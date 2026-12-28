using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

public class ConversationTopicWindow : ModalDialog
{
    /// <summary>The player typed something that isn't in the dictionary.</summary>
    public static readonly WordId UnknownWord = new(AssetType.Word, 0xfffe);

    const int RowHeight = 13;
    const int MaxRows = 11; // More don't fit on the screen together with the button, and a talk can bring thirty words
    const int ScrollBarWidth = 6;
    readonly List<(WordId Id, WordStatus Status)> _currentWords = [];
    AlbionTaskCore<IReadOnlyList<WordId>> _source;
    int _first;
    int _version;

    public ConversationTopicWindow(int depth) : base(DialogPositioning.Center, depth)
    {
        // TODO: Keyboard support
        On<UiRightClickEvent>(e =>
        {
            e.Propagating = false;
            OnWordsSelected([]);
        });

        OnDismiss(() => OnWordsSelected([]));
        OnQueryAsync<EnterWordEvent, WordId>(async _ => await PromptForWord() is [var word, ..] ? word : WordId.None);
        On<RespondEvent>(e =>
        {
            // TXT-01: Option is 1-based. The old guard mixed it with the 0-based Count, making
            // the last word unselectable and crashing on `respond 0` (index -1).
            if (e.Option < 1 || e.Option > _currentWords.Count)
                return;

            OnWordsSelected([_currentWords[e.Option - 1].Id]);
        });

        On<ScrollWindowEvent>(e => Scroll(e.Lines + e.Pages * MaxRows));
        On<UiScrollEvent>(e =>
        {
            e.Propagating = false;
            Scroll(-Math.Sign(e.Delta));
        });
    }

    /// <summary>What the partner makes of something that was typed: one word or several. Without it the best one in the dictionary counts</summary>
    public Func<string, IReadOnlyList<WordId>> Understand { get; init; }

    void OnWordsSelected(IReadOnlyList<WordId> words)
    {
        IsActive = false;

        var source = _source;
        _source = null;
        source?.SetResult(words);
    }

    /// <summary>One word of the list, those that somebody can have meant who typed one, <see cref="UnknownWord"/>, or nothing</summary>
    public AlbionTask<IReadOnlyList<WordId>> GetWords(IDictionary<WordId, WordStatus> words)
    {
        if (_source != null)
            throw new InvalidOperationException("Tried to get a word while another request was in progress");

        RemoveAllChildren();
        IsActive = true;
        _source = new AlbionTaskCore<IReadOnlyList<WordId>>("ConversationTopicWindow.GetWords");

        var elements = new List<IUiElement>();
        var lookup = Resolve<IWordLookup>();
        var language = ReadVar(V.User.Gameplay.Language);

        _first = 0;
        _version++;
        _currentWords.Clear();
        _currentWords.AddRange(words
            .GroupBy(x => lookup.GetText(x.Key, language)) // A translation can have one word for several, that is still one entry
            .Select(x => x.MinBy(y => y.Value))
            .OrderBy(x => x.Value)
            .ThenBy(x => lookup.GetText(x.Key, language), GetComparer(language))
            .Select(x => (x.Key, x.Value)));

        if (_currentWords.Count > 0)
        {
            int count = Math.Min(MaxRows, _currentWords.Count);
            IUiElement list = new VerticalStacker(Enumerable.Range(0, count).Select(BuildRow).ToArray());
            if (_currentWords.Count > MaxRows)
            {
                // As wide as the longest one, whatever can be seen of them
                var texts = Resolve<ITextManager>();
                int width = _currentWords.Max(x => (int)texts.Measure(new TextBlock(lookup.GetShownText(x.Id))).X) + 4;
                list = new HorizontalStacker(
                    new FixedSize(width, count * RowHeight, list),
                    new Spacing(2, 0),
                    new VerticalStacker(
                        new Button("<") { Typematic = true }.OnClick(() => Scroll(-1)),
                        new FixedSize(ScrollBarWidth, count * RowHeight - 26, new ScrollBar(
                            CommonColor.BlueGrey4,
                            ScrollBarWidth,
                            () => (_first, _currentWords.Count, MaxRows)) { Scroll = x => Scroll(x - _first) }),
                        new Button(">") { Typematic = true }.OnClick(() => Scroll(1))));
            }

            elements.Add(new GroupingFrame(list));
            elements.Add(new Spacing(0, 3));
        }

        elements.Add(new Button(Base.SystemText.MsgBox_EnterWord).OnClick(() =>
        {
            var task = PromptForWord();
            task.OnCompleted(() => OnWordsSelected(task.GetResult()));
        }));

        AttachChild(new DialogFrame(new Padding(new VerticalStacker(elements), 3)) { Background = DialogFrameBackgroundStyle.MainMenuPattern });

        return _source.Task;
    }

    void Scroll(int rows)
    {
        int first = Math.Clamp(_first + rows, 0, Math.Max(0, _currentWords.Count - MaxRows));
        if (first == _first)
            return;

        _first = first;
        _version++;
    }

    IUiElement BuildRow(int row)
    {
        var lookup = Resolve<IWordLookup>();
        var text = new DynamicText(() =>
        {
            var (id, status) = _currentWords[_first + row];
            return [new TextBlock(lookup.GetShownText(id))
            {
                ArrangementFlags = TextArrangementFlags.NoWrap,
                InkId = status switch
                {
                    WordStatus.Mentioned => Base.Ink.Yellow,
                    WordStatus.Discussed => Base.Ink.White,
                    _ => Base.Ink.Gray
                }
            }];
        }, _ => _version);

        return new Button(new UiText(text)) { Theme = ButtonTheme.Frameless }.OnClick(() => OnWordsSelected([_currentWords[_first + row].Id]));
    }

    StringComparer GetComparer(string language)
    {
        var languages = TryResolve<IModApplier>()?.Languages;
        return languages != null && languages.TryGetValue(language, out var config) && !string.IsNullOrEmpty(config.Culture)
            ? StringComparer.Create(CultureInfo.GetCultureInfo(config.Culture), true)
            : StringComparer.CurrentCulture;
    }

    async AlbionTask<IReadOnlyList<WordId>> PromptForWord()
    {
        var wordString = await RaiseQueryA(new TextPromptEvent());
        if (string.IsNullOrWhiteSpace(wordString)) // Cancelled
            return [];

        var words = Understand != null ? Understand(wordString) : [Resolve<IWordLookup>().Parse(wordString)];
        return words is [] or [{ IsNone: true }] ? [UnknownWord] : words;
    }
}