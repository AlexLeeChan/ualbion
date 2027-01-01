using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("assets:reload", "Flush the asset cache, forcing all data to be reloaded from disk")]
public class ReloadAssetsEvent : GameEvent
{
    /// <summary>No game changes them, so the next one can have those that are there</summary>
    public bool KeepsPictures { get; init; }
}