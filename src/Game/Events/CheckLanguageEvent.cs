using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>At the start of the game: the texts of the chosen language may have been taken away since the last time</summary>
[Event("check_language", "Go back to English if the texts of the current language aren't there.")]
public class CheckLanguageEvent : GameEvent;
