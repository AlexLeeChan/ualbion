namespace UAlbion.Core.Visual;

public interface IEtmManager
{
    IExtrudedTilemap CreateTilemap(TilemapRequest request);

    /// <summary>
    /// While another screen is in front of the map: nothing of it is drawn, and the graphics card forgets it. Only the pictures that were put together for it stay,
    /// with HD that takes half a second
    /// </summary>
    void HideTilemap(IExtrudedTilemap tilemap);
    void ShowTilemap(IExtrudedTilemap tilemap);
}