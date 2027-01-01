using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SerdesNet;
using UAlbion.Api;
using UAlbion.Config;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Containers;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Formats.Assets.Save;

public class SavedGame
{
    public const int MaxPartySize = 6;
    public const int CombatRows = 5;
    public const int CombatRowsForParty = 2;
    public const int CombatRowsForMobs = CombatRows - CombatRowsForParty;
    public const int CombatColumns = 6;
    const int MapCount = 512; // TODO
    const int SwitchCount = 1024; // 0x80 bytes
    const int ChestCount = 999; // 7D bytes
    const int DoorCount = 999; // 7D bytes
    const int NpcCountPerMap = 96; // total 49152 = 0x1800 bytes
    const int ChainCountPerMap = 250; // total 128000 = 0x3e80 bytes
    const int AutomapMarkerCount = 256; // = 0x20 bytes

    // #pragma warning disable CA1823 // Avoid unused private fields
    // const int Unk5Count = 1500; // Words? = 0xBC bytes
    // const int Unk6Count = 1500; // Words? = 0xBC bytes
    // const int Unk8Count = 1500; // ? = 0xBC bytes
    // #pragma warning restore CA1823 // Avoid unused private fields

    public static readonly DateTime Epoch = new(2230, 9, 8, 0, 0, 0); // Albion's lore start date (was a placeholder 2200-01-01)

    public string Name { get; set; }
    public uint Version { get; set; } = 138; // Original save format version; loader asserts on it
    public TimeSpan ElapsedTime { get; set; }
    public MapId MapId { get; set; }
    public MapId MapIdForNpcs { get; set; }
    public ushort PartyX { get; set; }
    public ushort PartyY { get; set; }
    public Direction PartyDirection { get; set; }

    public IDictionary<SheetId, CharacterSheet> Sheets { get; } = new Dictionary<SheetId, CharacterSheet>();
    public IDictionary<AssetId, Inventory> Inventories { get; } = new Dictionary<AssetId, Inventory>(); // TODO: Change to InventoryId?
    public IDictionary<AutomapId, byte[]> Automaps { get; } = new Dictionary<AutomapId, byte[]>();

    readonly FlagSet _switches = new(SwitchCount);
    readonly FlagSet _unlockedChests = new(ChestCount);
    readonly FlagSet _unlockedDoors = new(DoorCount);
    readonly FlagSet _removedNpcs = new(MapCount, NpcCountPerMap);
    readonly FlagSet _disabledChains = new(MapCount, ChainCountPerMap);
    readonly FlagSet _automapMarkersFound = new(AutomapMarkerCount);
    readonly TickerSet _tickers = [];

    public IDictionary<TickerId, byte> Tickers => _tickers;
    public bool GetSwitch(SwitchId flag) => _switches.GetFlag(flag.Id);
    public void SetSwitch(SwitchId flag, bool value) => _switches.SetFlag(flag.Id, value);

    // The goto-point (automap marker) visited bits — the original's switch type 7,
    // indexed by AutomapInfo.MarkerId and set by stepping on the marker's tile
    // (MAIN.EXE fcn.0005c10a). Gates the automap goto glyphs and the Teleporter
    // spell's destination list. Serialized at save offset 0x5972 (256 bits).
    public bool IsAutomapMarkerFound(int markerId)
        => markerId >= 0 && markerId < AutomapMarkerCount && _automapMarkersFound.GetFlag(markerId);

    public void SetAutomapMarkerFound(int markerId, bool value)
    {
        if (markerId >= 0 && markerId < AutomapMarkerCount)
            _automapMarkersFound.SetFlag(markerId, value);
    }

    // --- Spells that last for hours ---
    // Pairs of hours and strength in percent. The first is the light for the whole party. Then three for each person, in the
    // order of the numbers of the people and not of the party: attack (nothing in the game uses it), protection and magic
    // resistance.
    const int ActiveSpellTypes = 3;
    const int ActiveSpellPeople = 12;

    static int ActiveSpellIndex(int person, int type) => 2 + (person - 1) * ActiveSpellTypes * 2 + type * 2;
    static bool HasActiveSpells(int person, int type) => person is >= 1 and <= ActiveSpellPeople && type is >= 0 and < ActiveSpellTypes;

    /// <summary>Percent of an active-spell entry, gated on remaining hours (fcn.000606b5).</summary>
    public int GetActiveSpellPct(int person, int type)
    {
        if (!HasActiveSpells(person, type))
            return 0;
        int i = ActiveSpellIndex(person, type);
        return ActiveSpells[i] != 0 ? ActiveSpells[i + 1] : 0;
    }

