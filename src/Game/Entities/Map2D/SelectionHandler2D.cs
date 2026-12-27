using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Entities.Map2D;

sealed class SelectionHandler2D : GameComponent
{
    static readonly Vector3 Normal = Vector3.UnitZ;
    readonly LogicalMap2D _map;
    readonly MapRenderable2D _renderable;
    readonly Func<NpcManager2D> _getPeople; // They come later
    NpcManager2D People => _getPeople?.Invoke();
    bool _isHeld; // The right button
    readonly MapTileHit _mapTileHit = new();
    readonly DebugMapTileHit _debugMapTileHit = new();
    Func<object, string> _formatChain;
    int _lastHighlightIndex;
    Vector2? _lastPoint; // Where exactly the pointer is, unless the mark had to stay in the reach of the party
    UAlbion.Game.Input.CursorMode _cursorMode = UAlbion.Game.Input.CursorMode.Normal;

    // Click-to-walk path state: the remaining waypoints (tiles) the party auto-walks toward,
    // plus a stuck-watchdog so a blocked path can't spin forever issuing moves into a wall.
    readonly List<(int X, int Y)> _path = new();
    int _stuckTicks;
    int _lastTileX = int.MinValue, _lastTileY = int.MinValue;

    public SelectionHandler2D(LogicalMap2D map, MapRenderable2D renderable, Func<NpcManager2D> getPeople)
    {
        On<WorldCoordinateSelectEvent>(OnSelect);
        On<ShowMapMenuEvent>(e => ShowMapMenu(e.X ?? _lastHighlightIndex % _map.Width, e.Y ?? _lastHighlightIndex / _map.Width, e.X == null && e.Y == null ? _lastPoint : null));
        On<BeginFrameEvent>(_ => _cursorMode = UAlbion.Game.Input.CursorMode.Normal); // Comes again with every picture as long as the key is held
        On<CursorModeEvent>(e => _cursorMode = e.Mode);
        On<MouseModeEvent>(e => _isHeld &= e.Mode == MouseMode.RightButtonHeld); // Another screen or a film has come
        On<UiLeftClickEvent>(OnLeftClick); // #5: click-to-walk (A* path to the clicked tile)
        On<UAlbion.Game.Events.PartyGotoEvent>(e => StartGoto(e.X, e.Y)); // harness: walk like a click
        On<UAlbion.Game.Events.FastClockEvent>(_ => FollowPath());
        // Cancel an auto-walk the instant the player steers manually. EventExchange.Raise SKIPS the
        // sender's own subscriptions, so FollowPath's own PartyMoveEvent never triggers this — only
        // a keyboard/other-source move does.
        On<UAlbion.Formats.ScriptEvents.PartyMoveEvent>(_ => _path.Clear());
        On<UAlbion.Formats.ScriptEvents.PartyJumpEvent>(_ => _path.Clear()); // It led there from somewhere else
        On<UAlbion.Formats.MapEvents.DoScriptEvent>(_ => _path.Clear()); // Now the scene says where they go
        On<ScriptEndedEvent>(_ => _path.Clear()); // Whoever clicks in the middle of it doesn't mean the time afterwards
        On<UiRightClickEvent>(e =>
        {
            e.Propagating = false;
            _isHeld = true;
            Raise(new PushMouseModeEvent(MouseMode.RightButtonHeld));
        });

        _map = map ?? throw new ArgumentNullException(nameof(map));
        _renderable = renderable;
        _getPeople = getPeople;
    }

    // #5: left-clicking the 2D map steps the party one tile toward the clicked tile (the original's
    // click-to-walk; 2D was keyboard-only). Single-step per click — only in the Normal/PathFinding
    // cursor mode (the verb modes Examine/Manipulate/Take/Talk go through the right-click menu).
    void OnLeftClick(UiLeftClickEvent e)
    {
        if (_cursorMode is not (UAlbion.Game.Input.CursorMode.Normal or UAlbion.Game.Input.CursorMode.PathFinding))
            return;
        var leader = TryResolve<IParty>()?.Leader;
        if (leader == null)
            return;

        var pos = leader.GetPosition();
        int lx = (int)MathF.Round(pos.X), ly = (int)MathF.Round(pos.Y);
        int cx = _lastHighlightIndex % _map.Width, cy = _lastHighlightIndex / _map.Width;
        if ((cx == lx && cy == ly) || cx < 0 || cy < 0 || cx >= _map.Width || cy >= _map.Height)
            return;

        e.Propagating = false;
        StartGoto(cx, cy);
    }

