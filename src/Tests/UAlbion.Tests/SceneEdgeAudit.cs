using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Core.Visual;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// Not a test by itself: writes down where everybody is in every picture of every scene on a 2D map. Only runs when
/// ALBION_SCENE_AUDIT names the file
/// </summary>
[Collection(GameDataCollection.Name)]
public class SceneEdgeAudit
{
    const float SecondsPerPicture = 1 / 20f;
    public const string Variable = "ALBION_SCENE_AUDIT";

    sealed class Watcher : Component
    {
        readonly HashSet<string> _led = [];
        public bool IsOver { get; private set; }
        public IReadOnlySet<string> Led => _led;

        public Watcher()
        {
            On<NpcJumpEvent>(e => _led.Add($"npc{e.NpcNum}"));
            On<NpcMoveEvent>(e => _led.Add($"npc{e.NpcNum}"));
            On<NpcUnlockEvent>(e => _led.Remove($"npc{e.NpcNum}")); // He goes about his business, and that is different every time
            On<ScriptEndedEvent>(_ => IsOver = true);
        }
    }

    static T Field<T>(object from, string name) => (T)from.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(from);

    internal static IEnumerable<(string Name, MapSprite Sprite)> Everybody(HeadlessGame game)
    {
        foreach (var x in game.Exchange.AllSubscribers.OfType<IComponent>().Distinct().ToList())
        {
            if (x is Npc2D npc)
            {
                var sprite = Field<MapSprite>(npc, "_sprite");
                if (sprite.IsActive)
                    yield return ($"npc{Field<byte>(npc, "_npcNumber")}", sprite);
            }
            else if (x is LargePlayer or SmallPlayer)
            {
                var sprite = ConversationPlayer.Descendants(x).OfType<MapSprite>().Single();
                if (sprite.IsActive)
                    yield return ($"{Field<PartyMemberId>(x, "_id")}", sprite);
            }
        }
    }

    /// <summary>What he covers of the map, in its pixels</summary>
    public static MapArea Place(MapSprite sprite)
    {
        var (size, at) = (sprite.Size * sprite.Scale, new Vector2(sprite.Position.X, sprite.Position.Y));
        return (sprite.Flags & Core.Visual.SpriteFlags.BottomAligned) != 0
            ? new MapArea(at - new Vector2(size.X / 2, size.Y), at + new Vector2(size.X / 2, 0))
            : new MapArea(at, at + size);
    }

    /// <summary>The same in the original, without the empty edge of the picture</summary>
    public static MapArea OriginalPlace(MapSprite sprite)
    {
        const int empty = 4;
        var (place, size) = (Place(sprite), sprite.Size);
        var feet = new Vector2((place.From.X + place.To.X) / 2, place.To.Y);
        return new MapArea(feet - new Vector2(size.X / 2 - empty, size.Y - empty), feet + new Vector2(size.X / 2 - empty, 0));
    }

    public static readonly (string Name, int Width, MapSize MapSize)[] Windows =
        [("16:9", 1920, MapSize.Original), ("21:9", 2560, MapSize.Original), ("16:9 small map", 1920, MapSize.Small), ("21:9 small map", 2560, MapSize.Small)];

    internal static HeadlessGame Start(MapId map, int width, MapSize mapSize)
    {
        var (game, _) = SoundTestGame.Start($"Map.{map.Id} 2 2");
        V.User.Gameplay.MapSize.Write(game.Exchange.Resolve<UAlbion.Api.Settings.ISettings>(), (int)mapSize);
        ((Core.GameWindow)game.Exchange.Resolve<Core.IGameWindow>()).Resize(width, 1080);
        return game;
    }

    public static List<(int Script, MapId Map)> Scenes()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var result = new List<(int, MapId)>();
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
            if (assets.LoadMap(id) is BaseMapData { MapType: not MapType.ThreeD } map)
                foreach (var script in map.Events.Select(x => x.Event).OfType<DoScriptEvent>())
                    if (assets.LoadScript(script.ScriptId)?.Any(x => x is NpcJumpEvent or NpcMoveEvent or PartyJumpEvent or PartyMoveEvent) == true)
                        result.Add((script.ScriptId.Id, id));
        return result.Distinct().OrderBy(x => x.Item1).ToList();
    }

    sealed class AuditFactAttribute : FactAttribute
    {
        public AuditFactAttribute() => Skip = GameDataFactAttribute.Reason ?? (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable)) ? "Only if ALBION_SCENE_AUDIT is set" : null);
    }

    [AuditFact]
    public void Write()
    {
        var file = Environment.GetEnvironmentVariable(Variable);
        using var output = new StreamWriter(file!);
        output.WriteLine("window\tscript\tmap\tpicture\tseen\tleft\ttop\tvisible x0\ty0\tx1\ty1\tperson\tled\topacity\tx0\ty0\tx1\ty1\tin the original x0\ty0\tx1\ty1");
        foreach (var (window, width, mapSize) in Windows)
        foreach (var (script, map) in Scenes())
        {
            var game = Start(map, width, mapSize);
            for (int i = 0; i < 40; i++) // Scenes at the start of a map come to their end first
            {
                game.Exchange.Raise(new DismissMessageEvent(), null);
                game.Run(0.05f);
            }

            var watcher = new Watcher();
            game.Exchange.Attach(watcher);
            _ = game.Exchange.RaiseA(new DoScriptEvent(new ScriptId(AssetType.Script, script)), null);
            for (int picture = 0; !watcher.IsOver && picture < 180 / SecondsPerPicture; picture++)
            {
                game.Run(SecondsPerPicture);
                game.Exchange.Raise(new DismissMessageEvent(), null);
                if (game.Exchange.Resolve<IMapView>() is not { } view || game.Exchange.Resolve<IMapManager>()?.Current is not { } current || current.MapId != map)
                    continue;

                bool isSeen = game.Exchange.Resolve<IScreenFade>()?.IsDark != true;
                var (original, visible) = (view.Original, view.Visible);
                foreach (var (name, sprite) in Everybody(game))
                {
                    var (place, core) = (Place(sprite), OriginalPlace(sprite));
                    float opacity = (uint)(sprite.Flags & Core.Visual.SpriteFlags.OpacityMask) >> 24 is var o && o == 0 ? 1 : o / 255f;
                    output.WriteLine(string.Join('\t', new object[] { window, script, map.Id, picture, isSeen ? 1 : 0, original.From.X, original.From.Y, visible.From.X, visible.From.Y, visible.To.X, visible.To.Y,
                        name, watcher.Led.Contains(name) || !name.StartsWith("npc", StringComparison.Ordinal) ? 1 : 0, opacity, place.From.X, place.From.Y, place.To.X, place.To.Y, core.From.X, core.From.Y, core.To.X, core.To.Y }
                        .Select(x => Convert.ToString(x, CultureInfo.InvariantCulture))));
                }
            }

            output.WriteLine($"# {window} {script} {map.Id} {(watcher.IsOver ? "over" : "NOT OVER")}");
        }
    }
}
