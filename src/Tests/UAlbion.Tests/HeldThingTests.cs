using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Tests;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// The pointer shows what is in the hand, and nothing else. There was a lockpick on it that had been used up long ago, also on the map, and a broken thing looked whole.
/// Whatever happens, no thing is lost and none is there twice
/// </summary>
[Collection(GameDataCollection.Name)]
public class HeldThingTests
{
    const string Place = "Map.TorontoBegin 31 76";
    static InventoryId TomsThings => new((PartyMemberId)Base.PartyMember.Tom);
    static ItemId Pick => Base.Item.Lockpick;
    static ItemId Key => Base.Item.HunterClanKey;
    static ItemId Sword => Base.Item.Sword;

    static MouseGame Start()
    {
        var game = new MouseGame(Place);
        foreach (var slot in Tom(game).EnumerateAll().Where(x => x.Item.Type == AssetType.Item).ToList())
            slot.Clear();
        game.Raise(new InventoryChangedEvent(TomsThings));
        return game;
    }

    static Inventory Tom(MouseGame game) => ((CharacterSheet)game.Game.State.GetSheet(Base.PartySheet.Tom)).Inventory;
    static IReadOnlyItemSlot Hand(MouseGame game) => game.Exchange.Resolve<IInventoryManager>().ItemInHand;

    /// <summary>What is drawn at the pointer beside the pointer itself</summary>
    static List<string> OnThePointer(MouseGame game)
    {
        game.Frame();
        var assets = game.Exchange.Resolve<IAssetManager>();
        var things = assets.LoadTexture((SpriteId)Base.ItemGfx.ItemSprites);
        var broken = assets.LoadTexture((SpriteId)Base.CoreGfx.UiBroken);
        return game.Exchange.AllSubscribers
            .Concat(ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<IBatchManager<SpriteKey, SpriteInfo>>()))
            .OfType<MockSpriteBatch<SpriteInfo>>()
            .Distinct()
            .Where(x => x.Key.RenderOrder >= DrawLayer.Cursor && x.Instances.Length > 0 && x.Instances[0].Size.X != 0)
            .Select(x => x.Key.Texture == things ? "thing" : x.Key.Texture == broken ? "broken" : null)
            .Where(x => x != null)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    static int Count(MouseGame game, ItemId item)
    {
        var chest = game.Game.State.GetInventory(new InventoryId((ChestId)Base.Chest.Unknown1_Empty));
        return new IReadOnlyItemSlot[] { Hand(game) }.Concat(Tom(game).EnumerateAll()).Concat(chest.EnumerateAll()).Where(x => x.Item == item).Sum(x => x.Amount);
    }

    static void Check(MouseGame game, string when)
    {
        var hand = Hand(game);
        var expected = hand.Item.IsNone ? [] : (hand.Flags & ItemSlotFlags.Broken) != 0 ? new List<string> { "broken", "thing" } : ["thing"];
        Assert.True(expected.SequenceEqual(OnThePointer(game)), $"{when}: {hand} in the hand, on the pointer: {string.Join(", ", OnThePointer(game))}");
    }

    static void Open(MouseGame game, bool isDoor, string key, int difficulty)
    {
        _ = game.Exchange.RaiseA(Event.Parse($"{(isDoor ? "door Door.HClan_HunterClanKey" : "chest Chest.Unknown1_Empty")} {key} {difficulty} 255 255", out _), null);
        game.Frames(3);
        Assert.Equal(SceneId.Inventory, game.Game.Scene);
    }

    static void Take(MouseGame game, ItemId item, int amount, ItemSlotFlags flags = 0)
    {
        Tom(game).Slots[5].Set(item, (ushort)amount, flags);
        game.Raise(new InventoryChangedEvent(TomsThings));
        game.Raise(new InventoryPickupEvent((ushort)amount, TomsThings, (ItemSlotId)5));
        game.Frame();
        Assert.Equal((item, amount), (Hand(game).Item, Hand(game).Amount));
        Check(game, "taken");
    }