    /// <summary>Remaining duration (game hours) of an active-spell entry (0 = inactive).</summary>
    public int GetActiveSpellHours(int person, int type) => HasActiveSpells(person, type) ? ActiveSpells[ActiveSpellIndex(person, type)] : 0;

    /// <summary>Add an entry — only when EMPTY (fcn.000607da: active entries are not refreshed).</summary>
    public bool TryAddActiveSpell(int person, int type, ushort hours, ushort pct)
    {
        if (!HasActiveSpells(person, type) || hours == 0)
            return false;
        int i = ActiveSpellIndex(person, type);
        if (ActiveSpells[i] != 0)
            return false;
        ActiveSpells[i] = hours;
        ActiveSpells[i + 1] = pct;
        return true;
    }

    /// <summary>The Light spell's ambient entry percent (ActiveSpells[0..1]), gated on remaining hours.</summary>
    public int GetAmbientLightPct() => ActiveSpells[0] != 0 ? ActiveSpells[1] : 0;

    /// <summary>
    /// Merge a Light cast into the ambient entry (RE 5C fcn.0006085d → fcn.00060898):
    /// empty → {hours, pct}; active → hours += h, pct = max(pct, p) — unlike member
    /// entries, the ambient entry ACCUMULATES duration on re-cast.
    /// </summary>
    public void AddAmbientLight(ushort hours, ushort pct)
    {
        if (hours == 0)
            return;
        if (ActiveSpells[0] == 0)
        {
            ActiveSpells[0] = hours;
            ActiveSpells[1] = pct;
        }
        else
        {
            ActiveSpells[0] = (ushort)Math.Min(ushort.MaxValue, ActiveSpells[0] + hours);
            ActiveSpells[1] = Math.Max(ActiveSpells[1], pct);
        }
    }

    /// <summary>
    /// Hourly decay (fcn.000605ed → fcn.00060670, run from the game-hour tick): every
    /// entry's hour count decrements; the percent zeroes at expiry. Covers the ambient
    /// (light) entry at [0..1] and those of all people.
    /// </summary>
    public void TickActiveSpells()
    {
        for (int i = 0; i + 1 < ActiveSpells.Length; i += 2)
        {
            if (ActiveSpells[i] == 0)
                continue;
            if (--ActiveSpells[i] == 0)
                ActiveSpells[i + 1] = 0;
        }
    }
    public bool IsNpcDisabled(MapId mapId, int npcNumber)
    {
        if (mapId.IsNone)
            mapId = MapId;

        return npcNumber is < 0 or >= NpcCountPerMap
               || mapId.Id is < 1 or > MapCount
               || _removedNpcs.GetFlag(mapId, npcNumber);
    }

    public void SetNpcDisabled(MapId mapId, int npcNumber, bool isDisabled)
    {
        if (mapId.IsNone)
            mapId = MapId;

        if (npcNumber is < 0 or >= NpcCountPerMap)
            return;

        if (mapId.Id is < 1 or > MapCount)
            return;

        _removedNpcs.SetFlag(mapId, npcNumber, isDisabled);
    }

    public bool IsChainDisabled(MapId mapId, int chainNumber)
    {
        if (mapId.IsNone)
            mapId = MapId;

        return chainNumber is < 0 or >= ChainCountPerMap
               || mapId.Id is < 1 or > MapCount
               || _disabledChains.GetFlag(mapId, chainNumber);
    }

    public void SetChainDisabled(MapId mapId, int chainNumber, bool isDisabled)
    {
        if (mapId.IsNone)
            mapId = MapId;

        if (chainNumber is < 0 or >= ChainCountPerMap)
            return;

        if (mapId.Id is < 1 or > MapCount)
            return;

        _disabledChains.SetFlag(mapId, chainNumber, isDisabled);
    }

    public IEnumerable<(int Map, int Number)> AbsentPeople => _removedNpcs.MapFlags;
    public IEnumerable<(int Map, int Number)> DisabledChains => _disabledChains.MapFlags;
    public void SetMapFlags(IEnumerable<(int Map, int Number)> absentPeople, IEnumerable<(int Map, int Number)> disabledChains)
    {
        _removedNpcs.SetMapFlags(absentPeople);
        _disabledChains.SetMapFlags(disabledChains);
    }

