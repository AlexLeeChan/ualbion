using System;
using System.Globalization;
using System.Security.Cryptography;
using UAlbion.Api;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Save;

namespace UAlbion.Game.State;

/// <summary>What the lists of saved games show</summary>
/// <param name="Name">Null if it has none, or if it can't be read</param>
/// <param name="SavedAt">When it was saved, by the clock on the wall</param>
/// <param name="ElapsedTime">In the game</param>
public record SavedGameInfo(string Name, DateTimeOffset? SavedAt, TimeSpan? ElapsedTime)
{
    const string TimeFormat = "yyyy-MM-ddTHH:mm:sszzz";

    /// <summary>
    /// The file of the original has no place for the time, and that of the file itself is lost as soon as somebody copies it. So it is in a
    /// file beside it, together with a fingerprint: whatever else writes, replaces or brings back a saved game knows nothing about that file
    /// </summary>
    static string TimePath(string savePath) => savePath + ".time";

    static string Fingerprint(IFileSystem disk, string savePath) => Convert.ToHexString(SHA256.HashData(disk.ReadAllBytes(savePath)))[..32];

    /// <summary>To be called when the saved game has been written and closed</summary>
    public static void WriteTime(IFileSystem disk, string savePath, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(disk);
        disk.WriteAllText(TimePath(savePath), $"{now.ToString(TimeFormat, CultureInfo.InvariantCulture)} {Fingerprint(disk, savePath)}\n");
    }

    static DateTimeOffset? ReadTime(IFileSystem disk, string savePath)
    {
        try
        {
            if (disk.FileExists(TimePath(savePath))
                && disk.ReadAllText(TimePath(savePath)).Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries) is [var time, var fingerprint, ..]
                && DateTimeOffset.TryParseExact(time, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var savedAt)
                && fingerprint == Fingerprint(disk, savePath))
            {
                return savedAt;
            }
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { } // Then that of the file has to do

        return disk.GetLastWriteTime(savePath) is { } written ? new DateTimeOffset(written).ToLocalTime() : null;
    }

    /// <summary>
    /// Can it be loaded? One in a format of the future counts as well: whoever loads it is told what is the matter with it
    /// </summary>
    public static bool IsReadable(IFileSystem disk, IAssetManager assets, string savePath)
    {
        ArgumentNullException.ThrowIfNull(disk);
        ArgumentNullException.ThrowIfNull(assets);
        try
        {
            using (var file = disk.OpenRead(savePath))
                if (SavedGame.ReadMark(file) > SavedGame.CurrentMark)
                    return true;

            return assets.LoadSavedGame(savePath) != null;
        }
        catch (Exception e) when (!UAlbion.Core.CoreUtil.IsCriticalException(e)) { return false; }
    }

    /// <summary>Null if there is none</summary>
    public static SavedGameInfo Load(IFileSystem disk, string savePath)
    {
        ArgumentNullException.ThrowIfNull(disk);
        if (!disk.FileExists(savePath))
            return null;

        (string Name, TimeSpan? ElapsedTime) header = default;
        try
        {
            using var s = AlbionSerdes.CreateReader(disk.OpenRead(savePath));
            header = SavedGame.ReadHeader(s);
        }
        catch (Exception e) when (!UAlbion.Core.CoreUtil.IsCriticalException(e)) { } // Damaged. It still is in its place in the list

        return new SavedGameInfo(header.Name, ReadTime(disk, savePath), header.ElapsedTime);
    }

    /// <summary>The day and the hour, the year only if it isn't this one</summary>
    /// <param name="format">As the language has it, see UAlbionString.SaveTime</param>
    /// <param name="formatWithYear">See UAlbionString.SaveTimeWithYear</param>
    public string DescribeTime(DateTime now, string format, string formatWithYear)
    {
        if (SavedAt?.DateTime is not { } time)
            return "";

        try { return time.ToString(time.Year == now.Year ? format : formatWithYear, CultureInfo.InvariantCulture); }
        catch (FormatException) { return time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); } // A mistake in a translation
    }
}
