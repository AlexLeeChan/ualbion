using UAlbion.Game.State.Player;
using Xunit;

namespace UAlbion.Game.Tests;

public class MerchantPricingTests
{
    [Theory]
    [InlineData(1000, 100, 1000, 833)]
    [InlineData(1000, 50, 500, 416)]
    [InlineData(1000, 130, 1300, 1083)]
    [InlineData(1000, 38, 380, 316)]
    [InlineData(30000, 130, 39000, 32500)]
    [InlineData(5, 100, 5, 4)]
    [InlineData(0, 100, 1, 1)] // Never for nothing
    [InlineData(1000, 0, 1, 1)]
    public void MerchantsKeepASixthTest(int value, int percent, int toPay, int toGet)
    {
        Assert.Equal(toPay, MerchantPricing.BuyPrice(value, percent));
        Assert.Equal(toGet, MerchantPricing.SellPrice(value, percent));
    }

    [Theory]
    [InlineData(1, 100, true)]
    [InlineData(2, 100, true)]
    [InlineData(3, 100, false)]
    [InlineData(2, 130, false)]
    [InlineData(6, 38, true)]
    public void NobodyWantsWorthlessThingsTest(int value, int percent, bool isUseless) =>
        Assert.Equal(isUseless, MerchantPricing.IsUseless(value, percent));
}