    public bool IsChestOpen(ChestId id) => id.Id is < 0 or >= ChestCount || _unlockedChests.GetFlag(id.Id);
    public bool IsDoorOpen(DoorId id) => id.Id is < 0 or >= DoorCount || _unlockedDoors.GetFlag(id.Id);
    public void SetChestOpen(ChestId id, bool value)
    {
        if (id.Id is < 0 or >= ChestCount) return; // STATE-07: was DoorCount (copy-paste from SetDoorOpen)
        _unlockedChests.SetFlag(id.Id, value);
    }
    public void SetDoorOpen(DoorId id, bool value)
    {
        if (id.Id is < 0 or >= DoorCount) return;
        _unlockedDoors.SetFlag(id.Id, value);
    }

    // Fixed-size blobs must default to their on-disk sizes: a SavedGame built in memory
    // (new game) writes these directly, and a short/null array silently desyncs every
    // section after it (the loader then misreads the file). Loaded saves overwrite them.
    public ushort Unk0 { get; set; }
    public uint MagicNumber { get; set; } = 0x25051971; // Expected by the loader's sanity assert
    public uint Unk9 { get; set; }
    const int ActiveSpellCount = 2 + ActiveSpellPeople * ActiveSpellTypes * 2;
    public ushort[] ActiveSpells { get; set; } = new ushort[ActiveSpellCount];
    public byte[] WalkingOrder { get; set; } = new byte[MaxPartySize]; // Places in the status bar (1-6), 0 = nobody
    public View3DState View3D { get; set; } = new();
    public ushort MonsterMoveDelay { get; set; }
    public ushort UnkC2 { get; set; }

    /// <summary>The light of the current map. Events can make it differ from what the map itself says.</summary>
    public MapLightingMode Light { get; set; }
    public SongId SongId { get; set; } // The music of the current map
    public ushort TickOfDay { get; set; } // 48 per hour
    public ushort SubTick { get; set; } // 1600 for each of them

    const long LengthOfSubTick = 75 * TimeSpan.TicksPerSecond / 1600;

    /// <summary>How far the current one of the 48 steps of an hour is. The people on the map go on from there after loading</summary>
    public void SaveExactTime()
    {
        long subTicks = ElapsedTime.Ticks % TimeSpan.TicksPerDay / LengthOfSubTick;
        (TickOfDay, SubTick) = ((ushort)(subTicks / 1600), (ushort)(subTicks % 1600));
    }

    // Hours and minutes stand in the file as well. The original takes the minute in which the step has begun, we the current one.
    // When they don't agree, they count
    static TimeSpan FindExactTime(TimeSpan minute, ushort tickOfDay, ushort subTick)
    {
        static TimeSpan floor(TimeSpan x) => new(x.Ticks - x.Ticks % TimeSpan.TicksPerMinute);
        var step = TimeSpan.FromDays(minute.Days) + new TimeSpan(tickOfDay * 1600L * LengthOfSubTick);
        var exact = step + new TimeSpan(Math.Min(subTick, (ushort)1599) * LengthOfSubTick);
        minute = floor(minute);
        return minute == floor(step) || minute == floor(exact) ? exact : minute;
    }

    /// <summary>The original has never used this, but it keeps it when a game is loaded and saved again</summary>
    public byte[] UnkCC { get; set; } = BuildReserve();

    /// <summary>
    /// The format of our saved games: how they differ from those of the original. It is written into the reserve after our name, and a program that doesn't
    /// know the number doesn't load the game. Whoever changes the meaning of anything in the file raises it and adds a repair for the older ones.
    /// 1: the flags of people and event chains are at the place of their map, see MapFlagRepair
    /// 2: the spells that somebody knows are counted from 1, see SpellNumberRepair
    /// 3: where the events of a field have changed, it is the number of the first event, see ChainChangeRepair
    /// </summary>
    public const int CurrentMark = 3;

    static ReadOnlySpan<byte> MarkName => "AlbionHD "u8;
    static byte[] BuildReserve()
    {
        var result = new byte[200];
        WriteMark(result, CurrentMark);
        return result;
    }

    static void WriteMark(byte[] reserve, int mark)
    {
        MarkName.CopyTo(reserve);
        var digits = reserve.AsSpan(MarkName.Length, MostDigits);
        digits.Clear();
        System.Text.Encoding.ASCII.GetBytes(mark.ToString(System.Globalization.CultureInfo.InvariantCulture)).CopyTo(digits);
    }

    /// <summary>0 = from the original, or from a version of ours before December 24, 2026</summary>
    public int Mark
    {
        get => GetMark(UnkCC);
        set
        {
            if (value > 0)
                WriteMark(UnkCC, value);
            else
                UnkCC.AsSpan(0, MarkName.Length + MostDigits).Clear();
        }
    }

    const int MostDigits = 3;
    const int ReserveOffset = 0xcc; // From the date on

