using System;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>
/// One step on a 2D map, for the party and for everybody else who looks for his way (2D_COLL.C).
/// <list type="bullet">
/// <item>First turn, then walk: a quarter turn takes the place of a step, half a turn takes two.</item>
/// <item>What is in the way is walked around: a step aside, until the way is free. Nobody steps back to where he has just
/// come from by such a step.</item>
/// <item>Large figures stand on two squares, their own one and the next one to the east.</item>
/// <item>A chair catches large figures. The party and those who hunt it leave chairs and beds alone.</item>
/// </list>
/// </summary>
public static class Walk2D
{
    /// <param name="Dx">The way to go, 0 when somebody only turns, sits down or gets up. The last two change his place at once</param>
    /// <param name="Dy">The same from north to south</param>
    /// <param name="IsPossible">False when he is stuck. Turning is possible</param>
    public readonly record struct Move(int Dx, int Dy, bool IsPossible)
    {
        public static Move None => new(0, 0, false);
        public bool IsMoving => Dx != 0 || Dy != 0;
    }

    /// <summary>What becomes of the wish to go somewhere. Without a ground nothing is in the way</summary>
    public static Move Try(IGround2D ground, IMovementState walker, int dx, int dy)
    {
        ArgumentNullException.ThrowIfNull(walker);
        (dx, dy) = (Math.Sign(dx), Math.Sign(dy));
        return dx == 0 && dy == 0 ? Move.None : Try(ground, walker, dx, dy, true);
    }

    static Move Try(IGround2D ground, IMovementState walker, int dx, int dy, bool useChairs)
    {
        if (walker.SlideDirection != Direction.Unchanged)
            walker.WayBack = Opposite(walker.SlideDirection);

        if (GetTurn(walker.FacingDirection, dx, dy) is { } turn)
        {
            walker.SlideDirection = Direction.Unchanged;
            walker.WayBack = Direction.Unchanged;
            if (walker.Posture == SitMode.None)
            {
                walker.FacingDirection = turn;
                return new Move(0, 0, true);
            }

            walker.FacingDirection = DirectionOf(dx, dy); // Whoever sits looks there at once
        }

        if (ground == null)
            return new Move(dx, dy, true);

        var lastSlide = walker.SlideDirection;
        walker.SlideDirection = Direction.Unchanged; // Slide() sets it again
        var step = (dx != 0 && dy != 0, ground.HasLargeFigures) switch
        {
            (true, true) => TryLargeDiagonal(ground, walker, dx, dy, lastSlide),
            (true, false) => TrySmallDiagonal(ground, walker, dx, dy, lastSlide),
            (false, true) when dy != 0 => TryLargeVertical(ground, walker, dy, lastSlide),
            _ => TryStraight(ground, walker, dx, dy, lastSlide)
        };

        bool hasSlid = walker.SlideDirection != Direction.Unchanged;
        if (step.IsMoving && !hasSlid)
            walker.WayBack = Direction.Unchanged;

        return step.IsMoving && useChairs && ground.HasLargeFigures
            ? UseChairs(ground, walker, step)
            : step;
    }

    /// <summary>Is a turn needed before somebody can go there? Null if not, otherwise the next quarter</summary>
    static Direction? GetTurn(Direction facing, int dx, int dy)
    {
        int now = 2 * (int)facing;
        int wish = EighthOf(dx, dy);
        int clockwise = (wish - now + 8) % 8;
        int distance = Math.Min(clockwise, 8 - clockwise);
        if (distance < 2)
            return null;

        if (distance == 2)
            return (Direction)(wish / 2);

        bool isClockwise = distance == 4 ? wish > now : clockwise < 4;
        return (Direction)(((int)facing + (isClockwise ? 1 : 3)) % 4);
    }

    static int EighthOf(int dx, int dy) => (dx, dy) switch
    {
        (0, < 0) => 0, ( > 0, < 0) => 1, ( > 0, 0) => 2, ( > 0, > 0) => 3,
        (0, > 0) => 4, ( < 0, > 0) => 5, ( < 0, 0) => 6, _ => 7
    };

    /// <summary>Where somebody looks who goes there. On a diagonal way to the north or south</summary>
    public static Direction DirectionOf(int dx, int dy) =>
        dy < 0 ? Direction.North : dy > 0 ? Direction.South : dx < 0 ? Direction.West : dx > 0 ? Direction.East : Direction.Unchanged;

    static Direction Opposite(Direction d) => (Direction)(((int)d + 2) % 4);
    static (int X, int Y) VectorOf(Direction d) => d switch
    {
        Direction.North => (0, -1),
        Direction.East => (1, 0),
        Direction.South => (0, 1),
        _ => (-1, 0)
    };

