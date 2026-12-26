using System.Linq;
using System.Reflection;
using UAlbion.Core.Veldrid;
using VeldridGen.Interfaces;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// With OpenGL a sampler only counts for the pictures that were named before it in the same set. With the others the order is all the same, so nobody notices: the
/// sky of dungeons was smeared sideways with -gl, as its picture was not repeated
/// </summary>
public class ResourceOrderTests
{
    [Fact]
    public void ASamplerComesAfterItsPictures()
    {
        int sets = 0;
        foreach (var type in typeof(Engine).Assembly.GetTypes().Where(x => typeof(ResourceSetHolder).IsAssignableFrom(x)))
        {
            // Fields that aren't generated, in the order of the source
            var kinds = type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).OrderBy(x => x.MetadataToken)
                .Select(x => x.GetCustomAttribute<SamplerAttribute>() != null ? 'S' : x.GetCustomAttribute<TextureAttribute>() != null || x.GetCustomAttribute<TextureArrayAttribute>() != null ? 'T' : ' ')
                .ToList();
            if (!kinds.Contains('T'))
                continue;

            sets++;
            Assert.True(kinds.LastIndexOf('S') > kinds.LastIndexOf('T'), type.Name);
        }

        Assert.True(sets >= 6, $"{sets}");
    }
}