    static int GetMark(ReadOnlySpan<byte> reserve)
    {
        int mark = 0;
        if (reserve.StartsWith(MarkName))
            foreach (var digit in reserve.Slice(MarkName.Length, MostDigits))
            {
                if (digit is < (byte)'0' or > (byte)'9')
                    break;
                mark = mark * 10 + digit - '0';
            }

        return mark;
    }

    /// <summary>The mark of a file, without reading what may be in a format that nobody here knows. 0 if there is none</summary>
    public static int ReadMark(Stream file)
    {
        ArgumentNullException.ThrowIfNull(file);
        Span<byte> bytes = stackalloc byte[MarkName.Length + MostDigits];
        if (file.ReadAtLeast(bytes[..2], 2, false) < 2)
            return 0;

        file.Position = 4 + (bytes[0] | bytes[1] << 8) + 8 + ReserveOffset; // Length of the name, name, magic number and version
        return file.ReadAtLeast(bytes, bytes.Length, false) == bytes.Length ? GetMark(bytes) : 0;
    }

    /// <summary>
    /// Until December 2026 we wrote the flags of people and event chains to the place of the next map. Saved games without
    /// a mark are either from those versions or from the original, see MapFlagRepair.
    /// </summary>
    public bool IsFlagPlaceKnown
    {
        get => Mark > 0;
        set => Mark = value ? CurrentMark : 0;
    }

    /// <summary>
    /// Place of the leader in the status bar (1-6). The original always has one, so when this is zero the save was
    /// written by a version of this program that didn't know about the fields between WalkingOrder and ActiveMember.
    /// </summary>
    public ushort ActiveMember { get; set; }
    public int Unk1A2 { get; set; }
    public ActiveItems ActiveItems { get; set; }
    public ushort HoursSinceResting { get; set; }
    public byte[] CombatPositions { get; private set; } = new byte[MaxPartySize];
    public MiscState Misc { get; private set; } = new();
    public byte[] Unknown5B8C { get; set; } = new byte[0x2C];
    public NpcState[] Npcs { get; } = new NpcState[NpcCountPerMap];
    public const int MaxSounds = 64;
    public SavedSound[] Sounds { get; private set; } = new SavedSound[MaxSounds];
    public MapChangeCollection PermanentMapChanges { get; private set; } = [];
    public MapChangeCollection TemporaryMapChanges { get; private set; } = [];
    HashSet<VisitedEvent> _visitedSet = [];
    List<VisitedEvent> _visitedEvents = [];
    public IReadOnlyList<VisitedEvent> VisitedEvents => _visitedEvents;
    public IList<PartyMemberId> ActiveMembers { get; private set; } = new PartyMemberId[MaxPartySize];

    /// <summary>
    /// The original leaves the places of people who left the party empty, whereas we close up. Everything that is
    /// stored by place has to move along.
    /// </summary>
    public void CloseGapsInParty()
    {
        int target = 0;
        ushort leader = 0;
        for (int i = 0; i < MaxPartySize; i++)
        {
            if (ActiveMembers[i].IsNone)
                continue;

            if (ActiveMember == i + 1)
                leader = (ushort)(target + 1);

            if (target != i)
            {
                ActiveMembers[target] = ActiveMembers[i];
                ActiveMembers[i] = PartyMemberId.None;
                CombatPositions[target] = CombatPositions[i];
                CombatPositions[i] = 0;
            }

            target++;
        }

        ActiveMember = leader;
    }

    const uint ExpectedMagicNumber = 0x25051971; // Must be someone's birthday

    /// <summary>What a list of saved games tells about one of them, without reading all of it. The time is null if this is no saved game</summary>
    public static (string Name, TimeSpan? ElapsedTime) ReadHeader(ISerdes s)
    {
        var name = GetName(s);
        if (s.UInt32(nameof(MagicNumber), 0) != ExpectedMagicNumber)
            return (name, null);

        s.UInt32(nameof(Version), 0);
        s.UInt32(nameof(Unk9), 0);
        int days = s.UInt16("Days", 0), hours = s.UInt16("Hours", 0), minutes = s.UInt16("Minutes", 0);
        return (name, new TimeSpan(days, hours, minutes, 0));
    }

    /// <summary>Where the party is, without reading all of it. None if this is no saved game</summary>
    public static MapId ReadMap(ISerdes s) => ReadHeader(s).ElapsedTime == null ? MapId.None : MapId.SerdesU16(nameof(MapId), MapId.None, AssetMapping.Global, s);

