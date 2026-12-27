using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api;

namespace UAlbion.Tests;

/// <summary>The files of the game without some of them, and with settings of its own. Those are never written to the disk</summary>
sealed class HidingFileSystem(IFileSystem disk, Func<string, bool> isHidden, TestSettings settings) : IFileSystem
{
    /// <summary>Of these only the first half can be read</summary>
    public static Func<string, bool> IsDamaged { get; set; }

    /// <summary>Called when somebody empties a file and then begins to fill it</summary>
    public static Action<string> IsEmptied { get; set; }
    byte[] ReadHalf(string path) { var bytes = disk.ReadAllBytes(path); return bytes[..(bytes.Length / 2)]; }

    public bool IsReadOnly => disk.IsReadOnly;
    public string CurrentDirectory => disk.CurrentDirectory;
    public IFileSystem Duplicate(string currentDirectory) => new HidingFileSystem(disk.Duplicate(currentDirectory), isHidden, settings);
    bool IsSettings(string path) => settings != null && Path.GetFileName(path) == "settings.json";
    public bool FileExists(string path) => IsSettings(path) ? settings.Text != null : !isHidden(disk.ToAbsolutePath(path)) && disk.FileExists(path);
    public DateTime? GetLastWriteTime(string path) => FileExists(path) && !IsSettings(path) ? disk.GetLastWriteTime(path) : null;
    public bool DirectoryExists(string path) => !isHidden(disk.ToAbsolutePath(path) + "/") && disk.DirectoryExists(path);
    public IEnumerable<string> EnumerateFiles(string path, string filter = null) => disk.EnumerateFiles(path, filter).Where(x => !isHidden(disk.ToAbsolutePath(x)));
    public IEnumerable<string> EnumerateDirectories(string path) => disk.EnumerateDirectories(path);
    public void CreateDirectory(string path) => disk.CreateDirectory(path);
    public Stream OpenRead(string path) => isHidden(disk.ToAbsolutePath(path)) ? throw new FileNotFoundException(path) : IsDamaged?.Invoke(path) == true ? new MemoryStream(ReadHalf(path)) : disk.OpenRead(path);
    public Stream OpenWriteTruncate(string path) { IsEmptied?.Invoke(path); return disk.OpenWriteTruncate(path); }
    public void DeleteFile(string path) => disk.DeleteFile(path);
    public string ReadAllText(string path) => IsSettings(path) ? settings.Text : disk.ReadAllText(path);
    public void WriteAllText(string path, string fullText)
    {
        if (IsSettings(path)) settings.Text = fullText;
        else disk.WriteAllText(path, fullText);
    }

    public IEnumerable<string> ReadAllLines(string path) => disk.ReadAllLines(path);
    public byte[] ReadAllBytes(string path) => isHidden(disk.ToAbsolutePath(path)) ? throw new FileNotFoundException(path) : IsSettings(path) ? System.Text.Encoding.UTF8.GetBytes(settings.Text) : IsDamaged?.Invoke(path) == true ? ReadHalf(path) : disk.ReadAllBytes(path);
    public void WriteAllBytes(string path, ReadOnlySpan<byte> bytes) { IsEmptied?.Invoke(path); disk.WriteAllBytes(path, bytes); }
    public SafeWriting WriteSafely(string path, ReadOnlySpan<byte> bytes)
    {
        if (!IsSettings(path)) return disk.WriteSafely(path, bytes);
        settings.Text = System.Text.Encoding.UTF8.GetString(bytes);
        return SafeWriting.Exchanged;
    }

    public void Exchange(string source, string target) => disk.Exchange(source, target);
    public string ToAbsolutePath(string path) => disk.ToAbsolutePath(path);
}

/// <summary>What is in the file with the settings, null if there is none</summary>
sealed class TestSettings
{
    public string Text { get; set; }
}
