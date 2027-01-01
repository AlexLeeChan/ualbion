using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Tests;
using UAlbion.Game.Text;
using UAlbion.Scripting;

namespace UAlbion.Tests;

/// <summary>
/// The rules of the game running on the original data, without window, sound and drawing. Texts are written down and
/// closed at once, questions are answered with yes.
/// </summary>
sealed class HeadlessGame
{
    static bool _isInitialised;
    /// <summary>With everything that Albion.cs has: every screen with its own bar, the real menu, sound, clock, compass, eye and autosave</summary>
    public static bool Full { get; set; }
    /// <summary>All HD pictures are read beside the game, as in the program</summary>
    public static bool IsReadingAhead { get; set; }

    /// <summary>
    /// Where the games of the tests look for settings. Nothing is there, so they have the usual ones: with the settings of whoever plays on
    /// the same PC, e.g. "god mode", other tests failed
    /// </summary>
    public static string SettingsDir { get; } = Path.Combine(Path.GetTempPath(), "ualbion-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Makes the random numbers of the next games. Null for real ones</summary>
    public static Func<IComponent> Random { get; set; }

    /// <summary>The mods of the next game</summary>
    public static string[] Mods { get; set; } = ["Albion"];

    /// <summary>Files that aren't there for the next game, by their whole path. Null if all are</summary>
    public static Func<string, bool> IsHidden { get; set; }

    /// <summary>The settings of the player for the next games. Null if there are none</summary>
    public static TestSettings Settings { get; set; }

    public EventExchange Exchange { get; }
    public GameState State { get; }
    public TestObserver Observer { get; }
    public TestMapManager Maps { get; }
    public IParty Party => State.Party;
    public IEnumerable<string> Members => Party.StatusBarOrder.Select(x => ((AssetId)x.Id).ToString().Split('.')[1]);

    public static EventExchange LoadAssets()
    {
        if (!_isInitialised)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            AssetSystem.LoadEvents();
            _isInitialised = true;
        }

        AssetMapping.Global.Clear();
        IFileSystem disk = new FileSystem(GameDataFactAttribute.BasePath);
        if (IsHidden != null || Settings != null)
            disk = new HidingFileSystem(disk, IsHidden ?? (_ => false), Settings);

        return AssetSystem.Setup(ConfigUtil.FindBasePath(disk), "ualbion", AssetMapping.Global, disk, new FormatJsonUtil(), Mods, SettingsDir);
    }

    /// <param name="isComplete">
    /// With the real maps, clocks, fades and the screens for chests and merchants. Time only passes in <see cref="Run"/>.
    /// </param>
    /// <param name="random">Random numbers that a test decides</param>
    public HeadlessGame(bool isComplete = false, IComponent random = null)
    {
        Exchange = LoadAssets();
        State = new GameState();
        Observer = new TestObserver(!isComplete);
        Maps = isComplete ? null : new TestMapManager();
        if (Full) Exchange.Attach(new HoverKeeper()).Attach(new HdGraphics(IsReadingAhead));
        Exchange
            .Register<ICommonColors>(new CommonColors())
            .Register<IBatchManager<SpriteKey, SpriteInfo>>(new BatchManager<SpriteKey, SpriteInfo>(static (key, f) => f.CreateSpriteBatch(key)))
            .Attach(new MockGameFactory())
            .Attach(new MockCursorManager())
            .Attach(new GameWindow(720, 480, UiConstants.UiExtents.Width, UiConstants.UiExtents.Height))
            .Attach(isComplete ? new GameClock() : new TestClock())
            .Attach(BuildScenes())
            // From here on in the same order as in Albion.cs, as that decides who handles an event first
            .Attach(State)
            .Attach(Full ? new UAlbion.Game.State.Autosaver() : new Container("none"))
            .Attach(new UAlbion.Game.Magic.FieldMagic())
            .Attach(random ?? Random?.Invoke() ?? new RandomNumberGenerator())
            .Attach(new VideoManager());

        if (isComplete)
        {
            Exchange
                .Attach(new PlaceActionManager());
            if (Full) Exchange.Attach(new SoundTestGame.FakeOutput()).Attach(new UAlbion.Game.Audio.SoundSystem()).Attach(new UAlbion.Game.Gui.Menus.MainMenuLogic()).Attach(new UAlbion.Game.Gui.Menus.ExtrasMenuManager());
            Exchange
                .Attach(new SlowClock())
                .Attach(new IdleClock())
                .Attach(new CombatClock())
                .Attach(new ScreenFadeManager())
                .Attach(new CollisionManager())
                .Attach(new InventoryScreenManager())
                .Attach(new ItemTransitionManager());
        }

        Exchange
            .Attach(new EventChainManager())
            .Attach(new EventActionManager())
            .Attach(new Querier())
            .Attach(isComplete ? new MapManager() : Maps)
            .Attach(new SceneStack())
            .Attach(new TextFormatter())
            .Attach(new TextManager())
            .Attach(new LayoutManager())
            .Attach(new CombatManager())
            .Attach(Observer);

        Exchange.Raise(new SetSceneEvent(SceneId.Empty), null);
    }

