using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid.Diag;
using UAlbion.Core.Veldrid.Events;
using Veldrid;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

public class DeveloperWindowTests
{
    /// <summary>There is no window of the game among them, so nothing but the windows themselves hears the key</summary>
    [Theory]
    [InlineData(Key.F1, true, false, 1)]
    [InlineData(Key.F1, true, true, 0)] // Still held from when it opened them
    [InlineData(Key.F1, false, false, 0)]
    [InlineData(Key.F2, true, false, 0)]
    public void F1AlwaysLeadsBackToTheGame(Key key, bool isDown, bool isRepeat, int expected)
    {
        int toggles = 0;
        using var renderer = new UAlbion.Core.Veldrid.Diag.ImGuiRenderer(new OutputDescription());
        var exchange = new EventExchange();
        exchange
            .Attach(new AdHocComponent("toggles", x => x.On<ToggleDiagnosticsEvent>(_ => toggles++)))
            .Attach(new ImGuiManager(renderer));

        exchange.Raise(new InputEvent { Snapshot = new InputSnapshot { KeyEvents = { new KeyEvent(0, 0, isDown, isRepeat, key, default, ModifierKeys.None) } } }, null);
        Assert.Equal(expected, toggles);
    }
}