    public static string GetName(ISerdes s)
    {
        ArgumentNullException.ThrowIfNull(s);
        ushort nameLength = s.UInt16("NameLength", 0);
        if (nameLength > 1024) // Damaged
            return null;

        s.UInt16(nameof(Unk0), 0);
        return SavedGameName.FromBytes(s.Bytes(nameof(Name), null, nameLength));
    }

    // npcMapType: the gfx type to (de)serialize NPC sprites with. SAVE passes the live map's type
    // so 3D NPCs serialize as ObjectGroup (an AssetId — NOT a SpriteId, which would throw). LOAD
    // leaves it TwoD; the real type is applied at map load (NpcManager2D / DungeonMap re-key).
    public static SavedGame Serdes(SavedGame save, AssetMapping mapping, ISerdes s, ISpellManager spellManager, MapType npcMapType = MapType.TwoD)
    {
        ArgumentNullException.ThrowIfNull(s);
        save ??= new SavedGame();

        var name = SavedGameName.ToBytes(save.Name);
        ushort nameLength = s.UInt16("NameLength", (ushort)name.Length);
        save.Unk0 = s.UInt16(nameof(Unk0), save.Unk0);
        save.Name = SavedGameName.FromBytes(s.Bytes(nameof(Name), name, nameLength));

        save.MagicNumber = s.UInt32(nameof(MagicNumber), save.MagicNumber);
        ApiUtil.Assert(save.MagicNumber == ExpectedMagicNumber, $"Magic number was expected to be 0x{ExpectedMagicNumber:x} but it was 0x{save.MagicNumber:x}");
        save.Version = s.UInt32(nameof(Version), save.Version);
        ApiUtil.Assert(save.Version == 138, $"Expected save version to be 138, but it was {save.Version}");

        // ------------------------------
        // ---- START OF GAME HEADER ----
        // ------------------------------
        var headerOffset = s.Offset;

        // Comments with hex values after this point are relative to headerOffset
        // (i.e. a watch on "s.Offset - headerOffset" should match the comments while stepping through)
        save.Unk9 = s.UInt32(nameof(Unk9), save.Unk9); // 0
        ushort days = s.UInt16("Days", (ushort)save.ElapsedTime.TotalDays);  // 4
        ushort hours = s.UInt16("Hours", (ushort)save.ElapsedTime.Hours);    // 6
        ushort minutes = s.UInt16("Minutes", (ushort)save.ElapsedTime.Minutes); // 8
        save.ElapsedTime = new TimeSpan(days, hours, minutes, save.ElapsedTime.Seconds, save.ElapsedTime.Milliseconds);
        save.MapId = MapId.SerdesU16(nameof(MapId), save.MapId, mapping, s);      // A
        save.MapIdForNpcs = save.MapId;
        save.PartyX = s.UInt16(nameof(PartyX), save.PartyX);   // C
        save.PartyY = s.UInt16(nameof(PartyY), save.PartyY);   // E
        save.PartyDirection = s.EnumU8(nameof(PartyDirection), save.PartyDirection); // 10
        s.Pad(1); // High byte of the direction

        save.ActiveSpells = (ushort[])s.List( // [0] = Light spell hours, [1] = Light spell %
            nameof(ActiveSpells),
            save.ActiveSpells,
            ActiveSpellCount,
            (_, x, s2) => s2.UInt16(null, x),
            n => new ushort[n]); // 12

        save.WalkingOrder = s.Bytes(nameof(WalkingOrder), save.WalkingOrder, MaxPartySize); // A6
        save.View3D = s.Object(nameof(View3D), save.View3D, View3DState.Serdes); // AC
        save.MonsterMoveDelay = s.UInt16(nameof(MonsterMoveDelay), save.MonsterMoveDelay); // C0
        save.UnkC2 = s.UInt16(nameof(UnkC2), save.UnkC2); // C2
        save.Light = s.EnumU16(nameof(Light), save.Light); // C4
        save.SongId = SongId.SerdesU16(nameof(SongId), save.SongId, mapping, s); // C6
        save.TickOfDay = s.UInt16(nameof(TickOfDay), save.TickOfDay); // C8
        save.SubTick = s.UInt16(nameof(SubTick), save.SubTick); // CA
        if (s.IsReading())
            save.ElapsedTime = FindExactTime(save.ElapsedTime, save.TickOfDay, save.SubTick);
        save.UnkCC = s.Bytes(nameof(UnkCC), save.UnkCC, 200); // CC
        save.ActiveMember = s.UInt16(nameof(ActiveMember), save.ActiveMember); // 194

        save.ActiveMembers = s.List( // 196
            nameof(ActiveMembers),
            save.ActiveMembers,
            MaxPartySize,
            (name, _, s2) =>
            {
                var value = PartyMemberId.SerdesU8(null, save.ActiveMembers[name.N], mapping, s);
                s2.Pad(1);
                return value;
            });

        save.Unk1A2 = s.Int32(nameof(Unk1A2), save.Unk1A2); // 1A2
        save.ActiveItems = s.EnumU32(nameof(ActiveItems), save.ActiveItems); // 1A6
        save.HoursSinceResting = s.UInt16(nameof(HoursSinceResting), save.HoursSinceResting); // 1AA
        save.CombatPositions = s.Bytes(nameof(CombatPositions), save.CombatPositions, MaxPartySize); // 1AC

        save.Misc = s.Object(nameof(Misc), save.Misc, MiscState.Serdes); // 1B2
        save._switches.Serdes("Switches", s); // 272

        // save._unk5Flags.Serdes("Unk5Flags", s);
        // save._unk6Flags.Serdes("Unk6Flags", s);
        // save._unk8Flags.Serdes("Unk8Flags", s);

        // TODO: KnownWord flag dictionaries. Known 3D automap info markers? Battle positions?
        save._disabledChains.Serdes("DisabledChains", s); // 2f2
        save._removedNpcs.Serdes("RemovedNpcs", s); // 2f2 + 3e80 = 4172
        save._automapMarkersFound.Serdes("AutomapMarkers", s); // 5972
        save._unlockedChests.Serdes("UnlockedChests", s); // 5992
        save._unlockedDoors.Serdes("UnlockedDoors", s); // 5A0F
        s.Object(nameof(Tickers), save._tickers, TickerSet.Serdes); // 5A8C

        // ----------------------------
        // ---- END OF GAME HEADER ----
        // ----------------------------

        ApiUtil.Assert(s.Offset - headerOffset == 0x5b8c, $"Expected header to be 0x5b8c bytes, but it was {s.Offset - headerOffset:x}");
        save.Unknown5B8C = s.Bytes(nameof(Unknown5B8C), save.Unknown5B8C, 0x2C);
        // The save stores each NPC's sprite as a raw, type-agnostic INDEX (the original engine
        // picks small/large/object gfx from the loaded MAP, not the save). On SAVE the caller
        // passes the live map's type so the write uses the matching serdes (critically, 3D →
        // ObjectGroup via AssetId, since SpriteId can't represent ObjectGroup and would throw).
        // On LOAD the type defaults to TwoD and is corrected at map load (NpcManager2D / DungeonMap
        // re-key — all identity-mapped, so the raw index is preserved either way).
        var mapType = npcMapType;
        s.ListWithContext(nameof(save.Npcs), save.Npcs, (mapType, mapping), NpcCountPerMap, NpcState.Serdes); // 5bb8

        save.Sounds = (SavedSound[])s.List(nameof(Sounds), save.Sounds, MaxSounds, SavedSound.Serdes, n => new SavedSound[n]); // 8bb8

        // Temp + permanent map changes plus visited event details
        SerdesPermanentMapChanges(save, mapping, s);
        SerdesTemporaryMapChanges(save, mapping, s);
        SerdesVisitEventIds(save, mapping, s);

        // Embedded XLDs
        SerdesPartyCharacters(save, mapping, spellManager, s);
        SerdesAutomaps(save, mapping, s);
        SerdesChests(save, mapping, s);
        SerdesMerchants(save, mapping, s);
        SerdesNpcCharacters(save, mapping, spellManager, s);
        s.Pad("Padding", 4);

        // TODO: Save additional sheets & inventories from mods.

        return save;
    }

