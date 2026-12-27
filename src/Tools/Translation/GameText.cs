using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Text;

namespace UAlbion.Tools.Translation;

/// <param name="Key">Kind and numbers, e.g. "map.300.63", "talk.7.12", "system.702"</param>
/// <param name="Part">The file it belongs to</param>
/// <param name="Original">The text in the original language</param>
/// <param name="Context">Who says it, and where</param>
/// <param name="IsUsed">False if nothing in the data refers to it</param>
public record GameText(string Key, string Part, string Original, IReadOnlyList<string> Context, bool IsUsed);

/// <summary>Finds all texts of the game and what can be known about them.</summary>
public class GameTexts
{
    public const string Unused = "99_unused";
    const string NoText = "\0";

    // In the order of the story. The maps of a part are played together
    static readonly (string Name, int[] Maps)[] Parts =
    [
        ("20_toronto", [300, 301, 302, 150, 165, 166]),
        ("21_jirinaar", [111, 123, 112, 110, .. Range(113, 122), 164, 167, 168, 200, 212]),
        ("22_gratogel", [201, 202, .. Range(124, 142), 169]),
        ("23_drinno", [.. Range(143, 149)]),
        ("24_maini_beloveno", [203, 204, 205, 206, 207, 283, .. Range(260, 272)]),
        ("25_kounos_srimalinar", [273, 274, 275, 278, 279, 280, 281, 284, 170, 171, 213, 276, 277, 282]), // Apart, so that two can work side by side
        ("26_umajo", [215, 216, 217, 218, 219, .. Range(230, 242), 248, 249, 250, 251, .. Range(252, 256), 172]),
        ("27_device_maker", [.. Range(243, 247)]),
        ("28_khamulon", [.. Range(154, 162), .. Range(310, 313)]),
        ("29_dji_cantos", [320, 322, 173]),
        ("30_toronto_end", [151, 152, 153, 303, 304, 305, 174]),
        ("31_other_maps", [])
    ];

    static IEnumerable<int> Range(int first, int last) => Enumerable.Range(first, last - first + 1);
    static bool IsTestMap(MapId id) => id.ToString().Contains("TestMap", StringComparison.Ordinal);

    readonly IAssetManager _assets;
    readonly List<GameText> _texts = [];
    readonly Dictionary<string, List<string>> _uses = [];
    readonly Dictionary<int, HashSet<string>> _answers = [];
    readonly Dictionary<int, List<string>> _people = []; // Who has an event set
    readonly HashSet<int> _typedWords = [];

    public IReadOnlyList<GameText> Texts => _texts;

    /// <summary>Who has an answer to a word, by its number</summary>
    public IReadOnlyDictionary<int, HashSet<string>> Answers => _answers;

    /// <summary>Words with an answer that no text puts on the list. The player has to type them after he has read them somewhere</summary>
    public IReadOnlySet<int> TypedWords => _typedWords;

    public GameTexts(IAssetManager assets)
    {
        _assets = assets ?? throw new ArgumentNullException(nameof(assets));
        AddSystemTexts();
        AddNames();
        AddTalksAndMaps();
        AddWords(); // They depend on the texts
    }

    static IEnumerable<AssetId> All(AssetType type) => AssetMapping.Global.EnumerateAssetsOfType(type).OrderBy(x => x.Id);
    static bool HasLetters(string text) => text != null && Plain(text).Any(char.IsLetter);

    /// <summary>What can be read of a text, without its control codes</summary>
    public static string Plain(string text) => string.Concat(Tokeniser.Tokenise(text).Select(x => x.Token switch
    {
        Token.Text => ((string)x.Argument).Replace(Tokeniser.SoftHyphen, '|'), // Between the forms of a word it is no code at all
        Token.NewLine or Token.Block => " ",
        Token.Gender => ((string)x.Argument).Split('|')[0],
        _ => ""
    }));

    void Add(string key, string part, string text, IReadOnlyList<string> context, bool isUsed = true)
    {
        if (HasLetters(text) || Tokeniser.Tokenise(text).Any(x => x.Token == Token.Name))
            _texts.Add(new GameText(key, isUsed ? part : Unused, text, context, isUsed));
    }

