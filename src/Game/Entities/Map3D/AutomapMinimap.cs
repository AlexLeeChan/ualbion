using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>#43: the automap as a small picture in the upper right corner. Not in the original, off by default.</summary>
public class AutomapMinimap(IAutomapper automapper, int mapWidth, int mapHeight) : GameComponent
{
    const float Box = 0.75f; // Of the longer side in normalised coordinates
    const float Margin = 0.02f;
    SimpleTexture<uint> _texture;
    Sprite _sprite;

    protected override void Subscribed() => Refresh();
    protected override void Unsubscribed() => Remove();

    void Remove()
    {
        if (_sprite != null)
            RemoveChild(_sprite);
        _sprite = null;
    }

    public void Refresh()
    {
        if (Exchange == null)
            return;

        if (!ReadVar(V.Game.Graphics.Minimap))
        {
            Remove();
            return;
        }

        int width = mapWidth * AutomapPicture.FieldSize, height = mapHeight * AutomapPicture.FieldSize;
        var map = automapper.Compose();
        _texture ??= new SimpleTexture<uint>(new SpriteId(AssetType.AutomapGfx, 999), "Minimap", width, height,
            [new Region(Vector2.Zero, new Vector2(width, height), new Vector2(width, height), 0)]);

        var edge = ((map.Width - mapWidth) / 2 * AutomapPicture.FieldSize, (map.Height - mapHeight) / 2 * AutomapPicture.FieldSize);
        automapper.Draw(map, _texture.MutablePixelData, width, height, edge, 0);

        float aspect = width / (float)height;
        var size = aspect >= 1 ? new Vector2(Box, Box / aspect) : new Vector2(Box * aspect, Box);
        _sprite ??= AttachChild(new Sprite(SpriteId.None, DrawLayer.Interface, SpriteKeyFlags.NoTransform, SpriteFlags.LeftAligned | SpriteFlags.FlipVertical, _ => _texture));
        _sprite.Position = new Vector3(1f - size.X - Margin, 1f - size.Y - Margin, 0);
        _sprite.Size = size;
    }
}
