using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Everything that is said has room in its window, and the window on the screen, in all languages that are there</summary>
[Collection(GameDataCollection.Name)]
public sealed class WindowTests : IDisposable
{
    const int MapHeight = 192; // The status bar is below
    public void Dispose() => HeadlessGame.Mods = ["Albion"];

    static string[] LanguageMods => // Those whose texts are there: a translation, and what is corrected in English
        [.. new[] { "Czech", "English" }.Where(x => File.Exists(Path.Combine(GameDataFactAttribute.BasePath, "mods", x, "Texts", "system.json")))];
    static readonly string Report = Environment.GetEnvironmentVariable("WINDOW_REPORT"); // A folder for lists with sentences of the game

    static IEnumerable<HeadlessGame> Languages()
    {
        HeadlessGame.Mods = ["Albion", .. LanguageMods];
        var ids = HeadlessGame.LoadAssets().Resolve<IModApplier>().AvailableLanguages.Select(x => x.Id).ToList();
        foreach (var id in ids)
        {
            var game = new HeadlessGame();
            game.Exchange.Raise(new SetLanguageEvent(id), null);
            game.Do(new NewGameEvent(Base.Map.TorontoBegin, 20, 20));
            yield return game;
        }
    }

    static readonly System.Reflection.FieldInfo CutAt = typeof(UiTextLine).GetField("_scissorRegion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
    static string Language(HeadlessGame game) => V.User.Gameplay.Language.Read(game.Exchange.Resolve<Api.Settings.ISettings>());
    static IEnumerable<StringId> AllTexts(HeadlessGame game) => new[] { AssetType.EventText, AssetType.MapText }
        .SelectMany(x => AssetMapping.Global.EnumerateAssetsOfType(x))
        .Select(x => (StringSetId)x)
        .SelectMany(x => Enumerable.Range(0, game.Assets.LoadStringSet(x, null)?.Count ?? 0).Select(y => new StringId(x, (ushort)y)))
        .Where(x => !string.IsNullOrWhiteSpace(game.Assets.LoadStringSafe(x)));

    static (int Width, int Height) Size(HeadlessGame game, Dialog dialog, Action<Dialog> look = null)
    {
        game.Exchange.Attach(dialog);
        var size = dialog.GetSize();
        dialog.Render(new Rectangle(0, 0, (int)size.X, (int)size.Y), 0, null);
        Assert.Equal(size, dialog.GetSize()); // Also in its first picture
        look?.Invoke(dialog);
        dialog.Remove();
        return ((int)size.X, (int)size.Y);
    }

    // What has been measured, the highest first
    static void Write(HeadlessGame game, string kind, IEnumerable<(int Height, StringId Id)> found)
    {
        if (Report != null)
            File.WriteAllLines(Path.Combine(Report, $"{kind}_{Language(game)}.txt"), found.OrderByDescending(x => x.Height).Select(x => $"{x.Height}\t{x.Id.Id}:{x.Id.SubId}"));
    }

    /// <summary>The original has 18 lines in a window over the map. What is longer has pages: they end between two lines, and together they have the whole text</summary>
    [GameDataFact]
    public void TextsOverTheMapTest()
    {
        const int page = 18 * 9;
        foreach (var game in Languages())
        {
            var formatter = game.Exchange.Resolve<ITextFormatter>();
            var portrait = game.Assets.LoadSheet(Base.PartySheet.Tom).PortraitId;
            var found = new List<(int, StringId)>();
            int longOnes = 0, number = 0;
            foreach (var id in AllTexts(game))
            {
                // A page has room for more than 400 letters in one paragraph. Of the shorter ones a sample is enough
                var raw = game.Assets.LoadStringSafe(id);
                if (raw.Length < 350 && raw.Count(x => x == '^') < 9 && !raw.Contains("{BIG", StringComparison.Ordinal) && number++ % 40 != 0)
                    continue;

                foreach (var picture in new[] { SpriteId.None, portrait })
                {
                    var (width, height) = Size(game, new TextDialog(formatter.Format(id), picture), dialog =>
                    {
                        var ui = ConversationPlayer.Descendants(dialog).OfType<UiText>().Single();
                        var edges = new HashSet<int> { 0 };
                        foreach (var line in ConversationPlayer.Descendants(ui).OfType<UiTextLine>())
                            edges.Add(edges.Max() + line.Height);
                        int all = edges.Max();
                        found.Add((all, id));
                        Assert.Equal(Math.Max(0, all - page), ui.MaxScrollOffset);
                        Assert.All(ConversationPlayer.Descendants(ui).OfType<UiTextLine>(), x => Assert.Equal(all > page, CutAt.GetValue(x) != null)); // The other pages stay out of sight
                        if (all <= page)
                            return;

                        longOnes++;
                        bool isClosed = false;
                        ((TextDialog)dialog).Task.OnCompleted(() => isClosed = true);
                        int read = page;
                        while (read < all) // Every click brings the next page, only the last one closes the window
                        {
                            game.Exchange.Raise(new DismissMessageEvent(), null);
                            game.Exchange.Raise(new EngineUpdateEvent(1), null);
                            Assert.False(isClosed);
                            Assert.InRange(ui.ScrollOffset, 1, read); // Nothing is left out
                            Assert.Contains(ui.ScrollOffset, edges);
                            Assert.True(ui.ScrollOffset + page > read);
                            read = ui.ScrollOffset + page;
                        }

                        game.Exchange.Raise(new DismissMessageEvent(), null);
                        Assert.True(isClosed);
                    });
                    Assert.True(width <= UiConstants.UiExtents.Width && height <= MapHeight, $"{Language(game)} {id}: {width} x {height}");
                }
            }

            Assert.True(longOnes > 5, $"{Language(game)}: {longOnes} texts with more than a page");
            Write(game, "map", found);
        }
    }

    /// <summary>Two clicks in a hurry: the second one ends the movement of the page, and doesn't skip a page that nobody has seen</summary>
    [GameDataFact]
    public void DoubleClickTest()
    {
        const int page = 18 * 9;
        var game = new HeadlessGame();
        var text = string.Concat(Enumerable.Range(1, 45).Select(x => $"line {x}^")); // Three pages
        var dialog = new TextDialog(game.Exchange.Resolve<ITextFormatter>().Format(text));
        bool isClosed = false;
        dialog.Task.OnCompleted(() => isClosed = true);
        game.Exchange.Attach(dialog);
        var size = dialog.GetSize();
        dialog.Render(new Rectangle(0, 0, (int)size.X, (int)size.Y), 0, null);
        var ui = ConversationPlayer.Descendants(dialog).OfType<UiText>().Single();
        Assert.InRange(ui.MaxScrollOffset, page + 1, 2 * page);

        foreach (var expected in new[] { page, ui.MaxScrollOffset })
        {
            for (int i = 0; i < 2; i++) // No time in between
                game.Exchange.Raise(new DismissMessageEvent(), null);
            Assert.False(isClosed);
            Assert.Equal(expected, ui.ScrollOffset);
            game.Exchange.Raise(new EngineUpdateEvent(1), null); // And it stays there
            Assert.Equal(expected, ui.ScrollOffset);
        }

        game.Exchange.Raise(new DismissMessageEvent(), null);
        Assert.True(isClosed);
    }

    // All letters that are drawn somewhere, also those of texts that are switched off
    static List<string> Letters(IComponent component)
    {
        var children = (IEnumerable<IComponent>)typeof(Component).GetProperty("Children", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(component);
        return children!
            .SelectMany(x => x is UiTextBlock block && LettersOf.GetValue(block) != null ? [block.Block.Text] : Letters(x))
            .ToList();
    }

    static readonly System.Reflection.FieldInfo LettersOf = typeof(UiTextBlock).GetField("_sprite", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>A picture of a scene hides the bar, and somebody wants to save. The message must not stand in the picture. It has its ten seconds all the same, and what is left of them when the bar is back</summary>
    [GameDataFact]
    public void MessageWhileTheBarIsHiddenTest()
    {
        const string longText = "one^two^three^four";
        var game = new HeadlessGame();
        game.Do(new NewGameEvent(Base.Map.TorontoBegin, 20, 20)); // With a scene that has windows
        var formatter = game.Exchange.Resolve<ITextFormatter>();
        var bar = new Game.Gui.Status.StatusBar();
        game.Exchange.Attach(bar);
        void Draw() => bar.Render(new Rectangle(0, MapHeight, 360, 48), 0, null);
        void Say(string text) => game.Exchange.Raise(new DescriptionTextEvent(formatter.Format(text)), null);
        void Wait(float seconds) => game.Exchange.Raise(new EngineUpdateEvent(seconds), null);
        void Hide(bool isHidden)
        {
            game.Exchange.Raise(isHidden ? new ShowPictureEvent((PictureId)AssetId.From(Base.Picture.HarbourTown), 0, 0) : new ShowMapEvent(), null);
            Assert.Equal(isHidden, game.Exchange.Resolve<IVideoManager>().HidesPortraits);
            Draw();
        }

        Draw();
        Say("short");
        Draw();
        Assert.Equal(["short"], Letters(bar));

        // Something is there already when the picture comes
        Hide(true);
        Assert.Empty(Letters(bar));

        Say("not now");
        Assert.Empty(Letters(bar)); // Also before the next picture is drawn
        Draw();
        Wait(4);
        Draw();
        Assert.Empty(Letters(bar));
        Hide(false);
        Assert.Equal(["not now"], Letters(bar));
        Wait(5);
        Draw();
        Assert.Equal(["not now"], Letters(bar));
        Wait(2);
        Draw();
        Assert.Empty(Letters(bar));

        // Its time is over before the bar comes back
        Hide(true);
        Say("too late");
        Wait(11);
        Hide(false);
        Assert.Empty(Letters(bar));

        // A long one has its window above the picture, and leaves nothing in the bar
        foreach (var isHidden in new[] { true, false })
        {
            Hide(isHidden);
            Say("before");
            Say(longText);
            Assert.Empty(Letters(bar).Except(isHidden ? [] : ["before"])); // Gone with the next picture
            Draw();
            Assert.Empty(Letters(bar));
            Assert.Single(game.Windows.OfType<TextDialog>());
            game.Exchange.Raise(new DismissMessageEvent(), null);
            Assert.Empty(game.Windows.OfType<TextDialog>());
            Hide(false);
            Assert.Empty(Letters(bar));
        }
    }

    /// <summary>All questions with their answers and those that can always be asked, and all that want a yes or no</summary>
    [GameDataFact]
    public void QuestionsTest()
    {
        TextId[] standard = [Base.SystemText.Dialog_WhatsYourProfession, Base.SystemText.Dialog_WhatDoYouKnowAbout, Base.SystemText.Dialog_WhatDoYouKnowAboutThisItem, Base.SystemText.Dialog_IWouldLikeYouToLeaveUs, Base.SystemText.Dialog_ItsBeenNiceTalkingToYou];
        foreach (var game in Languages())
        {
            var formatter = game.Exchange.Resolve<ITextFormatter>();
            var wide = new List<(int, StringId)>();
            var always = standard.Select(x => (formatter.Format(x), (BlockId?)null, 0)).ToArray();
            var found = new List<(int, StringId)>();
            foreach (var (id, e) in Events(game))
            {
                if (e is PromptPlayerEvent)
                    Check(new YesNoMessageBox(formatter.Format(id), 1, formatter));
                else if (e is TextEvent { Location: TextLocation.Conversation or TextLocation.ConversationQuery or TextLocation.ConversationOptions or TextLocation.DefaultQuery } text)
                {
                    var words = formatter.Format(id);
                    var answers = words.GetBlocks().Select(x => x.BlockId).Distinct().Where(x => x != BlockId.MainText).Select(x => (words, (BlockId?)x, 0)).ToArray();
                    var window = new ConversationOptionsWindow(1);
                    game.Exchange.Attach(window);
                    _ = window.GetOption(answers, text.Location is TextLocation.Conversation or TextLocation.ConversationOptions || answers.Length == 0 ? always : null);
                    window.Remove();
                    Check(window);
                }

                void Check(Dialog dialog)
                {
                    var (width, height) = Size(game, dialog);
                    found.Add((height, id));
                    wide.Add((width, id));
                    Assert.True(width <= UiConstants.UiExtents.Width && height <= MapHeight, $"{Language(game)} {id}: {width} x {height}");
                }
            }

            Assert.True(found.Count > 100);
            Write(game, "questions", found);
            Write(game, "wide", wide);
        }
    }

    static IEnumerable<(StringId Id, IEvent Event)> Events(HeadlessGame game)
    {
        var sets = AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet).Select(x => (IEventSet)game.Assets.LoadEventSet(x))
            .Concat(AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (IEventSet)game.Assets.LoadMap(x)))
            .Where(x => x != null)
            .ToList();
        var seen = new HashSet<(StringId, Type, TextLocation?)>();
        foreach (var set in sets)
        {
            foreach (var e in set.Events.Select(x => x.Event))
            {
                StringId? id = e switch
                {
                    TextEvent text => text.ToId(set.StringSetId),
                    PromptPlayerEvent question => new StringId(set.StringSetId, question.Argument),
                    _ => null
                };
                if (id is { } x && seen.Add((x, e.GetType(), (e as TextEvent)?.Location)) && !string.IsNullOrWhiteSpace(game.Assets.LoadStringRaw(x)))
                    yield return (x, e);
            }
        }
    }

    /// <summary>Three lines have room in the status bar. The original opens a window for what is longer, and the chain waits for it</summary>
    [GameDataFact]
    public void MessagesInTheStatusBarTest()
    {
        const int room = 30;
        foreach (var game in Languages())
        {
            var formatter = game.Exchange.Resolve<ITextFormatter>();
            var bar = new Game.Gui.Status.StatusBar();
            var windows = new List<IText>();
            var waiting = new AlbionTaskCore("window");
            var listener = new AdHocComponent("listener", x => x.OnAsync<ShowMessageEvent>(e =>
            {
                windows.Add(e.Text);
                return waiting.UntypedTask;
            }));
            game.Exchange.Attach(listener);
            game.Exchange.Attach(bar);
            var shown = ConversationPlayer.Descendants(bar).OfType<UiText>().Last();
            var found = new List<(int, StringId)>();
            var texts = Events(game).Where(x => x.Event is TextEvent { Location: TextLocation.QuickInfo }).Select(x => x.Id)
                .Concat(AssetMapping.Global.EnumerateAssetsOfType(AssetType.Text).Select(x => new StringId((TextId)x)).Where(x => !string.IsNullOrWhiteSpace(game.Assets.LoadStringRaw(x))))
                .ToList();
            foreach (var id in texts)
            {
                var text = formatter.Format(id);
                var free = new UiText(text, 177);
                game.Exchange.Attach(free);
                int height = (int)free.GetSize().Y;
                free.Remove();
                found.Add((height, id));

                windows.Clear();
                var task = game.Exchange.RaiseA(new DescriptionTextEvent(text), null);
                Assert.Equal(height > room, windows.Contains(text));
                Assert.Equal(height <= room, task.IsCompleted);
                Assert.InRange(shown.GetSize().Y, 0, room);
                Assert.Equal(height <= room, ConversationPlayer.Descendants(shown).OfType<UiTextLine>().Any(x => x.Width > 0));
                waiting.Complete();
                for (int i = 0; i < 9 && !task.IsCompleted; i++) // The real window is there as well, some have more than a page
                {
                    game.Exchange.Raise(new DismissMessageEvent(), null);
                    game.Exchange.Raise(new EngineUpdateEvent(1), null);
                }

                Assert.True(task.IsCompleted);
                waiting = new AlbionTaskCore("window");
            }

            Assert.Contains(found, x => x.Item1 > room);
            Write(game, "bar", found);
            bar.Remove();
            listener.Remove();
        }
    }
}
