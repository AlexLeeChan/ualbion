using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

/// <summary>
/// The animated battle view: draws each monster's big combat graphic over the backdrop
/// using the original's CONFIRMED mini-3D projection (RE'd from MAIN.EXE — see
/// docs/re/RE_COMBAT.md "Battle view rendering"): camera height 83, focal length 148,
/// tile→world x = 64·col − 160, z = 128 − 64·row (row 3 ⇒ z = −21.33), screen
/// = (180 + 148x/(z+148), 96 + 148·(83-y)/(z+148)), sprite scale 148/(z+148) on top of the
/// monster's Width/HeightPercentage, bottom-centre anchored. Physical gfx frames are
/// animation-list frame ×2 (odd frames are shadow masks, drawn as the ground shadow).
/// Idle is the static Move[0] frame; damaged ones play Hit, killed ones play Die
/// and freeze on the last frame as a corpse — all at the pace of the original, see
/// TicksPerFrame. Party members are never drawn (the
/// original has no party battle sprites). Render classes 2/3/4 (MONCHAR +0x0D) get the
/// RE'd sine hover bob (±4-6 world units, 3.0-4.95 s, random phase; 2/4 add an X sway);
/// class 2 (ghostly) draws translucent; multi-tile moves lerp along their
/// waypoints. Banished demonic corpses play the soul-rise lift/shrink/fade with 3 wisps
/// (RE 6 worker 0xa1b20). Shadows are 50 %-opacity silhouettes instead of the darkening
/// LUT blit (deliberate deviation).
///
/// The battle waits for the view before it goes on, see <see cref="IsBusy"/>.
/// </summary>
public partial class BattleView : GameComponent
{
    sealed class Mob
    {
        public Sprite Sprite;
        public Sprite Shadow;
        public ICombatParticipant Participant;
        public int[] Frames; // Of the animation that is playing, null while it stands still
        public int AnimationStep;
        public bool IsFlinching; // The only animation that nobody waits for
        public bool Dying; // Die anim pending/playing; on tile clear the mob becomes a corpse
        public int Tile;

        // Hover bob (RE 5A, oscillator cb 0x54eeb): render classes 2 (ghostly) / 3
        // (flying) / 4 (sway) attach true-sine oscillators at 20 Hz — amplitude uniform
        // 4.00..5.99 world units (tile = 64), period 60..99 ticks (3.0..4.95 s), random
        // phase; classes 2/4 add an equal X sway. Ground monsters (class 1) hold still.
        public int RenderClass = 1;
        public float BobAmplitude;
        public int BobPeriod;
        public int BobPhase;
        public float SwayAmplitude;
        public int SwayPeriod;
        public int SwayPhase;

        public float BobOffset =>
            RenderClass >= 2 && BobPeriod > 0
                ? BobAmplitude * MathF.Sin(2 * MathF.PI * BobPhase / BobPeriod)
                : 0;

        public float SwayOffset =>
            RenderClass is 2 or 4 && SwayPeriod > 0
                ? SwayAmplitude * MathF.Sin(2 * MathF.PI * SwayPhase / SwayPeriod)
                : 0;

        // Soul-rise dissolve (RE 6 worker 0xa1b20): a banished demon's body rises in
        // world-Y at 250 units/frame toward 26000, shrinking by 3%/frame (floor 10%),
        // drawn translucent, then is removed. Spawns 3 rising soul wisps. Replaces the
        // normal Die-and-freeze for that mob.
        public bool SoulRising;
        public float SoulRiseWorldY;     // world units risen so far
        public float SoulRiseScale = 1f; // shrinks toward 0.1

        // Walking (RE 5A, vtable_2 sub 3 @0x52019): the sprite interpolates along
        // the waypoints at N engine frames per tile (N = Move anim length), stepping
        // the Move animation every engine frame while walking.
        public List<int> WalkPath;       // [start, wp1, wp2, ...] tile indices
        public int WalkSegment;          // index of the segment's START waypoint
        public int WalkFrame;            // engine frames into the current segment
        public int WalkFramesPerTile = 9;
        public int FleeStep;             // Running away into the background
        public bool Walking => WalkPath != null;