    // Faithful 2D click-to-walk: route to the target tile with A* (8-directional, walkability
    // via the registered Collider2D). FollowPath then steps the party tile-by-tile each tick.
    // If no route exists (unreachable / off-map), fall back to a single greedy step so a click
    // still nudges the party (the original behaviour before pathing). Also reachable via the
    // party_goto event (the harness's organic-walk primitive).
    void StartGoto(int cx, int cy)
    {
        var leader = TryResolve<IParty>()?.Leader;
        if (leader == null)
            return;

        var pos = leader.GetPosition();
        int lx = (int)MathF.Round(pos.X), ly = (int)MathF.Round(pos.Y);
        if ((cx == lx && cy == ly) || cx < 0 || cy < 0 || cx >= _map.Width || cy >= _map.Height)
            return;

        var path = FindPath(lx, ly, cx, cy);
        _path.Clear();
        _stuckTicks = 0;
        if (path != null && path.Count > 0)
        {
            _path.AddRange(path);
            return;
        }

        int dx = Math.Sign(cx - lx), dy = Math.Sign(cy - ly);
        if (dx != 0 || dy != 0)
            Raise(new UAlbion.Formats.ScriptEvents.PartyMoveEvent(dx, dy)); // +y = south
    }

    // Step the party toward the next waypoint each tick. Issues a PartyMoveEvent (a per-tick
    // direction intent the caterpillar integrates) toward the next path tile; pops the waypoint
    // when reached. A keyboard move or a new click replaces/ends the path. A stuck-watchdog
    // abandons the path if the party makes no tile progress for a while (e.g. an NPC blocks it).
    void FollowPath()
    {
        if (_path.Count == 0)
            return;

        var leader = TryResolve<IParty>()?.Leader;
        if (leader == null) { _path.Clear(); return; }

        var pos = leader.GetPosition();
        int lx = (int)MathF.Round(pos.X), ly = (int)MathF.Round(pos.Y);

        // Stuck detection: no tile change for ~40 ticks → give up on the path.
        if (lx == _lastTileX && ly == _lastTileY)
        {
            if (++_stuckTicks > 40) { _path.Clear(); _stuckTicks = 0; return; }
        }
        else { _stuckTicks = 0; _lastTileX = lx; _lastTileY = ly; }

        // Drop any waypoints we've already reached (including the immediate one).
        while (_path.Count > 0 && _path[0].X == lx && _path[0].Y == ly)
            _path.RemoveAt(0);
        if (_path.Count == 0)
            return;

        int dx = Math.Sign(_path[0].X - lx), dy = Math.Sign(_path[0].Y - ly);
        if (dx == 0 && dy == 0)
            return;
        Raise(new UAlbion.Formats.ScriptEvents.PartyMoveEvent(dx, dy));
    }

