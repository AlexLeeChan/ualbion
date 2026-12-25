using System;
using System.Collections.Generic;
using System.Numerics;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>Symbols on the automap, the numbers are those in the map and labyrinth data</summary>
public enum AutomapSymbol : byte
{
    None = 0,
    Wall = 1,
    RiddleMouth = 2,
    Teleporter = 3,
    Spinner = 4,
    Trap = 5,
    TrapDoor = 6,
    Special = 7,
    Monster = 8,
    ClosedDoor = 9,
    OpenDoor = 10,
    Merchant = 11,
    Tavern = 12,
    ClosedChest = 13,
    Exit = 14,
    OpenChest = 15,
    TrashHeap = 16,
    Person = 17,
    GotoPoint = 18,
    Event = 19
}

/// <summary>
/// The parchment with the plan of a map, as the original draws it (AUTOMAP.C). It consists of squares of 8 x 8 pixels, one for
/// every field of the map and at least four around it for the torn edge. Floors are small copies of the real ones,
/// walls are lines that join up with their neighbours, and the symbols are twice as large as a field and stand on it.
/// </summary>
public class AutomapPicture
{
    public const int FieldSize = 8;
    public const int SymbolSize = 16;
    public const int ScreenWidth = 360;
    public const int ScreenHeight = 192;
    const int Margin = 4;

    // The pictures in the order of the file. Corners and sides are stored in columns
    const int TopLeft = 0, TopRight = 64, BottomLeft = 128, BottomRight = 192;
    const int Top = 256, Bottom = Top + 4 * 16, Left = Bottom + 4 * 16, Right = Left + 3 * 16, Surface = Right + 3 * 16;
    const int Walls = Surface + 5 * 16;
    const int FirstSymbol = Walls + 16;
    static readonly int[] SymbolFrames = [4, 4, 4, 4, 4, 4, 4, 1, 1, 1, 1, 1, 1, 1, 1, 1, 8, 1]; // From the riddle mouth on
    static readonly int PartyHead = FirstSymbol + 46;
    static readonly int PartyFoot = PartyHead + 1;
    static readonly int PartyArrows = PartyHead + 2;

    // How often each version of a piece appears
    static readonly int[] HorizontalEdge = [3, 2, 2, 1];
    static readonly int[] VerticalEdge = [3, 3, 2];
    static readonly int[] Paper = [4, 4, 3, 4, 1];

    readonly int _mapWidth;
    readonly int _mapHeight;
    readonly int[] _ground; // Numbers of pictures, or -1 - number of a floor
    readonly AutomapSymbol[] _symbols;

    /// <summary>In fields, with the edge</summary>
    public int Width { get; }
    public int Height { get; }

    /// <summary>How much of it is seen at once, in pixels. In a wide window more than in the original</summary>
    public int ViewWidth { get; }

    public AutomapPicture(int mapWidth, int mapHeight, int mapNumber, int viewWidth = ScreenWidth)
    {
        ViewWidth = viewWidth;
        _mapWidth = mapWidth;
        _mapHeight = mapHeight;
        Width = Extent(mapWidth, viewWidth);
        Height = Extent(mapHeight, ScreenHeight);
        if (Width == Height)
            Width += 4;

        _ground = new int[Width * Height];
        _symbols = new AutomapSymbol[Width * Height];
        LayPaper((ushort)mapNumber);
    }

    static int Extent(int fields, int screen)
    {
        static int roundUp(int x) => (x + 3) / 4 * 4;
        int minimum = roundUp((screen + FieldSize - 1) / FieldSize);
        return fields > minimum - 2 * Margin ? roundUp(fields) + 2 * Margin : minimum;
    }

    /// <summary>Position of a field of the map, whose first one is (1, 1)</summary>
    (int X, int Y) Locate(int x, int y) => (x - 1 + (Width - _mapWidth) / 2, y - 1 + (Height - _mapHeight) / 2);
    int Index(int x, int y) { var (px, py) = Locate(x, y); return py * Width + px; }
    bool IsOnMap(int x, int y) => x >= 1 && y >= 1 && x <= _mapWidth && y <= _mapHeight;