    /// <summary>
    /// Can a single foot go from one square to another one? The square that it leaves and the one that it enters have a mark
    /// for each closed side. A diagonal way is closed only when both sides that it touches are.
    /// </summary>
    static bool IsOpen(IGround2D ground, IMovementState walker, int fromX, int fromY, int toX, int toY)
    {
        int dx = Math.Sign(toX - fromX);
        int dy = Math.Sign(toY - fromY);
        if (dx == 0 && dy == 0)
            return true;

        if (toX < 1 || toY < 1 || toX >= ground.Width || toY >= ground.Height)
            return false;

        var goal = ground.GetFlags(toX, toY);
        return !IsClosed(ground.GetFlags(fromX, fromY), dx, dy)
            && !IsClosed(goal, -dx, -dy)
            && ((uint)goal & ((uint)TileFlags.Solid << walker.TravelMode)) == 0
            && !(walker.AvoidsChairs && PostureOf(goal) is >= SitMode.NorthLeft and <= SitMode.Sleep or SitMode.Sleep2);
    }

    static bool IsClosed(TileFlags square, int dx, int dy)
    {
        bool horizontal = dx == 0 || (square & (dx > 0 ? TileFlags.CollRight : TileFlags.CollLeft)) != 0;
        bool vertical = dy == 0 || (square & (dy > 0 ? TileFlags.CollBottom : TileFlags.CollTop)) != 0;
        return horizontal && vertical;
    }

    static bool IsOpen(IGround2D ground, IMovementState walker, int dx, int dy) =>
        IsOpen(ground, walker, walker.X, walker.Y, walker.X + dx, walker.Y + dy);

    static bool IsSomebodyAt(IGround2D ground, IMovementState walker, int dx, int dy) =>
        ground.IsSomebodyAt(walker.X + dx, walker.Y + dy, walker);

    /// <summary>Nothing may be between the feet of a large figure</summary>
    static bool HasRoomForBothFeet(IGround2D ground, int x, int y) =>
        (ground.GetFlags(x, y) & TileFlags.CollRight) == 0 && (ground.GetFlags(x + 1, y) & TileFlags.CollLeft) == 0;

    static SitMode PostureOf(TileFlags flags) => (SitMode)((uint)(flags & TileFlags.SitMask) / (uint)TileFlags.Sit1);

    static Move Slide(IMovementState walker, Direction direction, Direction lastSlide)
    {
        if (lastSlide == direction) // The second time he looks where he is going
            walker.FacingDirection = direction;

        walker.SlideDirection = direction;
        var (dx, dy) = VectorOf(direction);
        return new Move(dx, dy, true);
    }

    static bool CanSlide(IGround2D ground, IMovementState walker, Direction direction)
    {
        var (dx, dy) = VectorOf(direction);
        if (IsSomebodyAt(ground, walker, dx, dy) || !IsOpen(ground, walker, dx, dy))
            return false;

        return !ground.HasLargeFigures
            || IsOpen(ground, walker, walker.X + 1, walker.Y, walker.X + 1 + dx, walker.Y + dy)
            && (dy == 0 || HasRoomForBothFeet(ground, walker.X, walker.Y + dy));
    }

    static Move TrySlide(IGround2D ground, IMovementState walker, Direction direction, Direction lastSlide) =>
        CanSlide(ground, walker, direction) ? Slide(walker, direction, lastSlide) : Move.None;

    // To this side or to the other one, but not back
    static Move SlideToEitherSide(IGround2D ground, IMovementState walker, Direction first, Direction lastSlide)
    {
        if (walker.WayBack != first && CanSlide(ground, walker, first))
            return Slide(walker, first, lastSlide);

        var second = Opposite(first);
        return walker.WayBack != second ? TrySlide(ground, walker, second, lastSlide) : Move.None;
    }

    /// <summary>Small figures in four directions, large ones to the east and west, where the foot in front counts</summary>
    static Move TryStraight(IGround2D ground, IMovementState walker, int dx, int dy, Direction lastSlide)
    {
        int x = ground.HasLargeFigures && dx > 0 ? walker.X + 1 : walker.X;
        int y = walker.Y;
        var (sideX, sideY) = dx != 0 ? (0, -1) : (-1, 0); // To the north, or to the west
        if (IsOpen(ground, walker, x, y, x + dx, y + dy) && !ground.IsSomebodyAt(x + dx, y + dy, walker))
            return new Move(dx, dy, true);

        bool isFirstOpen = IsOpen(ground, walker, x, y, x + dx + sideX, y + dy + sideY);
        bool isSecondOpen = IsOpen(ground, walker, x, y, x + dx - sideX, y + dy - sideY);
        if (!isFirstOpen && !isSecondOpen)
            return Move.None;

        var first = dx != 0 ? Direction.North : Direction.West;
        return SlideToEitherSide(ground, walker, isFirstOpen ? first : Opposite(first), lastSlide);
    }

