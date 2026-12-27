using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Text;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Something changes while the map (or another screen) is away, beside the same change before going there. Afterwards everything has to be the same</summary>
[Collection(GameDataCollection.Name)]
public class OrderAuditAway
{
    static void Ev(MouseGame g, string e) => _ = g.Exchange.RaiseA(Event.Parse(e, out var error) ?? throw new FormatException(error), null);

    static readonly Dictionary<string, (Action<MouseGame> Open, Action<MouseGame> Close)> Screens = new()
    {
        ["backpack"] = (g => g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)), g => g.Raise(new InventoryCloseEvent())),
        ["fight"] = (g => g.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon)), g => g.Raise(new EndCombatEvent(CombatResult.Retreat))),
        ["main menu"] = (g => g.Raise(new PushSceneEvent(SceneId.MainMenu)), g => g.Raise(new PopSceneEvent())),
        ["map"] = (g => g.Raise(new ShowAutomapEvent()), g => g.Raise(new ShowAutomapEvent())),
    };

    static readonly Dictionary<string, Action<MouseGame>> Changes = new()
    {
        ["nothing"] = _ => { },
        ["clock put on"] = g => Ev(g, "set_special_item_active Item.Clock true"),
        ["compass put on"] = g => Ev(g, "set_special_item_active Item.Compass true"),
        ["eye put on"] = g => Ev(g, "set_special_item_active Item.MonsterEye true"),
        ["seven hours"] = g => Ev(g, "modify_hours AddAmount 7"),
        ["light"] = g => Ev(g, "ambient_light 30"),
        ["light spell"] = g => { foreach (var e in new[] { "add_ambient_light 40 50", "add_active_spell 0 5 50" }) if (Event.Parse(e, out _) is { } x) _ = g.Exchange.RaiseA(x, null); },
        ["map lighting"] = g => Ev(g, "map_lighting NeedTorch"),
        ["another leader"] = g => Ev(g, "set_party_leader PartyMember.Drirr 3 0"),
        ["language"] = g => g.Raise(new SetLanguageEvent(Base.Language.German)),
        ["window"] = g => g.Resize(1280, 960),
        ["wound"] = g => g.Raise(new DataChangeEvent(Base.PartyMember.Tom, ChangeProperty.Health, NumericOperation.SubtractAmount, 5)),
        ["poison"] = g => g.Raise(new ChangeStatusEvent(Base.PartyMember.Tom, PlayerCondition.Poisoned, NumericOperation.SetToMaximum)),
        ["gold"] = g => g.Raise(new DataChangeEvent(Base.Target.Everyone, ChangeProperty.Gold, NumericOperation.AddAmount, 9)),
        ["person off"] = g => Ev(g, "npc_off 5"),
        ["wall"] = g => Ev(g, "change_icon 40 50 AbsTemp Wall 0"),
        ["wall on 2D"] = g => Ev(g, "change_icon 40 50 AbsTemp Underlay 5"),
        ["torch used"] = g => { _ = g.Exchange.RaiseA(new UseItemEvent(new InventorySlotId(new InventoryId((PartyMemberId)Base.PartyMember.Tom), (ItemSlotId)2)), null); },
        ["mouse look setting"] = g => g.Raise(new SetVarEvent("User.Gameplay.UseMouseLook", "true")),
        ["minimap"] = g => g.Raise(new SetVarEvent("Game.Graphics.Minimap", "false")),
        ["member leaves"] = g => { Ev(g, "remove_party_member PartyMember.Mellthas"); for (int i = 0; i < 5; i++) { g.Raise(new DismissMessageEvent()); g.Frame(); g.Raise(new InventoryCloseEvent()); g.Frame(); g.Raise(new RespondEvent(1)); g.Frame(); } },
        ["cursor mode"] = g => Ev(g, "cursor_mode examine"),
        ["zoom"] = g => Ev(g, "e:mag 1"),
        ["overlay"] = g => Ev(g, "toggle_overlay"),
        ["no clip"] = g => Ev(g, "noclip"),
        ["debug flag"] = g => Ev(g, "debug_flag toggle ZoneLayer"),
    };

    [OrderAuditTheory]
    [InlineData("2D")]
    [InlineData("3D")]
    public void ChangedWhileAway(string place)
    {
        foreach (var (screen, (open, close)) in Screens)
        {
            if (place == "2D" && screen == "map") continue;
            HashSet<string> always = null;
            foreach (var (name, change) in Changes.Where(x => screen != "map" || x.Key != "member leaves")) // Nobody leaves while somebody looks at the map
                try
                {
                    Dictionary<string, string> Run(bool away)
                    {
                        var g = OrderAudit.Prepare(place);
                        g.Point((180, 120)); OrderAudit.Rest(g);
                        if (!away) { change(g); g.Frames(12); }
                        open(g); g.Frames(6);
                        if (away) { change(g); g.Frames(12); }
                        close(g); g.Frames(6); g.Point((180, 120)); OrderAudit.Rest(g);
                        var f = Fingerprint.Take(g.Exchange);
                        f["SCENE | x"] = $"{g.Game.Scene} {ModeTests.Modes(g)}";
                        return f;
                    }

                    var a = Run(false); var b = Run(true);
                    if (always == null) { var c = Run(false); always = a.Keys.Union(b.Keys).Union(c.Keys).Where(k => a.GetValueOrDefault(k) != b.GetValueOrDefault(k) || a.GetValueOrDefault(k) != c.GetValueOrDefault(k)).ToHashSet(); }
                    var diff = Fingerprint.Differ(a, b, always);
                    OrderAuditFile.Write($"SEEN TRIP {place} {screen}, {name}: {diff.Count} differences{(a["SCENE | x"] == b["SCENE | x"] ? "" : " NOT HOME")}");
                    foreach (var d in diff.Where(x => !x.StartsWith("BatchManager", StringComparison.Ordinal)).Take(1200)) OrderAuditFile.Write("SEEN    " + d);
                }
                catch (Exception e) { OrderAuditFile.Write($"SEEN TRIP {place} {screen}, {name}: 0 differences FAILED {e.GetType().Name} {e.Message}"); }
        }
    }
}
