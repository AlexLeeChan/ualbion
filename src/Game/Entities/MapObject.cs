using System;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities;

public class MapObject : GameComponent
{
    readonly Vector3 _initialPosition;
    readonly Vector2 _size;
    readonly Vector3 _tileSize;
    readonly bool _onFloor;
    readonly bool _isBouncy;
    readonly bool _depthTest;
    readonly TilemapRequest _properties; // Of the map: its colours
    MapSprite _sprite;
    IMeshInstance _mesh;
    int _frame;
    bool _initialised;
    SpriteFlags _unshaded;
    bool _isHighlighted;

    public MapObject(MapObjectId id, Vector3 initialPosition, Vector2 size, Vector3 tileSize, bool onFloor, bool bouncy, bool depthTest, TilemapRequest properties = null)
    {
        Id = id;
        _initialPosition = initialPosition;
        _size = size;
        _tileSize = tileSize;
        _onFloor = onFloor;
        _isBouncy = bouncy;
        _depthTest = depthTest;
        _properties = properties;
        On<SlowClockEvent>(AdvanceFrame);
    }

    protected override void Subscribed()
    {
        if (_initialised)
            return;

        _initialised = true;
        var asset = Assets.LoadMapObject(Id);
        switch (asset)
        {
            case null:
                throw new AssetNotFoundException($"Could not find asset for id  {Id}");

            case ITexture:
                {
                    var keyFlags = _depthTest ? 0 : SpriteKeyFlags.NoDepthTest;
                    var flags =
                        _unshaded |
                        (_isHighlighted ? SpriteFlags.Highlight : 0) |
                        SpriteFlags.FlipVertical |
                        (_onFloor
                            ? SpriteFlags.Floor | SpriteFlags.MidAligned
                            : SpriteFlags.Billboard);

                    _sprite = AttachChild(new MapSprite(Id, _tileSize, DrawLayer.Billboards, keyFlags, flags, LoadPicture)
                    {
                        Size = _size,
                        Position = _initialPosition,
                        SelectionCallback = () => this
                    });
                    break;
                }

            case IMesh:
                {
                    // TODO: Load these from JSON or something
                    float widthCoefficient = 1 / 4.0f;
                    float heightCoefficient = 1 / 10.0f;

                    if (Id == Base.DungeonObject.Pylon)
                        widthCoefficient = 1 / 2.0f;

                    var manager = Resolve<IMeshManager>();
                    var adjustedSize = new Vector3(_size.X * widthCoefficient, _size.Y * heightCoefficient, _size.X * widthCoefficient);

                    _mesh = AttachChild(manager.BuildInstance(new MeshId(Id), _initialPosition, adjustedSize));
                    break;
                }

            default:
                throw new NotSupportedException($"Unsupported map object type {asset.GetType()} found for id {Id}");
        }
    }

    ITexture LoadPicture(IAssetId id)
    {
        var picture = Assets.LoadTexture(id);
        return _properties?.DayPalette is { } palette && ReadVar(V.User.Gameplay.HdMapColours)
            ? new PictureColours(palette, _properties.Id is MapId map ? map : MapId.None).Of(picture)
            : picture;
    }

    void AdvanceFrame(SlowClockEvent e)
    {
        if (_sprite != null)
        {
            if (_sprite.FrameCount <= 1) // Can't check this until after subscription
                Off<SlowClockEvent>();

            _frame++;
            _sprite.Frame = IsStandingStill && _sprite.FrameCount > 1
                ? _sprite.FrameCount / 2 // Get_object_graphics
                : AnimUtil.GetFrame(_frame, _sprite.FrameCount, _isBouncy);
        }

        // No mesh-animation branch: RE 6 confirmed Albion's 3D renderer has NO polygonal
        // mesh path — every dungeon object is a screen-aligned BILLBOARD whose only
        // animation is sprite-frame cycling (handled by the _sprite path above, FrameCount
        // at ObjectInfo+6, Properties bit0 = ping-pong = _isBouncy). The _mesh field has no
        // 1:1 counterpart to animate, so there is nothing to do here.
    }

    public MapObjectId Id { get; }

    /// <summary>People who don't move aren't animated</summary>
    public bool IsStandingStill { get; set; }

