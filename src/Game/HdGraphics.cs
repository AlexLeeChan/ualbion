using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;

namespace UAlbion.Game;

/// <summary>
/// Shows the HD pictures or those of the original, while the game goes on. What the player wants is in the settings, whoever has changed it there: F11, the options, the
/// extras. The other pictures are read beside the game, then all of them are exchanged at once. If he changes his mind meanwhile, what has been read is thrown away, so
/// nothing ever waits in a queue. The map isn't loaded again, and nothing but the pictures changes
/// </summary>
public sealed class HdGraphics : GameComponent, IDisposable
{
    const float SecondsOfResult = 2;
    const int PicturesUntilTidy = 3; // Until everybody has drawn once with the new ones, and the lists of what is drawn have forgotten the old ones
    readonly HdSign _sign = new();
    const int MostRounds = 3;
    readonly HashSet<AssetId> _asked = [];
    readonly Dictionary<AssetId, AssetLoadResult> _pictures = [];
    Task<IReadOnlyDictionary<AssetId, AssetLoadResult>> _reading;
    int _rounds;
    CancellationTokenSource _cancel;
    float _remaining; // Of the result
    int _untilTidy;

    public HdGraphics()
    {
        AttachChild(_sign);
        On<ToggleHdGraphicsEvent>(_ =>
        {
            if (TryResolve<IModApplier>()?.HasHd != true)
                return;

            var settings = Resolve<Api.Settings.ISettings>();
            V.User.Gameplay.HdGraphics.Write(settings, !ReadVar(V.User.Gameplay.HdGraphics));
            settings.Save(); // Who knows how the program ends
        });
        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
    }

    /// <summary>The other pictures are being read</summary>
    public bool IsReading => _reading != null;

    void Update(float seconds)
    {
        if (_untilTidy > 0 && --_untilTidy == 0)
            Raise(new GarbageCollectionEvent { IsThorough = true }); // Hundreds of MB that nobody needs any more

        if (_remaining > 0 && (_remaining -= seconds) <= 0)
        {
            _sign.Show(null);
            Raise(new GarbageCollectionEvent { IsThorough = true }); // What the graphics card has given back since then
        }

        if (TryResolve<IModApplier>() is not { HasHd: true } mods)
            return;

        bool isWanted = ReadVar(V.User.Gameplay.HdGraphics);
        if (_reading == null)
        {
            // The intro and the credits have no other pictures, and would only stumble
            if (isWanted != mods.IsHd && TryResolve<IVideoManager>()?.IsFilmRunning != true)
                Begin(mods, isWanted);
        }
        else if (isWanted == mods.IsHd) // He has changed his mind
        {
            Stop();
            ShowResult(mods.IsHd);
        }
        else if (_reading.IsCompleted && TryResolve<IVideoManager>()?.IsFilmRunning != true)
            Continue(mods, isWanted);
    }

    void Begin(IModApplier mods, bool isHd)
    {
        _cancel = new CancellationTokenSource();
        Read(mods, isHd, FindNew());
        _remaining = 0;
        _sign.Show(Assets.LoadStringSafe(Base.UAlbionString.HdGraphicsWorking));
    }

    List<AssetId> FindNew()
    {
        var e = new PicturesInUseEvent();
        Raise(e);
        return e.Ids.Select(x => AssetId.FromUInt32(x.ToUInt32())).Where(_asked.Add).ToList();
    }

    void Read(IModApplier mods, bool isHd, List<AssetId> ids)
    {
        _rounds++;
        _reading = mods.ReadPictures(isHd, ids, _cancel.Token);
    }

    void Continue(IModApplier mods, bool isHd)
    {
        if (_reading.IsFaulted)
            Error($"Reading the pictures failed, they are read as they are needed: {_reading.Exception?.GetBaseException().Message}");
        else foreach (var (id, picture) in _reading.Result)
            _pictures[id] = picture;

        // Perhaps the party has gone somewhere else meanwhile
        if (_rounds < MostRounds && FindNew() is { Count: > 0 } more)
        {
            Read(mods, isHd, more);
            return;
        }

        mods.SwitchHd(isHd, _pictures);
        Stop();
        Raise(new PicturesChangedEvent());
        _untilTidy = PicturesUntilTidy;
        ShowResult(isHd);
    }

    void ShowResult(bool isHd)
    {
        _sign.Show($"{Assets.LoadStringSafe(Base.UAlbionString.HdGraphics)}: {Assets.LoadStringSafe(isHd ? Base.UAlbionString.On : Base.UAlbionString.Off).ToLower(System.Globalization.CultureInfo.CurrentCulture)}");
        _remaining = SecondsOfResult;
    }

    void Stop()
    {
        _cancel?.Cancel();
        _cancel?.Dispose();
        (_cancel, _reading, _rounds) = (null, null, 0);
        _asked.Clear();
        _pictures.Clear();
    }

    protected override void Unsubscribed() => Stop();
    public void Dispose() => Stop();

    /// <summary>One line at the lower left edge of the view. Nothing can be done with it, and nothing below it is hidden from the mouse</summary>
    sealed class HdSign : Dialog
    {
        static readonly Rectangle Place = new(5, 180, 200, 10);
        readonly SimpleText _text = new("");

        public HdSign() : base(DialogPositioning.TopLeft, int.MaxValue - 1)
        {
            AttachChild(new FixedPosition(Place, _text));
            IsActive = false;
        }

        public void Show(string text)
        {
            if (text != null)
                _text.Text = text;
            IsActive = text != null;
        }

        public override System.Numerics.Vector2 GetSize() => new(Place.Right, Place.Bottom);
        public override int Selection(Rectangle extents, int order, SelectionContext context) => order;
    }
}

[Event("toggle_hd", "Switches between the HD pictures and those of the original")]
public class ToggleHdGraphicsEvent : GameEvent;
