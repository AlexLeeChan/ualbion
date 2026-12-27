using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;

namespace UAlbion.Game;

public interface IPlaceActionManager
{
    /// <summary>The price of the last deal, for texts that mention it</summary>
    int LastPrice { get; }

    /// <summary>
    /// Ask whether the player wants to pay that much, and take the money. There is no question if it's free, or if the
    /// party is too poor.
    /// </summary>
    /// <param name="price">In tenths of a gold piece</param>
    /// <param name="question">If null, the usual one</param>
    AlbionTask<bool> AskAndPay(int price, StringId? question);

    /// <summary>To be called when a merchant sold something</summary>
    void OnBought();
}
