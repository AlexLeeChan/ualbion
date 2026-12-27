using System;
using UAlbion.Api.Settings;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Turning in 3D can be faster. It is for the player's own turning, with the keys, the mouse and the corners</summary>
[Collection(GameDataCollection.Name)]
public class TurnSpeedTests
{
    readonly MouseGame _game = new("Map.Drinno 32 8");
    ICamera Camera => _game.Exchange.Resolve<ICameraProvider>().Camera;
    void Set(int speed) => V.User.Gameplay.TurnSpeed.Write(_game.Exchange.Resolve<ISettings>(), speed);
    static float Degrees(float x) => x * 180 / MathF.PI;

    float Turned(Action deed)
    {
        float before = Camera.Yaw;
        deed();
        return MathF.Abs(Degrees(MathF.IEEERemainder(Camera.Yaw - before, MathF.Tau))); // The yaw begins anew after a full turn
    }

    [GameDataFact]
    public void ItIsAsInTheOriginalUnlessSomebodyChoosesIt() => Assert.Equal(0, V.User.Gameplay.TurnSpeed.Read(_game.Exchange.Resolve<ISettings>()));

    /// <summary>It counts at once, without a new map. Values from a file that nobody knows are the nearest one that is known</summary>
    [GameDataTheory]
    [InlineData(0, 1)]
    [InlineData(1, 1.5f)]
    [InlineData(2, 2)]
    [InlineData(7, 2)]
    [InlineData(-1, 1)]
    public void TheKeysTheMouseAndTheCorners(int speed, float scale)
    {
        const int frames = 12;
        Set(0);
        float byKey = Turned(() => _game.Hold(Key.Left, frames));
        _game.Point((20, 60));
        float byMouse = Turned(() => { _game.Press(); _game.Frames(frames); _game.Release(); });
        Assert.InRange(byKey, 20, 35);

        Set(speed);
        _game.Point((180, 215));
        Assert.Equal(byKey * scale, Turned(() => _game.Hold(Key.Left, frames)), 0.05f);
        _game.Point((20, 60));
        Assert.Equal(byMouse * scale, Turned(() => { _game.Press(); _game.Frames(frames); _game.Release(); }), 0.05f);

        // A quarter turn takes less time, and ends exactly where it should
        _game.Point((5, 5));
        int needed = 0;
        float quarter = Turned(() =>
        {
            float last;
            _game.Press();
            _game.Release();
            do
            {
                last = Camera.Yaw;
                _game.Frame();
                needed++;
            } while (Camera.Yaw != last);
        });
        Assert.Equal(90, quarter, 0.01f);
        Assert.InRange(needed, 90 / 225f / scale * 30 - 4, 90 / 225f / scale * 30 + 2);
    }

    /// <summary>When a picture takes long it doesn't turn farther in one go than before</summary>
    [GameDataFact]
    public void ALongPictureDoesNotMakeItJump()
    {
        float once(int speed)
        {
            Set(speed);
            _game.Raise(new EngineUpdateEvent(3)); // That long was the last one
            return Turned(() => _game.Raise(new PartyMove3DEvent { Yaw = 1 }));
        }

        float normal = once(0);
        Assert.Equal(normal, once(1), 0.01f);
        Assert.Equal(normal, once(2), 0.01f);
    }

    /// <summary>Walking is as fast as ever, and so is what others do with the party: turning to somebody who speaks, and floors that spin</summary>
    [GameDataFact]
    public void NothingElseIsFaster()
    {
        (float Walk, int Face, int Spin) all(int speed)
        {
            Set(speed);
            _game.Raise(new UAlbion.Formats.ScriptEvents.PartyJumpEvent(32, 8));
            _game.Raise(new UAlbion.Formats.ScriptEvents.PartyTurnEvent(UAlbion.Formats.Direction.North));
            _game.Frame();
            var start = Camera.Position;
            _game.Raise(new PartyMove3DEvent { Velocity = new System.Numerics.Vector2(0, -1) });
            float walked = (Camera.Position - start).Length();
            int until()
            {
                int n = 0;
                float last;
                do
                {
                    last = Camera.Yaw;
                    _game.Frame();
                    n++;
                } while (Camera.Yaw != last && n < 500);
                return n;
            }

            _game.Raise(new PartyTurn3DEvent(90)); // The player has just turned by himself
            until();
            var tile = _game.Exchange.Resolve<UAlbion.Game.IMapManager>().Current.TileSize;
            _game.Raise(new PartyFace3DEvent(Camera.Position.X / tile.X, Camera.Position.Z / tile.Z + 5));
            int face = until();
            _ = _game.Exchange.RaiseA(new SpinnerEvent(0), null);
            return (walked, face, until());
        }

        var normal = all(0);
        Assert.True(normal.Face > 5 && normal.Spin > 20, $"{normal}");
        var fastest = all(2);
        Assert.Equal((normal.Face, normal.Spin), (fastest.Face, fastest.Spin));
        Assert.Equal(normal.Walk, fastest.Walk, 0.001f);
    }
}
