using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

[Collection(GameDataCollection.Name)]
public class OrderAuditWalks
{
    static bool IsWorld(MouseGame g) => g.Game.Scene is SceneId.World2D or SceneId.World3D;
    static bool IsClear(MouseGame g) => IsWorld(g) && !g.IsMenuOpen && !g.Game.Windows.Any() && !g.Exchange.AllSubscribers.Any(x => x.GetType().Name.StartsWith("Modern", StringComparison.Ordinal));

    static bool ComeHome(MouseGame g)
    {
        g.Release(); g.Release(MouseButton.Right); g.Frames(4);
        for (int i = 0; i < 40 && !IsClear(g); i++) { if (g.Game.Scene == SceneId.Combat) { g.Raise(new EndCombatEvent(CombatResult.Retreat)); g.Frames(8); continue; } g.Type(Key.Escape); g.Frames(6); if (!IsClear(g)) { g.Type(Key.Space); g.Frames(6); } }
        return IsClear(g);
    }

    static readonly (Key, ModifierKeys)[] Keys =
    [
        (Key.Tab, 0), (Key.I, 0), (Key.Escape, 0), (Key.Escape, 0), (Key.Space, 0), (Key.Return, 0), (Key.F8, 0), (Key.M, 0), (Key.T, 0), (Key.F, 0), (Key.Num1, 0), (Key.Num2, 0), (Key.Num3, 0),
        (Key.PageDown, 0), (Key.PageUp, 0), (Key.Home, 0), (Key.Num1, ModifierKeys.LeftControl), (Key.Num2, ModifierKeys.LeftControl), (Key.Num3, ModifierKeys.LeftControl), (Key.E, 0), (Key.F5, ModifierKeys.LeftControl)
    ];

