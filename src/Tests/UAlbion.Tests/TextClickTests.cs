using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Scenes;
using UAlbion.Game.Text;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// A text goes away with a click, wherever the pointer is (Wait_4_user takes either button). Once only a key did it: a click counted on the text itself
/// alone, which is at the upper edge of the screen, and was lost everywhere else
/// </summary>
[Collection(GameDataCollection.Name)]
public class TextClickTests
{
    MouseGame _mouse;
    HeadlessGame _game;
    List<IEvent> _deeds;

    void Raise(IEvent e) => _game.Exchange.Raise(e, null);
    List<TextDialog> Texts => _game.Windows.OfType<TextDialog>()
        .Concat(ConversationPlayer.Descendants((IComponent)_game.Exchange.Resolve<UAlbion.Game.Gui.Text.IConversationManager>()).OfType<TextDialog>()).ToList();

    void Begin(string map) => (_mouse, _game, _deeds) = (new MouseGame(map) is var x ? x : null, x.Game, x.Deeds);
    void Frame() => _mouse.Frame();
    void Point((int X, int Y) place) => _mouse.Point(place);
    void Press(MouseButton button = MouseButton.Left) => _mouse.Press(button);
    void Release(MouseButton button = MouseButton.Left) => _mouse.Release(button);

    const string Town = "Map.TorontoBegin 31 76";
    static IText Text(string text) => new LiteralText(text);
    static readonly string Long = string.Join(" ", Enumerable.Range(1, 400).Select(x => $"word{x}"));