    public (int X, int Y) Clamp(int x, int y) => (
        Math.Clamp(x, 0, Width * FieldSize - ViewWidth),
        Math.Clamp(y, 0, Height * FieldSize - ScreenHeight));

    /// <summary>Upper left corner of the screen in pixels when the party is to be in the middle</summary>
    public (int X, int Y) CentreOn(int x, int y)
    {
        var (px, py) = Locate(x, y);
        return Clamp((px - ViewWidth / FieldSize / 2) * FieldSize, (py - ScreenHeight / FieldSize / 2) * FieldSize);
    }

    void LayPaper(ushort seed)
    {
        // Corners
        Stamp(0, 0, 4, 10, TopLeft);
        Stamp(4, 0, 6, 4, TopLeft + 40);
        Stamp(Width - 10, 0, 6, 4, TopRight);
        Stamp(Width - 4, 0, 4, 10, TopRight + 24);
        Stamp(0, Height - 10, 4, 10, BottomLeft);
        Stamp(4, Height - 4, 6, 4, BottomLeft + 40);
        Stamp(Width - 10, Height - 4, 6, 4, BottomRight);
        Stamp(Width - 4, Height - 10, 4, 10, BottomRight + 24);

        // Everything else in squares of 4 x 4, where the number of the map decides which version is taken
        int next() => seed = (ushort)(seed * 17 + 87);
        for (int x = 10; x + 14 <= Width; x += 4) Stamp(x, 0, 4, 4, Top + 16 * Choose(HorizontalEdge, next() & 7));
        for (int x = 10; x + 14 <= Width; x += 4) Stamp(x, Height - 4, 4, 4, Bottom + 16 * Choose(HorizontalEdge, next() & 7));
        for (int y = 10; y + 14 <= Height; y += 4) Stamp(0, y, 4, 4, Left + 16 * Choose(VerticalEdge, next() & 7));
        for (int y = 10; y + 14 <= Height; y += 4) Stamp(Width - 4, y, 4, 4, Right + 16 * Choose(VerticalEdge, next() & 7));
        for (int y = 4; y + 8 <= Height; y += 4)
            for (int x = 4; x + 8 <= Width; x += 4)
                Stamp(x, y, 4, 4, Surface + 16 * Choose(Paper, next() >> 4 & 15));
    }

    static int Choose(int[] frequencies, int number)
    {
        int version = 0;
        while (number >= frequencies[version])
            number -= frequencies[version++];
        return version;
    }

    void Stamp(int left, int top, int width, int height, int picture)
    {
        for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
                _ground[(top + y) * Width + left + x] = picture + x * height + y;
    }

    public void SetFloor(int x, int y, int floor) => _ground[Index(x, y)] = -1 - floor;

    /// <param name="x">Field</param>
    /// <param name="y">Same</param>
    /// <param name="neighbours">Which neighbours are known walls: 1 = north, 2 = east, 4 = south, 8 = west</param>
    public void SetWall(int x, int y, int neighbours) => _ground[Index(x, y)] = Walls + neighbours;

    /// <summary>There is only one symbol on a field, the last one wins</summary>
    public void SetSymbol(int x, int y, AutomapSymbol symbol)
    {
        if (symbol > AutomapSymbol.Wall && symbol <= AutomapSymbol.Event && IsOnMap(x, y))
            _symbols[Index(x, y)] = symbol;
    }

    /// <summary>The symbol at a pixel of the parchment, and the field it stands on</summary>
    public (AutomapSymbol Symbol, int X, int Y) Find(int pixelX, int pixelY)
    {
        var (dx, dy) = Locate(1, 1);
        // Like the original, the field itself first. Its symbol also covers the field above and those to the right
        (int, int)[] candidates = [(0, 0), (0, 1), (-1, 0), (-1, 1)];
        foreach (var (ox, oy) in candidates)
        {
            int x = pixelX / FieldSize - dx + 1 + ox, y = pixelY / FieldSize - dy + 1 + oy;
            if (IsOnMap(x, y) && _symbols[Index(x, y)] is var symbol and not AutomapSymbol.None)
                return (symbol, x, y);
        }

        return (AutomapSymbol.None, 0, 0);
    }

    /// <summary>What is needed to draw. The pictures are 8 x 8 pixels up to the first symbol and 16 x 16 from there on</summary>
    public delegate uint Picture(int number, int x, int y);

