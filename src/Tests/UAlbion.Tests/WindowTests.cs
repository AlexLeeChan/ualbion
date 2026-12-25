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

    static bool HasCzech => File.Exists(Path.Combine(GameDataFactAttribute.BasePath, "mods", "Czech", "Texts", "system.json"));
    static readonly string Report = Environment.GetEnvironmentVariable("WINDOW_REPORT"); // A folder for lists with sentences of the game

    static IEnumerable<HeadlessGame> Languages()
    {
        HeadlessGame.Mods = HasCzech ? ["Albion", "Czech"] : ["Albion"];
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
