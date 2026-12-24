using System;

namespace UAlbion.Core.Visual;

public interface ISkybox : IRenderable, IDisposable
{
    /// <summary>Null = somewhere along the horizon</summary>
    SkyPlacement Placement { get; set; }
}
