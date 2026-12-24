using System;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Core.Visual;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// The eyes of the party in 3D, with the proportions of the original (Set_3DM_AspectRatio, Set_3DM_WindowSize and
/// Set_3DM_ViewDepth in its renderer). It draws into the 360 x 192 pixels above the status bar. Something at a distance
/// of d is enlarged by 443 / d in width and 430 / d in height, so the party sees 44 degrees from left to right.
/// The horizon is in the middle of that area, moved up and down when somebody looks down or up. Upright lines stay upright.
/// </summary>
public class DungeonCamera() : PerspectiveCamera(true)
{
    public const float EyeHeight = 165; // In cm, for every party on every map
    public const int ViewWidth = 360;
    public const int ViewHeight = 192;
    public const float FocalWidth = 256f * ViewWidth / 208;
    public const float FocalHeight = 251f * ViewHeight / 112; // The pixels are not quite square
    public const float NearestDistance = 40; // What is closer isn't drawn. In narrow shafts one stands right in front of plants
    public const int LookStep = ViewHeight / 4; // How much further up or down one goes at a time
    const float StatusBarHeight = 48;
    const float MaxHorizon = ViewHeight / 2f - 3;

    protected override float MaxPitch => MathF.Atan(MaxHorizon / FocalHeight);

    /// <summary>In pixels of the original from the middle of the view, positive = the party looks up</summary>
    public float Horizon
    {
        get => MathF.Tan(Pitch) * FocalHeight;
        set => Pitch = MathF.Atan(Math.Clamp(value, -MaxHorizon, MaxHorizon) / FocalHeight);
    }

    protected override (Vector2, float)? GetView()
    {
        var statusBar = StatusBarHeight * (TryResolve<IGameWindow>()?.GuiScale ?? 0);
        return Fit(Viewport, statusBar, Horizon);
    }

    /// <summary>
    /// In windows of another shape the height of the view is kept, as far as the sides go one sees more or less.
    /// </summary>
    public static (Vector2 Scale, float Horizon) Fit(Vector2 window, float statusBar, float horizon)
    {
        float height = MathF.Max(window.Y - statusBar, 1);
        float pixel = height / ViewHeight;
        float row = height / 2 + horizon * pixel;
        return (new Vector2(FocalWidth * 2 * pixel / window.X, FocalHeight * 2 * pixel / window.Y), 1 - 2 * row / window.Y);
    }
}
