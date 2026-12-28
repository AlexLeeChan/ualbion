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
    public void Exchange(string source, string target) => File.Move(ToAbsolutePath(source), ToAbsolutePath(target), true);
    public SafeWriting WriteSafely(string path, ReadOnlySpan<byte> bytes)
    {
        path = ToAbsolutePath(path);
        var whole = SafeFile.WholeOf(path);
        if (SafeFile.IsWholeOutdated(GetLastWriteTime(path), GetLastWriteTime(whole)))
            TryMove(whole, SafeFile.OldOf(path)); // The file is the newer one. If the copy can't go now, the next one takes its name
        else if (File.Exists(whole) && !TryMove(whole, path)) // From the last time, and perhaps all there is. Nothing else is done before it is safe
            throw new IOException($"{whole} can't take its place");

        var copy = WriteCopy(path, bytes);
        if (TryMove(copy, path))
            return SafeWriting.Exchanged;

        FileStream file = null;
        try
        {
            file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); // Not emptied
            File.Move(copy, whole, true);
            using var handle = File.OpenHandle(whole, FileMode.Open, FileAccess.Write);
            RandomAccess.FlushToDisk(handle); // Its name has to be there before the first byte of the other one, also if the power goes
        }
        catch
        {
            file?.Dispose();
            foreach (var x in new[] { copy, whole }) // Nobody has touched the old one
                File.Delete(x);
            throw;
        }

        // From here on the copy may be the only whole one, so it stays if anything goes wrong
        using (file)
        {
            file.Write(bytes);
            file.SetLength(bytes.Length);
            file.Flush(true);
        }

        try { File.Delete(whole); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // Both are the same now
        return SafeWriting.Direct;
    }

    /// <summary>In one step. Tries it for one second, as Windows takes more than 60 ms for these 50. The picture stands still meanwhile</summary>
    static bool TryMove(string source, string target)
    {
        for (int i = 0; i < 16; i++)
        {
            try
            {
                File.Move(source, target, true);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(50); } // A scanner or a backup has it for a moment
        }

        return false;
    }

    /// <summary>In the same folder, there Windows exchanges it in one step. On the disk, not only in the memory of Windows</summary>
    static string WriteCopy(string path, ReadOnlySpan<byte> bytes)
    {
        Exception fault = null;
        foreach (var copy in SafeFile.CopiesOf(path))
        {
            FileStream file;
            try { file = new FileStream(copy, FileMode.Create, FileAccess.Write); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) // Somebody has an old one, or it is read-only
            {
                fault = e;
                continue;
            }

            try
            {
                using (file)
                {
                    file.Write(bytes);
                    file.Flush(true);
                }

                return copy;
            }
            catch
            {
                File.Delete(copy); // The disk is full. Half a copy is of no use to anybody
                throw;
            }
        }

        throw new IOException($"Nothing can be written beside {path}: {fault?.Message}", fault);
    }

    public IEnumerable<string> EnumerateFiles(string path, string filter = null)
        => filter == null ? Directory.EnumerateFiles(ToAbsolutePath(path)) : Directory.EnumerateFiles(ToAbsolutePath(path), filter);
    public IEnumerable<string> EnumerateDirectories(string path) => Directory.EnumerateDirectories(ToAbsolutePath(path));
    public string ToAbsolutePath(string path) => ApiUtil.CombinePaths(_currentDirectory, path);
}