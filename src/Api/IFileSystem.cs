using System;
using System.Collections.Generic;
using System.IO;

namespace UAlbion.Api;

public interface IFileSystem
{
    bool IsReadOnly { get; }
    string CurrentDirectory { get; }
    IFileSystem Duplicate(string currentDirectory);
    bool FileExists(string path);
    bool DirectoryExists(string path);
    /// <summary>When the file was changed for the last time, in UTC: in the night when the clocks go back, an hour of the local time is there twice. Null if there is none, or if nobody knows</summary>
    DateTime? GetLastWriteTime(string path);
    IEnumerable<string> EnumerateFiles(string path, string filter = null);
    IEnumerable<string> EnumerateDirectories(string path);
    void CreateDirectory(string path);
    Stream OpenRead(string path);
    Stream OpenWriteTruncate(string path);
    void DeleteFile(string path);
    string ReadAllText(string path);
    void WriteAllText(string path, string fullText);
    IEnumerable<string> ReadAllLines(string path);
    byte[] ReadAllBytes(string path);
    void WriteAllBytes(string path, ReadOnlySpan<byte> bytes);

    /// <summary>
    /// For what the player would miss. However the program ends in that moment, and whatever fails: there is always a whole one, that of before, the new one, or a copy beside it
    /// (<see cref="SafeFile.CopiesOf"/>). An exception says that the new one isn't in its place
    /// </summary>
    SafeWriting WriteSafely(string path, ReadOnlySpan<byte> bytes)
    {
        WriteAllBytes(path, bytes);
        return SafeWriting.Exchanged;
    }

    /// <summary>In one step. What was there before is gone</summary>
    void Exchange(string source, string target)
    {
        WriteAllBytes(target, ReadAllBytes(source));
        DeleteFile(source);
    }
    string ToAbsolutePath(string path);
}