    /// <summary>Large figures to the north and south need two squares, and look at one more to each side</summary>
    static Move TryLargeVertical(IGround2D ground, IMovementState walker, int dy, Direction lastSlide)
    {
        int x = walker.X, y = walker.Y;
        bool isColumnOpen(int column) => // From both feet
            IsOpen(ground, walker, x, y, x + column, y + dy) && IsOpen(ground, walker, x + 1, y, x + column, y + dy);

        bool outerWest = isColumnOpen(-1), west = isColumnOpen(0) && !IsSomebodyAt(ground, walker, 0, dy), east = isColumnOpen(1), outerEast = isColumnOpen(2);
        switch (west, east)
        {
            case (true, true):
                if (HasRoomForBothFeet(ground, x, y + dy))
                    return new Move(0, dy, true);

                // Something like a railing leads straight on. Around it at the end that is open
                var side = outerWest != outerEast
                    ? outerWest ? Direction.West : Direction.East
                    : lastSlide is Direction.East or Direction.West
                        ? lastSlide
                        : x < (ground.Width - 1) / 2 ? Direction.West : Direction.East;
                return SlideToEitherSide(ground, walker, side, lastSlide);

            case (false, false):
                return outerWest != outerEast
                    ? SlideToEitherSide(ground, walker, outerWest ? Direction.West : Direction.East, lastSlide)
                    : Move.None;

            case (false, true): return outerEast ? SlideToEitherSide(ground, walker, Direction.East, lastSlide) : Move.None;
            case (true, false): return outerWest ? SlideToEitherSide(ground, walker, Direction.West, lastSlide) : Move.None;
        }
    }

    static Move TrySmallDiagonal(IGround2D ground, IMovementState walker, int dx, int dy, Direction lastSlide)
    {
        bool vertical = IsOpen(ground, walker, 0, dy), horizontal = IsOpen(ground, walker, dx, 0);
        if (!vertical && !horizontal)
            return Move.None;

        if (!vertical)
            return Slide(walker, DirectionOf(dx, 0), lastSlide);
        if (!horizontal)
            return Slide(walker, DirectionOf(0, dy), lastSlide);

        return IsOpen(ground, walker, dx, dy) && !IsSomebodyAt(ground, walker, dx, dy)
            ? new Move(dx, dy, true)
            : SlideAroundCorner(walker, dx, dy, lastSlide);
    }

    /// <summary>Only the square on the diagonal is closed: to that side where he doesn't look, unless he comes from there</summary>
    static Move SlideAroundCorner(IMovementState walker, int dx, int dy, Direction lastSlide)
    {
        var (horizontal, vertical) = (DirectionOf(dx, 0), DirectionOf(0, dy));
        var other = walker.FacingDirection == horizontal ? vertical : horizontal;
        return Slide(walker, walker.WayBack == other ? walker.FacingDirection : other, lastSlide);
    }

    static Move TryLargeDiagonal(IGround2D ground, IMovementState walker, int dx, int dy, Direction lastSlide)
    {
        // The feet come from two squares and go to two others. "Front" is the foot on the side where they are going
        int back = dx < 0 ? 1 : 0;
        bool besideBack = IsOpen(ground, walker, back, dy);
        bool backGoal = IsOpen(ground, walker, back + dx, dy) && !IsSomebodyAt(ground, walker, back + dx, dy);
        bool frontGoal = IsOpen(ground, walker, back + 2 * dx, dy) && !IsSomebodyAt(ground, walker, back + 2 * dx, dy);
        bool besideFront = IsOpen(ground, walker, back + 2 * dx, 0);
        bool hasRoom = HasRoomForBothFeet(ground, walker.X + dx, walker.Y + dy);

        // Corners of things that are drawn behind or below somebody don't stop him, although their squares are closed
        bool canPassFront() => IsCornerFree(ground, walker.X + back + 2 * dx, walker.Y, dx, dy, dy < 0);
        bool canPassBack() => IsCornerFree(ground, walker.X + back, walker.Y + dy, dx, dy, dy > 0);
        var diagonal = new Move(dx, dy, true);
        var (horizontal, vertical) = (DirectionOf(dx, 0), DirectionOf(0, dy));

        if (backGoal && frontGoal)
        {
            bool canPass = hasRoom && (besideFront || canPassFront()) && (besideBack || canPassBack());
            if (canPass)
                return diagonal;

            return (besideBack, besideFront) switch
            {
                (true, false) => TrySlide(ground, walker, vertical, lastSlide),
                (false, true) => TrySlide(ground, walker, horizontal, lastSlide),
                _ => Move.None
            };
        }

        if (besideFront)
            return !frontGoal && backGoal && besideBack
                ? SlideAroundCorner(walker, dx, dy, lastSlide)
                : TrySlide(ground, walker, horizontal, lastSlide);

        return backGoal && besideBack ? TrySlide(ground, walker, vertical, lastSlide) : Move.None;
    }