    /// <param name="target">Width x height pixels</param>
    /// <param name="width">Size of the section</param>
    /// <param name="height">Same</param>
    /// <param name="scroll">Upper left corner of the section on the parchment in pixels</param>
    /// <param name="picture">Pixels of the automap graphics, 0 = transparent</param>
    /// <param name="floors">Pixels of the small floors, 8 x 8 each</param>
    /// <param name="party">Where the party is, and where it is looking if it has a compass (0 = north .. 7, clockwise)</param>
    /// <param name="time">For the moving symbols</param>
    public void Draw(Span<uint> target, int width, int height, (int X, int Y) scroll, Picture picture, IReadOnlyDictionary<int, uint[]> floors, (int X, int Y, int? Direction)? party, int time)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(floors);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int px = x + scroll.X, py = y + scroll.Y;
                if (px < 0 || py < 0 || px >= Width * FieldSize || py >= Height * FieldSize)
                    continue;

                int ground = _ground[py / FieldSize * Width + px / FieldSize];
                int sx = px % FieldSize, sy = py % FieldSize;
                target[y * width + x] = ground >= 0
                    ? picture(ground, sx, sy)
                    : floors.TryGetValue(-1 - ground, out var floor) ? floor[sy * FieldSize + sx] : 0xff000000;
            }
        }

        // From north to south, so that symbols in front cover those behind them. The party is drawn with its row
        for (int cy = 0; cy < Height; cy++)
        {
            for (int cx = 0; cx < Width; cx++)
            {
                var symbol = _symbols[cy * Width + cx];
                if (symbol != AutomapSymbol.None)
                {
                    int frames = SymbolFrames[(int)symbol - 2];
                    int number = FirstSymbol;
                    for (int i = 0; i < (int)symbol - 2; i++)
                        number += SymbolFrames[i];

                    DrawSymbol(target, width, height, cx * FieldSize - scroll.X, (cy - 1) * FieldSize - scroll.Y, picture, number + (time + cx + 1 + cy * Width) % 8 % frames);
                }
            }
        }

        if (party is not { } p)
            return;

        var (partyX, partyY) = Locate(p.X, p.Y);
        int left = partyX * FieldSize - scroll.X, top = partyY * FieldSize - scroll.Y;
        DrawSymbol(target, width, height, left, top - FieldSize, picture, PartyFoot);
        DrawSymbol(target, width, height, left, top - 3 * FieldSize, picture, p.Direction is { } direction ? PartyArrows + direction : PartyHead);
    }

    static void DrawSymbol(Span<uint> target, int width, int height, int left, int top, Picture picture, int number)
    {
        for (int y = Math.Max(0, -top); y < SymbolSize && top + y < height; y++)
        {
            for (int x = Math.Max(0, -left); x < SymbolSize && left + x < width; x++)
            {
                uint colour = picture(number, x, y);
                if (colour != 0)
                    target[(top + y) * width + left + x] = colour;
            }
        }
    }

    /// <summary>Mean colours of a picture, shrunk to 8 x 8 pixels (Shrink_floor)</summary>
    public static uint[] Shrink(int width, int height, Func<int, int, uint> pixel)
    {
        ArgumentNullException.ThrowIfNull(pixel);
        var result = new uint[FieldSize * FieldSize];
        for (int j = 0; j < FieldSize; j++)
        {
            for (int i = 0; i < FieldSize; i++)
            {
                var sum = Vector3.Zero;
                int count = 0;
                for (int y = j * height / FieldSize; y < Math.Max(j * height / FieldSize + 1, (j + 1) * height / FieldSize); y++)
                {
                    for (int x = i * width / FieldSize; x < Math.Max(i * width / FieldSize + 1, (i + 1) * width / FieldSize); x++)
                    {
                        uint c = pixel(x, y);
                        sum += new Vector3(c & 0xff, c >> 8 & 0xff, c >> 16 & 0xff);
                        count++;
                    }
                }

                sum /= count;
                result[j * FieldSize + i] = 0xff000000 | (uint)sum.X | (uint)sum.Y << 8 | (uint)sum.Z << 16;
            }
        }

        return result;
    }
}
