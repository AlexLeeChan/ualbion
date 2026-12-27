using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace UAlbion.Api;

public class FileSystem : IFileSystem
{
    string _currentDirectory;
    public FileSystem(string currentDirectory) => CurrentDirectory = currentDirectory;

    public bool IsReadOnly => false;
    public string CurrentDirectory
    {
        get => _currentDirectory;
        set
        {
            if (!DirectoryExists(value))
                throw new InvalidOperationException($"Tried to set current directory to \"{value}\", but the directory does not exist");

            _currentDirectory = value;
        }
    }

    public override string ToString() => $"FileSystem @ {_currentDirectory}";
    public IFileSystem Duplicate(string currentDirectory) => new FileSystem(currentDirectory);
    public bool DirectoryExists(string path)              => Directory.Exists(ToAbsolutePath(path));
    public void CreateDirectory(string path)              => Directory.CreateDirectory(ToAbsolutePath(path));
    public bool FileExists(string path)                   => File.Exists(ToAbsolutePath(path));
    public DateTime? GetLastWriteTime(string path)       => FileExists(path) ? File.GetLastWriteTimeUtc(ToAbsolutePath(path)) : null;
    public void DeleteFile(string path)                   => File.Delete(ToAbsolutePath(path));
    public Stream OpenRead(string path)                   => File.OpenRead(ToAbsolutePath(path));
    public Stream OpenWriteTruncate(string path)          => File.Open(ToAbsolutePath(path), FileMode.Create, FileAccess.ReadWrite);
    public string ReadAllText(string path)                => File.ReadAllText(ToAbsolutePath(path));
    public void WriteAllText(string path, string fullText) => File.WriteAllText(ToAbsolutePath(path), fullText);
    public IEnumerable<string> ReadAllLines(string path)  => File.ReadAllLines(ToAbsolutePath(path));
    public byte[] ReadAllBytes(string path)               => File.ReadAllBytes(ToAbsolutePath(path));
    public void WriteAllBytes(string path, ReadOnlySpan<byte> bytes) => File.WriteAllBytes(ToAbsolutePath(path), bytes);
    public void WriteSafely(string path, ReadOnlySpan<byte> bytes)
    {
        path = ToAbsolutePath(path);
        var beside = path + ".new"; // In the same folder, there Windows exchanges it in one step
        try
        {
            using (var file = new FileStream(beside, FileMode.Create, FileAccess.Write))
            {
                file.Write(bytes);
                file.Flush(true); // On the disk, not only in the memory of Windows
            }

            for (int i = 0; i < 40; i++)
            {
                try
                {
                    File.Move(beside, path, true);
                    return;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(50); } // A scanner or a backup has it for a moment
            }

            // Somebody has it all the time, but perhaps lets others write. Better this way than not at all: the whole one is beside it until this is done. If it can't be done either, it is told
            File.WriteAllBytes(path, bytes);
        }
        finally { File.Delete(beside); } // Nothing to do if it has its place
    }
    public IEnumerable<string> EnumerateFiles(string path, string filter = null)
        => filter == null ? Directory.EnumerateFiles(ToAbsolutePath(path)) : Directory.EnumerateFiles(ToAbsolutePath(path), filter);
    public IEnumerable<string> EnumerateDirectories(string path) => Directory.EnumerateDirectories(ToAbsolutePath(path));
    public string ToAbsolutePath(string path) => ApiUtil.CombinePaths(_currentDirectory, path);
}