    static void ClickLock(MouseGame game)
    {
        var pane = ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<ISceneManager>().GetScene(SceneId.Inventory)).OfType<InventoryLockPane>().Single();
        var button = ConversationPlayer.Descendants(pane).OfType<UAlbion.Game.Gui.Controls.Button>().Single();
        game.Point(game.Find(x => x == button));
        game.Click();
        game.Frames(20);
    }

    static void Leave(MouseGame game)
    {
        for (int i = 0; i < 4 && game.Game.Scene == SceneId.Inventory; i++) // A text may lie above it
        {
            game.Raise(new InventoryCloseEvent());
            game.Frames(10);
        }

        Assert.NotEqual(SceneId.Inventory, game.Game.Scene);
    }

    /// <summary>With a lockpick, a key and something else at doors and chests: the last one is used up, others are left, and nothing opens it</summary>
    [GameDataTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void AtALockTest(bool isDoor)
    {
        HeadlessGame.LoadAssets(); // It knows the numbers of the things
        foreach (var (what, item, amount, key, difficulty, isOpened, left) in new[]
        {
            ("the last lockpick opens it", Pick, 1, "Item.Pistol", 50, true, 0),
            ("one of three lockpicks opens it", Pick, 3, "Item.Pistol", 50, true, 2),
            ("the last lockpick doesn't open it", Pick, 1, "Item.Pistol", 100, false, 0),
            ("one of three lockpicks doesn't open it", Pick, 3, "Item.Pistol", 100, false, 2),
            ("the right key", Key, 1, "Item.HunterClanKey", 100, true, -1), // Some of them are used up
            ("another key", Key, 1, "Item.Pistol", 50, false, 1),
            ("something else", Sword, 1, "Item.Pistol", 50, false, 1)
        })
        {
            var game = Start();
            Open(game, isDoor, key, difficulty);
            Take(game, item, amount);
            ClickLock(game);
            int expected = left >= 0 ? left : (game.Exchange.Resolve<IAssetManager>().LoadItem(item).Flags & ItemFlags.Unk4) != 0 ? 0 : 1;
            Assert.Equal((what, expected), (what, Count(game, item)));
            Check(game, what);
            Assert.Equal((what, isOpened && isDoor), (what, game.Game.Scene != SceneId.Inventory)); // Into the chest he can look now
            if (game.Game.Scene == SceneId.Inventory)
                Leave(game);
            Assert.True(Hand(game).Item.IsNone, what);
            Check(game, $"{what}, outside");
            Assert.Equal((what, expected), (what, Count(game, item)));
            Assert.Equal((what, expected), (what, Tom(game).EnumerateAll().Where(x => x.Item == item).Sum(x => x.Amount)));
        }
    }

    /// <summary>The rest of a heap goes back to whom it was taken from, whoever leads the party</summary>
    [GameDataTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void SomebodyElsesLockpicksTest(bool isDoor)
    {
        foreach (int amount in new[] { 1, 2, 4 })
        {
            var game = Start();
            game.Game.Do("add_party_member PartyMember.Drirr");
            game.Game.Do("dismiss_message");
            var drirr = ((CharacterSheet)game.Game.State.GetSheet(Base.PartySheet.Drirr)).Inventory;
            foreach (var slot in drirr.BackpackSlots)
                slot.Clear();
            drirr.Slots[2].Set(Pick, (ushort)amount);
            Open(game, isDoor, "Item.Pistol", 50);
            game.Raise(new InventoryPickupEvent((ushort)amount, drirr.Id, (ItemSlotId)2));
            game.Frame();
            Check(game, "taken");
            ClickLock(game);
            Check(game, "opened");
            Assert.True(Hand(game).Item.IsNone);
            Assert.Equal(amount - 1, drirr.Slots[2].Amount);
            Assert.Equal(0, Count(game, Pick)); // Tom has none
        }
    }

    static readonly Dictionary<string, Action<MouseGame>> Ways = new()
    {
        ["closed"] = Leave,
        ["right button"] = g => { g.Point((330, 150)); g.Click(MouseButton.Right); },
        ["given to somebody"] = g => g.Raise(new InventoryGiveItemEvent(Base.PartyMember.Tom)),
        ["put into the chest"] = g => g.Raise(new InventorySwapEvent(new InventoryId((ChestId)Base.Chest.Unknown1_Empty), 0)),
        ["swapped"] = g => { Tom(g).Slots[7].Set(Base.Item.Dagger, 1); g.Raise(new InventorySwapEvent(TomsThings, (ItemSlotId)7)); Assert.Equal((ItemId)Base.Item.Dagger, Hand(g).Item); },
        ["trap"] = g => { Leave(g); ((CharacterSheet)g.Game.State.GetSheet(Base.PartySheet.Tom)).Attributes.Dexterity.Current = 0; Open(g, true, "Item.Pistol", 50); g.Raise(new InventoryPickupEvent(1, TomsThings, (ItemSlotId)5)); g.Raise(new LockPickFailedEvent()); },
        ["merchant"] = g => { Leave(g); g.Raise(new MerchantEvent(Base.Merchant.Wania, Base.PartyMember.Tom, 100)); g.Raise(new InventoryPickupEvent(1, TomsThings, (ItemSlotId)5)); g.Frames(3); Assert.Equal(Sword, Hand(g).Item); Leave(g); },
        ["another map"] = g => g.Raise(new LoadMapEvent(Base.Map.TorontoPart1)),
        ["fight"] = g => g.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon)),
        ["talk"] = g => _ = g.Exchange.RaiseA(Event.Parse("start_dialogue NpcSheet.Riko", out _), null),
        ["saved"] = g => { PartyRulesTests.WithSavedGame(g.Game, () => { }); },
        ["saved and loaded"] = g => PartyRulesTests.WithSavedGame(g.Game, () => g.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot))),
    };

    public static TheoryData<string> WayNames => new(Ways.Keys);

    [GameDataTheory]
    [MemberData(nameof(WayNames))]
    public void NothingIsLostOrDoubledTest(string way)
    {
        foreach (var flags in new[] { ItemSlotFlags.ExtraInfo, ItemSlotFlags.Broken })
        {
            var game = Start();
            Open(game, false, "Item.Pistol", 0);
            Take(game, Sword, 1, flags);
            Ways[way](game);
            game.Frames(20);
            Check(game, way);
            Assert.Equal(1, Count(game, Sword));
            var chest = game.Game.State.GetInventory(new InventoryId((ChestId)Base.Chest.Unknown1_Empty));
            var sword = new[] { Hand(game) }.Concat(Tom(game).EnumerateAll()).Concat(chest.EnumerateAll()).Single(x => x.Item == Sword);
            Assert.Equal(flags, sword.Flags);
            if (way == "swapped")
                Assert.Equal(1, Count(game, Base.Item.Dagger));
        }
    }

    /// <summary>Another game begins while the portrait of somebody is on the pointer, or the window goes in another way</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void PeopleOnThePointerTest(bool isAnotherGame)
    {
        var game = Start();
        game.Raise(new InventoryOpenEvent(Base.PartyMember.Tom));
        var dialog = new CombatPositionDialog(1);
        game.Exchange.Attach(dialog);
        dialog.InHand = Base.PartyMember.Tom;
        var portrait = game.Exchange.Resolve<IAssetManager>().LoadTexture(game.Game.Party.Leader.Effective.PortraitId);
        Assert.True(IsShown());
        if (isAnotherGame)
            game.Game.Do($"new_game {Place}");
        dialog.Remove();
        Assert.False(IsShown());

        bool IsShown()
        {
            game.Frame();
            return game.Exchange.AllSubscribers
                .Concat(ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<IBatchManager<SpriteKey, SpriteInfo>>()))
                .OfType<MockSpriteBatch<SpriteInfo>>().Any(x => x.Key.Texture == portrait && x.Key.RenderOrder == DrawLayer.Cursor && x.Instances.Length > 0 && x.Instances[0].Size.X != 0);
        }
    }
}
