using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Text;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Everything that is kept in the fields of all components, those of the screens that are away as well, as lines "where | field = value"</summary>
static class Fingerprint
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    static readonly FieldInfo ChildrenField = typeof(Component).GetField("_children", All);

    static IEnumerable<IComponent> Children(IComponent c) => c is Component ? (IEnumerable<IComponent>)ChildrenField.GetValue(c) ?? [] : [];

    public static Dictionary<string, string> Take(EventExchange exchange)
    {
        var result = new Dictionary<string, string>();
        var roots = new List<IComponent>();
        foreach (var x in exchange.AllSubscribers)
        {
            var c = x;
            while (c is Component { Parent: { } parent }) c = parent;
            if (!roots.Contains(c)) roots.Add(c);
        }

        void Walk(IComponent c, string path, int depth)
        {
            if (c is TestObserver or AdHocComponent || depth > 40) return;
            result[path + " | (here)"] = c.IsSubscribed ? "on" : c.IsActive ? "off" : "inactive";
            for (var t = c.GetType(); t != null && t != typeof(Component) && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(All))
                    if (!f.IsStatic && !Skip(f)) result[$"{path} | {Name(f)}"] = Show(f.GetValue(c), 3);
            var number = new Dictionary<string, int>();
            foreach (var child in Children(c).ToList())
            {
                var n = child.GetType().Name;
                number[n] = number.GetValueOrDefault(n) + 1;
                Walk(child, $"{path}/{n}#{number[n]}", depth + 1);
            }
        }

        var count = new Dictionary<string, int>();
        foreach (var r in roots.OrderBy(x => x.GetType().Name + x))
        {
            var n = r.GetType().Name + (r is Container ? ":" + r : "");
            count[n] = count.GetValueOrDefault(n) + 1;
            Walk(r, $"{n}#{count[n]}", 0);
        }

        // Who hears what, and how often
        var subs = (IDictionary)typeof(EventExchange).GetField("_subscriptions", All)!.GetValue(exchange)!;
        foreach (DictionaryEntry x in subs)
            result["HANDLERS | " + ((Type)x.Key).Name] = Convert.ToString(x.Value!.GetType().GetProperty("Count")!.GetValue(x.Value), CultureInfo.InvariantCulture);
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies().Where(x => x.GetName().Name!.StartsWith("UAlbion", StringComparison.Ordinal) && !x.GetName().Name!.Contains("Tests", StringComparison.Ordinal)))
            foreach (var t in a.GetTypes().Where(x => !x.ContainsGenericParameters && !x.IsEnum && !x.Name.Contains('<', StringComparison.Ordinal) && x.Namespace?.Contains("Base", StringComparison.Ordinal) != true))
                foreach (var f in t.GetFields(All).Where(x => x.IsStatic && !x.IsLiteral && !Skip(x)))
                    try { result[$"STATIC {t.Name} | {Name(f)}"] = Show(f.GetValue(null), 2); } catch (Exception) { }
        return result;
    }

    static bool Skip(FieldInfo f) => typeof(Delegate).IsAssignableFrom(f.FieldType) || f.FieldType.Name.Contains("DisplayClass", StringComparison.Ordinal);
    static string Name(FieldInfo f) => f.Name.StartsWith('<') ? f.Name[1..f.Name.IndexOf('>', StringComparison.Ordinal)] : f.Name;

    static string Show(object x, int depth)
    {
        switch (x)
        {
            case null: return "null";
            case string s: return $"\"{s}\"";
            case float v: return Math.Round(v, 3).ToString(CultureInfo.InvariantCulture);
            case double v: return Math.Round(v, 3).ToString(CultureInfo.InvariantCulture);
            case IText text: try { return $"\"{string.Concat(text.GetBlocks().Select(b => b.Text))}\""; } catch (Exception) { return "text"; }
            case EventExchange or IComponent: return x.GetType().Name;
            case IEvent: return $"{x.GetType().Name}";
            case Type t: return t.Name;
        }

        var type = x.GetType();
        if (type.IsPrimitive || type.IsEnum || x is DateTime or TimeSpan or System.Numerics.Vector2 or System.Numerics.Vector3 or decimal || type.Namespace == "UAlbion.Formats.Ids" || type.Name.EndsWith("Id", StringComparison.Ordinal)) return Convert.ToString(x, CultureInfo.InvariantCulture);
        if (x is IDictionary dict)
        {
            if (depth <= 0 || dict.Count > 300) return $"[{dict.Count}]";
            var parts = new List<string>();
            foreach (DictionaryEntry e in dict) parts.Add($"{Show(e.Key, 0)}:{Show(e.Value, depth - 1)}");
            parts.Sort(StringComparer.Ordinal);
            return $"[{dict.Count}]{Short(string.Join(",", parts))}";
        }

        if (x is IEnumerable list and (ICollection or IEnumerable) && (type.IsArray || type.IsGenericType || x is ICollection))
        {
            if (x is Array { Length: > 4096 } big) return $"[{big.Length}]";
            var sb = new StringBuilder(); int n = 0;
            try { foreach (var y in list) { if (n < 2000) sb.Append(Show(y, depth - 1)).Append(','); n++; } } catch (Exception) { return type.Name; }
            return $"[{n}]{Short(sb.ToString())}";
        }

        if (depth <= 0 || type.Namespace?.StartsWith("UAlbion", StringComparison.Ordinal) != true && !type.IsValueType || type.Name.Contains("Task", StringComparison.Ordinal)) return type.Name;
        var r = new List<string>();
        for (var t = type; t != null && t != typeof(object) && t != typeof(ValueType); t = t.BaseType)
            foreach (var f in t.GetFields(All))
                if (!f.IsStatic && !Skip(f)) r.Add($"{Name(f)}={Show(f.GetValue(x), depth - 1)}");
        return $"{type.Name}{{{string.Join(",", r)}}}";
    }

    static string Short(string s) => s.Length < 400 ? s : $"{s[..120]}...#{s.GetHashCode(StringComparison.Ordinal)}"; // The same within one process

    public static List<string> Differ(Dictionary<string, string> a, Dictionary<string, string> b, HashSet<string> noise)
    {
        var r = new List<string>();
        foreach (var k in a.Keys.Union(b.Keys))
            if ((noise == null || !noise.Contains(k)) && a.GetValueOrDefault(k, "-") is var x && b.GetValueOrDefault(k, "-") is var y && x != y)
                r.Add($"{k}: {Cut(x, y)} > {Cut(y, x)}");
        return r;
    }

    static string Cut(string s, string other)
    {
        if (s.Length < 160) return s;
        int i = 0; while (i < s.Length && i < other.Length && s[i] == other[i]) i++;
        int from = Math.Max(0, i - 50); return ".." + s.Substring(from, Math.Min(150, s.Length - from));
    }
}