    void AddSystemTexts()
    {
        var spells = All(AssetType.Spell).Select(x => _assets.LoadSpell(x)).Where(x => x != null).Select(x => ((AssetId)x.Name).Id).ToHashSet();
        int ui = AssetId.From(Base.UAlbionString.LanguageLabel).Id;
        foreach (var id in All(AssetType.Text))
        {
            var text = _assets.LoadStringRaw((TextId)id);
            var name = id.ToString().Split('.')[^1];
            if (id.Id >= ui)
                Add($"ui.{id.Id - ui}", "02_ui", text, [name]);
            else
                Add($"system.{id.Id}", "01_system", text, [name + (spells.Contains(id.Id) ? " (spell)" : "")], text != "DELETED");
        }

        foreach (var id in All(AssetType.ItemName))
        {
            var item = _assets.LoadItem(new ItemId(AssetType.Item, id.Id));
            Add($"item.{id.Id}", "03_items", _assets.LoadStringRaw((TextId)id), [item?.TypeId.ToString() ?? "?"]);
        }
    }

    void AddWords()
    {
        var sets = All(AssetType.EventSet).Select(x => (x, Set: _assets.LoadEventSet(x))).Where(x => x.Set != null);
        var askers = sets
            .SelectMany(x => x.Set.Events.Select(y => (x.x, y.Event as ActionEvent)))
            .Where(x => x.Item2?.ActionType == ActionType.Word)
            .GroupBy(x => x.Item2.Argument.Id)
            .ToDictionary(x => x.Key, x => x.Select(y => y.x.ToString().Split('.')[^1]).Distinct().ToList());

        foreach (var word in sets
                     .SelectMany(x => x.Set.Events.Select(y => (x.x.Id, y.Event as ActionEvent)))
                     .Where(x => x.Item2?.ActionType == ActionType.Word)
                     .GroupBy(x => x.Item2.Argument.Id, x => x.Id))
            _answers[word.Key] = word.SelectMany(x => _people.GetValueOrDefault(x) ?? []).Select(x => x.Split(" (")[0]).ToHashSet();

        var talks = _texts.Where(x => x.IsUsed && x.Key.Split('.')[0] is "talk" or "map").ToList();
        var marked = talks.SelectMany(x => Tokeniser.Tokenise(x.Original)).Where(x => x.Token == Token.Word).Select(x => ((string)x.Argument).Trim().ToUpperInvariant()).ToHashSet();

        // The spelling in the original decides what is one word, so all of its numbers need the same translation
        foreach (var group in All(AssetType.Word)
                     .Select(x => (x.Id, Text: _assets.LoadStringRaw((TextId)x)?.Trim()))
                     .Where(x => HasLetters(x.Text))
                     .GroupBy(x => x.Text.ToUpperInvariant()))
        {
            var who = group.SelectMany(x => askers.GetValueOrDefault(x.Id) ?? []).Distinct().ToList();
            var context = new List<string> { who.Count == 0 ? "nobody has an answer to it" : $"{who.Count} answers: {string.Join(", ", who.Take(6))}" };
            if (!marked.Contains(group.Key) && group.Any(x => _answers.GetValueOrDefault(x.Id) is { Count: > 0 }))
            {
                _typedWords.UnionWith(group.Select(x => x.Id).Where(x => _answers.GetValueOrDefault(x) is { Count: > 0 }));
                var places = talks.Where(x => Contains(x.Original, group.First().Text)).DistinctBy(x => x.Original).Select(x => x.Key).ToList();
                context.Add($"ONLY TYPED, no text puts it on the list. Give the forms that are in the sentences: {(places.Count == 0 ? "it is in no text" : string.Join(' ', places.Take(12)) + (places.Count > 12 ? $" and {places.Count - 12} more" : ""))}");
            }

            foreach (var (id, _) in group)
                _texts.Add(new GameText($"word.{id}", "04_words", group.First().Text, context, true));
        }
    }