    // A* over the tile grid (8-connected). Walkability per directed edge comes from the registered
    // ICollisionManager (Collider2D), so it respects map passability exactly as keyboard movement
    // does. Returns the waypoint list (excluding the start), or null if unreachable. Bounded node
    // budget so a huge open map can't stall a click.
    List<(int X, int Y)> FindPath(int sx, int sy, int gx, int gy)
    {
        var detector = TryResolve<ICollisionManager>();
        if (detector == null)
            return null;

        const int MaxNodes = 20000;
        var open = new PriorityQueue<(int X, int Y), int>();
        var cameFrom = new Dictionary<(int, int), (int, int)>();
        var gScore = new Dictionary<(int, int), int> { [(sx, sy)] = 0 };
        open.Enqueue((sx, sy), Heuristic(sx, sy, gx, gy));
        int expanded = 0;

        while (open.Count > 0 && expanded++ < MaxNodes)
        {
            var cur = open.Dequeue();
            if (cur.X == gx && cur.Y == gy)
                return Reconstruct(cameFrom, cur);

            for (int ddy = -1; ddy <= 1; ddy++)
            for (int ddx = -1; ddx <= 1; ddx++)
            {
                if (ddx == 0 && ddy == 0) continue;
                int nx = cur.X + ddx, ny = cur.Y + ddy;
                if (nx < 0 || ny < 0 || nx >= _map.Width || ny >= _map.Height) continue;
                if (detector.IsOccupied(cur.X, cur.Y, nx, ny)) continue;
                // Diagonal: require both orthogonal neighbours open so we don't cut corners.
                if (ddx != 0 && ddy != 0 &&
                    (detector.IsOccupied(cur.X, cur.Y, cur.X + ddx, cur.Y) ||
                     detector.IsOccupied(cur.X, cur.Y, cur.X, cur.Y + ddy)))
                    continue;

                int tentative = gScore[(cur.X, cur.Y)] + ((ddx != 0 && ddy != 0) ? 14 : 10);
                var nkey = (nx, ny);
                if (gScore.TryGetValue(nkey, out var g) && tentative >= g)
                    continue;
                gScore[nkey] = tentative;
                cameFrom[nkey] = (cur.X, cur.Y);
                open.Enqueue((nx, ny), tentative + Heuristic(nx, ny, gx, gy));
            }
        }
        return null;
    }

    static int Heuristic(int x, int y, int gx, int gy)
    {
        int dx = Math.Abs(x - gx), dy = Math.Abs(y - gy);
        return 10 * (dx + dy) - 6 * Math.Min(dx, dy); // octile distance ×10
    }

    static List<(int X, int Y)> Reconstruct(Dictionary<(int, int), (int, int)> cameFrom, (int X, int Y) cur)
    {
        var path = new List<(int X, int Y)>();
        while (cameFrom.TryGetValue((cur.X, cur.Y), out var prev))
        {
            path.Add(cur);
            cur = prev;
        }
        path.Reverse();
        return path;
    }

    public event EventHandler<int> HighlightIndexChanged;
    protected override void Subscribed()
    {
        var eventFormatter = new EventFormatter(Assets.LoadStringSafe, _map.Id.ToMapText());
        _formatChain = x =>
        {
            var builder = new UnformattedScriptBuilder(false);
            eventFormatter.FormatChain(builder, (IEventNode)x);
            return builder.Build();
        };
    }

    void OnSelect(WorldCoordinateSelectEvent e)
    {
        float denominator = Vector3.Dot(Normal, e.Direction);
        if (Math.Abs(denominator) < 0.00001f)
            return;

        float t = Vector3.Dot(-e.Origin, Normal) / denominator;
        if (t < 0)
            return;

        Vector3 intersectionPoint = e.Origin + t * e.Direction;
        int x = (int)(intersectionPoint.X / _renderable.TileSize.X);
        int y = (int)(intersectionPoint.Y / _renderable.TileSize.Y);
        var pointed = (x, y);
        (x, y) = KeepInReach(x, y);
        _lastPoint = pointed == (x, y) ? new Vector2(intersectionPoint.X, intersectionPoint.Y) : null;

        _mapTileHit.Tile = new Vector2(x, y);
        e.Selections.Add(new Selection(e.Origin, e.Direction, t, _mapTileHit));

        if (e.Debug)
        {
            _debugMapTileHit.Tile = new Vector2(x, y);
            _debugMapTileHit.IntersectionPoint = intersectionPoint;
            _debugMapTileHit.UnderlayTile = _map.GetUnderlay(x, y);
            _debugMapTileHit.OverlayTile = _map.GetOverlay(x, y);
            e.Selections.Add(new Selection(e.Origin, e.Direction, t, _debugMapTileHit));
        }
        e.Selections.Add(new Selection(e.Origin, e.Direction, t, this));

        if (e.Debug)
        {
            var zone = _map.GetZone(x, y);
            if (zone != null)
                e.Selections.Add(new Selection(e.Origin, e.Direction, t, zone));

            var chain = zone?.Chain;
            if (chain != null)
                e.Selections.Add(new Selection(e.Origin, e.Direction, t, zone.Node, _formatChain));
        }

        int highlightIndex = y * _map.Width + x;
        if (_lastHighlightIndex != highlightIndex)
        {
            HighlightIndexChanged?.Invoke(this, highlightIndex);
            _lastHighlightIndex = highlightIndex;
        }
    }