    /// <summary>A little lighter than it is, see <see cref="Map3D.UsableFields"/></summary>
    public bool IsHighlighted
    {
        get => _isHighlighted;
        set
        {
            _isHighlighted = value;
            SetFlags(value ? SpriteFlags.Highlight : 0, SpriteFlags.Highlight);
        }
    }

    /// <summary>The position the object was built at (tile contribution + sub-object offset).
    /// Used by Npc3D to derive each part's offset so the group can be repositioned.</summary>
    public Vector3 InitialPosition => _initialPosition;

    [DiagEdit(Style = DiagEditStyle.Position)]
    public Vector3 Position
    {
        get
        {
            if (_sprite != null)
                return _sprite.Position;
            if (_mesh != null)
                return _mesh.Position;
            return Vector3.Zero;
        }
        set
        {
            if (_sprite != null)
                _sprite.Position = value;

            _mesh?.SetPosition(value);
        }
    }

    public void SetFlags(SpriteFlags flag, SpriteFlags mask)
    {
        if (_sprite != null)
            _sprite.Flags = (_sprite.Flags & ~mask) | flag;
    }

    public override string ToString()
    {
        if (_sprite != null)
            return $"MapObjSprite {Id} @ {_sprite.TilePosition} {_sprite.Size.X}x{_sprite.Size.Y}";

        return "MapObjMesh";
    }

    static Vector4 GetRelativeObjectPosition(LabyrinthData labyrinth, SubObject subObject, float objectYScaling)
    {
        var offset = new Vector4(
            (float)subObject.X / SubObject.FieldSize,
            subObject.Y * objectYScaling / labyrinth.WallHeight,
            1 - (float)subObject.Z / SubObject.FieldSize, // Counted from the south
            0);

        return offset - new Vector4(0.5f, 0, 0.5f, 0);
    }

    /// <summary>Middle of the field, in fields</summary>
    public static MapObject Build(float tileX, float tileY, LabyrinthData labyrinth, SubObject subObject, TilemapRequest properties, bool depthTest = true)
    {
        ArgumentNullException.ThrowIfNull(labyrinth);
        ArgumentNullException.ThrowIfNull(properties);
        if (subObject == null) return null;
        if (subObject.ObjectInfoNumber >= labyrinth.Objects.Count)
        {
            ApiUtil.Assert(labyrinth.Objects.Count == 0
                ? $"Tried to place object with index {subObject.ObjectInfoNumber} in {labyrinth.Id}, but the labyrinth has no objects defined"
                : $"Tried to place object with index {subObject.ObjectInfoNumber} in {labyrinth.Id}, but the maximum defined index is {labyrinth.Objects.Count - 1}");
            return null;
        }

        if (labyrinth.Objects[subObject.ObjectInfoNumber] is not { } definition) return null;
        if (definition.Id.IsNone) return null;

        bool onFloor = (definition.Properties & LabyrinthObjectFlags.FloorObject) != 0;
        bool backAndForth = (definition.Properties & LabyrinthObjectFlags.Unk0) != 0;
        bool isUnshaded = (definition.Properties & LabyrinthObjectFlags.Unk1) != 0;

        var offset = GetRelativeObjectPosition(labyrinth, subObject, properties.ObjectYScaling);

        // Cut down on z-fighting. TODO: Find a better solution, still happens sometimes.
        var tweak = onFloor ? subObject.ObjectInfoNumber * (offset.Y < float.Epsilon ? 0.0001f : -0.0001f) : 0;
        offset.Y += tweak;

        Vector3 pos3 =
            tileX * properties.HorizontalSpacing
            + tileY * properties.VerticalSpacing
            + new Vector3(offset.X, offset.Y, offset.Z) * properties.Scale;

        var size =
                new Vector2(definition.MapWidth, definition.MapHeight)
                / new Vector2(labyrinth.EffectiveWallWidth, labyrinth.WallHeight)
            ;

        size *= new Vector2(properties.Scale.X, properties.Scale.Y);

        return new MapObject(
            definition.Id,
            pos3,
            size,
            labyrinth.TileSize,
            onFloor,
            backAndForth,
            depthTest,
            properties) { _unshaded = isUnshaded ? SpriteFlags.Unshaded : 0 };
    }
}
