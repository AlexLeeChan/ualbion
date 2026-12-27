using System.Collections.Generic;

namespace UAlbion.Api;

public enum SafeWriting
{
    /// <summary>The usual way: written beside, then exchanged in one step</summary>
    Exchanged,
    /// <summary>Somebody had the file all the time and lets nobody exchange it, so it was written over</summary>
    Direct
}

public static class SafeFile
{
    /// <summary>The names of the copies that <see cref="IFileSystem.WriteSafely"/> puts beside a file. The second one is only used if nobody may write the first. One that is left is the trace of a writing that didn't come to its end</summary>
    public static IEnumerable<string> CopiesOf(string path) => [path + ".new", path + ".new2"];
}