    static void SerdesPartyCharacters(SavedGame save, AssetMapping mapping, ISpellManager spellManager, ISerdes s)
    {
        var partyIds = save.Sheets.Keys.Where(x => x.Type == AssetType.PartySheet).Select(x => x.Id).ToList();
        partyIds.Add(199); // Force extra XLD length fields to be written for empty objects to preserve compat with original game.
        partyIds.Add(299);

        // s.Object($"XldPartyCharacter.0");
        var context = (save, mapping, spellManager);
        XldContainer.Serdes(XldCategory.PartyCharacter, 1, 99, context, s, SerdesPartyCharacter, partyIds);
        XldContainer.Serdes(XldCategory.PartyCharacter, 100, 199, context, s, SerdesPartyCharacter, partyIds);
        XldContainer.Serdes(XldCategory.PartyCharacter, 200, 299, context, s, SerdesPartyCharacter, partyIds);
    }

    static void SerdesNpcCharacters(SavedGame save, AssetMapping mapping, ISpellManager spellManager, ISerdes s)
    {
        var npcIds = save.Sheets.Keys.Select(x => x.Id).ToList(); // TODO: Allow extension somehow
        npcIds.Add(299);
        var context = (save, mapping, spellManager);
        XldContainer.Serdes(XldCategory.NpcCharacter, 1, 99, context, s, SerdesNpcCharacter, npcIds);
        XldContainer.Serdes(XldCategory.NpcCharacter, 100, 199, context, s, SerdesNpcCharacter, npcIds);
        XldContainer.Serdes(XldCategory.NpcCharacter, 200, 299, context, s, SerdesNpcCharacter, npcIds);
    }

