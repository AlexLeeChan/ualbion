using System;
using System.Collections.Generic;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// An extra, the original has nothing like it: on which fields of a 3D map there is something to look at, to take or to use at the moment. The same places that
/// have a menu, see <see cref="SelectionHandler3D"/>. An event that is over doesn't count.
/// </summary>
public class UsableFields : GameComponent
{
    const TriggerTypes Hands = TriggerTypes.Manipulate | TriggerTypes.Take | TriggerTypes.UseItem;
    const TriggerTypes Any = Hands | TriggerTypes.Examine | TriggerTypes.TalkTo;

    readonly LogicalMap3D _map;
    readonly Action<int, int, bool> _show;
    readonly HashSet<int> _fields = [];

    /// <param name="map">The map</param>
    /// <param name="show">Called with x, y and whether there is something, whenever that changes</param>
    public UsableFields(LogicalMap3D map, Action<int, int, bool> show)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _show = show ?? throw new ArgumentNullException(nameof(show));
        On<SlowClockEvent>(_ => Update());
    }

    public bool Contains(int x, int y) => _fields.Contains(_map.Index(x, y));
    protected override void Subscribed() => Update();

    void Update()
    {
        bool isOn = ReadVar(V.Game.Graphics.HighlightInteractableTiles);
        if (!isOn && _fields.Count == 0)
            return;

        var state = TryResolve<IGameState>();
        for (int y = 0; y < _map.Height; y++)
        {
            for (int x = 0; x < _map.Width; x++)
            {
                bool isUsable = isOn && IsUsable(state, x, y);
                if (isUsable ? _fields.Add(_map.Index(x, y)) : _fields.Remove(_map.Index(x, y)))
                    _show(x, y, isUsable);
            }
        }
    }

    bool IsUsable(IGameState state, int x, int y)
    {
        var zone = _map.GetOffsetZone(x, y);
        if (zone?.Node == null || (zone.Trigger & Any) == 0 || state?.IsChainDisabled(_map.Id, zone.Chain) == true)
            return false;

        // Whole halls have a description, and nothing can be seen there but the floor
        bool isEmpty = _map.GetWall(x, y).Item2 == null && _map.GetObject(x, y) == null;
        return !isEmpty || (zone.Trigger & Hands) != 0;
    }
}
