using System;
using UAlbion.Config;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities;

/// <summary>
/// How large the figures on 2D maps are compared with the map around them. It is only the drawing: their feet stay where they are, and fields, ways and events know
/// nothing of it. Things and animals that are only moved like people stay as they are.
/// </summary>
public enum PeopleSize
{
    Original,
    Larger,
    Large
}

public static class PeopleSizes
{
    static readonly float[] Scales = [1, 1.25f, 1.4f];

    public static PeopleSize Read(int setting) => (PeopleSize)Math.Clamp(setting, 0, (int)PeopleSize.Large);
    public static PeopleSize Next(PeopleSize size) => (PeopleSize)(((int)size + 1) % ((int)PeopleSize.Large + 1));
    public static float GetScale(int setting) => Scales[(int)Read(setting)];
    public static float GetScale(int setting, SpriteId picture) => IsFigure(picture) ? GetScale(setting) : 1;

    /// <summary>
    /// Is it a person or a monster? It depends on the picture: the data says "person" of flies and pigs on some maps and "thing" on others, and of a ship
    /// and of the computer of the Toronto as well
    /// </summary>
    public static bool IsFigure(SpriteId picture) => picture.Type switch
    {
        AssetType.NpcSmallGfx => (Base.NpcSmallGfx)picture.Id is not (
            Base.NpcSmallGfx.Parrot or Base.NpcSmallGfx.Pig or Base.NpcSmallGfx.CatLivestock or Base.NpcSmallGfx.Toad
            or Base.NpcSmallGfx.Flies or Base.NpcSmallGfx.LargeInsect or Base.NpcSmallGfx.InsectSwarm or Base.NpcSmallGfx.InsectSwarm2
            or Base.NpcSmallGfx.Ship or Base.NpcSmallGfx.ScoutShip),
        AssetType.NpcLargeGfx => (Base.NpcLargeGfx)picture.Id != Base.NpcLargeGfx.CPU,
        AssetType.PartyLargeGfx or AssetType.PartySmallGfx => true,
        _ => false
    };
}
