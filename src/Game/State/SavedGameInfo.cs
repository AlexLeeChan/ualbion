using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using UAlbion.Api;
using UAlbion.Config;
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

    /// <summary>
    /// Has the writing of this game not come to its end, e.g. as the program was gone? Then there is a copy beside it (<see cref="IFileSystem.WriteSafely"/>), and its name tells which of them counts: beside
    /// <see cref="SafeFile.WholeOf"/> the saved game may be a mix of two, so the copy is the good one. Beside <see cref="SafeFile.CopiesOf"/> nobody has touched the saved game, so it counts if it can be read.
    /// The good one gets its place, and what nobody needs any more goes. Costs nothing if there is no copy
    /// </summary>
    /// <param name="tell">What has been done</param>
    /// <returns>What is to be read: the saved game, or the copy if it can't take its place</returns>
    public static string Mend(IFileSystem disk, IAssetManager assets, string savePath, Action<string> tell)
    {
        ArgumentNullException.ThrowIfNull(disk);
        ArgumentNullException.ThrowIfNull(tell);
        var whole = SafeFile.WholeOf(savePath);
        bool isWrittenOver = disk.FileExists(whole);
        var copies = SafeFile.CopiesOf(savePath).Where(disk.FileExists).ToList();
        if (!isWrittenOver && copies.Count == 0)
            return savePath;

        if (isWrittenOver && SafeFile.IsWholeOutdated(disk.GetLastWriteTime(savePath), disk.GetLastWriteTime(whole)) && IsReadable(disk, assets, savePath))
        {
            // Left from long ago, and somebody has saved there since. The saved game counts, and the copy gets out of the way
            isWrittenOver = false;
            var old = SafeFile.OldOf(savePath);
            try
            {
                disk.Exchange(whole, old);
                tell($"{whole} is older than the saved game. It's {System.IO.Path.GetFileName(old)} now, and not used");
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { tell($"{whole} is older than the saved game and isn't used: {e.Message}"); }
        }

        string good = isWrittenOver && IsReadable(disk, assets, whole) ? whole : null;
        if (good == null && disk.FileExists(savePath) && IsReadable(disk, assets, savePath))
            good = savePath;
        good ??= copies.Where(x => IsReadable(disk, assets, x)).OrderByDescending(x => disk.GetLastWriteTime(x)).FirstOrDefault();
        if (good == null)
            return savePath; // Nobody knows better, so nothing is thrown away

        if (good != savePath)
        {
            try { disk.Exchange(good, savePath); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
            {
                tell($"The writing of {savePath} had been interrupted, {good} is read instead. It can't take its place: {e.Message}");
                return good;
            }

            tell($"The writing of {savePath} had been interrupted, {System.IO.Path.GetFileName(good)} has taken its place");
        }

        foreach (var x in (isWrittenOver ? copies.Append(whole) : copies).Where(x => x != good && disk.FileExists(x)))
        {
            try { disk.DeleteFile(x); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { tell($"{x} is of no use any more, but can't be deleted: {e.Message}"); }
        }

        return savePath;
    }

    /// <summary>All of them, before they are listed</summary>
    public static void MendAll(IFileSystem disk, IAssetManager assets, IPathResolver resolver, Action<string> tell)
    {
        for (int i = 1; i <= SavedGameList.HighestPlace; i++)
            Mend(disk, assets, SavedGameList.GetPath(resolver, i), tell);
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
