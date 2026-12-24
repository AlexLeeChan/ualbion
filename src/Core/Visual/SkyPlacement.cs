using System.Numerics;

namespace UAlbion.Core.Visual;

/// <summary>Where the picture of the sky is</summary>
/// <param name="PicturesPerTurn">So many of them make up the whole horizon</param>
/// <param name="HorizonRow">The row of the picture at the height of the horizon</param>
/// <param name="FocalHeight">Rows of the picture for a slope of 1</param>
/// <param name="Offset">What is in the middle when one looks to the north, as an angle clockwise from the start of the picture</param>
/// <param name="Colour">Above and below the picture</param>
public record SkyPlacement(float PicturesPerTurn, float HorizonRow, float FocalHeight, float Offset, Vector3 Colour);
