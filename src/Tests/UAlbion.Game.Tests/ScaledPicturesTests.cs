using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Assets;
using UAlbion.Game.Combat;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events.Transitions;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Game.Tests;

/// <summary>
/// The rule for scaled pictures: a scene looks the same whether the pictures are the original ones or larger
/// replacements. Every test plays one scene with both and compares all sprites handed to the renderer.
/// </summary>
public class ScaledPicturesTests
{
    const int Scale = 4;
    const int MonsterTile = 7, SecondTile = 14, FlyingTile = 3, PartyTile = 25, TrapTile = 9, FrozenTile = 14;

    sealed class FixedRandom : ServiceComponent<IRandom>, IRandom { public int Generate(int max) => max / 3; }

    sealed class Fighter(int position, SheetId id, IEffectiveCharacterSheet sheet) : ICombatParticipant
    {
        public int CombatPosition { get; set; } = position;
        public SheetId SheetId { get; } = id;
        public IEffectiveCharacterSheet Effective { get; } = sheet;
    }

    sealed class Field : IReadOnlyBattle
    {
        public List<ICombatParticipant> Fighters { get; } = [];
        public IReadOnlyList<ICombatParticipant> Mobs => Fighters;
        public ICombatParticipant GetTile(int x, int y) => GetTile(y * SavedGame.CombatColumns + x);
        public ICombatParticipant GetTile(int tileIndex) => Fighters.FirstOrDefault(x => x.CombatPosition == tileIndex);
        public int GetLifePoints(ICombatParticipant participant) => 1;
        public int GetSpellPoints(ICombatParticipant participant) => 1;
        public PlayerConditions GetConditions(ICombatParticipant participant) => 0;
        public CombatOrder GetOrder(ICombatParticipant participant) => CombatOrder.None;
        public Base.SystemText? GetObstacle(ICombatParticipant participant, CombatAction action) => null;
        public bool HasTrap(int tileIndex) => tileIndex == TrapTile;
        public int GetRoundsLeft(ICombatParticipant participant, CombatEffect effect) => participant.CombatPosition == FrozenTile ? 1 : 0;
        public bool IsLifeVisible => false;
        public int GetLastDamage(ICombatParticipant participant) => 0;
        public bool CanAdvance => false;
        public bool IsRoundInProgress => false;
    }

    sealed class Scene
    {
        readonly BatchManager<SpriteKey, SpriteInfo> _sprites = new(static (key, f) => f.CreateSpriteBatch(key));
        public EventExchange Exchange { get; } = new(new LogExchange());

        public Scene(int scale)
        {
            AssetMapping.GlobalIsThreadLocal = true;
            AssetMapping.Global.Clear()
                .RegisterAssetType(typeof(Base.Palette), AssetType.Palette)
                .RegisterAssetType(typeof(Base.CoreGfx), AssetType.CoreGfx)
                .RegisterAssetType(typeof(Base.CombatGfx), AssetType.CombatGfx)
                .RegisterAssetType(typeof(Base.MonsterGfx), AssetType.MonsterGfx)
                .RegisterAssetType(typeof(Base.MonsterSheet), AssetType.MonsterSheet)
                .RegisterAssetType(typeof(Base.PartySheet), AssetType.PartySheet)
                .RegisterAssetType(typeof(Base.Spell), AssetType.Spell);

            var assets = new MockModApplier();
            foreach (var id in Enum.GetValues<Base.CombatGfx>())
                Add(assets, (SpriteId)id, scale, (20, 12), (14, 18), (31, 9));
            foreach (var id in Enum.GetValues<Base.MonsterGfx>()) // odd frames are the shadows
                Add(assets, (SpriteId)id, scale, (57, 97), (39, 23), (61, 90), (42, 20), (70, 60), (50, 25));
            foreach (var id in Enum.GetValues<Base.CoreGfx>())
                Add(assets, (SpriteId)id, scale, (16, 16));

            var palette = (PaletteId)Base.Palette.Inventory;
            var common = (PaletteId)Base.Palette.Common;
            assets.Add(palette, new AlbionPalette(palette.ToUInt32(), "PInv", new uint[256]));
            assets.Add(common, new AlbionPalette(common.ToUInt32(), "PCommon", new uint[256]));

            var window = new GameWindow(720, 480, UiConstants.UiExtents.Width, UiConstants.UiExtents.Height);
            Exchange
                .Attach(assets)
                .Attach(new AssetManager())
                .Attach(new MockSettings())
                .Attach(new FixedRandom())
                .Attach(_sprites)
                .Attach(new MockGameFactory())
                .Attach(window);
            window.Resize(720, 480); // without it every size is 0
        }

