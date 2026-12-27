using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>Enter in a question that has an "OK"</summary>
[Event("confirm_question", "Presses OK in the question on top, if it has one")]
public class ConfirmQuestionEvent : GameEvent { }
