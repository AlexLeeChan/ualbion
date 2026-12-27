using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>Escape in a question. Not the same as <see cref="CloseWindowEvent"/>: that also reaches the menu behind it, and confirms a number</summary>
[Event("cancel_question", "Answers the question on top with no or nothing")]
public class CancelQuestionEvent : GameEvent { }