    static bool IsCornerFree(IGround2D ground, int x, int y, int dx, int dy, bool isBehind)
    {
        if (x < 1 || y < 1 || x >= ground.Width || y >= ground.Height)
            return false;

        return isBehind ? ground.CanPassBehind(x, y) : ground.CanPassInFront(x, y, dx * dy < 0);
    }

    /// <summary>
    /// The two halves of a chair that looks to the north or south have different marks, so there is only one place to sit. Whoever
    /// comes onto a part of it is taken there at once, and whoever gets up is taken off to the side.
    /// </summary>
    static Move UseChairs(IGround2D ground, IMovementState walker, Move step)
    {
        int x = walker.X + step.Dx, y = walker.Y + step.Dy;
        var left = PostureOf(ground.GetFlags(x, y));
        var right = PostureOf(ground.GetFlags(x + 1, y));
        if (walker.Posture is SitMode.West or SitMode.East && left == SitMode.None)
            return GetUp(ground, walker, x, y, step.Dx);

        if (right is SitMode.West or SitMode.East)
            return Sit(walker, x + 1, y, right);
        if (left is SitMode.West or SitMode.East)
            return Sit(walker, x, y, left);
        if (left is SitMode.NorthLeft or SitMode.SouthLeft || right is SitMode.NorthRight or SitMode.SouthRight)
            return Sit(walker, x, y, left);

        if (walker.Posture is SitMode.NorthLeft or SitMode.NorthRight or SitMode.SouthLeft or SitMode.SouthRight
            && (left == SitMode.None || right == SitMode.None))
            return GetUp(ground, walker, x, y, step.Dx);

        if (right is SitMode.NorthLeft or SitMode.SouthLeft && (step.Dx > 0 || step.Dy != 0))
            return Sit(walker, x + 1, y, right);
        if (left is SitMode.NorthRight or SitMode.SouthRight && (step.Dx < 0 || step.Dy != 0))
            return Sit(walker, x - 1, y, left - 1);

        walker.Posture = left;
        return step;
    }

    static Move Sit(IMovementState walker, int x, int y, SitMode posture)
    {
        (walker.X, walker.Y) = ((ushort)x, (ushort)y);
        walker.Posture = posture;
        return new Move(0, 0, true);
    }

    static Move GetUp(IGround2D ground, IMovementState walker, int x, int y, int dx)
    {
        var (oldX, oldY) = (walker.X, walker.Y);
        (walker.X, walker.Y) = ((ushort)x, (ushort)y);
        var (facing, slide, wayBack) = (walker.FacingDirection, walker.SlideDirection, walker.WayBack);
        var aside = Try(ground, walker, dx < 0 ? -1 : 1, 0, false);
        (walker.FacingDirection, walker.SlideDirection, walker.WayBack) = (facing, slide, wayBack);
        walker.Posture = SitMode.None;
        if (!aside.IsPossible)
        {
            (walker.X, walker.Y) = (oldX, oldY);
            return Move.None;
        }

        return Sit(walker, x + aside.Dx, y + aside.Dy, SitMode.None);
    }

    /// <summary>
    /// Does a step end exactly there, without turning, sliding or sitting down? For the search for a way, and for everybody who
    /// asks from outside. From a square to itself: can somebody stand there?
    /// </summary>
    public static bool IsFree(IGround2D ground, IMovementState walker, int dx, int dy)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(walker);
        if (dx == 0 && dy == 0)
        {
            bool isSolid(int x) => x < 1 || walker.Y < 1 || x >= ground.Width || walker.Y >= ground.Height || (ground.GetFlags(x, walker.Y) & TileFlags.Solid) != 0;
            return !isSolid(walker.X) && !(ground.HasLargeFigures && isSolid(walker.X + 1));
        }

        walker.FacingDirection = DirectionOf(dx, dy);
        walker.SlideDirection = walker.WayBack = Direction.Unchanged;
        walker.Posture = SitMode.None;
        return Try(ground, walker, dx, dy, false) == new Move(dx, dy, true) && walker.SlideDirection == Direction.Unchanged;
    }
}