        public Vector3 Position
        {
            get
            {
                var position = Ground(Tile);
                if (WalkPath != null && WalkSegment + 1 < WalkPath.Count)
                {
                    float t = Math.Clamp(WalkFrame / (float)Math.Max(1, WalkFramesPerTile), 0, 1);
                    position = Vector3.Lerp(Ground(WalkPath[WalkSegment]), Ground(WalkPath[WalkSegment + 1]), t);
                }

                position.Z += FleeStep * FleeDistancePerStep;
                return position;
            }
        }
    }

    const float UiW = 360f, UiH = 240f;
    // The clock of the original has 60 ticks per second, and one more for every picture it draws (so it runs faster on
    // a faster PC). With 60 pictures per second these are 2 ticks per frame. Things fly and hover in steps of 3 ticks,
    // the monsters show their next picture with every third step. Everything else goes by frames.
    const int TicksPerFrame = 2;
    const int TicksPerStep = 3;
    const int StepsPerAnimStep = 3;
    const int FramesPerEffectStep = 2;
    const int FleeSteps = 20;
    const float FleeDistancePerStep = 50;

    // Draw-order: the world's render passes end at 0x202 and the UI layout assigns
    // orders from Interface+1 (0x302) upward, so the combat presentation slots into the
    // unused 0x203..0x300 band: backdrop, then shadows (the original's "pass 1"), then
    // monster rows back-to-front (painter's algorithm, like the original's
    // worldZ-descending qsort), then hit effects on top. These sprites are NoDepthTest,
    // so the DrawLayer IS the draw order — rows must get distinct layers or overlapping
    // monsters with different textures would sort arbitrarily.
    public const DrawLayer BackdropLayer = (DrawLayer)0x2F0;
    const DrawLayer ShadowLayer = (DrawLayer)0x2F1;
    const DrawLayer EffectLayer = (DrawLayer)0x2FE;
    static DrawLayer RowLayer(int row) => (DrawLayer)(0x2F2 + row); // rows 0..3 => 0x2F2..0x2F5

    // Soul-rise tuning, RE 6 worker 0xa1b20 (world units; tile = 64): body lifts at
    // 250 u/frame to 26000, shrinks 3%/frame (floor 10%); 3 wisps rise at 100-150 u/frame.
    const float SoulRiseSpeed = 250f;
    const float SoulRiseTargetY = 26000f;
    const float SoulRiseShrinkPerFrame = 0.03f;
    const float SoulRiseMinScale = 0.10f;

    /// <summary>Supernatural creatures and ghosts don't leave a corpse</summary>
    const int VanishingClassMask = 0x44;

    sealed class Wisp { public Sprite Sprite; public float UiX; public float UiY; public float VelUiY; public int Frames; }

    readonly IReadOnlyBattle _battle;
    readonly Dictionary<int, Mob> _mobs = [];
    readonly List<Mob> _corpses = [];
    readonly List<Mob> _soulRisers = []; // banished demons mid-dissolve (detached from their cleared tile)
    readonly List<Mob> _fleeing = [];
    readonly List<Wisp> _wisps = [];
    int _ticks;
    int _steps;
    bool _hasStarted;

    public BattleView(IReadOnlyBattle battle)
    {
        _battle = battle ?? throw new ArgumentNullException(nameof(battle));
        On<PostEngineUpdateEvent>(_ => Update());
        On<CombatAnimationEvent>(e => SetAnimation(e.TileIndex, e.Animation));
        On<CombatBlowEvent>(OnBlow);
        On<CombatShotEvent>(OnShot);
        On<CombatFleeEvent>(OnFlee);
        On<CombatHitEvent>(OnHit);
        On<CombatWalkEvent>(OnWalk);
        On<CombatSoulRiseEvent>(OnSoulRise);
        On<CombatSpellCastEvent>(OnSpellCast);
    }