/// <summary>Not tests by themselves: they write down what is different, into the file that ALBION_ORDER_AUDIT names</summary>
static class OrderAuditFile
{
    public const string Variable = "ALBION_ORDER_AUDIT";
    static readonly string Path = Environment.GetEnvironmentVariable(Variable);
    public static bool IsWanted => Path != null;
    public static void Write(string line) => System.IO.File.AppendAllText(Path, line + "\n");
}

[AttributeUsage(AttributeTargets.Method)]
sealed class OrderAuditFactAttribute : FactAttribute { public OrderAuditFactAttribute() { if (!OrderAuditFile.IsWanted) Skip = "Only if ALBION_ORDER_AUDIT is set"; } }

[AttributeUsage(AttributeTargets.Method)]
sealed class OrderAuditTheoryAttribute : TheoryAttribute { public OrderAuditTheoryAttribute() { if (!OrderAuditFile.IsWanted) Skip = "Only if ALBION_ORDER_AUDIT is set"; } }

[Collection(GameDataCollection.Name)]
public class OrderAudit
{
    static readonly Dictionary<string, string> Places = new() { ["2D"] = "Map.TorontoBegin 31 76", ["3D"] = "Map.Jirinaar 45 54", ["2D open"] = "Map.Nakiridaani 120 120", ["dungeon"] = "Map.HunterClanCellar 14 20" };

