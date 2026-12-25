using System;
using Veldrid.Sdl2;

namespace UAlbion.Game.Veldrid.Input;

public struct KeyBinding : IEquatable<KeyBinding>
{
    public Key Key { get; }
    public ModifierKeys Modifiers { get; }
    public KeyBinding(Key key, ModifierKeys modifiers) { Key = key; Modifiers = Simplify(modifiers); }

    // The right ones are as good as the left ones. The lock keys and the keys of Windows don't matter
    static ModifierKeys Simplify(ModifierKeys modifiers)
    {
        var result = ModifierKeys.None;
        if ((modifiers & (ModifierKeys.LeftShift | ModifierKeys.RightShift)) != 0) result |= ModifierKeys.LeftShift;
        if ((modifiers & (ModifierKeys.LeftControl | ModifierKeys.RightControl)) != 0) result |= ModifierKeys.LeftControl;
        if ((modifiers & (ModifierKeys.LeftAlt | ModifierKeys.RightAlt)) != 0) result |= ModifierKeys.LeftAlt;
        return result;
    }

    public bool Equals(KeyBinding other) { return Key == other.Key && Modifiers == other.Modifiers; }
    public override bool Equals(object obj) { return obj is KeyBinding other && Equals(other); }
    public static bool operator ==(KeyBinding left, KeyBinding right) => left.Equals(right);
    public static bool operator !=(KeyBinding left, KeyBinding right) => !(left == right);
    public override int GetHashCode() { unchecked { return ((int)Key * 397) ^ (int)Modifiers; } }
    public override string ToString() => $"{Modifiers} + {Key}";
}