        static void Add(MockModApplier assets, SpriteId id, int scale, params (int W, int H)[] frames)
        {
            int width = frames.Max(x => x.W) * scale, height = frames.Sum(x => x.H) * scale, y = 0;
            var texture = new SimpleTexture<byte>(id, width, height);
            foreach (var (w, h) in frames)
            {
                texture.AddRegion(0, y, w * scale, h * scale);
                y += h * scale;
            }

            texture.MutablePixelData.Fill(1);
            if (scale > 1)
                TextureScale.Set(texture, scale);
            assets.Add(id, texture);
        }

        public IEnumerable<string> Frame()
        {
            Exchange.Raise(new PrepareFrameEvent(), this);
            var batches = new List<IRenderable>();
            _sprites.Collect(batches);
            foreach (var batch in batches.Cast<RenderableBatch<SpriteKey, SpriteInfo>>())
            {
                foreach (var x in batch.Snapshot())
                {
                    Assert.NotEqual(0, x.Size.X * x.Size.Y);
                    yield return FormattableString.Invariant($"{batch.Key.Texture.Name} {(int)batch.RenderOrder:x} {x.Position} {x.Size} {x.TexPosition} {x.TexSize} {(uint)x.Flags}");
                }
            }
        }
    }

    static void Compare(Func<Scene, IEnumerable<string>> play, params string[] mustOccur)
    {
        var original = play(new Scene(1)).ToList();
        var large = play(new Scene(Scale)).ToList();
        Assert.NotEmpty(original);
        foreach (var name in mustOccur)
            Assert.Contains(original, x => x.StartsWith(name, StringComparison.Ordinal));
        Assert.Equal(original, large);
    }

    static Fighter Monster(int tile, Base.MonsterGfx gfx, byte renderClass)
    {
        var id = (SheetId)Base.MonsterSheet.Skrinn1;
        return new Fighter(tile, id, new EffectiveCharacterSheet(id)
        {
            Type = CharacterType.Monster,
            UnkownD = renderClass,
            Monster = new MonsterData
            {
                CombatGfx = gfx,
                WidthPercentage = 120,
                HeightPercentage = 90,
                Unk152 = (short)(renderClass > 1 ? -20 : 0),
                Animations = new Dictionary<CombatAnimationId, int[]>
                {
                    [CombatAnimationId.Move] = [0, 1, 2],
                    [CombatAnimationId.Melee] = [1, 2],
                    [CombatAnimationId.Hit] = [2],
                    [CombatAnimationId.Die] = [1, 2]
                }
            }
        });
    }

    static IEnumerable<string> Fight(Scene scene, params object[] events)
    {
        var field = BuildField();
        scene.Exchange.Attach(new BattleView(field));

        foreach (var e in events.Prepend(null))
        {
            if (e is CombatWalkEvent walk)
                ((Fighter)field.GetTile(walk.FromTile)).CombatPosition = walk.Waypoints[^1];
            if (e is CombatBlinkEvent blink)
                ((Fighter)field.GetTile(blink.FromTile)).CombatPosition = blink.ToTile;
            if (e is CombatFleeEvent flight)
                field.Fighters.Remove(field.GetTile(flight.TileIndex));
            if (e != null)
                scene.Exchange.Raise((IEvent)e, null);
            if (e is CombatHitEvent { Killed: true } hit)
                field.Fighters.Remove(field.GetTile(hit.TileIndex));

            for (int frame = 0; frame < 45; frame++)
            {
                scene.Exchange.Raise(new PostEngineUpdateEvent(), null);
                foreach (var line in scene.Frame())
                    yield return line;
            }
        }
    }

    [Fact]
    public void MonstersAndShadows() => Compare(
        x => Fight(x,
            new CombatAnimationEvent(MonsterTile, CombatAnimationId.Melee),
            new CombatWalkEvent(SecondTile, [SecondTile + 6, SecondTile + 7]),
            new CombatFleeEvent(FlyingTile)),
        nameof(Base.MonsterGfx) + ".Skrinn1", nameof(Base.MonsterGfx) + ".Rinrii1");