    IEvent Build(string kind) => kind switch
    {
        "message" => new ShowMessageEvent(Text("Only a few words")),
        "of the map" => new TextEvent(1, TextLocation.NoPortrait, SheetId.None),
        "somebody speaks" => new TextEvent(1, TextLocation.PortraitLeft3, SheetId.None),
        "too long for the status bar" => new DescriptionTextEvent(Text(Long[..600])),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    [GameDataTheory]
    [InlineData(Town, false)]
    [InlineData("Map.Drinno 32 8", true)]
    [InlineData("Map.Drinno 32 8", true, true)]
    public void AClickClosesATextAndDoesNothingElse(string map, bool is3D, bool isLooking = false)
    {
        Begin(map);
        Assert.Equal(is3D ? SceneId.World3D : SceneId.World2D, _game.Scene);
        if (isLooking)
        {
            Raise(new ToggleMouseLookEvent());
            Frame(); // It ignores the first one
        }

        var camera = _game.Exchange.Resolve<ICameraProvider>().Camera;
        var wrong = new List<string>();
        foreach (var kind in (string[])["message", "of the map", "somebody speaks", "too long for the status bar"])
            foreach (var place in MouseGame.Places)
                foreach (var button in (MouseButton[])[MouseButton.Left, MouseButton.Right])
                {
                    Point(place);
                    var task = _game.Exchange.RaiseA(Build(kind), null);
                    _game.Run(0.1f);
                    Assert.Single(Texts);
                    _deeds.Clear();
                    var before = (camera.Position, camera.Yaw, _game.Party.Leader.GetPosition());

                    Press(button);
                    for (int i = 0; i < 10; i++) // Held for a while
                        Frame();
                    bool isClosed = Texts.Count == 0 && task.IsCompleted;
                    Release(button);
                    _game.Run(0.3f);

                    if (!isClosed || _deeds.Count > 0 || before != (camera.Position, camera.Yaw, _game.Party.Leader.GetPosition()) || _game.Windows.Any())
                        wrong.Add($"{kind}, {button} at {place}: {(isClosed ? "closed" : "still there")}, {string.Join(", ", _deeds.Take(3))}");
                    Raise(new DismissMessageEvent());
                    Raise(new CloseWindowEvent());
                    _game.Run(0.1f);
                }

        Assert.True(wrong.Count == 0, $"{wrong.Count}: {string.Join("\n", wrong.Take(12))}");
    }

    /// <summary>A text of several pages goes on by one with every click, and a button that is held counts once. The second text waits for a click of its own</summary>
    [GameDataTheory]
    [InlineData(Town)]
    [InlineData("Map.Drinno 32 8")]
    public void OneClickOnePage(string map)
    {
        Begin(map);
        Point((180, 120));
        var chain = _game.Exchange.RaiseA(new ShowMessageEvent(Text(Long)), null);
        chain.OnCompleted(() => Raise(new ShowMessageEvent(Text("The second"))));
        _game.Run(0.1f);
        var first = Texts.Single();
        var part = ConversationPlayer.Descendants(first).OfType<UAlbion.Game.Gui.Text.UiText>().Single(x => x.MaxScrollOffset > 0);
        int pages = (int)MathF.Ceiling(part.MaxScrollOffset / (float)part.PageSize) + 1;
        Assert.True(pages > 2);
        for (int page = 1; page < pages; page++)
        {
            Press();
            for (int i = 0; i < 40; i++)
                Frame();
            Release();
            Assert.Same(first, Texts.Single());
            Assert.Equal(Math.Min(part.MaxScrollOffset, page * part.PageSize), part.ScrollOffset);
        }

        Press();
        for (int i = 0; i < 40; i++)
            Frame();
        Release();
        Assert.True(chain.IsCompleted);
        Assert.NotSame(first, Texts.Single());
        Press();
        Release();
        Assert.Empty(Texts);
    }

    /// <summary>In 3D the button that has closed the text is still down. One walks again with the next click</summary>
    [GameDataFact]
    public void ThenOneWalksAgain()
    {
        Begin("Map.Drinno 32 8");
        Point((60, 60)); // Turn left
        Raise(new ShowMessageEvent(Text("A few words")));
        _game.Run(0.1f);
        _deeds.Clear();
        Press();
        for (int i = 0; i < 20; i++)
            Frame();
        Assert.Empty(Texts);
        Assert.Empty(_deeds);
        Release();
        Press();
        Frame();
        Assert.NotEmpty(_deeds.OfType<PartyMove3DEvent>());

        // The other way round: a text that comes while one walks stops that until the button is pressed again (Wait_4_unclick)
        Raise(new ShowMessageEvent(Text("A few words")));
        Frame();
        _deeds.Clear();
        Frame();
        Raise(new DismissMessageEvent());
        Frame();
        Frame();
        Assert.Empty(_deeds);
        Release();
    }

    /// <summary>What the other one says goes on with a click anywhere, and that click chooses none of the answers that appear under the pointer</summary>
    [GameDataTheory]
    [InlineData(MouseButton.Left)]
    [InlineData(MouseButton.Right)]
    public void InATalk(MouseButton button)
    {
        foreach (var place in MouseGame.Places)
        {
            var test = new TextClickTests();
            test.Talk(place, button);
        }
    }

    void Talk((int X, int Y) place, MouseButton button)
    {
        Begin(Town);
        var tom = (UAlbion.Formats.Assets.Sheets.CharacterSheet)_game.State.GetSheet(Base.PartySheet.Tom);
        tom.Languages |= _game.State.GetSheet(Base.NpcSheet.Riko).Languages;
        Point(place);
        _ = _game.Exchange.RaiseA(new StartDialogueEvent((AssetId)(SheetId)Base.NpcSheet.Riko), null);
        _game.Run(0.2f);
        bool isAsked() => _game.Windows.OfType<ConversationOptionsWindow>().Any();
        Assert.Single(_game.Windows.OfType<ConversationTextWindow>());
        int clicks = 0;
        for (; clicks < 12 && !isAsked(); clicks++)
        {
            Press(button);
            _game.Run(0.4f);
            Release(button);
        }

        Assert.True(clicks > 0 && isAsked(), $"{place}, {clicks}");
        Press(button); // Where there is no answer nothing happens
        Release(button);
        _game.Run(0.2f);
        Assert.True(place == (180, 120) || isAsked(), $"{place}");

        // A text with a portrait lies over the windows of the talk
        var task = _game.Exchange.RaiseA(new TextEvent(1, TextLocation.PortraitLeft3, SheetId.None), null);
        _game.Run(0.1f);
        if (Texts.Count == 0)
            return;
        Press(button);
        Release(button);
        Assert.True(Texts.Count == 0 && task.IsCompleted, $"With a portrait, {place}");
    }

    /// <summary>In the backpack and after a scene, where the game only waits for a click</summary>
    [GameDataFact]
    public void OverOtherScreens()
    {
        Begin(Town);
        Raise(new InventoryOpenEvent(Base.PartyMember.Tom));
        _game.Run(0.2f);
        Assert.Equal(SceneId.Inventory, _game.Scene);
        foreach (var place in MouseGame.Places)
        {
            foreach (var e in (IEvent[])[new ShowMessageEvent(Text("A few words")), new WaitForClickEvent()])
            {
                Point(place);
                var task = _game.Exchange.RaiseA(e, null);
                _game.Run(0.1f);
                Assert.False(task.IsCompleted);
                _deeds.Clear();
                Press();
                Release();
                Assert.True(task.IsCompleted, $"{e} at {place}");
                Assert.Empty(_deeds);
                Assert.Equal(SceneId.Inventory, _game.Scene);
            }
        }
    }
}
