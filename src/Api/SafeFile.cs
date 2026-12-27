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
    /// <summary>
    /// The names of the copies that <see cref="IFileSystem.WriteSafely"/> puts beside a file. The second one is only used if nobody may write the first. As long as a copy has one of these names nobody has touched the
    /// file itself. One that is left is the trace of a writing that didn't come to its end
    /// </summary>
    public static IEnumerable<string> CopiesOf(string path) => [path + ".new", path + ".new2"];

    /// <summary>The copy gets this name before the file itself is written over. So if it is there, the file may be half of one and half of the other, even if it can be read, and the copy is the good one</summary>
    public static string WholeOf(string path) => path + ".whole";
}