    static List<int> LayersOf(IEnumerable<string> lines, string picture) => lines
        .Where(x => x.StartsWith(picture + " ", StringComparison.Ordinal))
        .Select(x => int.Parse(x.Split(' ')[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture))
        .Where(x => x > 0x205) // The shadows are behind everybody
        .ToList();

    /// <summary>What belongs to a spell is between the monsters: light from above behind its victim, ice crystals on it</summary>
    [Fact]
    public void SpellsAreDrawnBetweenTheMonsters()
    {
        List<int> layers(Base.Spell spell, string picture) => LayersOf(PlaySpell(new Scene(1), spell, PartyTile, [SecondTile]).ToList(), picture);
        int behind = layers(Base.Spell.BlindingSpark, "MonsterGfx.Skrinn1").Distinct().Single(), victim = layers(Base.Spell.BlindingSpark, "MonsterGfx.Krondir1").Min();
        Assert.True(behind < victim);
        Assert.All(layers(Base.Spell.BlindingSpark, "CombatGfx.HGradientBlue"), x => Assert.InRange(x, behind + 1, victim - 1));
        Assert.All(layers(Base.Spell.FrostSplinter, "CombatGfx.SplashBlue").Take(20), x => Assert.InRange(x, victim + 1, victim + 32)); // Later they fly away
    }

    /// <summary>Whoever is nearer is in front of the others, also after he has changed the row</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MonstersAreDrawnFromTheBackToTheFront(bool isMagic)
    {
        // The last picture of the body
        static int layerOf(List<string> lines, Base.MonsterGfx who) => LayersOf(lines, $"{nameof(Base.MonsterGfx)}.{who}")[^1];
        const int nearTile = 20;
        var before = Fight(new Scene(1)).ToList();
        var after = Fight(new Scene(1), isMagic ? new CombatBlinkEvent(MonsterTile, nearTile) : new CombatWalkEvent(MonsterTile, [MonsterTile + 7, nearTile])).ToList();
        Assert.True(layerOf(before, Base.MonsterGfx.Skrinn1) < layerOf(before, Base.MonsterGfx.Krondir1));
        Assert.True(layerOf(after, Base.MonsterGfx.Skrinn1) > layerOf(after, Base.MonsterGfx.Krondir1));
    }

    [Fact]
    public void BlowsAndShots() => Compare(
        x => Fight(x,
            new CombatBlowEvent(MonsterTile),
            new CombatShotEvent(PartyTile, FlyingTile, 0),
            new CombatShotEvent(MonsterTile, PartyTile, 8)),
        nameof(Base.CombatGfx) + ".DamageSwipe", nameof(Base.CombatGfx) + ".Arrow2Away", nameof(Base.CombatGfx) + ".BoltGreen");

    [Fact]
    public void TheBattleWaitsForTheViewTest()
    {
        // For an attack until it is over, for a victim only as long as the splash is to be seen
        int attack = StepsUntilIdle(new CombatAnimationEvent(MonsterTile, CombatAnimationId.Melee));
        int blow = StepsUntilIdle(new CombatBlowEvent(MonsterTile));
        int hit = StepsUntilIdle(new CombatHitEvent(MonsterTile, 5, false));
        Assert.InRange(attack, 5, 9); // Two pictures of 9 ticks, 2 ticks per frame, and the first one has begun before
        Assert.Equal(3, blow); // Three pictures of one frame
        Assert.Equal(6, hit); // Three pictures of two frames
        Assert.Equal(3, StepsUntilIdle(new CombatHitEvent(PartyTile, 5, false))); // Of one frame for the party
        Assert.Equal(0, StepsUntilIdle(new CombatAnimationEvent(MonsterTile, CombatAnimationId.Hit)));
        Assert.Equal(3, StepsUntilIdle(new CombatWalkEvent(SecondTile, [SecondTile + 6]))); // One frame for each picture
        Assert.Equal(20, StepsUntilIdle(new CombatFleeEvent(FlyingTile)));
    }

    static int StepsUntilIdle(IEvent e)
    {
        var scene = new Scene(1);
        var field = BuildField();
        var view = new BattleView(field);
        scene.Exchange.Attach(view);
        for (int i = 0; i < 45; i++) // Until everybody has arrived
            scene.Exchange.Raise(new PostEngineUpdateEvent(), null);

        if (e is CombatWalkEvent walk)
            ((Fighter)field.GetTile(walk.FromTile)).CombatPosition = walk.Waypoints[^1];
        scene.Exchange.Raise(e, null);
        int steps = 0;
        for (; view.IsBusy && steps < 1000; steps++)
            scene.Exchange.Raise(new PostEngineUpdateEvent(), null);
        return steps;
    }

    static Field BuildField()
    {
        var field = new Field();
        field.Fighters.Add(Monster(MonsterTile, Base.MonsterGfx.Skrinn1, 1));
        field.Fighters.Add(Monster(SecondTile, Base.MonsterGfx.Krondir1, 1));
        field.Fighters.Add(Monster(FlyingTile, Base.MonsterGfx.Rinrii1, 2));
        return field;
    }

    [Fact]
    public void HitsAndCorpses() => Compare(
        x => Fight(x,
            new CombatHitEvent(MonsterTile, 5, false),
            new CombatHitEvent(PartyTile, 5, false),
            new CombatHitEvent(MonsterTile, 25, true)),
        nameof(Base.CombatGfx) + ".DamageSplat", nameof(Base.CombatGfx) + ".DamageScratch");

    [Fact]
    public void Shots() => Compare(
        x => Fight(x, new CombatShotEvent(PartyTile, MonsterTile, 0), new CombatShotEvent(MonsterTile, PartyTile, 6)),
        nameof(Base.CombatGfx) + ".Arrow2Away", nameof(Base.CombatGfx) + ".SmallRock1");

    // ------------------------------------------------------------------ spells

    /// <summary>Play the pictures of a spell from the beginning to the end. Only some of the frames are returned.</summary>
    static IEnumerable<string> PlaySpell(Scene scene, SpellId spell, int caster, params int[] targets)
    {
        var view = new BattleView(BuildField());
        scene.Exchange.Attach(view);
        scene.Exchange.Raise(new PostEngineUpdateEvent(), null);
        int frames = 0, count = 0;
        IEnumerable<string> Watch(Func<bool> isDone)
        {
            for (int frame = 0; !isDone(); frame++)
            {
                Assert.True(frame < 60 * 12, $"{spell} never ends");
                scene.Exchange.Raise(new PostEngineUpdateEvent(), null);
                if (frames++ % 16 != 0)
                    continue;

                foreach (var line in scene.Frame())
                {
                    count++;
                    yield return line;
                }
            }
        }

        var show = view.StartSpell(spell, caster, 60);
        Action[] parts =
        [
            () => show.Begin(targets),
            .. targets.SelectMany(x => new Action[] { () => show.Approach(x), () => show.Hit(x) }),
            () => show.End(targets),
            () => show.GoOff(targets[0])
        ];

        foreach (var part in parts)
        {
            part();
            foreach (var line in Watch(() => show.HasStruck && !view.IsBusy))
                yield return line;
        }

        // Nothing is left when it is over, except for the trap and the one who is frozen (and the roots of the snare)
        for (int frame = 0; frame < 7 * 60; frame++)
            scene.Exchange.Raise(new PostEngineUpdateEvent(), null);
        scene.Exchange.Raise(new PostEngineUpdateEvent(), null);
        int left = scene.Frame().Count(x => x.StartsWith("CombatGfx", StringComparison.Ordinal) && !x.StartsWith("CombatGfx.WigglyBolt", StringComparison.Ordinal));
        Assert.True(left <= (spell == Base.Spell.ThornSnare ? 2 * targets.Length : 0), $"{spell}: {left} pictures are left");
        yield return $"{spell}: {count} pictures, {frames} frames";
        view.Remove();
    }

    public static TheoryData<int> AllShows()
    {
        var result = new TheoryData<int>();
        foreach (var spell in Enum.GetValues<Base.Spell>().Where(x => !x.ToString().StartsWith("Unused", StringComparison.Ordinal)))
            result.Add((int)spell);
        return result;
    }

    /// <summary>All spells of the party at monsters and of monsters at the party: they come to an end, and look the same with large pictures.</summary>
    [Theory]
    [MemberData(nameof(AllShows))]
    public void Spells(int spell)
    {
        foreach (bool byMonster in new[] { false, true })
        {
            Compare(x => PlaySpell(x, new SpellId(spell), byMonster ? MonsterTile : PartyTile, byMonster ? [PartyTile, PartyTile + 2] : [MonsterTile, SecondTile]));
        }
    }

    [Fact]
    public void FrozenMonstersAndTraps()
    {
        var frame = Fight(new Scene(1)).ToList();
        Assert.Contains(frame, x => x.StartsWith("CombatGfx.WigglyBolt", StringComparison.Ordinal));
        static bool IsBlue(string line) => ((SpriteFlags)uint.Parse(line.Split(' ')[^1], CultureInfo.InvariantCulture) & SpriteFlags.SilhouetteMask) == SpriteFlags.SilhouetteIce;
        Assert.Contains(frame, x => x.StartsWith("MonsterGfx.Krondir1", StringComparison.Ordinal) && IsBlue(x));
        Assert.DoesNotContain(frame, x => x.StartsWith("MonsterGfx.Skrinn1", StringComparison.Ordinal) && IsBlue(x));
    }

    [Fact]
    public void FlyingItems() => Compare(scene =>
    {
        scene.Exchange.Attach(new ItemTransitionManager());
        scene.Exchange.Raise(new LinearItemTransitionEvent(AssetId.Gold, 10, 10, 100, 100, 5), null);
        scene.Exchange.Raise(new LinearItemTransitionEvent(AssetId.Rations, 30, 10, 100, 100, 5), null);
        return scene.Frame();
    }, "CoreGfx.UiGold", "CoreGfx.UiFood");

    [Fact]
    public void InterfacePictures() => Compare(scene =>
    {
        var element = new UiSpriteElement(Base.CoreGfx.UiGold);
        scene.Exchange.Attach(element);
        var size = element.GetSize();
        element.Render(new Rectangle(5, 6, (int)size.X, (int)size.Y), 1000, null);
        return scene.Frame().Append(size.ToString());
    });

    [Fact]
    public void WindowBackground() => Compare(scene =>
    {
        var element = new RepeatedBackground(new Spacing(1, 1));
        scene.Exchange.Attach(element);
        element.Render(new Rectangle(5, 6, 50, 40), 1000, null);
        return scene.Frame();
    });

    [Fact]
    public void WindowFrame() => Compare(scene => // corners, lines and the same lines turned by 90 degrees
    {
        var element = new DialogFrame(new Spacing(1, 1)) { Background = DialogFrameBackgroundStyle.MainMenuPattern };
        scene.Exchange.Attach(element);
        element.Render(new Rectangle(5, 6, 90, 70), 1000, null);
        return scene.Frame();
    });

    [Fact]
    public void SpritesWithoutAGivenSize() => Compare(scene =>
    {
        scene.Exchange.Attach(new Sprite((SpriteId)Base.CombatGfx.Fireball, DrawLayer.Billboards, 0, 0) { Frame = 1 });
        var monster = new MonsterSprite((SpriteId)Base.MonsterGfx.Skrinn1, DrawLayer.Billboards, 0);
        scene.Exchange.Attach(monster);
        return scene.Frame().Append(monster.MaxSize.ToString());
    }, nameof(Base.CombatGfx) + ".Fireball", nameof(Base.MonsterGfx) + ".Skrinn1");

    [Fact]
    public void AutomapShowsFloorsOfReplacements()
    {
        const int size = 16;
        var palette = new uint[256];
        for (int i = 0; i < 256; i++)
            palette[i] = 0xff000000 | (uint)(i * 0x010101);

        var original = new SimpleTexture<byte>(null, size, size);
        original.AddRegion(0, 0, size, size);
        var large = new SimpleTexture<uint>(null, size * Scale, size * Scale);
        large.AddRegion(0, 0, size * Scale, size * Scale);
        var pixels = original.MutablePixelData;
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = (byte)(i % 200 + 20);
        var largePixels = large.MutablePixelData;
        for (int i = 0; i < largePixels.Length; i++)
            largePixels[i] = palette[pixels[i / large.Width / Scale * size + i % large.Width / Scale]];

        var expected = Automapper.Shrink(original, palette);
        Assert.True(expected.Distinct().Count() > 40);
        Assert.Equal(expected, Automapper.Shrink(PaletteShadedTexture.Build(large, original, palette), palette));
        Assert.Equal(expected, Automapper.Shrink(large, palette));
        Assert.Null(Automapper.Shrink(null, palette));
    }
}
