using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// Everybody who is on a 3D map. First all of them move, then one after the other does what he does there (Handle_3D_NPCs), so that somebody who is
/// sent back to the beginning of his round trip by another one doesn't get ahead of him.
/// </summary>
class NpcManager3D : Component
{
    readonly Dictionary<int, Npc3D> _npcs;
    int _lastStep = -1;

    public NpcManager3D(Dictionary<int, Npc3D> npcs)
    {
        _npcs = npcs ?? throw new ArgumentNullException(nameof(npcs));
        On<FastClockEvent>(e => Update(e.Frames / 60.0f));
        After<ModifyNpcOffEvent>(e => UpdatePresence(e.NpcNum));
        After<NpcOffEvent>(e => UpdatePresence(e.NpcNum));
        After<NpcOnEvent>(e => UpdatePresence(e.NpcNum));
    }

    void UpdatePresence(byte number)
    {
        if (_npcs.TryGetValue(number, out var npc) && TryResolve<IGameState>() is { } game)
            npc.UpdatePresence(!game.IsNpcDisabled(MapId.None, (byte)number));
    }

    void Update(float seconds)
    {
        if (Exchange == null || TryResolve<IGameState>() is not { } game) // Removed by somebody who has heard of the tick before
            return;

        int step = (int)(game.Time.TimeOfDay.TotalSeconds / GameTime.SecondsPerStep);
        bool isNextStep = _lastStep >= 0 && step != _lastStep;
        _lastStep = step;

        var numbers = _npcs.Keys.Order().ToList(); // Their events can change who is there
        foreach (var number in numbers)
        {
            if (!_npcs.TryGetValue(number, out var npc) || !npc.IsSubscribed)
                continue;

            npc.IsOnNewSquare = false; // Of all of them, before the first one looks who stands where he comes to
            npc.Move(seconds, isNextStep);
        }

        foreach (var number in numbers)
        {
            if (!IsSubscribed || TryResolve<IClock>()?.IsRunning == false) // A fight or a text has begun, the others have to wait
                return;

            if (_npcs.TryGetValue(number, out var npc) && npc.IsSubscribed)
                npc.React();
        }
    }
}
