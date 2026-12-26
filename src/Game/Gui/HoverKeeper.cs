using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui;

/// <summary>
/// Things are bought, taken, drunk and swapped while the pointer stands still, and windows go away under it. The name and the price that it shows would be those of
/// before, until the player moves away and comes back.
/// The same line also tells why something wasn't possible. That has nothing to do with the pointer and stays until something else is written there
/// </summary>
public class HoverKeeper : GameComponent
{
    IText _shown;
    bool _isOfPointer;
    bool _isGolden; // The pointer, over something that can be taken

    public HoverKeeper()
    {
        On<HoverTextEvent>(e =>
        {
            _shown = e.Source;
            _isOfPointer = TryResolve<ISelectionManager>()?.IsTellingHover == true;
            if (_shown == null && !_isOfPointer) // Windows empty the line when they close. What the pointer is on may have something to tell all the same
                Raise(new HoverAgainEvent());
        });

        // Also comes with every change of a person, and of what is in the hand
        On<InventoryChangedEvent>(_ => Raise(new HoverAgainEvent()));
        On<LanguageChangedEvent>(_ => Raise(new HoverAgainEvent()));
        On<SetCursorEvent>(e => _isGolden = e.CursorId == Base.CoreGfx.CursorSelected);
        On<HoverLostEvent>(_ =>
        {
            Forget();
            Raise(new HoverAgainEvent());
            if (_isGolden)
                Raise(new SetCursorEvent(TryResolve<IInventoryManager>()?.ItemInHand.Item.IsNone == false ? Base.CoreGfx.CursorSmall : Base.CoreGfx.Cursor));
            _isGolden = false;
        });
        // A reason belongs to the screen where it was given
        On<SetSceneEvent>(_ => Clear());
        On<HoverRefreshEvent>(e =>
        {
            Forget();
            e.IsRefused = _shown != null;
        });
    }

    void Forget()
    {
        if (_isOfPointer)
            Clear();
    }

    void Clear()
    {
        if (_shown == null)
            return;

        Raise(new HoverTextEvent(null));
        _shown = null; // Nobody is told what he has said himself
    }
}
