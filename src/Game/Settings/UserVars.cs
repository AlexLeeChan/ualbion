using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Settings;

#pragma warning disable CA1034 // Nested types should not be visible
#pragma warning disable CA1724 // Type names should not match namespaces
namespace UAlbion.Game.Settings;

public class UserVars
{
    UserVars() { }
    public static VarLibrary Library { get; } = new();
    public static UserVars Instance { get; } = new();

    public DebugVars Debug { get; } = new();
    public class DebugVars
    {
        public CustomVar<DebugFlags, int> DebugFlags { get; } = new(Library, "User.Debug.Flags", 0, x => (int)x, x => (DebugFlags)x, j => j.GetInt32());

        // Playthrough Test Cockpit combat toggles (in-memory only — not persisted to disk).
        public BoolVar GodMode { get; } = new(Library, "User.Debug.GodMode", false);
        public BoolVar OneShotKill { get; } = new(Library, "User.Debug.OneShotKill", false);

        /// <summary>
        /// Known faults of the original are repaired. This brings them back to compare the rules with the original program. It is in no menu, and
        /// never in the file with the settings (see <see cref="SettingsManager"/>). It goes away with its branches after the last comparison.
        /// </summary>
        public BoolVar OriginalFaults { get; } = new(Library, "User.Debug.OriginalFaults", false);
    }

    public AudioVars Audio { get; } = new();
    public class AudioVars
    {
        public IntVar FxVolume { get; } = new(Library, "User.Audio.FxVolume", 127); // Both as loud as possible, as in the original
        public IntVar MusicVolume { get; } = new(Library, "User.Audio.MusicVolume", 127);

    }

    public GameplayVars Gameplay { get; } = new();
    public class GameplayVars
    {
        public StringVar Language { get; } = new(Library, "User.Gameplay.Language", Base.Language.English);
        public IntVar CombatDelay { get; } = new(Library, "User.Gameplay.Combat.MessageDelay", 3); // In 1/20 s. As quick as the original on a fast PC

        /// <summary>
        /// 1 to 5. More light and sparks in the blinding spells and in the thunderstorm, nothing else: the original only made them easier for slow PCs
        /// </summary>
        public IntVar MapSize { get; } = new(Library, "User.Gameplay.MapSize", (int)Entities.MapSize.Medium); // Of 2D maps
        public IntVar PeopleSize { get; } = new(Library, "User.Gameplay.PeopleSize", (int)Entities.PeopleSize.Larger); // Of the figures there
        public IntVar TurnSpeed { get; } = new(Library, "User.Gameplay.TurnSpeed", (int)Entities.Map3D.TurnSpeed.Normal); // Of the party in 3D
        public IntVar CombatDetail { get; } = new(Library, "User.Gameplay.Combat.Detail", 3);

        /// <summary>Only counts if there are HD pictures. Read by HdGraphics, which exchanges them</summary>
        public BoolVar HdGraphics { get; } = new(Library, "User.Gameplay.HdGraphics", true);
        /// <summary>
        /// HD pictures on a map with another palette than they were painted with: the colours of the original there, softly enlarged. False: the former rule, with coloured speckles.
        /// Counts from the next map on. In no menu
        /// </summary>
        public BoolVar HdMapColours { get; } = new(Library, "User.Gameplay.HdMapColours", true);

        /// <summary>
        /// How much memory the program may have, in MB, so that F11 works at once: the HD pictures and those of the original stay, of this map and of as many former ones as
        /// there is room for. The HD pictures of all other maps are read beside the game, as long as there is room as well. The same on the graphics card, but never more than half
        /// of it, or 3 GB. 0: nothing is kept and nothing is read in advance. -1: a quarter of the memory of the PC, at most 6 GB. In no menu
        /// </summary>
        public IntVar HdMemory { get; } = new(Library, "User.Gameplay.HdMemory", -1);
        public BoolVar UseMouseLook { get; } = new(Library, "User.Gameplay.UseMouseLook", false);

        public CustomVar<List<string>, string> ActiveMods { get; } = new(
            Library,
            "User.Gameplay.ActiveMods",
            ["Albion", "English", "Czech"], // With the corrections of the English edition, and with Czech among the languages of the options
            x => string.Join(",", x),
            x => (x ?? "").Split(',').ToList(),
            j => j.GetString());

    }

    public PathVars Path { get; } = new();
    public class PathVars
    {
        public StringVar Albion { get; } = new(Library, "User.Path.ALBION", "ALBION");
        public StringVar Saves { get; } = new(Library, "User.Path.SAVE", "$(ALBION)/SAVES");
    }
}
#pragma warning restore CA1724 // Type names should not match namespaces
#pragma warning restore CA1034 // Nested types should not be visible