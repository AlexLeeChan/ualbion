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

/// <summary>
/// A script puts animations over the map. They show parts of the map themselves, so it has to have the size and the place
/// it has in the original until the script ends, whatever the player has chosen.
/// </summary>
[Event("scene_view")]
public class SceneViewEvent : GameEvent;

/// <summary>camera_jump of the scripts: the upper left corner of what the original shows of the map, in its pixels</summary>
[Event("scene_camera_jump")]
public class SceneCameraJumpEvent : GameEvent
{
    public SceneCameraJumpEvent(int x, int y) { X = x; Y = y; }
    [EventPart("x")] public int X { get; }
    [EventPart("y")] public int Y { get; }
}

/// <summary>camera_move of the scripts: by so many pixels, at once. Scrolling is made of many of them</summary>
[Event("scene_camera_move")]
public class SceneCameraMoveEvent : GameEvent
{
    public SceneCameraMoveEvent(int x, int y) { X = x; Y = y; }
    [EventPart("x")] public int X { get; }
    [EventPart("y")] public int Y { get; }
}
