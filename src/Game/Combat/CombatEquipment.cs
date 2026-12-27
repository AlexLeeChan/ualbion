using System;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Combat;

/// <summary>Weapons and ammunition. The rules are the same for the party and for monsters.</summary>
public static class CombatEquipment
{
    static ItemData Load(IReadOnlyItemSlot slot, Func<ItemId, ItemData> getItem)
        => slot == null || slot.Item.Type != AssetType.Item ? null : getItem(slot.Item);

    static bool IsBroken(IReadOnlyItemSlot slot) => (slot.Flags & ItemSlotFlags.Broken) != 0;

    /// <summary>The first thing of a kind that somebody wears.</summary>
    public static ItemData FindWorn(IInventory inventory, ItemType type, Func<ItemId, ItemData> getItem)
        => inventory?.EnumerateBodyParts().Select(x => Load(x, getItem)).FirstOrDefault(x => x?.TypeId == type);

    /// <summary>Whether somebody carries the right ammunition ready for this weapon, not just in his backpack.</summary>
    public static bool IsLoaded(IInventory inventory, ItemData weapon, Func<ItemId, ItemData> getItem)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(weapon);
        return weapon.AmmoType == AmmunitionType.Intrinsic
               || inventory.EnumerateBodyParts().Any(x =>
                   Load(x, getItem) is { TypeId: ItemType.Ammo } ammo
                   && ammo.AmmoType == weapon.AmmoType
                   && !IsBroken(x));
    }

    /// <summary>
    /// What flies when somebody shoots: the ammunition in the left hand, or the weapon itself if it needs none.
    /// Nothing if neither is used up by a shot.
    /// </summary>
    public static (ItemData Projectile, ItemSlotId UsedUp) FindProjectile(IInventory inventory, Func<ItemId, ItemData> getItem)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var weapon = Load(inventory.RightHand, getItem);
        if (weapon == null)
            return (null, ItemSlotId.None);

        var ammo = Load(inventory.LeftHand, getItem);
        if (weapon.AmmoType != AmmunitionType.Intrinsic && ammo != null)
        {
            return ammo.TypeId == ItemType.Ammo && ammo.AmmoType == weapon.AmmoType
                ? (ammo, ItemSlotId.LeftHand)
                : (null, ItemSlotId.None);
        }

        return (weapon, (weapon.Flags & ItemFlags.Unk4) != 0 ? ItemSlotId.RightHand : ItemSlotId.None); // Unk4: destroyed by use
    }

    /// <summary>A shot is replaced from the backpack at once. Returns true if this was the last one.</summary>
    public static bool IsLast(IInventory inventory, ItemSlotId hand)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var item = inventory.GetSlot(hand).Item;
        return !inventory.Slots.Take((int)ItemSlotId.NormalSlotCount).Any(x => x.Item == item);
    }

    /// <summary>Use up one: the one in the hand only when there are no others in the backpack.</summary>
    public static void UseUp(Inventory inventory, ItemSlotId hand)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var slot = inventory.GetSlot(hand);
        var item = slot.Item;
        if (item.IsNone)
            return;

        slot = inventory.Slots.Take((int)ItemSlotId.NormalSlotCount).FirstOrDefault(x => x.Item == item) ?? slot;
        TakeOne(slot);
    }

    public static void TakeOne(ItemSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (slot.Amount <= 1)
            slot.Clear();
        else
            slot.Amount--;
    }

    /// <summary>
    /// A monster without a loaded long-range weapon lets go of what it has in its hand, and takes up the first
    /// weapon in its backpack that it could use right away.
    /// </summary>
    /// <param name="inventory">The things of the monster</param>
    /// <param name="getItem">Loads the data of an item</param>
    /// <param name="drop">Receives what it lets go of</param>
    /// <param name="originalFaults">The original lets go first and looks for another weapon afterwards. The new one
    /// never arrives in the hand, it vanishes together with its ammunition.</param>
    /// <returns>The kind of the new weapon, or none if there isn't any</returns>
    public static ItemType? TakeUpNewWeapon(Inventory inventory, Func<ItemId, ItemData> getItem, Action<ItemSlot> drop, bool originalFaults)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(drop);

        var backpack = inventory.Slots.Take((int)ItemSlotId.NormalSlotCount).Where(x => !x.Item.IsNone && !IsBroken(x)).ToList();
        ItemSlot weaponSlot = null, ammoSlot = null;
        ItemData weapon = null;
        foreach (var slot in backpack)
        {
            var item = Load(slot, getItem);
            if (item?.TypeId is not (ItemType.CloseRangeWeapon or ItemType.LongRangeWeapon))
                continue;

            if (item.TypeId == ItemType.LongRangeWeapon && item.AmmoType != AmmunitionType.Intrinsic)
            {
                ammoSlot = backpack.FirstOrDefault(x => Load(x, getItem) is { TypeId: ItemType.Ammo } ammo && ammo.AmmoType == item.AmmoType);
                if (ammoSlot == null)
                    continue;
            }

            (weaponSlot, weapon) = (slot, item);
            break;
        }

        if ((weapon != null || originalFaults) && !inventory.RightHand.Item.IsNone)
            Move(inventory.RightHand, null, drop);

        if (weapon == null)
            return null;

        if (originalFaults)
        {
            TakeOne(weaponSlot);
            if (ammoSlot != null)
                TakeOne(ammoSlot);
            return weapon.TypeId;
        }

        if (ammoSlot != null)
            Move(ammoSlot, inventory.LeftHand, drop);
        Move(weaponSlot, inventory.RightHand, drop);
        return weapon.TypeId;
    }

    // Move one of them into another place, or drop it
    static void Move(ItemSlot from, ItemSlot to, Action<ItemSlot> drop)
    {
        var one = from.DeepClone();
        one.Amount = 1;
        TakeOne(from);
        if (to == null)
        {
            drop(one);
            return;
        }

        if (!to.Item.IsNone)
            drop(to.DeepClone());
        to.Set(one.Item, 1, one.Flags, one.Charges, one.Enchantment);
    }
}
