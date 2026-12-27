using System;
using SerdesNet;
using UAlbion.Api.Eventing;

namespace UAlbion.Formats.MapEvents;

[Event("place_action")]
public class PlaceActionEvent : MapEvent
{
    public static PlaceActionEvent Serdes(PlaceActionEvent e, ISerdes s)
    {
        ArgumentNullException.ThrowIfNull(s);
        e ??= new PlaceActionEvent();
        e.Type = s.EnumU8(nameof(Type), e.Type);
        e.SelectorText = s.UInt8(nameof(SelectorText), e.SelectorText);
        e.BuyText = s.UInt8(nameof(BuyText), e.BuyText);
        e.ActionText = s.UInt8(nameof(ActionText), e.ActionText);
        e.Value = s.UInt8(nameof(Value), e.Value);
        e.Price = s.UInt16(nameof(Price), e.Price);
        e.MerchantNumber = s.UInt16(nameof(MerchantNumber), e.MerchantNumber);
        return e;
    }
    PlaceActionEvent() { }
    public PlaceActionEvent(PlaceActionType type, byte selectorText, byte buyText, byte actionText, byte value, ushort price, ushort merchantNumber)
    {
        Type = type;
        SelectorText = selectorText;
        BuyText = buyText;
        ActionText = actionText;
        Value = value;
        Price = price;
        MerchantNumber = merchantNumber;
    }

    /// <summary>The number of a text that stands for the usual message of the service</summary>
    public const byte StandardText = 0xff;

    [EventPart("type")] public PlaceActionType Type { get; private set; }
    /// <summary>Shown when the player has to choose something, or when a shop opens</summary>
    [EventPart("selector_text")] public byte SelectorText { get; private set; }
    /// <summary>The question whether the player wants to pay</summary>
    [EventPart("buy_text")] public byte BuyText { get; private set; }
    /// <summary>Shown afterwards</summary>
    [EventPart("action_text")] public byte ActionText { get; private set; }
    /// <summary>The skill of a trainer, the school of a teacher of magic, the recovery in percent at an inn</summary>
    [EventPart("value")] public byte Value { get; private set; }
    /// <summary>In tenths of a gold piece, or a percentage of the value of a thing. What it is for depends on the type.</summary>
    [EventPart("price")] public ushort Price { get; private set; }
    [EventPart("merchant")] public ushort MerchantNumber { get; private set; }
    public override MapEventType EventType => MapEventType.PlaceAction;
}