    /// <summary>True as long as anything that somebody did is still to be seen. Hovering and lying around don't count.</summary>
    public bool IsBusy =>
        _effects.Count > 0
        || _fleeing.Count > 0
        || _mobs.Values.Any(x => x.Frames != null && !x.IsFlinching || x.Walking || x.Dying)
        || _corpses.Any(x => x.AnimationStep < x.Frames.Length - 1);

    // ------------------------------------------------------------------ the battlefield as the camera sees it

    static Vector3 Ground(int tile)
    {
        int col = tile % SavedGame.CombatColumns, row = tile / SavedGame.CombatColumns;
        return new Vector3(64f * col - 160f, 0, row == 3 ? -21.33f : 128f - 64f * row);
    }

    /// <summary>The party stands just behind the camera, close together.</summary>
    static Vector3 PartyPosition(int tile) => new(16f * (tile % SavedGame.CombatColumns) - 40f, 80f, -110f);

    static (float X, float Y, float Scale) Project(Vector3 p)
    {
        const float Focal = 148f, CameraHeight = 83f, Nearest = -110f;
        float invDepth = Focal / (Math.Max(p.Z, Nearest) + Focal);
        return (180f + p.X * invDepth, 96f + (CameraHeight - p.Y) * invDepth, invDepth);
    }

    /// <summary>The place to hit somebody, or the bare ground if nobody is there.</summary>
    Vector3 Centre(int tile)
    {
        if (_mobs.TryGetValue(tile, out var mob))
            return Centre(mob);

        return _battle.GetTile(tile) is { } x && x.SheetId.Type == Config.AssetType.PartySheet
            ? PartyPosition(tile)
            : Ground(tile);
    }

    Vector3 Centre(Mob mob)
    {
        var monster = mob.Participant?.Effective?.Monster;
        float percentage = monster == null || monster.HeightPercentage <= 0 ? 100 : monster.HeightPercentage;
        var texture = Assets.LoadTexture(mob.Participant?.Effective?.CombatGfx ?? SpriteId.None);
        float height = FrameSize(texture, mob.Sprite.Frame, 32).Y * percentage / 100f;
        var position = mob.Position;
        position.Y += height * 0.75f - (monster?.Unk152 ?? 0) + mob.BobOffset;
        return position;
    }

    /// <summary>Size of a frame in UI pixels before projection: that of the original picture, also when a mod supplies a larger one.</summary>
    static Vector2 FrameSize(ITexture texture, int frame, float fallback)
        => texture?.Regions is { Count: > 0 } ? texture.LogicalSize(frame % texture.Regions.Count) : new Vector2(fallback);

    // ------------------------------------------------------------------ what the monsters do

    /// <summary>
    /// Banish dissolve (RE 6): mark the mob soul-rising (it lifts/shrinks/fades and is
    /// then removed instead of becoming a corpse) and spawn 3 rising translucent wisps
    /// (combat-gfx #40). Arrives before the kill's CombatHitEvent, which OnHit then skips.
    /// </summary>
    void OnSoulRise(CombatSoulRiseEvent e)
    {
        if (!_mobs.TryGetValue(e.TileIndex, out var mob))
            return;

        mob.SoulRising = true;
        mob.Sprite.Flags = mob.Sprite.Flags.SetOpacity(0.6f);

        // Spawn 3 rising translucent soul wisps (RE 6: comgfx #40, render kind 8) near the
        // body's feet point, drifting up. Velocity is in UI pixels (the exact world-unit
        // figure isn't player-distinguishable; the body lift/shrink below uses the RE
        // constants verbatim).
        var (x, y, _) = Project(Ground(e.TileIndex));
        var rng = TryResolve<IRandom>();
        int Roll(int n) => rng?.Generate(n) ?? 0;
        for (int i = 0; i < 3; i++)
        {
            var sprite = AttachChild(new Sprite(
                (SpriteId)Base.CombatGfx.HGradientBlue, // comgfx #40 = soul sprite (RE 6)
                EffectLayer,
                SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest,
                SpriteFlags.LeftAligned.SetOpacity(0.6f)));
            _wisps.Add(new Wisp
            {
                Sprite = sprite,
                UiX = x + (Roll(21) - 10),  // ±10 UI px jitter
                UiY = y - Roll(20),         // staggered over the body's lower band
                VelUiY = 2f + Roll(2)       // 2-3 UI px/frame up
            });
        }
    }

