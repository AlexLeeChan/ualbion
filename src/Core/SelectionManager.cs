using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;

namespace UAlbion.Core;

public class SelectionManager : ServiceComponent<ISelectionManager>, ISelectionManager
{
    readonly BlurEvent _blurEvent = new();
    readonly HoverEvent _hoverEvent = new();
    readonly HoverLostEvent _lostEvent = new();
    readonly HoverRefreshEvent _refreshEvent = new();
    readonly ScreenCoordinateSelectEvent _selectEvent = new();
    readonly DoubleBuffered<List<object>> _selection = new(() => []);

    readonly Func<Selection, IComponent> _hoverSelectorDelegate;
    readonly Func<object, IComponent> _blurSelectorDelegate;
    bool _isAgain; // Everything counts as new the next time
    bool _isRefreshing;
    readonly List<WeakReference<IComponent>> _switchedOff = []; // While the pointer was over them. Most of them never come back

    public SelectionManager()
    {
        _hoverSelectorDelegate = HoverSelector;
        _blurSelectorDelegate = BlurSelector;
        On<HoverAgainEvent>(_ => _isAgain = true);
        On<EngineUpdateEvent>(_ => ForgetWhatIsGone()); // Before the next picture is made
    }

    public bool IsTellingHover { get; private set; }

    void ForgetWhatIsGone()
    {
        SayGoodbye();
        foreach (var x in _selection.Front)
            if (x is IComponent { IsSubscribed: false } component && !_switchedOff.Exists(y => y.TryGetTarget(out var known) && known == component)) // Some never come back, and are met with every picture
                _switchedOff.Add(new WeakReference<IComponent>(component));

        if (_selection.Front.RemoveAll(static x => x is IComponent { IsSubscribed: false }) > 0)
            Raise(_lostEvent);
    }

    /// <summary>The window of a fight is only switched off during a round. When it is back, the button that was lit at that time has to learn that the pointer has left</summary>
    void SayGoodbye()
    {
        for (int i = _switchedOff.Count - 1; i >= 0; i--)
        {
            if (_switchedOff[i].TryGetTarget(out var component))
            {
                if (!component.IsSubscribed)
                    continue;

                component.Receive(_blurEvent, this);
            }

            _switchedOff.RemoveAt(i);
        }
    }

    bool IsRefreshing()
    {
        if (!_isAgain)
            return false;

        _isAgain = false;
        _refreshEvent.IsRefused = false;
        Raise(_refreshEvent);
        return !_refreshEvent.IsRefused;
    }

    IComponent HoverSelector(Selection o)
    {
        if (!_isRefreshing && _selection.Back.Contains(o.Target))
            return null;

        return o.Target as IComponent;
    }

    IComponent BlurSelector(object o)
    {
        if (_selection.Front.Contains(o))
            return null;

        return o as IComponent;
    }

    public void CastRayFromScreenSpace(List<Selection> hits, Vector2 pixelPosition, bool debug, bool performFocusAlerts)
    {
        ArgumentNullException.ThrowIfNull(hits);
        _selectEvent.Position = pixelPosition;
        _selectEvent.Debug = debug;
        _selectEvent.Selections = hits;
        Raise(_selectEvent);
        hits.Sort(static (x, y) => x.Distance.CompareTo(y.Distance));

        if (!performFocusAlerts)
            return;

        ForgetWhatIsGone();
        _selection.Swap();
        _selection.Front.Clear();

        for (int index = 0; index < hits.Count; index++)
        {
            var hit = hits[index];
            _selection.Front.Add(hit.Target);

            if (hit.Target is ISelectionBlocker)
            {
                hits.RemoveRange(index + 1, hits.Count - index - 1);
                break;
            }
        }

        // First whatever is left takes back what it has shown, then the new one shows its own. All of them write into the same line and change the same pointer
        Distribute(_blurEvent, _selection.Back, _blurSelectorDelegate);
        _isRefreshing = IsRefreshing();
        IsTellingHover = true;
        try { Distribute(_hoverEvent, hits, _hoverSelectorDelegate); }
        finally { IsTellingHover = false; }
    }
}