using System.IO;
using UAlbion.Api;
using UAlbion.Config;
using Xunit;

namespace UAlbion.Tests;

/// <summary>A test that works on the data of the original game, and is skipped on machines that don't have it.</summary>
public sealed class GameDataFactAttribute : FactAttribute
{
    public static string BasePath { get; } = ConfigUtil.FindBasePath(new FileSystem(Directory.GetCurrentDirectory()));

    public GameDataFactAttribute()
    {
        if (BasePath == null || !File.Exists(Path.Combine(BasePath, "ALBION", "CD", "XLDLIBS", "MAPDATA1.XLD")))
            Skip = "The data of the original game is not available";
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public class GameDataCollection
{
    public const string Name = "Game data";
}
