using System;
using System.Buffers.Binary;

namespace UAlbion.Formats.Assets;

/// <summary>
/// Maps, scripts and events don't name a song but a kind of music. For each kind there is a song and a bed of sounds that plays along
/// (Set_music). The two lists are part of the program of the original and are read from there. They lie behind each other in every known
/// version, but not at the same place, so they are found by how the first one begins.
/// </summary>
public class MapMusicTable
{
    const int Count = 60;
    const int LastUsed = 59; // The last entry is never asked for
    readonly int[] _songs;
    readonly int[] _ambients;

    public MapMusicTable(int[] songs, int[] ambients)
    {
        ArgumentNullException.ThrowIfNull(songs);
        ArgumentNullException.ThrowIfNull(ambients);
        _songs = songs;
        _ambients = ambients;
    }

    /// <summary>The numbers of the songs, 0 = silence. False if this kind of music doesn't exist, everything stays as it is then.</summary>
    public bool TryGet(int music, out int song, out int ambient)
    {
        (song, ambient) = (0, 0);
        if (music is <= 0 or > LastUsed || music > _songs.Length)
            return false;

        (song, ambient) = (_songs[music - 1], _ambients[music - 1]);
        return true;
    }

    /// <summary>Null if the lists aren't there</summary>
    public static MapMusicTable Find(ReadOnlySpan<byte> program)
    {
        // Kinds 1 to 4 are the songs of the same number, then come twelve without a song
        const int beginning = 16;
        Span<byte> pattern = stackalloc byte[2 * beginning];
        pattern.Clear();
        for (int i = 0; i < 4; i++)
            pattern[2 * i] = (byte)(i + 1);

        int offset = program.IndexOf(pattern);
        if (offset < 0 || offset + 4 * Count > program.Length)
            return null;

        return new MapMusicTable(Read(program[offset..]), Read(program[(offset + 2 * Count)..]));
    }

    static int[] Read(ReadOnlySpan<byte> data)
    {
        var result = new int[Count];
        for (int i = 0; i < Count; i++)
            result[i] = BinaryPrimitives.ReadUInt16LittleEndian(data[(2 * i)..]);
        return result;
    }
}
