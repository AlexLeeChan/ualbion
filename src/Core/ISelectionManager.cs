using System.Collections.Generic;
using System.Numerics;
using UAlbion.Core.Events;

namespace UAlbion.Core;

public interface ISelectionManager
{
    /// <summary>Those that the pointer has come to are being told so. What they show now is only right as long as it is there</summary>
    bool IsTellingHover { get; }
    void CastRayFromScreenSpace(List<Selection> hits, Vector2 pixelPosition, bool debug, bool performFocusAlerts);
}