    const string HdTrip = "HD graphics off and on";

    static MouseGame Start(string place)
    {
        HeadlessGame.Full = true;
        try
        {
            var game = new MouseGame(Places[place]);
            foreach (var name in new[] { "Drirr", "Sira", "Mellthas" })
                game.Game.Do("add_party_member PartyMember." + name);
            var tom = game.Game.State.GetSheet(Base.PartySheet.Tom).Inventory;
            ItemId[] things = [Base.Item.GreenHealingPotion, Base.Item.Torch, Base.Item.Sword, Base.Item.Book];
            for (int i = 0; i < things.Length; i++)
                ((ItemSlot)tom.Slots[i + 1]).Set(things[i], 3);
            game.Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Tom)));
            Rest(game);
            return game;
        }
        finally { HeadlessGame.Full = false; }
    }

    /// <summary>Everything runs out: numbers that glide, messages, clicks that wait for a second one</summary>
    internal static MouseGame Prepare(string place) { var g = Start(place); Trips["backpack"](g); g.Frames(3); Fight(g); Win(g); Trips["main menu"](g); g.Frames(3); if (place == "3D") { Trips["map of the dungeon"](g); g.Frames(3); } return g; }
    internal static void Trip(MouseGame g, string name) => Trips[name](g);
    internal static IEnumerable<string> TripNames => Trips.Keys;

    /// <summary>One of those that scripts and maps play, until it is over</summary>
    static void Animate(MouseGame g, bool isEnded, params string[] events)
    {
        foreach (var e in events)
            Begin(g, e);
        g.Frames(4);
        if (isEnded) g.Click();
        for (int i = 0; i < 4000 && g.Input.InputMode == Formats.Config.InputMode.Film; i++) g.Frame();
        g.Raise(new ShowMapEvent());
        g.Frames(4);
    }

    internal static void Rest(MouseGame g)
    {
        for (int i = 0; i < 12; i++) { g.Raise(new DismissMessageEvent()); g.Frame(); }
        System.Threading.Thread.Sleep(350);
        g.Frames(40);
    }

    static void Begin(MouseGame g, string e) => _ = g.Exchange.RaiseA(Event.Parse(e, out var error) ?? throw new FormatException(error), null);
    static void Ask<T>(MouseGame g, IQueryEvent<T> e) => _ = g.Exchange.RaiseQueryA(e, null);
    static void Fight(MouseGame g) { g.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon)); g.Frames(6); }
    static void Win(MouseGame g) { g.Raise(new EndCombatEvent(CombatResult.Retreat)); g.Frames(6); }

    /// <summary>Goes somewhere and comes back to where it was</summary>
    static readonly Dictionary<string, Action<MouseGame>> Trips = new()
    {
        ["nothing"] = g => g.Frames(20),
        ["backpack"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Frames(6); g.Raise(new InventoryCloseEvent()); },
        ["backpack, pointer on a thing"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Point((300, 25)); g.Frames(3); g.Raise(new InventoryCloseEvent()); g.Frame(); },
        ["backpack, other person and pages"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Frames(3); g.Raise(new InventorySetPageEvent(InventoryPage.Misc)); g.Frames(3); g.Raise(new InventoryOpenEvent(Base.PartyMember.Drirr)); g.Frames(3); g.Raise(new InventoryCloseEvent()); },
        ["backpack, something in the hand"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Raise(new InventoryPickupEvent(1, new InventoryId((PartyMemberId)Base.PartyMember.Tom), (ItemSlotId)3)); g.Frames(3); g.Raise(new InventoryCloseEvent()); },
        ["backpack, message"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Raise(new DescriptionTextEvent(new LiteralText("Told in the backpack"))); g.Frames(3); g.Raise(new InventoryCloseEvent()); },
        ["backpack, menu open"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Point((284, 25)); g.Click(MouseButton.Right); g.Frames(3); g.Raise(new InventoryCloseEvent()); },
        ["backpack, details open"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Raise(new InventoryExamineEvent(Base.Item.Sword) { Slot = g.Game.Party.Leader.Effective.Inventory.Slots[3] }); g.Frames(3); g.Raise(new InventoryCloseEvent()); g.Frames(2); g.Raise(new InventoryCloseEvent()); },
        ["shop"] = g => { g.Raise(new MerchantEvent(Base.Merchant.Wania, Base.PartyMember.Tom, 100)); g.Point((27, 19)); g.Frames(4); g.Raise(new InventoryCloseEvent()); },
        ["chest"] = g => { Begin(g, "chest Chest.Unknown1_Empty Item.Pistol 0 255 255"); g.Frames(4); g.Raise(new InventoryCloseEvent()); },
        ["locked door"] = g => { Begin(g, "door Door.HClan_HunterClanKey Item.HunterClanKey 100 255 255"); g.Point((66, 128)); g.Frames(4); g.Raise(new InventoryCloseEvent()); },
        ["main menu"] = g => { g.Raise(new PushSceneEvent(SceneId.MainMenu)); g.Frames(6); g.Raise(new PopSceneEvent()); },
        ["main menu, pointer on a portrait before"] = g => { g.Point((18, 215)); g.Raise(new PushSceneEvent(SceneId.MainMenu)); g.Frames(3); g.Point((100, 100)); g.Raise(new PopSceneEvent()); },
        ["extras"] = g => { g.Raise(new ShowExtrasMenuEvent()); g.Frames(4); g.Raise(new ShowExtrasMenuEvent()); },
        ["extras under the backpack"] = g => { g.Raise(new ShowExtrasMenuEvent()); g.Frames(4); g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Frames(4); g.Raise(new InventoryCloseEvent()); },
        ["menu of a portrait"] = g => { g.Point((18, 215)); g.Click(MouseButton.Right); g.Frames(4); g.Raise(new CloseWindowEvent()); },
        ["menu of a portrait, then the backpack"] = g => { g.Point((18, 215)); g.Click(MouseButton.Right); g.Frames(4); g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Frames(4); g.Raise(new InventoryCloseEvent()); g.Raise(new CloseWindowEvent()); },
        ["menu of the map"] = g => { g.Point((180, 90)); g.Click(MouseButton.Right); g.Frames(4); g.Raise(new CloseWindowEvent()); },
        ["menu of the map, then the backpack"] = g => { g.Point((180, 90)); g.Click(MouseButton.Right); g.Frames(4); g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Frames(4); g.Raise(new InventoryCloseEvent()); g.Raise(new CloseWindowEvent()); },
        ["right button held, backpack"] = g => { g.Point((180, 90)); g.Press(MouseButton.Right); g.Frames(20); g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Frames(4); g.Release(MouseButton.Right); g.Raise(new InventoryCloseEvent()); },
        ["right button held, main menu"] = g => { g.Point((180, 90)); g.Press(MouseButton.Right); g.Frames(20); g.Raise(new PushSceneEvent(SceneId.MainMenu)); g.Frames(4); g.Release(MouseButton.Right); g.Raise(new PopSceneEvent()); },
        ["right button held, message"] = g => { g.Point((180, 90)); g.Press(MouseButton.Right); g.Frames(20); g.Raise(new ShowMessageEvent(Base.SystemText.InvMsg_ThisIsAVitalItem)); g.Frames(4); g.Release(MouseButton.Right); g.Raise(new DismissMessageEvent()); g.Frames(3); g.Raise(new CloseWindowEvent()); },
        ["left button held on a button of the backpack"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Point((318, 173)); g.Press(); g.Frames(2); g.Raise(new InventoryCloseEvent()); g.Frames(2); g.Release(); },
        ["message"] = g => { g.Raise(new ShowMessageEvent(Base.SystemText.InvMsg_ThisIsAVitalItem)); g.Frames(4); g.Raise(new DismissMessageEvent()); },
        ["question"] = g => { Ask(g, new YesNoPromptEvent(new StringId(Base.SystemText.InvMsg_ReallyThrowThisItemAway))); g.Frames(4); g.Raise(new RespondEvent(2)); },
        ["number"] = g => { Ask(g, new NumericPromptEvent(Base.SystemText.MsgBox_EnterNumber, 0, 99)); g.Frames(4); g.Raise(new CloseWindowEvent()); },
        ["text entry"] = g => { Ask(g, new TextPromptEvent { Title = Base.SystemText.MainMenu_PleaseEnterANameForThisSavedGame, Value = "x" }); g.Frames(4); g.Raise(new TextEntryAbortEvent()); },
        ["who"] = g => { Ask(g, new PartyMemberPromptEvent(new StringId(Base.SystemText.InvMsg_WhoShouldDrinkThis))); g.Frames(4); g.Raise(new CloseWindowEvent()); },
        ["spells"] = g => { g.Raise(new UAlbion.Game.Magic.ShowMagicMenuEvent(Base.PartyMember.Sira)); g.Frames(4); g.Raise(new CloseWindowEvent()); g.Frames(3); g.Raise(new CloseWindowEvent()); },
        ["fight"] = g => { Fight(g); Win(g); },
        ["fight, pointer on a square"] = g => { Fight(g); g.Point((180, 90)); g.Frames(3); Win(g); },
        ["fight, backpack in it"] = g => { Fight(g); g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Frames(4); g.Raise(new InventoryCloseEvent()); g.Frames(4); Win(g); },
        ["fight, main menu in it"] = g => { Fight(g); g.Raise(new PushSceneEvent(SceneId.MainMenu)); g.Frames(4); g.Raise(new PopSceneEvent()); g.Frames(4); Win(g); },
        ["talk"] = g => { Begin(g, "change_language PartyMember.Tom Celtic SetToMaximum"); Begin(g, "start_dialogue NpcSheet.Riko"); g.Frames(8); g.Raise(new EndDialogueEvent()); g.Frames(4); },
        ["film"] = g => { g.Raise(new PlayFilmEvent(Base.Video.Intro)); g.Frames(6); g.Raise(new CloseWindowEvent()); g.Frames(3); g.Type(Key.Escape); g.Frames(10); },
        ["animation"] = g => Animate(g, false, "play_anim 3 0 0 1 3"),
        ["animation, ended by a click"] = g => Animate(g, true, "play_anim 3 0 0 1 3"),
        ["animation, some pictures of it"] = g => Animate(g, false, "start_anim 3 0 0 3", "play 5"),
        [HdTrip] = g =>
        {
            if (g.Exchange.AllSubscribers.OfType<HdGraphics>().FirstOrDefault() is not { } hd) return; // Only in a game that has everything
            for (int n = 0; n < 2; n++) { g.Type(Key.F11); for (int i = 0; i < 6000 && (i == 0 || hd.IsReading); i++) { g.Frame(); System.Threading.Thread.Sleep(2); } g.Frames(80); }
        },
        ["mouse look on and off"] = g => { g.Raise(new ToggleMouseLookEvent()); g.Frames(4); g.Raise(new ToggleMouseLookEvent()); },
        ["save"] = g => { g.Raise(new SaveGameEvent(97, "x")); g.Frames(4); },
        ["map of the dungeon"] = g => { g.Raise(new ShowAutomapEvent()); g.Frames(6); g.Point((3, 3)); g.Frames(4); g.Raise(new ShowAutomapEvent()); },
        ["map of the dungeon, main menu"] = g => { g.Raise(new ShowAutomapEvent()); g.Frames(6); g.Raise(new PushSceneEvent(SceneId.MainMenu)); g.Frames(3); g.Raise(new PopSceneEvent()); g.Frames(3); g.Raise(new ShowAutomapEvent()); },
        ["member goes and comes"] = g => { Begin(g, "remove_party_member PartyMember.Mellthas"); g.Frames(4); for (int i = 0; i < 5; i++) { g.Raise(new DismissMessageEvent()); g.Frame(); g.Raise(new InventoryCloseEvent()); g.Frame(); g.Raise(new RespondEvent(1)); g.Frame(); } Begin(g, "add_party_member PartyMember.Mellthas"); g.Frames(4); },
    };

    public static TheoryData<string> PlaceNames => ["2D", "3D"];

    [OrderAuditTheory]
    [MemberData(nameof(PlaceNames))]
    public void RoundTrips(string place)
    {
        int real = 0; var always = new HashSet<string>();
        foreach (var (name, trip) in Trips)
        {
            if (place != "3D" && name.Contains("dungeon", StringComparison.Ordinal)) continue;
            if (name == HdTrip && HdGraphicsTests.HdMods.Length == 0) { OrderAuditFile.Write("SEEN    no mods with HD pictures here"); continue; }
            HeadlessGame.Mods = name == HdTrip ? ["Albion", .. HdGraphicsTests.HdMods] : ["Albion"];
            try
            {
                var game = Start(place);
                (int, int) at = (180, 120);
                Trips["backpack"](game); game.Frames(3); Fight(game); Win(game); Trips["main menu"](game); game.Frames(3); if (place == "3D") { Trips["map of the dungeon"](game); game.Frames(3); }
                game.Point(at); Rest(game);
                // Twice at rest: what changes by itself
                var noise = new HashSet<string>();
                var a = Fingerprint.Take(game.Exchange);
                for (int i = 0; i < 3; i++)
                {
                    game.Frames(7 + i * 13); Rest(game);
                    var b = Fingerprint.Take(game.Exchange);
                    foreach (var k in a.Keys.Union(b.Keys)) if (a.GetValueOrDefault(k) != b.GetValueOrDefault(k)) noise.Add(k);
                    a = b;
                }

                var before = game.Game.Scene;
                var modes = ModeTests.Modes(game);
                trip(game);
                game.Frames(3); game.Point(at); Rest(game);
                var now = Fingerprint.Take(game.Exchange);
                noise.UnionWith(always); var diff = Fingerprint.Differ(a, now, noise);
                if (name == "nothing") always.UnionWith(a.Keys.Union(now.Keys).Where(k => a.GetValueOrDefault(k) != now.GetValueOrDefault(k)));
                OrderAuditFile.Write($"SEEN TRIP {place} {name}: {diff.Count} differences, {noise.Count} change by themselves of {a.Count}, scene {game.Game.Scene}{(game.Game.Scene == before && !game.IsMenuOpen ? "" : " NOT HOME")}{(ModeTests.Modes(game) == modes ? "" : $" NOT HOME, keys and mouse are {ModeTests.Modes(game)} instead of {modes}")}, errors {string.Join(" / ", game.Game.Observer.Errors.Take(2))}");
                foreach (var d in diff.Take(400)) OrderAuditFile.Write("SEEN    " + d);
                real += diff.Count;
            }
            catch (Exception e) { OrderAuditFile.Write($"SEEN TRIP {place} {name}: FAILED {e.GetType().Name} {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault()}"); }
            finally { HeadlessGame.Mods = ["Albion"]; }
        }

        OrderAuditFile.Write($"SEEN {place}: {real}");
    }
}
