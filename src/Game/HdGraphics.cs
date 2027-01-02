using System;
using UAlbion.Api.Eventing;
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
/// extras. The store has both sets, so they are exchanged between two pictures. Only if it isn't ready yet the game goes on for a moment, with a line that says so. If he
/// changes his mind meanwhile there is nothing to exchange, so nothing ever waits in a queue. The map isn't loaded again, and nothing but the pictures changes
/// </summary>
public sealed class HdGraphics : GameComponent
{
    const float SecondsOfResult = 2;
    const float MostSeconds = 20; // Something new comes onto the screen all the time? Then the rest is read when it is needed
    readonly HdSign _sign = new();
    readonly PictureStore _store;
    float _remaining; // Of the result
    float _waited;

    /// <param name="isReadingAhead">All HD pictures of the game, beside it, from the start of the program on</param>
    public HdGraphics(bool isReadingAhead = false)
    {
        AttachChild(_sign);
        _store = AttachChild(new PictureStore { IsReadingAhead = isReadingAhead });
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

    /// <summary>The other pictures aren't all there yet, and somebody waits for them</summary>
    public bool IsWaiting { get; private set; }

    /// <summary>The next switch works at once</summary>
    public bool IsReady => _store.IsReady;

    public string Describe() => FormattableString.Invariant($"{_store.MapCount} maps, {_store.BytesOnCard >> 20} MB on the graphics card {_store.State} | ahead {_store.StateAhead}");

    void Update(float seconds)
    {
        if (_remaining > 0 && (_remaining -= seconds) <= 0)
        {
            _remaining = 0;
            _sign.Show(null);
        }

        // The intro and the credits change their own pictures at once, see Film. They would only stumble over all the others
        if (TryResolve<IModApplier>() is not { HasHd: true } mods || TryResolve<IVideoManager>()?.IsFilmRunning == true)
            return;

        bool isWanted = ReadVar(V.User.Gameplay.HdGraphics);
        if (isWanted == mods.IsHd)
        {
            if (!IsWaiting)
                return;

            IsWaiting = _store.IsHurried = false; // He has changed his mind
            ShowResult(mods.IsHd);
            return;
        }

        _waited = IsWaiting ? _waited + seconds : 0;
        _store.IsHurried = true;
        _store.Look();
        if (_store.IsReady || _waited > MostSeconds)
        {
            Exchange(mods, isWanted);
            return;
        }

        if (IsWaiting)
            return;

        IsWaiting = true;
        _remaining = 0;
        _sign.Show(Assets.LoadStringSafe(Base.UAlbionString.HdGraphicsWorking));
    }

    void Exchange(IModApplier mods, bool isHd)
    {
        IsWaiting = _store.IsHurried = false;
        mods.SwitchHd(isHd);
        Raise(new PicturesChangedEvent());
        if (!_store.KeepsBoth)
        {
            _store.ForgetOthers();
            Raise(new GarbageCollectionEvent { IsThorough = true });
        }

        ShowResult(isHd);
    }

    void ShowResult(bool isHd)
    {
        _sign.Show($"{Assets.LoadStringSafe(Base.UAlbionString.HdGraphics)}: {Assets.LoadStringSafe(isHd ? Base.UAlbionString.On : Base.UAlbionString.Off).ToLower(System.Globalization.CultureInfo.CurrentCulture)}");
        _remaining = SecondsOfResult;
    }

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
            _text.Text = text ?? "";
            IsActive = text != null;
        }

        public override System.Numerics.Vector2 GetSize() => new(Place.Right, Place.Bottom);
        public override int Selection(Rectangle extents, int order, SelectionContext context) => order;
    }
}

[Event("toggle_hd", "Switches between the HD pictures and those of the original")]
public class ToggleHdGraphicsEvent : GameEvent;
