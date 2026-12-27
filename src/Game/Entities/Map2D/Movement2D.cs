using System;
using UAlbion.Api;
using UAlbion.Formats;
using UAlbion.Formats.Assets;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>Takes somebody from square to square. Which way he goes says <see cref="Walk2D"/></summary>
public static class Movement2D
{
    /// <summary>
    /// Scripts lead people without asking whether something is in the way, and nobody loses time by turning round. A step that is
    /// still going on is taken as done.
    /// </summary>
    public static void StartScriptedStep(IMovementState state, int dx, int dy)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.HasTarget)
            (state.X, state.Y) = (state.MoveToX, state.MoveToY);

        state.FacingDirection = (Math.Sign(dx), Math.Sign(dy)) switch
        {
            ( > 0, _) => Direction.East,
            ( < 0, _) => Direction.West,
            (_, > 0) => Direction.South,
            (_, < 0) => Direction.North,
            _ => state.FacingDirection
        };

        state.MoveToX = (ushort)(state.X + dx);
        state.MoveToY = (ushort)(state.Y + dy);
        state.StartTick = state.MovementTick;
        state.HasTarget = dx != 0 || dy != 0;
    }

    public static bool Update<TContext>(
        IMovementState state,
        IMovementSettings settings,
        IGround2D ground,
        TContext context,
        Func<TContext, (int X, int Y)> getDesiredDirection,
        Action<int, int> onStep)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(getDesiredDirection);

        GameTrace.Log.MoveStart(state.Id.ToString(), state.X, state.Y, state.PixelX, state.PixelY);

        bool moved = false;
        if (state.Pause > 0)
        {
            state.Pause--;
        }
        else if (!state.HasTarget)
        {
            var (dx, dy) = getDesiredDirection(context);
            var oldDirection = state.FacingDirection;
            var step = Walk2D.Try(state.IgnoresObstacles ? null : ground, state, dx, dy);
            if (!step.IsPossible)
            {
                GameTrace.Log.MoveStop(state.Id.ToString(), false);
                return false;
            }

            state.HasTarget = step.IsMoving;
            state.MoveToX = (ushort)(state.X + step.Dx);
            state.MoveToY = (ushort)(state.Y + step.Dy);
            state.StartTick = state.MovementTick;
            if (!step.IsMoving) // Only turned round, but that has to be seen as well
            {
                state.Pause = settings.TicksPerTurn - 1;
                moved = true;
            }

            onStep?.Invoke(state.MoveToX, state.MoveToY);
            GameTrace.Log.MoveDir(oldDirection, state.FacingDirection, state.FacingDirection);
            GameTrace.Log.MovePos(state.X, state.Y, state.MoveToX, state.MoveToY, 0);
        }

        if (state.HasTarget)
        {
            state.MovementTick++;
            var t = (float)(state.MovementTick - state.StartTick) / settings.TicksPerTile;
            state.PixelX = settings.TileWidth * ApiUtil.Lerp(state.X, state.MoveToX, t);
            state.PixelY = settings.TileHeight * ApiUtil.Lerp(state.Y, state.MoveToY, t);
            moved = true;

            GameTrace.Log.MoveDir(state.FacingDirection, state.FacingDirection, state.FacingDirection);
            GameTrace.Log.MovePos(state.X, state.Y, state.MoveToX, state.MoveToY, state.MovementTick - state.StartTick);

            if (state.MovementTick - state.StartTick >= settings.TicksPerTile)
            {
                state.X = state.MoveToX;
                state.Y = state.MoveToY;
                state.HasTarget = false;
            }
        }
        else
        {
            state.PixelX = settings.TileWidth * state.X;
            state.PixelY = settings.TileHeight * state.Y;
        }

        GameTrace.Log.MoveStop(state.Id.ToString(), moved);
        return moved;
    }

    public static bool Update(
        IMovementState state,
        IMovementSettings settings,
        IGround2D ground,
        int dx,
        int dy,
        Action<int, int> onStep) => Update(state, settings, ground, (dx,dy), dir => dir, onStep);
}
