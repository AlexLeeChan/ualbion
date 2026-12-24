using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// The right mouse button in 3D (3D_SEL.C, MAP_PUM.C): as long as it is held, the status bar tells when the thing under the mouse is
/// too far away. When it is released, a menu offers what can be done with it.
/// </summary>
public sealed class SelectionHandler3D : GameComponent
{
    /// <param name="X">Field, or 0 when there is nothing</param>
    /// <param name="Y">Same</param>
    /// <param name="Person">Somebody who can be addressed, or null</param>
    /// <param name="Triggers">What can be done, from any distance</param>
    readonly record struct Target(int X, int Y, Npc3D Person, TriggerTypes Triggers);

    readonly LogicalMap3D _map;
    readonly INpcBodies _bodies;
    readonly MapTileHit _mapTileHit = new();
    FieldPicker _picker;
    Vector3 _origin;
    Vector3 _direction;
    bool _isHeld;
    Base.SystemText? _hint;

    public SelectionHandler3D(LogicalMap3D map, INpcBodies bodies)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _bodies = bodies ?? throw new ArgumentNullException(nameof(bodies));

        On<WorldCoordinateSelectEvent>(OnSelect);
        On<ShowMapMenuEvent>(_ => ShowMapMenu());
        On<UiRightClickEvent>(e =>
        {
            _isHeld = true;
            e.Propagating = false;
            Raise(new PushMouseModeEvent(MouseMode.RightButtonHeld));
            ShowHint();
        });
    }

    protected override void Subscribed() => _picker ??= new FieldPicker(_map, Assets);
    protected override void Unsubscribed() => _isHeld = false;

    void OnSelect(WorldCoordinateSelectEvent e)
    {
        // The ray begins at the far end of the view and leads to the camera
        _origin = e.Origin + e.Direction;
        _direction = -e.Direction;
        if (_isHeld)
            ShowHint();

        if (e.Debug && Pick() is { X: > 0 } target)
        {
            _mapTileHit.Tile = new Vector2(target.X, target.Y);
            e.Selections.Add(new Selection(e.Origin, e.Direction, 1.0f, _mapTileHit));
            if (_map.GetZone(target.X, target.Y) is { } zone)
                e.Selections.Add(new Selection(e.Origin, e.Direction, 1.0f, zone));
        }

        // The menu is there wherever one clicks
        e.Selections.Add(new Selection(e.Origin, e.Direction, 1.0f, this));
    }

    Target Pick()
    {
        if (_direction == Vector3.Zero || TryResolve<ICameraProvider>()?.Camera is not { } camera)
            return default;

        var people = _bodies.All.Where(x => x.IsPresent).ToList();
        var hit = _picker.Pick(_origin, _direction, camera.LookDirection, people.Select(x => (x.Group, x.Position)).ToList());
        if (hit is not var (x, y, index))
            return default;

        if (index >= 0)
        {
            var person = people[index];
            (x, y) = person.Tile;
            if (person.HasEvent)
                return new Target(x, y, person, person.State.Triggers);

            if (person.State.Type is NpcType.Party or NpcType.Npc)
                return new Target(x, y, person, TriggerTypes.TalkTo);
        }

        // Somebody who stands there comes first
        foreach (var person in people)
            if (person.Tile == (x, y) && !person.IsMonster && person.HasEvent && person.State.Triggers != 0)
                return new Target(x, y, person, person.State.Triggers);

        return new Target(x, y, null, ZoneAt(x, y)?.Trigger ?? 0);
    }

    MapEventZone ZoneAt(int x, int y)
    {
        var zone = _map.GetOffsetZone(x, y);
        return zone?.Node == null || TryResolve<IGameState>()?.IsChainDisabled(_map.Id, zone.Chain) == true ? null : zone;
    }

    (int Distance, bool IsBlocked) Measure(Target target)
    {
        var position = TryResolve<IParty>()?.Leader?.GetPosition() ?? Vector3.Zero;
        var party = ((int)MathF.Floor(position.X), (int)MathF.Floor(position.Z));
        int distance = Reach3D.Distance(party, (target.X, target.Y), _map.Labyrinth.EffectiveWallWidth);
        bool isBlocked = TryResolve<ICollisionManager>() is { } detector && FieldLine.IsBlocked(detector, (target.X, target.Y), party, Collision3DStep.PartyClass);
        return (distance, isBlocked);
    }

    void ShowHint()
    {
        var target = Pick();
        var (distance, isBlocked) = Measure(target);
        SetHint(Reach3D.GetHint(target.Triggers, distance, isBlocked));
    }

    void SetHint(Base.SystemText? text)
    {
        if (text == _hint)
            return;

        _hint = text;
        Raise(new HoverTextEvent(text is { } id ? Resolve<ITextFormatter>().Format(id) : null));
    }

    void ShowMapMenu()
    {
        _isHeld = false;
        SetHint(null);

        var target = Pick();
        var (distance, isBlocked) = Measure(target);
        var tf = Resolve<ITextFormatter>();
        IText text(TextId textId) => tf.Center().Format(textId);

        var options = new List<ContextMenuOption>();
        void add(TriggerTypes deed, Base.SystemText name, IEvent e)
        {
            if ((target.Triggers & deed) == 0 || e == null)
                return;

            var obstacle = Reach3D.GetObstacle(deed, distance, isBlocked);
            options.Add(obstacle is { } reason
                ? new ContextMenuOption(tf.Center().Ink(Base.Ink.Gray).Format(name), new HoverTextEvent(tf.Format(reason)), ContextMenuGroup.Actions, true)
                : new ContextMenuOption(text(name), e, ContextMenuGroup.Actions));
        }

        bool hasItem = !(TryResolve<State.Player.IInventoryManager>()?.ItemInHand.Item.IsNone ?? true);
        add(TriggerTypes.TalkTo, Base.SystemText.MapPopup_TalkTo, target.Person is { HasEvent: false } person ? new TalkTo3DEvent(person.Number) : Deed(target, TriggerType.TalkTo));
        add(TriggerTypes.Examine, Base.SystemText.MapPopup_Examine, Deed(target, TriggerType.Examine));
        add(TriggerTypes.Manipulate, Base.SystemText.MapPopup_Manipulate, Deed(target, TriggerType.Manipulate));
        add(TriggerTypes.UseItem, Base.SystemText.MapPopup_UseItem, hasItem ? Deed(target, TriggerType.UseItem) : null);
        add(TriggerTypes.Take, Base.SystemText.MapPopup_Take, Deed(target, TriggerType.Take));

        options.Add(new ContextMenuOption(text(Base.SystemText.MapPopup_Map), new ShowAutomapEvent(), ContextMenuGroup.Actions2));
        AddRest(options, tf, text);
        options.Add(new ContextMenuOption(text(Base.SystemText.MapPopup_MainMenu), new PushSceneEvent(SceneId.MainMenu), ContextMenuGroup.System));

        var window = Resolve<IGameWindow>();
        var normPosition = Resolve<ICameraProvider>().Camera.ProjectWorldToNorm(_origin + _direction);
        var heading = text(target.Person != null ? Base.SystemText.MapPopup_Person : Base.SystemText.MapPopup_Environment);
        Raise(new ContextMenuEvent(window.NormToUi(normPosition.X, normPosition.Y), heading, options));
    }

    static IEvent Deed(Target target, TriggerType type) =>
        target.Person is { HasEvent: true } person
            ? new TriggerChainEvent(person.State.EventSet, person.State.EventIndex, new EventSource(person.State.Id, type))
            : new TriggerMapTileEvent(type, target.X, target.Y);

    // Rest availability by map RestMode (mapFlags & 0xC): one can wait in towns and camp in dungeons, but not in houses or in the spaceship
    void AddRest(List<ContextMenuOption> options, ITextFormatter tf, Func<TextId, IText> text)
    {
        var map = Resolve<IMapManager>().Current?.MapData;
        bool isSpaceship = map != null && (map.Flags & MapFlags.TorontoAutomap) != 0;
        bool isWatched = _bodies.All.Any(x => x.IsWatching);
        void add(Base.SystemText name, IEvent e) => options.Add(isWatched
            ? new ContextMenuOption(tf.Center().Ink(Base.Ink.Gray).Format(name), new HoverTextEvent(tf.Format(Base.SystemText.MapPopup_ItsTooDangerousHere)), ContextMenuGroup.Actions2, true)
            : new ContextMenuOption(text(name), e, ContextMenuGroup.Actions2));

        switch (map?.RestMode ?? RestMode.NoResting)
        {
            case RestMode.Wait:
                add(Base.SystemText.MapPopup_Wait, new PartyWaitEvent());
                break;
            case RestMode.RestEightHours:
            case RestMode.RestUntilDawn:
                if (!isSpaceship)
                    add(Base.SystemText.MapPopup_Rest, new RestEvent(0)); // 0 = auto duration
                break;
        }
    }

    /// <summary>What happens when the party talks to somebody who has no event of his own</summary>
    public static IEvent BuildNpcInteraction(NpcState npc, IAssetManager assets = null)
    {
        ArgumentNullException.ThrowIfNull(npc);
        switch (npc.Id.Type)
        {
            case AssetType.NpcSheet: return new StartDialogueEvent(npc.Id);
            case AssetType.MapTextIndex: return new TextEvent((ushort)npc.Id.Id, TextLocation.NoPortrait, SheetId.None);
            case AssetType.EventSet:
                // Party-companion NPC: its id is the recruitment EventSet (run from entry 0).
                var set = assets?.LoadEventSet((EventSetId)npc.Id);
                return set is { Events.Count: > 0 } ? new TriggerChainEvent(set, 0, new EventSource(npc.Id, TriggerType.TalkTo)) : null;
            default: return null;
        }
    }
}
