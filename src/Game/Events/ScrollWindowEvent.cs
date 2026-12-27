using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>What the wheel of the mouse does, with the keys: in a long text or list</summary>
[Event("scroll_window", "Scrolls the text or list on top by so many lines and pages")]
public class ScrollWindowEvent(int lines, int pages) : GameEvent
{
    [EventPart("lines")] public int Lines { get; } = lines;
    [EventPart("pages", true, 0)] public int Pages { get; } = pages;

    /// <summary>Home and End: to the very first or last, however many there are</summary>
    public bool IsToTheEnd => System.Math.Abs((long)Pages) >= 999;
}
