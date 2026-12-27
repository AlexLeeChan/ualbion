using UAlbion.Config;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.TestCommon;
using Xunit;

namespace UAlbion.Formats.Tests;

public class CharacterTests
{
    const int InventoryOffset = 742; // Everything before is the same for all kinds of people
    const int SlotSize = 6;

    static CharacterSheet BuildMonster()
    {
        AssetMapping.GlobalIsThreadLocal = true;
        AssetMapping.Global.Clear()
            .RegisterAssetType(typeof(Base.Item), AssetType.Item)
            .RegisterAssetType(typeof(Base.MonsterGfx), AssetType.MonsterGfx)
            .RegisterAssetType(typeof(Base.MonsterSheet), AssetType.MonsterSheet);

        var id = (SheetId)Base.MonsterSheet.Bandit2;
        var inventory = new Inventory(new InventoryId(id));
        inventory.RightHand.Set(Base.Item.ShortSword, 1);
        inventory.LeftFinger.Set(Base.Item.Shoes, 1);
        inventory.Slots[0].Set(Base.Item.Bow, 1);
        inventory.Slots[(int)ItemSlotId.NormalSlotCount - 1].Set(Base.Item.Arrow, 10);

        return new CharacterSheet(id)
        {
            Type = CharacterType.Monster,
            EnglishName = "",
            GermanName = "Bandit 2",
            FrenchName = "",
            UnusedBlock = new byte[48],
            Inventory = inventory,
            Age = new CharacterAttribute(),
            Attributes = { Speed = new CharacterAttribute { Current = 30, Max = 99 } },
            Combat = { LifePoints = new CharacterAttribute { Current = 40, Max = 990 } },
            Magic = { SpellPoints = new CharacterAttribute { Current = 15, Max = 990 } },
            Monster = new MonsterData { CombatGfx = Base.MonsterGfx.Skrinn1, WidthPercentage = 100, HeightPercentage = 110, Unk152 = 19 }
        };
    }

    static int ItemAt(byte[] bytes, int slot) => bytes[InventoryOffset + slot * SlotSize + 4] | bytes[InventoryOffset + slot * SlotSize + 5] << 8;

    [Fact]
    public void MonstersWearTheirFirstNineItems()
    {
        var sheet = BuildMonster();
        using var writer = AlbionSerdes.CreateWriter(4096);
        CharacterSheet.Serdes(sheet.Id, sheet, AssetMapping.Global, writer, new MockSpellManager());
        var bytes = writer.GetMemory().ToArray();

        Assert.Equal((int)Base.Item.ShortSword, ItemAt(bytes, 3)); // Neck, head, tail, right hand
        Assert.Equal((int)Base.Item.Shoes, ItemAt(bytes, 8)); // Body, left hand, right finger, feet, left finger
        Assert.Equal((int)Base.Item.Bow, ItemAt(bytes, 9)); // The backpack
        Assert.Equal((int)Base.Item.Arrow, ItemAt(bytes, 32));
        Assert.Equal(1214, bytes.Length);

        using var reader = AlbionSerdes.CreateReader(bytes);
        var loaded = CharacterSheet.Serdes(sheet.Id, null, AssetMapping.Global, reader, new MockSpellManager());
        Assert.Equal(Base.Item.ShortSword, loaded.Inventory.RightHand.Item);
        Assert.Equal(Base.Item.Bow, loaded.Inventory.Slots[0].Item);
        Assert.Equal(10, loaded.Inventory.Slots[(int)ItemSlotId.NormalSlotCount - 1].Amount);
        Assert.Equal(110, loaded.Monster.HeightPercentage);
        Assert.Equal(19, loaded.Monster.Unk152);
    }

    [Fact]
    public void EveryMonsterHasItsOwnSheet()
    {
        var sheet = BuildMonster();
        var clone = sheet.DeepClone(new MockSpellManager());
        Assert.NotSame(sheet, clone);

        clone.Combat.LifePoints.Current = 1;
        clone.Attributes.Speed.Current = 1;
        clone.Inventory.RightHand.Clear();
        Assert.Equal(40, sheet.Combat.LifePoints.Current);
        Assert.Equal(30, sheet.Attributes.Speed.Current);
        Assert.Equal(Base.Item.ShortSword, sheet.Inventory.RightHand.Item);
    }
}
