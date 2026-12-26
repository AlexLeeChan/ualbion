using System.Collections.Generic;
using Veldrid.Sdl2;

namespace UAlbion.Game.Veldrid.Input;

/// <summary>
/// Any key ends a film, when it is released: so the press and the release belong to it, and nothing behind it gets a part of them. Not those that mean something else:
/// F1 to F12, whatever is pressed together with Ctrl, Alt or the Windows key, and those that are for the computer and not for us (Print Screen, volume, locks and so on)
/// </summary>
public class FilmKeys
{
    readonly HashSet<Key> _pressed = []; // During this film
    readonly HashSet<Key> _held = []; // During any, and not yet released

    static bool Counts(Key key) => key is
        >= Key.A and <= Key.Z or >= Key.Num1 and <= Key.Num9 or Key.Num0 or >= Key.Keypad1 and <= Key.Keypad9 or Key.Keypad0
        or Key.Up or Key.Down or Key.Left or Key.Right or Key.Return or Key.Escape or Key.Space or Key.Tab or Key.Backspace
        or Key.Insert or Key.Delete or Key.PageUp or Key.PageDown or Key.Home or Key.End
        or Key.KeypadDivide or Key.KeypadMultiply or Key.KeypadMinus or Key.KeypadPlus or Key.KeypadPeriod or Key.KeypadDecimal or Key.KeypadEnter
        or Key.Minus or Key.Equals or Key.LeftBracket or Key.RightBracket or Key.Semicolon or Key.Apostrophe or Key.Comma or Key.Period or Key.Slash
        or Key.Backslash or Key.NonUsBackslash or Key.NonUsHash or Key.Grave;

    const ModifierKeys Others = ModifierKeys.LeftControl | ModifierKeys.RightControl | ModifierKeys.LeftAlt | ModifierKeys.RightAlt | ModifierKeys.LeftGui | ModifierKeys.RightGui;

    /// <summary>Another film: a key that was pressed before has nothing to do with it</summary>
    public void Begin() => _pressed.Clear();

    /// <summary>True if the key is for the film, and for nothing else until it is released</summary>
    public bool Press(KeyEvent e)
    {
        if (!Counts(e.Physical) || (e.Modifiers & Others) != 0)
            return false;

        if (!e.Repeat) // It was held already
        {
            _pressed.Add(e.Physical);
            _held.Add(e.Physical);
        }

        return true;
    }

    /// <summary>True if this ends the film</summary>
    public bool Release(Key key)
    {
        _held.Remove(key);
        return _pressed.Remove(key);
    }

    /// <summary>Pressed during a film that has ended meanwhile. Nobody shall begin to walk because of it</summary>
    public bool IsHeld(Key key) => _held.Contains(key);
}
