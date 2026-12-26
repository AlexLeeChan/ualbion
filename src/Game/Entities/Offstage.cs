using System;
using System.Numerics;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats;
using UAlbion.Game.Entities.Map2D;

namespace UAlbion.Game.Entities;

/// <summary>
/// The scenes of the original count on 360 x 192 pixels: whoever is meant to go away takes a few steps over that edge and stops there. Our windows
/// show more, and there he would stand, often cut in half. So he goes on in the same direction until we don't see him any more either. When the
/// script brings him back he comes from beyond our edge, a little faster, until he is where he should be. Where a wall is in the way he fades
/// instead of walking through it.
///
/// It is only the picture: for the script, for everybody else and for saved games he is where the script has put him. Those who wait outside of the
/// picture for the camera to come aren't meant, nobody has seen them go.
/// </summary>
public sealed class Offstage
{
    public enum Stage { Here, Leaving, Away, Coming, FadingOut, FadingIn }

    const float SecondsUntilStill = 0.15f; // Scripts lead people square by square
    const float SecondsToFade = 0.35f;
    const float Haste = 1.5f; // Of those who have farther to go than the script knows
    const int TileSize = 16;

    readonly PlayerMovementState _walker = new(); // Only for the picture and for the way
    Vector2 _place; // Where the script has him, in pixels
    Vector2 _shown;
    Vector2 _direction; // Of his last step by the script, for each axis -1 to 1
    bool _hasWalkedOut;
    float _still;
    float _ticks;

    /// <summary>What there is around him</summary>
    /// <param name="GetArea">What he covers of the map when he stands at this place</param>
    /// <param name="GetOriginalArea">The same in the original, without the empty edge of his picture</param>
    /// <param name="IsDark">Nobody sees the map now</param>
    /// <param name="Speed">In pixels per second</param>
    public readonly record struct Surroundings(IMapView View, IGround2D Ground, Func<Vector2, MapArea> GetArea, Func<Vector2, MapArea> GetOriginalArea, bool IsDark, float Speed)
    {
        public bool IsInOriginal(Vector2 place) => GetOriginalArea(place).Overlaps(View.Original);
    }


    public Stage State { get; private set; }
    public float Opacity { get; private set; } = 1;
    /// <summary>Is he somewhere else than the script says, or not to be seen at all?</summary>
    public bool IsActing => State != Stage.Here;
    public bool IsHidden => State == Stage.Away;
    public Vector2 Shown => _shown;

    /// <summary>For his picture while he is somewhere else</summary>
    public IMovementState Walker => _walker;

    void Set(Stage state)
    {
        State = state;
        Opacity = state switch { Stage.FadingIn when Opacity >= 1 => 0, Stage.FadingIn or Stage.FadingOut => Opacity, _ => 1 };
        if (state is Stage.Here or Stage.Away)
            _shown = _place;
        if (state == Stage.Here)
            _hasWalkedOut = false;
    }

    /// <summary>He is where the script has him</summary>
    public void Reset() => Set(Stage.Here);

    /// <summary>The script has put him somewhere else</summary>
    /// <param name="place">In pixels</param>
    public void Jump(Vector2 place, in Surroundings around)
    {
        var old = _shown;
        bool wasGoing = State is Stage.Leaving or Stage.FadingOut || State == Stage.Here && _hasWalkedOut;
        (_place, _still) = (place, 0);
        if (around.IsDark || around.View == null || around.IsInOriginal(place))
        {
            Set(Stage.Here); // As in the original, whether he was seen before or not
            return;
        }

        if (wasGoing && Overlaps(around, old))
        {
            _shown = old;
            if (State == Stage.Here)
                Leave(around);
            return;
        }

        Set(Stage.Away); // He gets ready
    }

    /// <summary>The script has switched him off. True if he is still to be seen on his way</summary>
    public bool Vanish(in Surroundings around)
    {
        if (State == Stage.Here && _hasWalkedOut && !around.IsDark && Overlaps(around, _shown))
            Leave(around);
        return State is Stage.Leaving or Stage.FadingOut;
    }

    static bool Overlaps(in Surroundings around, Vector2 place) => around.View != null && around.GetArea(place).Overlaps(around.View.Visible);

    void Leave(in Surroundings around)
    {
        _walker.FacingDirection = Walk2D.DirectionOf((int)_direction.X, 0) is var d && d != Direction.Unchanged ? d : Walk2D.DirectionOf(0, (int)_direction.Y);
        Set(IsFree(around, _shown, _direction, GetWay(around, _shown, _direction)) ? Stage.Leaving : Stage.FadingOut);
    }

    void Come(in Surroundings around, bool isWalking)
    {
        if (State is Stage.Leaving) // Turns round
        {
            Set(Stage.Coming);
            return;
        }

        if (State == Stage.FadingOut)
        {
            Set(Stage.FadingIn);
            return;
        }

        float way = isWalking ? GetWay(around, _place, -_direction) : 0;
        bool canWalk = isWalking && IsFree(around, _place, -_direction, way);
        Set(Stage.Here);
        if (canWalk)
        {
            if (way <= 0) // He is out of our sight anyway
                return;
            Set(Stage.Coming);
            _shown = _place - _direction * way;
        }
        else if (Overlaps(around, _place))
        {
            Opacity = 1;
            Set(Stage.FadingIn);
        }
    }

