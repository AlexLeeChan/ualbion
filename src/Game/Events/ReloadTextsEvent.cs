using System.Collections.Generic;
using UAlbion.Config;

namespace UAlbion.Game.Events;

/// <summary>Forget the texts and films that were loaded, and only them: the language is another one now</summary>
/// <param name="others">Pictures and the like that aren't the same in all languages</param>
public class ReloadTextsEvent(IReadOnlySet<AssetId> others) : GameEvent
{
    public IReadOnlySet<AssetId> Others { get; } = others;
}
