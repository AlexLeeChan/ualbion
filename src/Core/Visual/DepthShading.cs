using System.Numerics;

namespace UAlbion.Core.Visual;

/// <summary>
/// How things fade into the distance. A distance times <see cref="Factor"/> gives a step, 0 to 1023. Up to step
/// <see cref="Start"/> nothing changes, from there on the colour goes one 64th further to <see cref="Colour"/> after every
/// <see cref="Slope"/> steps. The last of the 63 levels is complete.
/// </summary>
/// <param name="Factor">Steps per unit of distance, 0 = nothing fades</param>
/// <param name="Start">Number of steps</param>
/// <param name="Slope">Number of steps</param>
/// <param name="Colour">0 to 1 each</param>
/// <param name="FirstLuminousIndex">Palette entries from here on are light sources and don't fade</param>
/// <param name="WallLevels">Added for walls to the north, east, south and west of the camera</param>
public record DepthShading(float Factor, float Start, float Slope, Vector3 Colour, int FirstLuminousIndex, Vector4 WallLevels);
