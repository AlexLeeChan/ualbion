using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

[Event("play_film", "Plays one of the films with sound from the CD: Video.Intro or Video.Credits")]
public class PlayFilmEvent(VideoId videoId) : GameEvent
{
    [EventPart("id")] public VideoId VideoId { get; } = videoId;
}

/// <summary>Raised by keys and by the mouse while a film is running</summary>
[Event("skip_film", "Ends the film that is running")]
public class SkipFilmEvent(bool isClick = false) : GameEvent
{
    /// <summary>The films from the CD only end with a key</summary>
    [EventPart("click", true, false)] public bool IsClick { get; } = isClick;
}

/// <summary>Goes on when the player clicks or presses a key</summary>
public class WaitForClickEvent : GameEvent;

/// <summary>There is nothing to go on with any more, the main menu treats it like a defeat</summary>
public class StoryEndedEvent : GameEvent;

/// <summary>Whatever a script has shown disappears with its end</summary>
public class ScriptEndedEvent : GameEvent;
