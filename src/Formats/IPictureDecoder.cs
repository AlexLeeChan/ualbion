using System;

namespace UAlbion.Formats;

/// <summary>Turns a compressed picture into points. Any thread may ask</summary>
public interface IPictureDecoder
{
    /// <param name="jpeg">Begins with it</param>
    /// <param name="length">How many bytes belong to it</param>
    /// <param name="target">Gets the points row by row. The picture must have exactly this size, otherwise it is an exception</param>
    void DecodeJpeg(byte[] jpeg, int length, int width, int height, Span<uint> target);
}
