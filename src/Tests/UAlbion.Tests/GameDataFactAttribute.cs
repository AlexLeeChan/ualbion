using System.IO;
using UAlbion.Api;
using UAlbion.Config;
using Xunit;

namespace UAlbion.Tests;

/// <summary>A test that works on the data of the original game, and is skipped on machines that don't have it.</summary>
public sealed class GameDataFactAttribute : FactAttribute
{
    public static string BasePath { get; } = ConfigUtil.FindBasePath(new FileSystem(Directory.GetCurrentDirectory()));

    /// <summary>Null if there is no reason to skip a test</summary>
    public static string Reason { get; } = BasePath == null || !File.Exists(Path.Combine(BasePath, "ALBION", "CD", "XLDLIBS", "MAPDATA1.XLD"))
        ? "The data of the original game is not available"
        : null;

    public GameDataFactAttribute() => Skip = Reason;
}

/// <summary>The same for tests with several sets of values</summary>
public sealed class GameDataTheoryAttribute : TheoryAttribute
{
    public GameDataTheoryAttribute() => Skip = GameDataFactAttribute.Reason;
}

[CollectionDefinition(Name, DisableParallelization = true)]
public class GameDataCollection
{
    public const string Name = "Game data";
}