    static string Step(MouseGame g, Random r)
    {
        var place = (r.Next(0, 360), r.Next(0, 240));
        switch (r.Next(20))
        {
            case 0 or 1 or 2: g.Point(place); return $"point {place}";
            case 3 or 4: g.Point(place); g.Click(); return $"click {place}";
            case 5: g.Point((r.Next(182, 356), r.Next(2, 180))); g.Click(MouseButton.Right); return "right";
            case 6: g.Point((18 + 28 * r.Next(4), 215)); g.Click(r.Next(2) == 0 ? MouseButton.Right : MouseButton.Left); return "portrait";
            case 7: g.Point(place); g.Press(MouseButton.Right); g.Frames(r.Next(12)); return $"hold right {place}";
            case 8: g.Release(MouseButton.Right); return "release right";
            case 9: g.Point(place); g.Press(); return $"hold left {place}";
            case 10: g.Release(); return "release left";
            case 11: g.Hold(new[] { Key.W, Key.A, Key.S, Key.D }[r.Next(4)], r.Next(1, 15)); return "walk";
            case 12: g.Frames(r.Next(1, 25)); return "wait";
            case 13 when r.Next(3) == 0 && IsClear(g): g.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon)); g.Frames(6); return "FIGHT";
            case 14 when g.Game.Scene == SceneId.Combat && r.Next(3) == 0: g.Raise(new EndCombatEvent(CombatResult.Retreat)); g.Frames(6); return "END OF FIGHT";
            case 15 when r.Next(3) == 0 && IsClear(g): g.Raise(new MerchantEvent(Base.Merchant.Wania, Base.PartyMember.Tom, 100)); g.Frames(4); return "SHOP";
            case 16 when r.Next(2) == 0 && IsClear(g): _ = g.Exchange.RaiseA(Event.Parse("start_dialogue NpcSheet.Riko", out _), null); g.Frames(5); return "TALK";
            case 17 when r.Next(2) == 0 && IsClear(g): _ = g.Exchange.RaiseA(Event.Parse("chest Chest.HClan_3Stim25r Item.Torch 0 255 255", out _), null); g.Frames(5); return "CHEST";
            case 18 when r.Next(3) == 0 && IsWorld(g): g.Raise(new ShowMessageEvent(Base.SystemText.InvMsg_ThisIsAVitalItem)); g.Frames(2); return "MESSAGE";
            default: var (k, m) = Keys[r.Next(Keys.Length)]; g.Type(k, m); return $"{(m != 0 ? "Ctrl+" : "")}{k}";
        }
    }

    [OrderAuditTheory]
    [InlineData("2D", 100)]
    [InlineData("3D", 100)]
    public void Walk(string place, int first)
    {
        int steps = 0, home = 0;
        for (int seed = first; seed < first + 20; seed++)
        {
            var log = new List<string>();
            var r = new Random(seed);
            MouseGame g = null;
            try
            {
                g = OrderAudit.Prepare(place);
                (int, int) at = (180, 120);
                g.Point(at); OrderAudit.Rest(g);
                var noise = new HashSet<string>();
                var a = Fingerprint.Take(g.Exchange);
                for (int i = 0; i < 2; i++) { g.Frames(7 + i * 13); g.Point(at); OrderAudit.Rest(g); var b = Fingerprint.Take(g.Exchange); foreach (var k in a.Keys.Union(b.Keys)) if (a.GetValueOrDefault(k) != b.GetValueOrDefault(k)) noise.Add(k); a = b; }
                int n = r.Next(6, 22);
                for (int i = 0; i < n; i++) { log.Add(Step(g, r)); steps++; if (g.Game.Observer.IsGameOver) break; }
                if (!ComeHome(g)) { OrderAuditFile.Write($"SEEN TRIP {place} walk {seed}: 0 differences NOT HOME scene {g.Game.Scene} windows {string.Join(",", g.Game.Windows)} [{string.Join("; ", log)}]"); continue; }
                home++;
                g.Point(at); OrderAudit.Rest(g);
                if (!IsClear(g)) ComeHome(g);
                if (!ModeTests.Modes(g).StartsWith(place == "2D" ? "World2D [Global] Normal2D" : "World3D [Global] ", StringComparison.Ordinal))
                    OrderAuditFile.Write($"SEEN TRIP {place} walk {seed}, modes: 0 differences NOT HOME {ModeTests.Modes(g)} [{string.Join("; ", log)}]");
                var diff = Fingerprint.Differ(a, Fingerprint.Take(g.Exchange), noise);
                OrderAuditFile.Write($"SEEN TRIP {place} walk {seed}: {diff.Count} differences, errors {string.Join(" / ", g.Game.Observer.Errors.Take(2))} [{string.Join("; ", log)}]");
                foreach (var d in diff.Where(x => !x.StartsWith("BatchManager", StringComparison.Ordinal)).Take(1500)) OrderAuditFile.Write("SEEN    " + d);
            }
            catch (Exception e) { OrderAuditFile.Write($"SEEN TRIP {place} walk {seed}: 0 differences FAILED {e.GetType().Name} {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(x => x.Contains("Game", StringComparison.Ordinal))} [{string.Join("; ", log)}]"); }
        }

        OrderAuditFile.Write($"SEEN {place}: {steps} steps, {home} times home");
    }

    /// <summary>A new game and a loaded one after much has been done, beside the same in a program that has just been started</summary>
    [OrderAuditFact]
    public void AnotherGame()
    {
        const string start = "new_game Map.Jirinaar 45 54";
        static void Settle(MouseGame g) { g.Point((180, 120)); OrderAudit.Rest(g); OrderAudit.Rest(g); }
        static void Everything(MouseGame g)
        {
            foreach (var x in new[] { "backpack", "shop", "main menu", "fight", "fight, backpack in it", "talk", "map of the dungeon", "menu of a portrait", "spells", "mouse look on and off", "extras", "backpack, message", "backpack, something in the hand" }) { OrderAudit.Trip(g, x); g.Frames(4); }
            foreach (var e in new[] { "set_special_item_active Item.Clock true", "set_special_item_active Item.Compass true", "modify_hours AddAmount 7", "npc_off 3", "sound_fx_off", "ambient Song.Ambient1", "camera_lock", "toggle_overlay" })
                if (Event.Parse(e, out _) is { } parsed) _ = g.Exchange.RaiseA(parsed, null);
            g.Raise(new UAlbion.Game.Events.DescriptionTextEvent(new UAlbion.Game.Text.LiteralText("From the game before")));
            g.Frames(20);
        }

        foreach (var way in new[] { "new game", "load" })
        {
            var fresh = OrderAudit.Prepare("3D");
            if (way == "load") { fresh.Raise(new SaveGameEvent(97, "audit")); fresh.Frames(3); fresh = OrderAudit.Prepare("2D"); }
            void Begin(MouseGame g) { if (way == "load") g.Raise(new LoadGameEvent(97)); else g.Game.Do(start); for (byte i = 0; i < 96; i++) g.Raise(new NpcOffEvent(i)); Settle(g); }
            Begin(fresh); var a = Fingerprint.Take(fresh.Exchange);
            var second = OrderAudit.Prepare("2D"); Begin(second); var b = Fingerprint.Take(second.Exchange);
            if (way != "load") { fresh = OrderAudit.Prepare("2D"); Begin(fresh); a = Fingerprint.Take(fresh.Exchange); }
            var noise = a.Keys.Union(b.Keys).Where(k => a.GetValueOrDefault(k) != b.GetValueOrDefault(k)).ToHashSet();
            var used = OrderAudit.Prepare("3D"); Everything(used); Begin(used);
            var diff = Fingerprint.Differ(a, Fingerprint.Take(used.Exchange), noise);
            OrderAuditFile.Write($"SEEN TRIP {way} walk 0: {diff.Count} differences, {noise.Count} by themselves");
            foreach (var d in diff.Where(x => !x.StartsWith("BatchManager", StringComparison.Ordinal)).Take(3000)) OrderAuditFile.Write("SEEN    " + d);
        }
    }
}