    static void SerdesAutomaps(SavedGame save, AssetMapping mapping, ISerdes s)
    {
        var automapIds = save.Automaps.Keys.Select(x => x.Id).ToList(); // TODO: Allow extension somehow
        automapIds.Add(199);
        automapIds.Add(399);

        var context = (save, mapping);
        XldContainer.Serdes(XldCategory.Automap, 100, 199, context, s, SerdesAutomap, automapIds);
        XldContainer.Serdes(XldCategory.Automap, 200, 299, context, s, SerdesAutomap, automapIds);
        XldContainer.Serdes(XldCategory.Automap, 300, 399, context, s, SerdesAutomap, automapIds);
    }

    static void SerdesChests(SavedGame save, AssetMapping mapping, ISerdes s)
    {
        var chestIds = save.Inventories.Keys.Where(x => x.Type == AssetType.Chest).Select(x => x.Id).ToList(); // TODO: Allow extension somehow
        chestIds.Add(199);
        chestIds.Add(599);

        var context = (save, mapping);
        XldContainer.Serdes(XldCategory.Chest, 1, 99, context, s, SerdesChest, chestIds);
        XldContainer.Serdes(XldCategory.Chest, 100, 199, context, s, SerdesChest, chestIds);
        XldContainer.Serdes(XldCategory.Chest, 200, 299, context, s, SerdesChest, chestIds);
        XldContainer.Serdes(XldCategory.Chest, 500, 599, context, s, SerdesChest, chestIds);
    }

    static void SerdesMerchants(SavedGame save, AssetMapping mapping, ISerdes s)
    {
        var merchantIds = save.Inventories.Keys.Where(x => x.Type == AssetType.Merchant).Select(x => x.Id).ToList(); // TODO: Allow extension somehow
        merchantIds.Add(199);
        merchantIds.Add(299);

        var context = (save, mapping);
        XldContainer.Serdes(XldCategory.Merchant, 1, 99, context, s, SerdesMerchant, merchantIds);
        XldContainer.Serdes(XldCategory.Merchant, 100, 199, context, s, SerdesMerchant, merchantIds);
        XldContainer.Serdes(XldCategory.Merchant, 200, 299, context, s, SerdesMerchant, merchantIds);
    }

    /// <summary>
    /// The original writes how large its piece of memory is and how many entries of it are in use. Behind them there is rubbish. Seen in a game that was
    /// saved in DOSBox: 575 entries, and room for 607
    /// </summary>
    /// <returns>How many bytes come after the entries</returns>
    static int GetUnused(uint size, ref ushort count, int sizeOfEntry)
    {
        int room = (int)Math.Max(size, 2) - 2;
        if (count * sizeOfEntry > room)
        {
            ApiUtil.Assert($"{count} entries of {sizeOfEntry} bytes don't fit into {room} bytes");
            count = (ushort)(room / sizeOfEntry);
        }

        return room - count * sizeOfEntry;
    }

    static void SkipUnused(ISerdes s, int bytes)
    {
        if (bytes > 0)
            s.Bytes(null, null, bytes);
    }

    static void SerdesPermanentMapChanges(SavedGame save, AssetMapping mapping, ISerdes s)
    {
        uint permChangesSize = s.UInt32("PermanentMapChanges_Size", (uint)(save.PermanentMapChanges.Count * MapChange.SizeOnDisk + 2)); // 9478
        ushort permChangesCount = s.UInt16("PermanentMapChanges_Count", (ushort)save.PermanentMapChanges.Count); // 947c
        int unused = GetUnused(permChangesSize, ref permChangesCount, MapChange.SizeOnDisk);

        save.PermanentMapChanges = (MapChangeCollection)s.ListWithContext( // 947e
            nameof(PermanentMapChanges),
            save.PermanentMapChanges,
            mapping,
            permChangesCount,
            MapChange.Serdes,
            _ => (MapChangeCollection)[]);
        SkipUnused(s, unused);
    }

