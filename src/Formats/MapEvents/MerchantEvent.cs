using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;

namespace UAlbion.Formats.MapEvents;

[Event("inv:merchant", "Opens the inventory screen for the given merchant")]
public class MerchantEvent : Event
{
    public MerchantEvent(MerchantId merchantId, PartyMemberId member, ushort pricePercent = 100) // member None → current leader
    {
        MerchantId = merchantId;
        PartyMemberId = member;
        PricePercent = pricePercent;
    }

    [EventPart("id")] public MerchantId MerchantId { get; }
    [EventPart("partyMember")] public PartyMemberId PartyMemberId { get; }
    // The prices of the shop, in percent of the value of a thing
    [EventPart("pricePercent", true, (ushort)100)] public ushort PricePercent { get; }

    public bool OnlySells { get; init; } // Those who sell spell scrolls don't buy anything
    public StringId? GreetingText { get; init; } // Shown when the shop opens
    public StringId? BuyText { get; init; } // The question whether the player wants to pay
    public StringId? BoughtText { get; init; } // Shown afterwards
}