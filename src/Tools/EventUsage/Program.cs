using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UAlbion;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace EventUsage;

/// <summary>
/// Counts how often each event type (and each interesting parameter) is used by the original game's own data.
/// Usage: EventUsage [output directory]. Run it from the repository root; needs the original game data.
/// </summary>
static class Program
{
    record Usage(string Kind, AssetId Source, IEvent Event, bool Reachable, ushort Node);

    static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // Required for code page 850 support in .NET Core
        Event.AddEventsFromAssembly(typeof(ActionEvent).Assembly); // Needed to parse the scripts
        var outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "event_usage");
        Directory.CreateDirectory(outDir);

        var disk = new FileSystem(Directory.GetCurrentDirectory());
        var exchange = AssetSystem.SetupSimple(disk, AssetMapping.Global, "Albion");
        var assets = exchange.Resolve<IAssetManager>();
        var usages = new List<Usage>();

        IEnumerable<AssetId> All(AssetType type) => AssetMapping.Global.EnumerateAssetsOfType(type);

        using (var w = new StreamWriter(Path.Combine(outDir, "maps.tsv")))
        using (var n = new StreamWriter(Path.Combine(outDir, "npcs.tsv")))
        using (var z = new StreamWriter(Path.Combine(outDir, "zones.tsv")))
        {
            w.WriteLine("id\tname\ttype\tsize\tlight\trest\tflags\tlab\tnpcs\tevents\tautomapNotes\tbackground");
            n.WriteLine("map\tmaptype\tnum\tid\tnpctype\tmove\tflags\ttriggers\tgfx\tsound\tevent");
            z.WriteLine("map\tmaptype\tx\ty\ttrigger\tfirstEvent");
            foreach (var id in All(AssetType.Map))
            {
                if (assets.LoadMap(id) is not BaseMapData map)
                    continue;

                var map3d = map as MapData3D;
                var kind = map.MapType.ToString();
                w.WriteLine(string.Join('\t', id.Id, id, kind, $"{map.Width}x{map.Height}", map.LightingMode, map.RestMode, map.Flags,
                    map3d?.LabDataId, map.Npcs.Count(x => !x.IsUnused), map.Events.Count, map3d?.Automap.Count, map.CombatBackgroundId));

                for (int i = 0; i < map.Npcs.Count; i++)
                {
                    var npc = map.Npcs[i];
                    if (!npc.IsUnused)
                        n.WriteLine(string.Join('\t', id.Id, kind, i, npc.Id, npc.Type, npc.Movement, npc.Flags, npc.Triggers, npc.SpriteOrGroup, npc.Sound, npc.Node?.Event));
                }

                var zones = new List<MapEventZone>();
                foreach (TriggerTypes t in Enum.GetValues<TriggerTypes>())
                {
                    var found = new List<MapEventZone>();
                    map.GetZonesOfType(found, t);
                    foreach (var zone in found.Where(x => !zones.Contains(x)))
                        zones.Add(zone);
                }

                foreach (var zone in zones)
                    z.WriteLine(string.Join('\t', id.Id, kind, zone.X, zone.Y, zone.Trigger, zone.Node?.Event));

                var roots = map.Chains.Concat(map.ExtraEntryPoints);
                AddUsages(usages, kind, id, map.Events, roots);
            }
        }

        foreach (var id in All(AssetType.EventSet))
            if (assets.LoadEventSet(id) is { } set)
                AddUsages(usages, "EventSet", id, set.Events, set.Chains);

        foreach (var id in All(AssetType.Script))
        {
            var script = assets.LoadScript(id);
            if (script == null) continue;
            for (ushort i = 0; i < script.Count; i++)
                usages.Add(new Usage("Script", id, script[i], true, i));
        }

        WriteUsages(outDir, usages);

        DumpProperties(Path.Combine(outDir, "spells.tsv"), All(AssetType.Spell).Select(x => (x, (object)assets.LoadSpell(x), assets.LoadSpell(x) is { } s ? assets.LoadStringSafe((TextId)s.Name) : "")));
        DumpProperties(Path.Combine(outDir, "items.tsv"), All(AssetType.Item).Select(x => (x, (object)assets.LoadItem(x), assets.LoadItem(x) is { } s ? assets.LoadStringSafe(s.Name) : "")));
        DumpProperties(Path.Combine(outDir, "labyrinths.tsv"), All(AssetType.Labyrinth).Select(x => (x, (object)assets.LoadLabyrinthData(x), "")));
        DumpSheets(Path.Combine(outDir, "monsters.tsv"), All(AssetType.MonsterSheet).Select(x => assets.LoadSheet(x)));
        DumpSheets(Path.Combine(outDir, "party.tsv"), All(AssetType.PartySheet).Select(x => assets.LoadSheet(x)));

        using (var w = new StreamWriter(Path.Combine(outDir, "monster_groups.tsv")))
            foreach (var id in All(AssetType.MonsterGroup))
                if (assets.LoadMonsterGroup(id) is { } g)
                    w.WriteLine($"{id.Id}\t{id}\t{string.Join(',', g.Grid.Select(x => x.IsNone ? "-" : x.ToString()))}");

        using (var w = new StreamWriter(Path.Combine(outDir, "lab_flags.tsv")))
        {
            foreach (var id in All(AssetType.Labyrinth))
            {
                if (assets.LoadLabyrinthData(id) is not { } lab) continue;
                foreach (var x in lab.Walls) w.WriteLine($"{id.Id}\twall\t{x.Collision:x6}\t{x.Properties}\t{x.AutoGfxType}\t{x.FrameCount}");
                foreach (var x in lab.Objects) w.WriteLine($"{id.Id}\tobject\t{x.Collision:x6}\t{x.Properties}\t{x.Unk7}\t{x.FrameCount}");
                foreach (var x in lab.FloorAndCeilings) w.WriteLine($"{id.Id}\tfloor\t{x.Unk1:x2}{x.Unk2:x2}{x.Unk3:x2}\t{x.Properties}\t{x.Unk5}\t{x.FrameCount}");
            }
        }

        Console.WriteLine($"{usages.Count} events written to {outDir}");
    }

    static void AddUsages(List<Usage> usages, string kind, AssetId id, IList<EventNode> events, IEnumerable<ushort> roots)
    {
        var seen = new HashSet<IEventNode>();
        var stack = new Stack<IEventNode>(roots.Where(x => x < events.Count).Select(x => (IEventNode)events[x]));
        while (stack.TryPop(out var node))
        {
            if (node == null || !seen.Add(node)) continue;
            stack.Push(node.Next);
            if (node is IBranchNode branch) stack.Push(branch.NextIfFalse);
        }

        foreach (var node in events)
            usages.Add(new Usage(kind, id, node.Event, seen.Contains(node), node.Id));
    }

    static string EventName(IEvent e) => e.GetType().GetCustomAttribute<EventAttribute>()?.Name ?? e.GetType().Name;

    static void WriteUsages(string outDir, List<Usage> usages)
    {
        using (var w = new StreamWriter(Path.Combine(outDir, "all_events.tsv")))
            foreach (var u in usages)
                w.WriteLine($"{u.Kind}\t{u.Source}\t{u.Node}\t{(u.Reachable ? 1 : 0)}\t{u.Event.GetType().Name}\t{u.Event}");

        string[] kinds = ["TwoD", "TwoDOutdoors", "ThreeD", "EventSet", "Script"];
        using var c = new StreamWriter(Path.Combine(outDir, "event_counts.tsv"));
        c.WriteLine($"name\tclass\ttotal\treachable\tsources\t{string.Join('\t', kinds)}");
        foreach (var g in usages.GroupBy(x => (EventName(x.Event), x.Event.GetType().Name)).OrderByDescending(x => x.Count(y => y.Reachable)))
        {
            var perKind = kinds.Select(k => g.Count(x => x.Kind == k && x.Reachable));
            c.WriteLine($"{g.Key.Item1}\t{g.Key.Name}\t{g.Count()}\t{g.Count(x => x.Reachable)}\t{g.Select(x => x.Source).Distinct().Count()}\t{string.Join('\t', perKind)}");
        }
    }

    static bool IsSimple(Type t) => t.IsPrimitive || t.IsEnum || t == typeof(string) || t.IsValueType;

    static void DumpProperties(string path, IEnumerable<(AssetId, object, string)> rows)
    {
        using var w = new StreamWriter(path);
        PropertyInfo[] props = null;
        foreach (var (id, value, name) in rows)
        {
            if (value == null) continue;
            if (props == null)
            {
                props = value.GetType().GetProperties().Where(x => x.GetIndexParameters().Length == 0 && IsSimple(x.PropertyType)).ToArray();
                w.WriteLine("num\tid\tname\t" + string.Join('\t', props.Select(x => x.Name)));
            }

            w.WriteLine($"{id.Id}\t{id}\t{name}\t" + string.Join('\t', props.Select(x => x.GetValue(value))));
        }
    }

    static void DumpSheets(string path, IEnumerable<CharacterSheet> sheets)
    {
        using var w = new StreamWriter(path);
        w.WriteLine("id\tname\tclass\trace\tlevel\tAP\tLP\tSP\tspellClasses\tknown\tattributes\tskills\tbaseDef\tbonusDef\tmorale\txp\timmune\tE\tunk37\tanims\titems");
        foreach (var s in sheets)
        {
            if (s == null) continue;
            var items = s.Inventory?.EnumerateAll().Where(x => !x.Item.IsNone).Select(x => $"{x.Item}x{x.Amount}") ?? [];
            var anims = s.Monster?.Animations.Select(x => $"{x.Key}:{x.Value.Length}") ?? [];
            w.WriteLine(string.Join('\t', s.Id, s.EnglishName, s.PlayerClass, s.Race, s.Level, s.Combat.ActionPoints, s.Combat.LifePoints, s.Magic.SpellPoints,
                s.Magic.SpellClasses, string.Join(',', s.Magic.KnownSpells), s.Attributes, s.Skills, s.Combat.BaseDefense, s.Combat.BonusDefense,
                s.Morale, s.ExperienceReward, s.SpellTypeImmunities, s.UnknownE, s.Monster?.Unk37, string.Join(',', anims), string.Join(',', items)));
        }
    }
}
