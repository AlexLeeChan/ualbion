using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>Backspace in a question for a number</summary>
[Event("delete_digit", "Takes away the last digit of the number that is being typed")]
public class DeleteDigitEvent : GameEvent { }