    /// <summary>The menu of the square that is marked, or of the person who can be seen there</summary>
    void ShowMapMenu(int x, int y, Vector2? point)
    {
        _isHeld = false;
        var game = Resolve<IGameState>();
        var person = People?.FindPerson(x, y, point);
        if (person is { HasEvent: false, IsPerson: false }) // Nobody to talk to
            person = null;

        var zone = _map.GetOffsetZone(x, y);
        if (zone?.Node == null || game.IsChainDisabled(_map.Id, zone.Chain))
            zone = null;

        // Whoever has no event of his own can at least be spoken to
        var deeds = person switch
        {
            null => zone?.Trigger ?? 0,
            { HasEvent: true } => person.State.Triggers,
            _ => TriggerTypes.TalkTo
        };

        var menu = new MapMenu(Resolve<ITextFormatter>());
        var leader = Resolve<IParty>().Leader;
        void add(TriggerType deed, Base.SystemText name)
        {
            if ((deeds & deed.ToBitField()) != 0)
                menu.Add(name, build(deed), ContextMenuGroup.Actions, MapMenu.GetObstacle(deed.ToBitField(), leader));
        }

        IEvent build(TriggerType deed) =>
            person == null ? new TriggerMapTileEvent(deed, zone.X, zone.Y)
            : person.HasEvent ? new TriggerPersonEvent(deed, person.Number)
            : new TalkTo2DEvent(person.Number);

        add(TriggerType.TalkTo, Base.SystemText.MapPopup_TalkTo);
        add(TriggerType.Examine, Base.SystemText.MapPopup_Examine);
        add(TriggerType.Manipulate, Base.SystemText.MapPopup_Manipulate);
        add(TriggerType.UseItem, Base.SystemText.MapPopup_UseItem); // The map asks what should be used
        add(TriggerType.Take, Base.SystemText.MapPopup_Take);
        menu.AddRest(Resolve<IMapManager>().Current);
        menu.Add(Base.SystemText.MapPopup_MainMenu, new PushSceneEvent(SceneId.MainMenu), ContextMenuGroup.System);

        var worldPosition = new Vector2(x, y) * _map.TileSize;
        var normPosition = Resolve<ICameraProvider>().Camera.ProjectWorldToNorm(new Vector3(worldPosition, 0.0f));
        var heading = Resolve<ITextFormatter>().Center().Format(person != null ? Base.SystemText.MapPopup_Person : Base.SystemText.MapPopup_Environment);
        Raise(new ContextMenuEvent(Resolve<IGameWindow>().NormToUi(normPosition.X, normPosition.Y), heading, menu.Options));
    }

    /// <summary>
    /// The hands and eyes of the party reach two squares to each side of the leader and one above and below him. The mark
    /// stays inside of this area (Select_M2_ModInit).
    /// </summary>
    (int X, int Y) KeepInReach(int x, int y)
    {
        if (!_isHeld || !ReadVar(V.Game.Ui.ContextMenuReachLimit) || TryResolve<IParty>()?.Leader?.GetPosition() is not { } position)
            return (x, y);

        var (width, height) = _map.UseSmallSprites ? (1, 2) : (2, 3);
        int left = (int)position.X, bottom = (int)position.Y;
        return (
            Math.Clamp(Math.Clamp(x, left - 2, left + width + 1), 1, _map.Width - 1),
            Math.Clamp(Math.Clamp(y, bottom - height, bottom + 1), 1, _map.Height - 1));
    }
}
