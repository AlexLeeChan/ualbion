using System;
using System.IO;
using UAlbion.Config;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The games of the tests have the usual settings, not those of whoever plays on the same PC, and they don't write any there either</summary>
[Collection(GameDataCollection.Name)]
public class HeadlessSettingsTests
{
    [GameDataFact]
    public void TheSettingsOfThePlayerStayOutTest()
    {
        var game = new HeadlessGame();
        string path = game.Exchange.Resolve<IPathResolver>().ResolvePath("$(CONFIG)/settings.json");
        Assert.StartsWith(HeadlessGame.SettingsDir, path, StringComparison.Ordinal);
        Assert.False(path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + Path.DirectorySeparatorChar + "ualbion" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Assert.False(File.Exists(path));
    }
}
