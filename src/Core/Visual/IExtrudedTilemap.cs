using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core.Textures;

namespace UAlbion.Core.Visual;

public interface IExtrudedTilemap : IDisposable
{
    DungeonTilemapPipeline RendererId { get; set; }
    public Vector3 Scale { get; set; }
    public Vector3 Rotation { get; set; }
    public Vector3 Origin { get; set; }
    public Vector3 HorizontalSpacing { get; set; }
    public Vector3 VerticalSpacing { get; set; }
    public uint Width { get; set; }
    public uint AmbientLightLevel { get; set; }
    public uint FogColor { get; set; }
    public Vector4 Shade { get; set; } // #33: x=bump strength (0=off)
    public float ObjectYScaling { get; set; }
    int TileCount { get; set; }
    CompositedTexture DayWalls { get; }
    CompositedTexture DayFloors { get; }
    CompositedTexture NightWalls { get; }
    CompositedTexture NightFloors { get; }
    int FirstLuminousIndex { set; }
    ISet<int> AnimatedTiles { get; }
    void DefineFloor(int id, ITexture texture);
    /// <param name="isThing">This part of the wall is what one can do something with, see <see cref="EtmTileFlags.HighlightThing"/></param>
    void DefineWall(int id, ITexture texture, int x, int y, byte? transparentColour, bool isAlphaTested, byte? tint = null, bool isThing = false);
    /// <summary>Are walls with holes also drawn from inside, where the neighbouring field is open?</summary>
    bool HasBackSides { get; set; }
    void SetTile(int index, byte floorSubImage, byte ceilingSubImage, byte wallSubImage, int frame, EtmTileFlags flags);
}