    /// <summary>
    /// A combatant walked: re-key its mob to the destination tile and start walking there
    /// (the battle state has already committed the final tile).
    /// </summary>
    void OnWalk(CombatWalkEvent e)
    {
        if (e.Waypoints is not { Count: > 0 } || !_mobs.TryGetValue(e.FromTile, out var mob))
            return;

        int dest = e.Waypoints[^1];
        _mobs.Remove(e.FromTile);
        _mobs[dest] = mob;
        mob.Tile = dest;

        var path = new List<int>(e.Waypoints.Count + 1) { e.FromTile };
        path.AddRange(e.Waypoints);
        mob.WalkPath = path;
        mob.WalkSegment = 0;
        mob.WalkFrame = 0;
        mob.WalkFramesPerTile = Math.Max(1, FramesOf(mob, CombatAnimationId.Move)?.Length ?? 9); // RE 5A
        mob.Frames = null;
        mob.AnimationStep = 0;
    }

    void OnFlee(CombatFleeEvent e)
    {
        if (!_mobs.Remove(e.TileIndex, out var mob))
            return;

        mob.Frames = null;
        mob.WalkPath = null;
        _fleeing.Add(mob);
    }

    void OnHit(CombatHitEvent e)
    {
        if (e.Heal)
            return;

        if (e.Killed)
        {
            // Die-and-freeze: vtable_2 sub 9 plays Die then leaves the sprite on the LAST
            // Die frame as a corpse (non-demonic ground monsters — the common case).
            // A banished demon is already soul-rising — leave it to that path, don't
            // overwrite it with the corpse freeze or splash.
            if (_mobs.TryGetValue(e.TileIndex, out var mob))
            {
                if (mob.SoulRising)
                    return;
                mob.Frames = FramesOf(mob, CombatAnimationId.Die);
                mob.AnimationStep = 0;
                mob.Dying = true;
            }
        }
        else
            SetAnimation(e.TileIndex, CombatAnimationId.Hit);

        if (e.Amount > 0)
            SpawnSplash(e);
    }

    void SetAnimation(int tileIndex, CombatAnimationId animation)
    {
        if (!_mobs.TryGetValue(tileIndex, out var mob) || mob.Dying)
            return;

        mob.Frames = FramesOf(mob, animation);
        mob.IsFlinching = animation == CombatAnimationId.Hit;
        mob.AnimationStep = 0;
    }

    /// <summary>The frames of an animation, or null if the monster doesn't have it. Some are played forwards and then backwards.</summary>
    static int[] FramesOf(Mob mob, CombatAnimationId animation)
    {
        var monster = mob.Participant?.Effective?.Monster;
        if (monster?.Animations == null || !monster.Animations.TryGetValue(animation, out var frames) || frames is not { Length: > 0 })
            return null;

        bool isWave = (monster.Unk37 & (1 << (int)animation)) != 0;
        return isWave && animation != CombatAnimationId.Die && frames.Length > 2
            ? [.. frames, .. frames.Skip(1).Take(frames.Length - 2).Reverse()]
            : frames;
    }

    // ------------------------------------------------------------------ every frame

