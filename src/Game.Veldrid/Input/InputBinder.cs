using System;
using System.Collections.Generic;
using System.Linq;
using Veldrid.Sdl2;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Input;

namespace UAlbion.Game.Veldrid.Input;

public class InputBinder : GameServiceComponent<IInputBinder>, IInputBinder
{
    sealed class BindingSet : Dictionary<InputMode, IDictionary<KeyBinding, string>> { }

    readonly BindingSet _bindings = new();
    readonly HashSet<Key> _pressedKeys = [];
    readonly Dictionary<Key, string> _begun = []; // What a key did when it was pressed
    readonly FilmKeys _filmKeys = new();
    MapId _mapId = Base.Map.TestMapIskai;

    public bool IsAltPressed => _pressedKeys.Contains(Key.LeftAlt) || _pressedKeys.Contains(Key.RightAlt);
    public bool IsCtrlPressed => _pressedKeys.Contains(Key.LeftControl) || _pressedKeys.Contains(Key.RightControl);
    public bool IsShiftPressed => _pressedKeys.Contains(Key.LeftShift) || _pressedKeys.Contains(Key.RightShift);

    public InputBinder()
    {
        On<KeyboardInputEvent>(OnKeyboard);
        On<RebindInputEvent>(_ => Rebind());
        On<LoadMapEvent>(e => _mapId = e.MapId);
        On<PushInputModeEvent>(e =>
        {
            if (e.Mode == InputMode.Film)
                _filmKeys.Begin();
        });
        On<AssetUpdatedEvent>(e =>
        {
            if (e.Id == AssetId.From(Base.Special.InputConfig))
                Rebind();
        });
    }

    protected override void Subscribed() => Rebind();

