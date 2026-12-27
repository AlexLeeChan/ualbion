using System;
using UAlbion.Game.Gui.Controls;

namespace UAlbion.Game.Gui;

public interface IDialogManager
{
    /// <summary>Is anything waiting for the player in the active scene?</summary>
    bool HasDialogs { get; }
    /// <summary>Is there no other window above this one?</summary>
    bool IsOnTop(IDialog dialog);
    T AddDialog<T>(Func<int, T> constructor) where T : ModalDialog;
}