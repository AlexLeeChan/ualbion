using System;

namespace UAlbion.Core.Visual;

public interface ISkybox : IRenderable, IDisposable
{
    /// <summary>Null = somewhere along the horizon</summary>
    SkyPlacement Placement { get; set; }

    /// <summary>Not behind another screen, it would be seen beside that in a wide window</summary>
    bool IsVisible { get; set; }
}
