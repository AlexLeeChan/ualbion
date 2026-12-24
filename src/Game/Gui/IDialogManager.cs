using System;
using UAlbion.Game.Gui.Controls;

namespace UAlbion.Game.Gui;

public interface IDialogManager
{
    /// <summary>Is anything waiting for the player in the active scene?</summary>
    bool HasDialogs { get; }
    T AddDialog<T>(Func<int, T> constructor) where T : ModalDialog;
}