    /// <summary>Is the word in what can be read of a text?</summary>
    public static bool Contains(string text, string word) =>
        System.Text.RegularExpressions.Regex.IsMatch(Plain(text), $@"(?<![\p{{L}}\p{{N}}]){System.Text.RegularExpressions.Regex.Escape(word.Trim())}(?![\p{{L}}\p{{N}}])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    void AddNames()
    {
        foreach (var (type, kind) in new[] { (AssetType.PartySheet, "PartySheet"), (AssetType.NpcSheet, "NpcSheet"), (AssetType.MonsterSheet, "MonsterSheet") })
        {
            foreach (var id in All(type))
            {
                if (_assets.LoadSheet(id) is { } sheet)
                    Add($"name.{kind}.{id.Id}", "05_names", sheet.GetName(Base.Language.English), [$"{sheet.Race} {sheet.Gender} {sheet.PlayerClass}"]);
            }
        }
    }

    void Use(string key, string context)
    {
        if (!_uses.TryGetValue(key, out var list))
            _uses[key] = list = [];
        if (!list.Contains(context) && list.Count < 4)
            list.Add(context);
    }

    static string Short(string text)
    {
        text = Plain(text ?? "").Trim();
        return text.Length > 70 ? text[..67] + "..." : text;
    }

    string NameOf(SheetId id) => id.IsNone || _assets.LoadSheet(id) is not { } sheet ? null : Name(sheet);
    static string Name(CharacterSheet sheet) => sheet.GetName(Base.Language.English) + sheet.Gender switch { Gender.Female => " (f)", _ => "" }; // Czech verbs need it. Not everybody who is a man there really is one

    // Everything that an event refers to in the texts of its own map or conversation
    static IEnumerable<(int Number, string How, SheetId Speaker)> TextsOf(IEvent e)
    {
        const byte none = 255;
        switch (e)
        {
            case TextEvent x when x.SubId != none: yield return (x.SubId, x.Location.ToString(), x.Speaker); break;
            case NpcTextEvent x: yield return (x.TextId, "portrait", x.NpcId); break;
            case PartyMemberTextEvent x: yield return (x.TextId, "portrait", x.MemberId.ToSheet()); break;
            case ActiveMemberTextEvent x: yield return (x.TextId, "portrait of the leader", SheetId.None); break;
            case PromptPlayerEvent x: yield return (x.Argument, "question, yes or no", SheetId.None); break;
            case ILockedInventoryEvent x:
                if (x.OpenedText != none) yield return (x.OpenedText, "it opens", SheetId.None);
                if (x.UnlockedText != none) yield return (x.UnlockedText, "it is unlocked", SheetId.None);
                break;
            case PlaceActionEvent x:
                if (x.SelectorText != none) yield return (x.SelectorText, $"service {x.Type}, question", SheetId.None);
                if (x.BuyText != none) yield return (x.BuyText, $"service {x.Type}, price", SheetId.None);
                if (x.ActionText != none) yield return (x.ActionText, $"service {x.Type}, done", SheetId.None);
                break;
        }
    }

    void Walk(string prefix, IEventNode start, string trigger, SheetId speaker, HashSet<int> scripts)
    {
        var seen = new HashSet<IEventNode>();
        var open = new Stack<IEventNode>([start]);
        while (open.TryPop(out var node))
        {
            if (node == null || !seen.Add(node))
                continue;

            foreach (var (number, how, who) in TextsOf(node.Event))
                Use($"{prefix}.{number}", string.Join(" | ", new[] { NameOf(who.IsNone ? speaker : who), how, trigger }.Where(x => !string.IsNullOrEmpty(x))));

            if (node.Event is DoScriptEvent script)
                UseScript(prefix, script.ScriptId, trigger, scripts);

            if (node is IBranchNode branch)
                open.Push(branch.NextIfFalse);
            open.Push(node.Next);
        }
    }

    void UseScript(string prefix, ScriptId id, string trigger, HashSet<int> scripts)
    {
        if (!scripts.Add(id.Id))
            return;

        foreach (var e in _assets.LoadScript(id) ?? [])
        {
            foreach (var (number, how, who) in TextsOf(e))
                Use($"{prefix}.{number}", string.Join(" | ", new[] { NameOf(who), how, $"scene {id.Id}", trigger }.Where(x => !string.IsNullOrEmpty(x))));
            if (e is DoScriptEvent inner)
                UseScript(prefix, inner.ScriptId, trigger, scripts);
        }
    }

    void AddTalksAndMaps()
    {
        var maps = All(AssetType.Map)
            .Select(x => (MapId)x)
            .Select(x => (Id: x, Map: _assets.LoadMap(x) as BaseMapData))
            .Where(x => x.Map != null)
            .ToDictionary(x => x.Id.Id, x => x.Map);
        var partOfMap = Parts.SelectMany(x => x.Maps, (part, map) => (map, part.Name)).ToDictionary(x => x.map, x => x.Name);
        var reached = FindReachableMaps(maps);
        string PartOf(int map) => !reached.Contains(map) ? Unused : partOfMap.GetValueOrDefault(map, Parts[^1].Name);

        // Who is met where decides about the file of a conversation. The parts are in order
        var partOfSet = new Dictionary<int, string>();
        var people = _people;
        var firstMap = new Dictionary<int, int>(); // Where the owner of a set is met first
        void Meet(SheetId id, string part, string place)
        {
            if (_assets.LoadSheet(id) is not { } sheet)
                return;

            var who = Name(sheet) + (place == null ? "" : $" ({place})");
            MeetSet(sheet.EventSetId, part, who);
            MeetSet(sheet.WordSetId, part, who);
        }

        void MeetSet(EventSetId set, string part, string who)
        {
            if (set.IsNone)
                return;

            if (!partOfSet.TryGetValue(set.Id, out var old) || string.CompareOrdinal(part, old) < 0)
                partOfSet[set.Id] = part;
            if (!people.TryGetValue(set.Id, out var list))
                people[set.Id] = list = [];
            if (!list.Contains(who))
                list.Add(who);
        }

        // These are asked wherever the party is
        foreach (var set in new EventSetId[] { Base.EventSet.InventoryItems, Base.EventSet.SpellsUnused, Base.EventSet.FestivalTime })
            MeetSet(set, "11_everywhere", set.ToString());

        foreach (var id in All(AssetType.PartySheet))
            Meet(id, "10_party", null);

        var order = Parts.SelectMany(x => x.Maps).Concat(maps.Keys).Distinct().Where(maps.ContainsKey).ToList(); // Of the story
        foreach (var number in order.Where(x => PartOf(x) != Unused))
        {
            var map = maps[number];
            var before = partOfSet.Keys.ToHashSet();
            var place = map.Id.ToString().Split('.')[^1];
            foreach (var npc in map.Npcs)
            {
                if (npc.Id.Type == AssetType.NpcSheet)
                    Meet(npc.Id, PartOf(number), place);
                else if (npc.Id.Type == AssetType.EventSet)
                    MeetSet(npc.Id, PartOf(number), place);
            }

            foreach (var e in map.Events.Select(x => x.Event))
                Change(e, PartOf(number), place);

            foreach (var set in partOfSet.Keys.Where(x => !before.Contains(x)))
                firstMap[set] = number;
            foreach (var e in map.Events.Select(x => x.Event).OfType<StartDialogueEvent>())
                Meet(e.NpcId, PartOf(number), place);
        }

        // Somebody can get something new to talk about
        void Change(IEvent e, string part, string place)
        {
            if (e is ChangeEventSetEvent { EventSet: var set })
                MeetSet(set, part, place);
            if (e is ChangeWordSetEvent { WordSet: var words })
                MeetSet(words, part, place);
        }

        foreach (var id in All(AssetType.EventSet).Where(x => partOfSet.ContainsKey(x.Id)).ToList())
            foreach (var node in _assets.LoadEventSet(id)?.Events ?? [])
                Change(node.Event, partOfSet[id.Id], id.ToString());

        // In the order of the story: those who are met on a map, then the map itself
        void AddTalks(IEnumerable<AssetId> ids)
        {
            foreach (var id in ids)
                AddTalk(id, partOfSet.GetValueOrDefault(id.Id), people.GetValueOrDefault(id.Id) ?? []);
        }

        AddTalks(All(AssetType.EventSet).Where(x => !firstMap.ContainsKey(x.Id)));
        foreach (var number in order)
        {
            AddTalks(All(AssetType.EventSet).Where(x => firstMap.TryGetValue(x.Id, out var map) && map == number));
            AddMap(maps[number], PartOf(number));
        }
    }

    HashSet<int> FindReachableMaps(Dictionary<int, BaseMapData> maps)
    {
        // Conversations and scenes can lead somewhere as well
        var elsewhere = All(AssetType.EventSet).SelectMany(x => _assets.LoadEventSet(x)?.Events.Select(y => y.Event) ?? [])
            .Concat(All(AssetType.Script).SelectMany(x => _assets.LoadScript(x) ?? []))
            .OfType<TeleportEvent>()
            .Where(x => !x.MapId.IsNone && !IsTestMap(x.MapId));

        var reached = new HashSet<int>();
        var open = new Stack<int>([300, .. elsewhere.Select(x => x.MapId.Id)]);
        while (open.TryPop(out var id))
        {
            if (!maps.TryGetValue(id, out var map) || !reached.Add(id))
                continue;

            foreach (var target in map.Events.Select(x => x.Event).OfType<TeleportEvent>().Where(x => !x.MapId.IsNone && !IsTestMap(x.MapId)))
                open.Push(target.MapId.Id);
        }

        return reached;
    }

    void AddTalk(EventSetId id, string part, List<string> people)
    {
        var prefix = $"talk.{id.Id}";
        var texts = _assets.LoadStringSet(id.ToEventText(), null);
        if (texts == null)
            return;

        string Text(int number) => texts.GetString(new StringId(id.ToEventText(), (ushort)number));
        if (_assets.LoadEventSet(id) is { } set)
        {
            foreach (var chain in set.Chains.Where(x => x < set.Events.Count))
            {
                var node = set.Events[chain];
                var trigger = node.Event is not ActionEvent action ? node.Event.ToString() : action.ActionType switch
                {
                    ActionType.Word => $"asked about \"{_assets.LoadStringRaw((TextId)action.Argument)}\"",
                    ActionType.DialogueLine => $"after \"{Short(Block(Text(action.Argument.Id), action.Block))}\"",
                    ActionType.AskAboutItem => $"asked about the thing {action.Argument}",
                    ActionType.StartDialogue => "beginning",
                    ActionType.FinishDialogue => "end",
                    _ => action.ActionType.ToString()
                };
                Walk(prefix, node, trigger, SheetId.None, []);
            }
        }

        var who = people.Count == 0 ? id.ToString() : string.Join(", ", people.Take(5));
        for (int i = 0; i < texts.Count; i++)
        {
            var text = Text(i) ?? NoText;
            var uses = _uses.GetValueOrDefault($"{prefix}.{i}");
            if (uses == null && i == 0 && Tokeniser.Tokenise(text).Any(x => x.Token == Token.Block && x.Argument is 0))
                uses = ["asked about the profession"];

            Add($"{prefix}.{i}", part ?? Unused, text, [who, .. uses ?? []], uses != null && part != null);
        }
    }

    static string Block(string text, int number)
    {
        int block = -1;
        return string.Concat(Tokeniser.Tokenise(text).Select(x =>
        {
            if (x.Token == Token.Block) block = (int)x.Argument;
            return block == number && x.Token == Token.Text ? (string)x.Argument : "";
        }));
    }

    void AddMap(BaseMapData map, string part)
    {
        var prefix = string.Create(CultureInfo.InvariantCulture, $"map.{map.Id.Id}");
        var texts = _assets.LoadStringSet(map.Id.ToMapText(), null);
        if (texts == null)
            return;

        var walked = new HashSet<IEventNode>();
        var zones = new List<MapEventZone>();
        foreach (var type in Enum.GetValues<TriggerTypes>())
        {
            zones.Clear();
            map.GetZonesOfType(zones, type);
            foreach (var zone in zones.Where(x => x.Node != null && walked.Add(x.Node)))
                Walk(prefix, zone.Node, zone.Global ? zone.Trigger.ToString() : $"{zone.Trigger} {zone.X},{zone.Y}", SheetId.None, []);
        }

        foreach (var npc in map.Npcs.Where(x => !x.IsUnused))
        {
            if (npc.Id.Type == AssetType.MapTextIndex)
                Use($"{prefix}.{npc.Id.Id}", $"somebody says it who has no name | {npc.SpriteOrGroup}");
            if (npc.Node != null && walked.Add(npc.Node))
                Walk(prefix, npc.Node, "met", npc.Id.Type == AssetType.NpcSheet ? npc.Id : SheetId.None, []);
        }

        foreach (var node in map.Chains.Where(x => x < map.Events.Count).Select(x => map.Events[x]).Where(walked.Add))
            Walk(prefix, node, "chain", SheetId.None, []);

        if (map is MapData3D)
            Use($"{prefix}.0", "notes on the automap");

        var place = map.Id.ToString().Split('.')[^1];
        for (int i = 0; i < texts.Count; i++)
        {
            var uses = _uses.GetValueOrDefault($"{prefix}.{i}");
            Add($"{prefix}.{i}", part, texts.GetString(new StringId(map.Id.ToMapText(), (ushort)i)), [place, .. uses ?? []], uses != null && part != Unused);
        }
    }
}