    void Update()
    {
        _ticks += TicksPerFrame;
        bool isStep = _ticks >= TicksPerStep;
        bool stepAnims = isStep && ++_steps % StepsPerAnimStep == 0;
        if (isStep)
        {
            _ticks -= TicksPerStep;
            foreach (var m in _mobs.Values)
            {
                if (m.RenderClass < 2) continue;
                if (m.BobPeriod > 0) m.BobPhase = (m.BobPhase + 1) % m.BobPeriod;
                if (m.SwayPeriod > 0) m.SwayPhase = (m.SwayPhase + 1) % m.SwayPeriod;
            }
        }

        for (int tile = 0; tile < SavedGame.CombatRows * SavedGame.CombatColumns; tile++)
        {
            int row = tile / SavedGame.CombatColumns;
            if (row > SavedGame.CombatRowsForMobs)
                continue; // party rows aren't drawn; monsters may advance into row 3 (z=-21.33)

            // Monsters only — the original never draws party battle sprites (no back-view
            // gfx exist), and party sheets can carry junk Monster/CombatGfx data.
            var occupant = _battle.GetTile(tile);
            if (occupant?.Effective?.Monster == null
                || occupant.Effective.CombatGfx.IsNone
                || occupant.SheetId.Type != Config.AssetType.MonsterSheet)
            {
                if (_mobs.Remove(tile, out var stale))
                    TakeAway(stale);
                continue;
            }

            if (!_mobs.TryGetValue(tile, out var mob) || !ReferenceEquals(mob.Participant, occupant))
            {
                if (mob != null)
                    TakeAway(mob);

                mob = BuildMob(occupant, tile, row);
                _mobs[tile] = mob;
                if (!_hasStarted) // Some come out of the ground
                    mob.Frames = FramesOf(mob, CombatAnimationId.Initial);
                Info($"[BattleView] tile {tile} ({tile % SavedGame.CombatColumns},{row}): {occupant.SheetId} gfx {occupant.Effective.CombatGfx} class {mob.RenderClass}");
            }

            Animate(mob, stepAnims);
        }

        _hasStarted = true;
        UpdateCorpses(stepAnims);
        UpdateFleeing();
        UpdateSoulRisers();
        UpdateWisps();
        UpdateEffects();
    }

    // A dying monster's tile is cleared by Battle the moment it's killed.
    void TakeAway(Mob mob)
    {
        mob.Shadow?.Remove();
        mob.Shadow = null;

        if (mob.SoulRising) // Banished: keep dissolving upward as a detached sprite.
            _soulRisers.Add(mob);
        else if (mob.Dying && (mob.Participant.Effective.UnknownE & VanishingClassMask) != 0)
        {
            SpawnExplosion(mob);
            mob.Sprite.Remove();
        }
        else if (mob.Dying && mob.Frames != null) // Keep the sprite as a corpse frozen on its last Die frame.
            _corpses.Add(mob);
        else
            mob.Sprite.Remove();
    }

    Mob BuildMob(ICombatParticipant occupant, int tile, int row)
    {
        // Render class (MONCHAR +0x0D): class 2 (ghostly) draws translucent
        // (the original's render kind 8) — resolved before sprite creation.
        int renderClass = Math.Max((int)occupant.Effective.UnkownD, 1);
        var bodyFlags = SpriteFlags.LeftAligned;
        if (renderClass == 2)
            bodyFlags = bodyFlags.SetOpacity(0.6f);

        var mob = new Mob
        {
            Participant = occupant,
            Tile = tile,
            Sprite = AttachChild(new Sprite(
                occupant.Effective.CombatGfx,
                RowLayer(row), // above the backdrop+shadows, below the UI; back rows draw first
                SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest,
                bodyFlags)),
            // The ground shadow: the odd physical frame is the mask, drawn in the
            // original's pass 1 (under every body sprite) centred on the feet
            // (anchor 50,50). Deliberate deviation (ledger §8): drawn as a
            // half-opacity BLACK silhouette (DropShadow renders every opaque mask
            // pixel black — the mask's own palette colour is a light grey); the
            // original darkens the backdrop through a dest-pixel LUT the sprite
            // pipeline can't express. Visually identical minus palette quantisation.
            Shadow = AttachChild(new Sprite(
                occupant.Effective.CombatGfx,
                ShadowLayer,
                SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest,
                (SpriteFlags.LeftAligned | SpriteFlags.DropShadow).SetOpacity(0.5f))),
            RenderClass = renderClass
        };

        // Hover-bob oscillators (RE 5A): classes 2/3/4 bob, 2/4 sway.
        if (mob.RenderClass >= 2)
        {
            var rng = TryResolve<IRandom>();
            int Roll(int n) => rng?.Generate(n) ?? 0;
            mob.BobPeriod = Roll(40) + 60;             // 60..99 logic ticks (20 Hz)
            mob.BobPhase = Roll(mob.BobPeriod);
            mob.BobAmplitude = (Roll(200) + 400) / 100f; // 4.00..5.99 world units
            mob.SwayPeriod = Roll(40) + 60;
            mob.SwayPhase = Roll(mob.SwayPeriod);
            mob.SwayAmplitude = (Roll(200) + 400) / 100f;
        }

        return mob;
    }

