using System;

namespace UAlbion.Game.State.Player;

/// <summary>
/// What merchants ask and pay for one piece, in tenths of a gold piece. Every merchant has his own percentage of the
/// value of a thing. He sells for that price, and buys for a sixth less. There is no haggling.
/// </summary>
public static class MerchantPricing
{
    public const int DefaultPercent = 100;

    /// <summary>What the player has to pay</summary>
    public static int BuyPrice(int itemValue, int percent) => Math.Max(1, itemValue * percent / 100);

    /// <summary>What the player gets</summary>
    public static int SellPrice(int itemValue, int percent) => Math.Max(1, itemValue * percent / 120);

    /// <summary>Nobody pays a single coin for anything</summary>
    public static bool IsUseless(int itemValue, int percent) => SellPrice(itemValue, percent) <= 1;
}
