using System;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;

namespace UAlbion.Game.Entities;

/// <summary>
/// The plans of people have an entry for each of the 1152 steps of a day. Those on a round trip (<see cref="NpcMovement.Waypoints2"/>) don't look
/// at the clock but count for themselves, in the saved game: where they come from, where they go, and which entry is next.
/// </summary>
static class RoundTrip
{
    /// <summary>Somebody who isn't on the map at that time has 0, 0 in his plan, or a square outside of the map</summary>
    /// <param name="path">The plan</param>
    /// <param name="index">Begins again behind the last entry</param>
    /// <param name="width">Of the map with its empty column 0</param>
    /// <param name="height">The same for the rows</param>
    public static NpcWaypoint At(NpcWaypoint[] path, int index, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(path);
        var entry = path[index % path.Length];
        return entry.X < width && entry.Y < height ? entry : default;
    }

    /// <summary>Whoever arrives with the party or is switched on stands at the beginning until the next step</summary>
    public static void Begin(NpcState state, NpcWaypoint first)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.WaypointIndex = 0;
        SetWay(state, first, first);
    }

    public static void SetWay(NpcState state, NpcWaypoint from, NpcWaypoint to)
    {
        ArgumentNullException.ThrowIfNull(state);
        (state.OldX, state.OldY, state.MoveToX, state.MoveToY) = (from.X, from.Y, to.X, to.Y);
    }

    /// <summary>In dungeons a trip is over when the next entry is empty, and begins again with the same step (Update_path_NPC_3D). On 2D maps it isn't</summary>
    public static void GoOnIn3D(NpcState state, NpcWaypoint[] path, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(state);
        int index = state.WaypointIndex;
        if (At(path, index + 1, width, height) is { X: 0 } or { Y: 0 })
            index = 0;

        SetWay(state, At(path, index, width, height), At(path, index + 1, width, height));
        state.WaypointIndex = (ushort)((index + 1) % path.Length);
    }
}
