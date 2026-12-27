using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;

namespace UAlbion.Game.Gui.Inventory;

public class InventoryChestPane : UiElement
{
    const int InventoryWidth = 6;
    const int InventoryHeight = 4;

    readonly ChestId _id;
    readonly bool _isJunkPile;
    bool _wasSeen;
    readonly UiSpriteElement _background;
    readonly LogicalInventorySlot _gold;
    readonly LogicalInventorySlot _food;

    public InventoryChestPane(ChestId id, bool isJunkPile = false)
    {
        On<InventoryChangedEvent>(e =>
        {
            if (e.Id != new InventoryId(_id))
                return;

            UpdateBackground();
        });

        _id = id;
        _isJunkPile = isJunkPile;
        _background = new UiSpriteElement(Base.Picture.OpenChestWithGold);

        var backgroundStack = new FixedPositionStacker();
        backgroundStack.Add(_background, 0, 0);
        AttachChild(backgroundStack);

        var slotSpans = new IUiElement[InventoryHeight];
        for (int j = 0; j < InventoryHeight; j++)
        {
            var slotsInRow = new IUiElement[InventoryWidth];
            for (int i = 0; i < InventoryWidth; i++)
            {
                int index = j * InventoryWidth + i;
                slotsInRow[i] = new LogicalInventorySlot(new InventorySlotId(_id, (ItemSlotId)((int)ItemSlotId.Slot0 + index))) { IsJunkPile = isJunkPile };
            }
            slotSpans[j] = new HorizontalStacker(slotsInRow);
        }

        var slotStack = new VerticalStacker(slotSpans);
        var slotHalfFrame = new ButtonFrame(slotStack) {Theme = ButtonTheme.InventoryOuterFrame, Padding = -1 };
        _gold = new LogicalInventorySlot(new InventorySlotId(_id, ItemSlotId.Gold)) { IsJunkPile = isJunkPile };
        _food = new LogicalInventorySlot(new InventorySlotId(_id, ItemSlotId.Rations)) { IsJunkPile = isJunkPile };

        var takeAllButton =
            new Button(
                (UiElement)new UiTextBuilder(TextId.From(Base.UAlbionString.TakeAll)).Center()
            ).OnClick(() => Raise(new InventoryTakeAllEvent(new InventoryId(_id))));

        var header = new Header(Base.SystemText.Chest_Chest);
        var moneyAndFoodStack = new HorizontalStacker(_gold, takeAllButton, _food);

        var stack = new VerticalStacker(
            header,
            slotHalfFrame,
            new Spacing(0, 78),
            moneyAndFoodStack
        ) { Greedy = false };

        AttachChild(stack);
    }

    void UpdateBackground()
    {
        var inv = Resolve<IGameState>().GetInventory(new InventoryId(_id));
        _background.Id = _isJunkPile ? Base.Picture.LootPile : inv == null || inv.IsEmpty
            ? Base.Picture.OpenChest 
            : Base.Picture.OpenChestWithGold;
    }

    protected override void Subscribed()
    {
        UpdateBackground();
        if (!_isJunkPile || _wasSeen)
            return;

        // In a junk pile there is only a place for money and food when there is some at first
        _wasSeen = true;
        var inv = Resolve<IGameState>().GetInventory(new InventoryId(_id));
        _gold.IsActive = inv?.Gold.Amount > 0;
        _food.IsActive = inv?.Rations.Amount > 0;
    }
}