    // As in the real game every scene has its own windows. Those of the scenes that aren't active don't receive events.
    static SceneManager BuildScenes()
    {
        var manager = new SceneManager();
        IScene[] scenes = [new EmptyScene(), new FlatScene(), new DungeonScene(), new InventoryScene(), new AutomapScene(), new CombatScene(), Full ? new MenuScene() : new TestMenuScene()];
        foreach (var scene in scenes)
        {
            if (Full && scene is AutomapScene) scene.Add(new UAlbion.Game.Gui.AutomapScreen());
            if (Full && scene is not MenuScene) scene.Add(new UAlbion.Game.Gui.Status.StatusBar());
            scene.Add(new DialogManager());
            scene.Add(new PaletteManager());
            if (scene is not (EmptyScene or TestMenuScene or MenuScene) && !(Full && scene is AutomapScene))
                scene.Add(new ConversationManager());
            if (Full && scene is FlatScene or DungeonScene) { scene.Add(new UAlbion.Game.Gui.Status.ClockWidget()); if (scene is DungeonScene) scene.Add(new UAlbion.Game.Gui.Status.Compass()); scene.Add(new UAlbion.Game.Gui.Status.MonsterEye()); }
            if (scene is InventoryScene)
                scene.Add(new UAlbion.Game.Gui.Inventory.InventoryInspector());
            if (scene is CombatScene)
                scene.Add(new MonsterFactory());
            manager.Add(scene);
        }

        return manager;
    }

    public void Do(string text)
    {
        var e = Event.Parse(text, out var error) ?? throw new FormatException(error);
        Do(e);
    }

    /// <summary>Raise an event and play on until everything it caused is over.</summary>
    public void Do(IEvent e)
    {
        var task = Exchange.RaiseA(e, null);
        Finish(() => task.IsCompleted, e.ToString());
    }

    public void Finish(Func<bool> isDone, string what)
    {
        for (int i = 0; !isDone(); i++)
        {
            if (i > 2000)
                throw new TimeoutException($"\"{what}\" never ends. Last texts: {string.Join(" | ", Observer.Texts.TakeLast(3))}");

            Exchange.Raise(new DismissMessageEvent(), null);
            Exchange.Raise(new EngineUpdateEvent(1.0f), null); // Long texts have to be scrolled
            Exchange.Raise(new IdleClockEvent(), null); // Films
            Exchange.Raise(new LayoutEvent(), null);
            Exchange.Raise(new RespondEvent(1), null);
        }

        // An event chain skips an event that fails, and goes on
        if (Observer.Errors.Count > 0)
            throw new InvalidOperationException($"\"{what}\" caused errors: {string.Join(" | ", Observer.Errors)}");
    }

    /// <summary>Let the time pass, without any input from the player. Only for the complete game.</summary>
    public void Run(float seconds)
    {
        const float frame = 1 / 30.0f;
        for (float t = 0; t < seconds; t += frame)
        {
            Exchange.Raise(new BeginFrameEvent(), null);
            Exchange.Raise(new EngineUpdateEvent(frame), null);
            Exchange.Raise(new LayoutEvent(), null);
            Exchange.FlushQueuedEvents();
        }
    }

    public SceneId Scene => Exchange.Resolve<ISceneManager>().ActiveSceneId;

    /// <summary>Everything that is open in the active scene</summary>
    public IEnumerable<IComponent> Windows => ConversationPlayer
        .Descendants((Component)Exchange.Resolve<IDialogManager>())
        .OfType<UAlbion.Game.Gui.Controls.Dialog>();

    /// <summary>Is the window that asks for the new leader open?</summary>
    public bool IsAskingForLeader => ConversationPlayer
        .Descendants((Component)Exchange.Resolve<IDialogManager>())
        .Any(x => x.GetType().Name == "PartyMemberPromptDialog");

    public T Query<T>(IQueryEvent<T> e) => Exchange.RaiseQuery(e, null);
    public IAssetManager Assets => Exchange.Resolve<IAssetManager>();
}

/// <summary>Any events as one chain</summary>
class TestEventSet(StringSetId texts, params EventNode[] nodes) : IEventSet
{
    public AssetId Id { get; init; } = new EventSetId(AssetType.EventSet, 999);
    public StringSetId StringSetId => texts;
    public IList<EventNode> Events => nodes;
    public IList<ushort> Chains => [0];
    public IList<ushort> ExtraEntryPoints => null;
    public ushort GetChainForEvent(ushort index) => 0;
    public DecompilationResult Decompiled { get; set; }
}

class TestObserver : Component
{
    public List<string> Texts { get; } = [];
    public List<IEvent> Seen { get; } = [];
    public List<IText> Messages { get; } = []; // At the bottom of the screen
    public List<string> Errors { get; } = [];
    public List<string> Sounds { get; } = []; // Those that last until the party leaves the map
    public bool IsGameOver { get; private set; }