    static void SerdesTemporaryMapChanges(SavedGame save, AssetMapping mapping, ISerdes s)
    {
        uint tempChangesSize = s.UInt32("TemporaryMapChanges_Size", (uint)(save.TemporaryMapChanges.Count * MapChange.SizeOnDisk + 2));
        ushort tempChangesCount = s.UInt16("TemporaryMapChanges_Count", (ushort)save.TemporaryMapChanges.Count);

        int unused = GetUnused(tempChangesSize, ref tempChangesCount, MapChange.SizeOnDisk);

        save.TemporaryMapChanges = (MapChangeCollection)s.ListWithContext(
            nameof(TemporaryMapChanges),
            save.TemporaryMapChanges,
            mapping,
            tempChangesCount,
            MapChange.Serdes,
            _ => (MapChangeCollection)[]);
        SkipUnused(s, unused);
    }

    static void SerdesVisitEventIds(SavedGame save, AssetMapping mapping, ISerdes s)
    {
        uint visitedEventsSize = s.UInt32("VisitedEvents_Size", (uint)(save.VisitedEvents.Count * VisitedEvent.SizeOnDisk + 2));
        ushort visitedEventsCount = s.UInt16("VisitedEvents_Count", (ushort)save.VisitedEvents.Count);

        int unused = GetUnused(visitedEventsSize, ref visitedEventsCount, VisitedEvent.SizeOnDisk);

        save._visitedEvents =
            (List<VisitedEvent>)s.ListWithContext(
                nameof(VisitedEvents),
                save._visitedEvents,
                mapping,
                visitedEventsCount,
                VisitedEvent.Serdes);
        SkipUnused(s, unused);
        save._visitedSet = [.. save._visitedEvents];
    }

    static void SerdesPartyCharacter(int i, int size, (SavedGame save, AssetMapping mapping, ISpellManager spellManager) context, ISerdes serdes)
    {
        if (i > 0xff)
            return;

        var id = SheetId.FromDisk(AssetType.PartySheet, i, context.mapping);
        CharacterSheet existing = null;
        if (size > 0 || context.save.Sheets.TryGetValue(id, out existing))
            context.save.Sheets[id] = CharacterSheet.Serdes(id, existing, context.mapping, serdes, context.spellManager);
    }

    static void SerdesNpcCharacter(int i, int size, (SavedGame save, AssetMapping mapping, ISpellManager spellManager) context, ISerdes serdes)
    {
        if (i > 0xff)
            return;

        var id = SheetId.FromDisk(AssetType.NpcSheet, i, context.mapping);
        CharacterSheet existing = null;
        if (serdes.IsReading() || context.save.Sheets.TryGetValue(id, out existing))
            context.save.Sheets[id] = CharacterSheet.Serdes(id, existing, context.mapping, serdes, context.spellManager);
    }

    static void SerdesAutomap(int i, int size, (SavedGame, AssetMapping) context, ISerdes serdes)
    {
        var save = context.Item1;
        var mapping = context.Item2;
        var key = AutomapId.FromDisk(i, mapping);
        if (save.Automaps.TryGetValue(key, out _))
            serdes.Bytes(null, save.Automaps[key], save.Automaps[key].Length);
        else if (serdes.IsReading())
            save.Automaps[key] = serdes.Bytes(null, null, size);
    }

    static void SerdesChest(int i, int size, (SavedGame, AssetMapping) context, ISerdes serdes)
    {
        var save = context.Item1;
        var mapping = context.Item2;
        var key = ChestId.FromDisk(i, mapping);
        Inventory existing = null;

        if (serdes.IsReading() || save.Inventories.TryGetValue(key, out existing))
            save.Inventories[key] = Inventory.SerdesChest(i, existing, mapping, serdes);
    }

    static void SerdesMerchant(int i, int size, (SavedGame, AssetMapping) context, ISerdes serdes)
    {
        if (i > 0xff)
            return;

        var save = context.Item1;
        var mapping = context.Item2;
        var key = MerchantId.FromDisk(i, mapping);
        Inventory existing = null;

        if (serdes.IsReading() || save.Inventories.TryGetValue(key, out existing))
            save.Inventories[key] = Inventory.SerdesMerchant(i, existing, mapping, serdes);
    }

    public bool IsEventUsed(VisitedEvent visited) => _visitedSet.Contains(visited);
    public void UseEvent(VisitedEvent visited)
    {
        ArgumentNullException.ThrowIfNull(visited);
        if (_visitedSet.Add(visited))
            _visitedEvents.Add(visited);
    }
}
