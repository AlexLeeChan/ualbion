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

    /// <summary>For what the player would miss. However the program ends in that moment: either all of it is there afterwards, or what was there before</summary>
    void WriteSafely(string path, ReadOnlySpan<byte> bytes) => WriteAllBytes(path, bytes);
    string ToAbsolutePath(string path);
}