    public TestObserver(bool skipDelays)
    {
        On<TextEvent>(e => Texts.Add(e.ToString()));
        On<DescriptionTextEvent>(e =>
        {
            if (e.Source != null)
            {
                Messages.Add(e.Source);
                Texts.Add(string.Concat(e.Source.GetBlocks().Select(x => x.Text))); // ToString knows the text in debug builds only
            }
        });
        On<GameOverEvent>(_ => IsGameOver = true);
        On<LogEvent>(e =>
        {
            if (e.Severity >= LogLevel.Error)
                Errors.Add(e.Message);
        });
        On<UnloadMapEvent>(_ => Sounds.Clear());
        On<SoundEvent>(e =>
        {
            if (e.Mode == SoundMode.LocalLoop && Context is EventContext { Source: { } source })
                Sounds.Add($"{e.SoundId} at {source.X}, {source.Y}");
        });
        On<NewGameEvent>(_ => IsGameOver = false);
        On<EncounterEvent>(e => Seen.Add(e));
        On<TeleportEvent>(e => Seen.Add(e));
        On<ShowMessageEvent>(e => Seen.Add(e));
        On<PartyMemberPromptEvent>(e => Seen.Add(e));
        if (skipDelays)
            OnAsync<WallClockTimerEvent>(_ => AlbionTask.CompletedTask);
    }
}

class TestClock : ServiceComponent<IClock>, IClock
{
    public float ElapsedTime => 0;
    public bool IsRunning { get; private set; }
    public TestClock()
    {
        On<StartClockEvent>(_ => IsRunning = true);
        On<StopClockEvent>(_ => IsRunning = false);
    }
}

/// <summary>The main menu without its picture and buttons</summary>
[Scene(SceneId.MainMenu)]
class TestMenuScene() : Container("Menu"), IScene
{
    bool _clockWasRunning;
    public ICamera Camera => null;

    protected override void Subscribed()
    {
        _clockWasRunning = Resolve<IClock>().IsRunning;
        Raise(new StopClockEvent());
    }

    protected override void Unsubscribed()
    {
        if (_clockWasRunning)
            Raise(new StartClockEvent());
    }
}

/// <summary>Provides the data of the current map and fires its chains, but doesn't build anything that can be seen.</summary>
class TestMapManager : ServiceComponent<IMapManager>, IMapManager
{
    public IMap Current { get; private set; }
    public TestMapManager()
    {
        OnAsync<LoadMapEvent>(async e =>
        {
            Raise(new UnloadMapEvent());
            RemoveAllChildren();
            var map = Resolve<IAssetManager>().LoadMap(e.MapId);
            Raise(new SetSceneEvent(map.MapType == MapType.ThreeD ? SceneId.World3D : SceneId.World2D));
            Current = AttachChild(new TestMap(e.MapId, map));
            foreach (var member in Resolve<IParty>()?.StatusBarOrder ?? [])
                member.SetPositionFunc(() => Vector3.One);
            await RaiseA(new MapInitEvent { IsSavedGame = e.IsSavedGame });
        });
        OnAsync<TeleportEvent>(async e =>
        {
            if (e.MapId != Current?.MapId)
                await Exchange.RaiseA(new LoadMapEvent(e.MapId), null);
        });
        On<PartyChangedEvent>(_ =>
        {
            foreach (var member in TryResolve<IParty>()?.StatusBarOrder ?? [])
                member.SetPositionFunc(() => Vector3.One);
        });
    }
}

class TestMap : Component, IMap
{
    public MapId MapId { get; }
    public MapType MapType => MapData.MapType;
    public Vector3 TileSize => Vector3.One;
    public float BaseCameraHeight => 0;
    public Direction PartyDirection => Direction.East;
    public (int X, int Y) PartyPosition => (1, 1);
    public IMapData MapData { get; }
    public List<(int X, int Y)> EnteredTiles { get; } = [];

    public TestMap(MapId id, IMapData data)
    {
        MapId = id;
        MapData = data;
        AttachChild(new ScriptManager());
        OnAsync<MapInitEvent>(e => e.IsSavedGame ? AlbionTask.CompletedTask : Fire(TriggerType.MapInit));
        On<PlayerEnteredTileEvent>(e => EnteredTiles.Add((e.X, e.Y)));
        OnAsync<HourElapsedEvent>(_ => Fire(TriggerType.EveryHour));
    }

    async AlbionTask Fire(TriggerType type)
    {
        var zones = new List<MapEventZone>();
        ((BaseMapData)MapData).GetZonesOfType(zones, type.ToBitField());
        foreach (var zone in zones)
            if (zone.Node != null)
                await RaiseA(new TriggerChainEvent(MapData, zone.Node.Id, new EventSource(MapId, type, zone.X, zone.Y)));
    }
}