    void Rebind()
    {
        var config = Assets.LoadInputConfig();
        if (config == null)
            throw new InvalidOperationException("Input config could not be loaded");

        _bindings.Clear();

        foreach (var rawMode in config.Bindings)
        {
            if (!_bindings.ContainsKey(rawMode.Key))
                _bindings.Add(rawMode.Key, new Dictionary<KeyBinding, string>());

            var mode = _bindings[rawMode.Key];
            foreach (var rawBinding in rawMode.Value)
            {
                var parts = rawBinding.Key.Split('+').Select(x => x.Trim().ToUpperInvariant()).ToArray();
                Key key = Key.Unknown;
                var modifiers = ModifierKeys.None;
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i == parts.Length - 1)
                    {
                        key = int.TryParse(parts[i], out var numeric)
                            ? KeyHelper.KeyForDigit(numeric)
                            : Enum.Parse<Key>(parts[i], true);
                    }
                    else
                    {
                        if (!Enum.TryParse(parts[i], true, out ModifierKeys modifier))
                        {
                            modifier = parts[i].ToUpperInvariant() switch
                            {
                                "SHIFT" => ModifierKeys.LeftShift,
                                "ALT" => ModifierKeys.LeftAlt,
                                "CTRL" or "CONTROL" => ModifierKeys.LeftControl,
                                "WIN" or "GUI" => ModifierKeys.LeftGui,
                                _ => modifier
                            };
                        }

                        modifiers |= modifier;
                    }
                }

                if (key != Key.Unknown)
                    mode[new KeyBinding(key, modifiers)] = rawBinding.Value;
            }
        }
    }

    public IEnumerable<(InputMode, IEnumerable<(string, string)>)> Bindings
    {
        get
        {
            foreach (var mode in _bindings)
                yield return (mode.Key, mode.Value.Select(x => (x.Key.ToString(), x.Value)));
        }
    }

    ModifierKeys Modifiers
    {
        get
        {
            ModifierKeys m = ModifierKeys.None;
            if (IsShiftPressed) m |= ModifierKeys.LeftShift;
            if (IsCtrlPressed) m |= ModifierKeys.LeftControl;
            if (IsAltPressed) m |= ModifierKeys.LeftAlt;
            return m;
        }
    }

    static bool IsModifier(Key key) =>
        key switch
        {
            Key.LeftControl or Key.RightControl
            or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt
            or Key.LeftGui or Key.RightGui => true,
            _ => false
        };

    /// <summary>
    /// Whoever types a text wants letters, and with AltGr (Ctrl + Alt) there are many: on a Czech keyboard AltGr+1 is a tilde. Only Alt+Enter and Alt+F4 are
    /// for the window and not for the text
    /// </summary>
    internal static bool IsForWindow(Key key, ModifierKeys modifiers) =>
        key is Key.Return or Key.KeypadEnter or Key.F4 && (modifiers & Alt) != 0 && (modifiers & Ctrl) == 0; // The two conditions count for all three keys

    static readonly string[] Steps = ["scroll_window ", "e:mag ", "delete_digit", "party_look_3d ", "update ", "debug_step"];
    static bool IsStep(string action) => Array.Exists(Steps, x => action.StartsWith(x, StringComparison.Ordinal));

    const ModifierKeys Alt = ModifierKeys.LeftAlt | ModifierKeys.RightAlt;
    const ModifierKeys Ctrl = ModifierKeys.LeftControl | ModifierKeys.RightControl;

    string FindAction(InputMode mode, Key key, ModifierKeys modifiers)
    {
        var binding = new KeyBinding(key, modifiers);
        if (_bindings[mode].TryGetValue(binding, out var action) || _bindings[InputMode.Global].TryGetValue(binding, out action))
            return action.Trim();

        // On many keyboards, e.g. Czech and German ones, the right Alt is AltGr, and Windows reports it as Ctrl + Alt
        const ModifierKeys altGr = ModifierKeys.RightAlt | ModifierKeys.LeftControl;
        return (modifiers & altGr) == altGr ? FindAction(mode, key, modifiers & ~ModifierKeys.LeftControl) : null;
    }

    void OnKeyboard(KeyboardInputEvent e)
    {
        var inputManager = Resolve<IInputManager>();

        // e.KeyEvents is IReadOnlyList, so using foreach will allocate an enumerator
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < e.KeyEvents.Count; index++)
        {
            var keyEvent = e.KeyEvents[index];
            if (!keyEvent.Down)
            {
                _pressedKeys.Remove(keyEvent.Physical);
                if (_filmKeys.Release(keyEvent.Physical) && inputManager.InputMode == InputMode.Film)
                    Raise(new SkipFilmEvent());
                continue;
            }

            _pressedKeys.Add(keyEvent.Physical);

            if (IsModifier(keyEvent.Physical))
                continue;

            if (inputManager.InputMode == InputMode.Film && _filmKeys.Press(keyEvent))
            {
                _begun[keyEvent.Physical] = null; // If the film ends by itself meanwhile, the repeats mean nothing
                continue;
            }

            if (inputManager.InputMode == InputMode.TextEntry && !IsForWindow(keyEvent.Physical, keyEvent.Modifiers))
                continue;

            var mode = _bindings.ContainsKey(inputManager.InputMode) ? inputManager.InputMode : InputMode.Global;
            if (FindAction(mode, keyEvent.Physical, keyEvent.Modifiers) is not { } action)
                continue;

            if (action.StartsWith('+')) // Continuous actions are handled later
                continue;

            // Whoever holds a key a little longer wants one thing: the full screen, and not back and forth many times per second. The text closed, and not the main menu
            // as well. Only what goes step by step is repeated, as long as the key still means the same
            if (!keyEvent.Repeat)
                _begun[keyEvent.Physical] = action;
            else if (!IsStep(action) || _begun.GetValueOrDefault(keyEvent.Physical) != action || new KeyBinding(keyEvent.Physical, keyEvent.Modifiers).Modifiers != ModifierKeys.None)
                continue;

            if (action == "!loadprevmap")
            {
                _mapId = MapId.FromUInt32(_mapId.ToUInt32() - 1);
                Raise(new LoadMapEvent(_mapId));
                continue;
            }

            if (action == "!loadnextmap")
            {
                _mapId = MapId.FromUInt32(_mapId.ToUInt32() + 1);
                Raise(new LoadMapEvent(_mapId));
                continue;
            }

            var actionEvent = Event.Parse(action, out var error);
            Raise(actionEvent ?? new LogEvent(LogLevel.Error, $"The action \"{action}\" could not be parsed: {error}"));
        }

        if (inputManager.InputMode == InputMode.TextEntry)
            return;

        // Handle continuous bindings
        foreach (var key in _pressedKeys)
        {
            if (_filmKeys.IsHeld(key))
                continue;

            var mode = _bindings.ContainsKey(inputManager.InputMode) ? inputManager.InputMode : InputMode.Global;
            if (FindAction(mode, key, Modifiers) is not { } action || !action.StartsWith('+'))
                continue;

            var actionEvent = Event.Parse(action[1..], out _);
            if (actionEvent != null)
                Raise(actionEvent);
        }
    }

    /*
    void OnUpdate(FastClockEvent fastClockEvent)
    {
        // TODO: Re-emit any held events
    }

    public bool GetKey(Key key) { return CurrentlyPressedKeys.Contains(key); }
    public bool GetKeyDown(Key key) { return NewKeysThisFrame.Contains(key); }
    public bool GetMouseButton(MouseButton button) { return CurrentlyPressedMouseButtons.Contains(button); }
    public bool GetMouseButtonDown(MouseButton button) { return NewMouseButtonsThisFrame.Contains(button); }
    */
}