    void Animate(Mob mob, bool stepAnims)
    {
        if (mob.Frames != null)
        {
            if (stepAnims && ++mob.AnimationStep >= mob.Frames.Length)
            {
                mob.Frames = null;
                mob.AnimationStep = 0;
            }
        }
        else if (mob.Walking)
        {
            // Walking steps the Move anim EVERY engine frame (RE 5A) and advances
            // the lerp; arrival drops back to the static idle frame.
            mob.AnimationStep++;
            if (++mob.WalkFrame >= mob.WalkFramesPerTile)
            {
                mob.WalkFrame = 0;
                mob.WalkSegment++;
                if (mob.WalkSegment + 1 >= mob.WalkPath.Count)
                {
                    mob.WalkPath = null;
                    mob.AnimationStep = 0;
                }
            }
        }

        // Idle is the STATIC Move[0] frame (the original doesn't cycle idles)
        var frames = mob.Frames ?? FramesOf(mob, CombatAnimationId.Move);
        LayoutMob(mob, frames == null ? 0 : frames[mob.AnimationStep % frames.Length]);
    }

    /// <summary>
    /// Banished demons (RE 6 worker 0xa1b20 phase C): the body rises in world-Y at
    /// 250 units/frame toward 26000, shrinking 3%/frame (floor 10%) and drawn translucent,
    /// then is removed. The grid tile is already cleared, so these are detached sprites.
    /// </summary>
    void UpdateSoulRisers()
    {
        for (int i = _soulRisers.Count - 1; i >= 0; i--)
        {
            var m = _soulRisers[i];
            m.SoulRiseWorldY = Math.Min(SoulRiseTargetY, m.SoulRiseWorldY + SoulRiseSpeed);
            m.SoulRiseScale = Math.Max(SoulRiseMinScale, m.SoulRiseScale - SoulRiseShrinkPerFrame);

            LayoutMob(m, 0); // idle frame; the rise offset + shrink come from the soul-rise state

            if (m.SoulRiseWorldY >= SoulRiseTargetY)
            {
                m.Sprite.Remove();
                _soulRisers.RemoveAt(i);
            }
        }
    }

    /// <summary>Whoever runs away gets smaller and smaller.</summary>
    void UpdateFleeing()
    {
        for (int i = _fleeing.Count - 1; i >= 0; i--)
        {
            var mob = _fleeing[i];
            if (++mob.FleeStep >= FleeSteps)
            {
                mob.Sprite.Remove();
                mob.Shadow?.Remove();
                _fleeing.RemoveAt(i);
                continue;
            }

            var frames = FramesOf(mob, CombatAnimationId.Move);
            LayoutMob(mob, frames == null ? 0 : frames[mob.FleeStep % frames.Length]);
        }
    }

    void UpdateWisps()
    {
        for (int i = _wisps.Count - 1; i >= 0; i--)
        {
            var w = _wisps[i];
            w.UiY -= w.VelUiY;
            w.Frames++;
            if (w.UiY < -12 || w.Frames > 120)
            {
                w.Sprite.Remove();
                _wisps.RemoveAt(i);
                continue;
            }

            var tex = Assets.LoadTexture(w.Sprite.Id);
            var (ww, wh) = (FrameSize(tex, 0, 8).X, FrameSize(tex, 0, 8).Y);
            w.Sprite.Position = new Vector3(-1 + 2 * (w.UiX - ww / 2) / UiW, 1 - 2 * (w.UiY - wh) / UiH, 0);
            w.Sprite.Size = new Vector2(2 * ww / UiW, -2 * wh / UiH);
        }
    }

