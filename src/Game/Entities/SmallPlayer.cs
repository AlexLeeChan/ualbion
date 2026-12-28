using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;

namespace UAlbion.Game.Entities;

public class SmallPlayer : Component
{
    readonly PartyMemberId _id;
    readonly Func<(Vector3, int)> _positionFunc;
    readonly Vector3 _tileSize;
    readonly MapSprite _sprite;

    public SmallPlayer(PartyMemberId charId, Func<(Vector3, int)> positionFunc, Vector3 tileSize)
    {
        On<FastClockEvent>(_ => Update());
        On<PartyPlacedEvent>(_ => Update());

        _id = charId;
        _positionFunc = positionFunc;
        _tileSize = tileSize;
        _sprite = AttachChild(new MapSprite(
            charId.ToSmallGfx(),
            tileSize,
            DrawLayer.Character,
            0,
            SpriteFlags.LeftAligned));
    }

    protected override void Subscribed() => Update();

    void Update()
    {
        var (pos, frame) = _positionFunc();
        float scale = _sprite.Scale = PeopleSizes.GetScale(ReadVar(V.User.Gameplay.PeopleSize));
        var larger = new Vector3((scale - 1) / 2 * _sprite.Size.X, (scale - 1) * _sprite.Size.Y, 0) / _tileSize; // The feet stay where they are
        _sprite.TilePosition = pos + new Vector3(0.0f, -1.0f, 0.0f) - larger; // TODO: Hacky, find a better way of fixing.
        _sprite.Frame = frame;
    }

    public override string ToString() => $"SPlayer {_id}";
}
