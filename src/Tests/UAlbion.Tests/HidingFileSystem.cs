using System;
using System.Collections.Generic;
using System.IO;
using UAlbion.Api;

namespace UAlbion.Tests;

/// <summary>The files of the game without some of them</summary>
sealed class HidingFileSystem(IFileSystem disk, Func<string, bool> isHidden) : IFileSystem
{
    public bool IsReadOnly => disk.IsReadOnly;
    public string CurrentDirectory => disk.CurrentDirectory;
    public IFileSystem Duplicate(string currentDirectory) => new HidingFileSystem(disk.Duplicate(currentDirectory), isHidden);
    public bool FileExists(string path) => !isHidden(disk.ToAbsolutePath(path)) && disk.FileExists(path);
    public bool DirectoryExists(string path) => !isHidden(disk.ToAbsolutePath(path) + "/") && disk.DirectoryExists(path);
    public IEnumerable<string> EnumerateFiles(string path, string filter = null) => disk.EnumerateFiles(path, filter);
    public IEnumerable<string> EnumerateDirectories(string path) => disk.EnumerateDirectories(path);
    public void CreateDirectory(string path) => disk.CreateDirectory(path);
    public Stream OpenRead(string path) => isHidden(disk.ToAbsolutePath(path)) ? throw new FileNotFoundException(path) : disk.OpenRead(path);
    public Stream OpenWriteTruncate(string path) => disk.OpenWriteTruncate(path);
    public void DeleteFile(string path) => disk.DeleteFile(path);
    public string ReadAllText(string path) => disk.ReadAllText(path);
    public void WriteAllText(string path, string fullText) => disk.WriteAllText(path, fullText);
    public IEnumerable<string> ReadAllLines(string path) => disk.ReadAllLines(path);
    public byte[] ReadAllBytes(string path) => disk.ReadAllBytes(path);
    public void WriteAllBytes(string path, ReadOnlySpan<byte> bytes) => disk.WriteAllBytes(path, bytes);
    public string ToAbsolutePath(string path) => disk.ToAbsolutePath(path);
}