    /// <summary>
    /// Corpses play their Die animation through once and freeze on the LAST frame
    /// (vtable_2 sub 9 for non-demonic ground monsters), staying for the rest of the
    /// battle like the original's corpse sprites.
    /// </summary>
    void UpdateCorpses(bool stepAnims)
    {
        foreach (var corpse in _corpses)
        {
            if (stepAnims && corpse.AnimationStep < corpse.Frames.Length - 1)
                corpse.AnimationStep++;

            LayoutMob(corpse, corpse.Frames[corpse.AnimationStep]);
        }
    }

    /// <summary>
    /// Project the mob's position and update its body sprite (bottom-centre anchored on the
    /// tile point) and ground shadow (odd physical frame, centred on the feet).
    /// Physical gfx frame = animation-list frame ×2 (odd frames are shadow masks).
    /// </summary>
    void LayoutMob(Mob mob, int listFrame)
    {
        var monster = mob.Participant?.Effective?.Monster;
        if (monster == null)
            return;

        int physicalFrame = listFrame * 2;
        var animTex = Assets.LoadTexture(mob.Participant.Effective.CombatGfx);
        if (animTex?.Regions is { Count: > 0 } && physicalFrame >= animTex.Regions.Count)
            physicalFrame = 0;
        mob.Sprite.Frame = physicalFrame;

        // Position: UI pixels → NDC, bottom-centre anchored (the original's anchor).
        var (x, y, scale) = Project(mob.Position);
        float wPct = monster.WidthPercentage <= 0 ? 100 : monster.WidthPercentage;
        float hPct = monster.HeightPercentage <= 0 ? 100 : monster.HeightPercentage;

        var frameSize = FrameSize(animTex, physicalFrame, 32);
        float w = frameSize.X * wPct / 100f * scale * mob.SoulRiseScale;
        float h = frameSize.Y * hPct / 100f * scale * mob.SoulRiseScale;

        // Vertical offset: the original sets slot.y = -Unk152 world units (ShowCombatant,
        // sheet+0x4B8) — flying monsters have NEGATIVE values, lifting the body above the
        // ground; the shadow slot stays at y = 0. Classes 2/3/4 add the sine bob (and
        // 2/4 the X sway) — world units project through the same scale factor. A banished
        // demon additionally lifts by its accumulated soul-rise world-Y (RE 6).
        float bodyY = y + (monster.Unk152 - mob.BobOffset - mob.SoulRiseWorldY) * scale;
        float bodyX = x + mob.SwayOffset * scale;

        // Bottom-centre at (bodyX, bodyY): top-left = (bodyX - w/2, bodyY - h).
        mob.Sprite.Position = new Vector3(-1 + 2 * (bodyX - w / 2) / UiW, 1 - 2 * (bodyY - h) / UiH, 0);
        mob.Sprite.Size = new Vector2(2 * w / UiW, -2 * h / UiH);

        if (mob.Shadow != null)
        {
            // The odd physical frame is a small pre-squashed ground-shadow blob (e.g.
            // Skrinn frame 1 is 39x23 vs the 57x97 body) — drawn at its OWN frame size
            // scaled like the body, centred on the feet point (anchor 50,50).
            int shadowFrame = physicalFrame + 1;
            if (animTex?.Regions is { Count: > 0 } && shadowFrame < animTex.Regions.Count)
            {
                var shadowSize = FrameSize(animTex, shadowFrame, 0);
                float sw = shadowSize.X * wPct / 100f * scale;
                float sh = shadowSize.Y * hPct / 100f * scale;
                mob.Shadow.Frame = shadowFrame;
                mob.Shadow.Position = new Vector3(-1 + 2 * (x - sw / 2) / UiW, 1 - 2 * (y - sh / 2) / UiH, 0);
                mob.Shadow.Size = new Vector2(2 * sw / UiW, -2 * sh / UiH);
            }
        }
    }
}