    /// <summary>How far it is until he can't be seen any more, in steps of a pixel</summary>
    static float GetWay(in Surroundings around, Vector2 from, Vector2 direction)
    {
        if (direction == Vector2.Zero)
            return 0;

        const int farthest = 2000;
        float way = 0;
        while (way < farthest && Overlaps(around, from + direction * way))
            way++;
        return way;
    }

    bool IsFree(in Surroundings around, Vector2 from, Vector2 direction, float way)
    {
        if (direction == Vector2.Zero)
            return false;

        if (around.Ground == null)
            return true;

        var (x, y) = ((int)MathF.Round(from.X / TileSize), (int)MathF.Round(from.Y / TileSize));
        var ground = new WithoutPeople(around.Ground);
        for (int i = 0; i < MathF.Ceiling(way / TileSize); i++, x += (int)direction.X, y += (int)direction.Y)
        {
            if (x < 1 || y < 1 || x >= ground.Width || y >= ground.Height) // Beyond the map
                return true;

            var probe = new PlayerMovementState { X = (ushort)x, Y = (ushort)y, FacingDirection = _walker.FacingDirection };
            var step = Walk2D.Try(ground, probe, (int)direction.X, (int)direction.Y);
            if (!step.IsMoving && step.IsPossible) // Has only turned
                step = Walk2D.Try(ground, probe, (int)direction.X, (int)direction.Y);
            if ((step.Dx, step.Dy) != ((int)direction.X, (int)direction.Y))
                return false;
        }

        return true;
    }

    sealed class WithoutPeople(IGround2D ground) : IGround2D
    {
        public int Width => ground.Width;
        public int Height => ground.Height;
        public bool HasLargeFigures => ground.HasLargeFigures;
        public TileFlags GetFlags(int x, int y) => ground.GetFlags(x, y);
        public bool IsSomebodyAt(int x, int y, IMovementState except) => false;
        public bool CanPassBehind(int x, int y) => ground.CanPassBehind(x, y);
        public bool CanPassInFront(int x, int y, bool isRightCorner) => ground.CanPassInFront(x, y, isRightCorner);
    }

    /// <summary>With every picture</summary>
    /// <param name="place">Where the script, or he himself, has him now. In pixels</param>
    /// <param name="isLed">By a script</param>
    public void Update(float seconds, Vector2 place, bool isLed, in Surroundings around)
    {
        var step = place - _place;
        _place = place;
        if (around.View == null)
        {
            Set(Stage.Here);
            return;
        }

        _still = step == Vector2.Zero ? _still + seconds : 0;
        if (step != Vector2.Zero)
            _direction = new Vector2(Math.Sign(step.X), Math.Sign(step.Y));

        bool isInside = around.IsInOriginal(place);
        if (State == Stage.Here)
        {
            bool hasCrossed = isLed && !isInside && step != Vector2.Zero && around.IsInOriginal(place - step);
            _hasWalkedOut = isLed && !isInside && (_hasWalkedOut || hasCrossed);
            _shown = place;
            if (_hasWalkedOut && around.IsDark)
                Set(Stage.Away);
            else if (_hasWalkedOut && _still > SecondsUntilStill)
                Leave(around);
            return;
        }

        if (around.IsDark)
        {
            Set(isInside || !isLed ? Stage.Here : Stage.Away);
            return;
        }

        bool isComing = isInside || step != Vector2.Zero && IsTowards(around.View.Original, place, step);
        switch (State)
        {
            case Stage.Leaving when isLed && isComing:
            case Stage.FadingOut when isLed && isComing:
            case Stage.Away when isLed && isComing:
                Come(around, step != Vector2.Zero);
                break;

            case Stage.Away when !isLed: // The scene is over, he goes about his business
                Set(Stage.Here);
                if (Overlaps(around, place))
                    Set(Stage.FadingIn);
                break;

            case Stage.Leaving:
                Walk(_direction * around.Speed * seconds, seconds);
                if (!Overlaps(around, _shown))
                    Set(Stage.Away);
                break;

            case Stage.Coming:
                var way = place - _shown;
                float length = Haste * around.Speed * seconds;
                if (way.Length() <= length)
                    Set(Stage.Here);
                else
                    Walk(Vector2.Normalize(way) * length, seconds);
                break;

            case Stage.FadingOut:
                Opacity -= seconds / SecondsToFade;
                if (Opacity <= 0)
                    Set(Stage.Away);
                break;

            case Stage.FadingIn:
                _shown = place;
                Opacity += seconds / SecondsToFade;
                if (Opacity >= 1)
                    Set(Stage.Here);
                break;
        }
    }

    static bool IsTowards(MapArea area, Vector2 place, Vector2 step) => Vector2.Dot((area.From + area.To) / 2 - place, step) > 0;

    void Walk(Vector2 way, float seconds)
    {
        _shown += way;
        _ticks += seconds * 60;
        _walker.MovementTick = (int)_ticks;
        _walker.FacingDirection = Math.Abs(way.X) >= Math.Abs(way.Y)
            ? Walk2D.DirectionOf(Math.Sign(way.X), 0)
            : Walk2D.DirectionOf(0, Math.Sign(way.Y));
    }
}
