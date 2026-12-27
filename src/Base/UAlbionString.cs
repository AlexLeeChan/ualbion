namespace UAlbion.Base;

public enum UAlbionString
{
    LanguageLabel = 0,
    TakeAll = 1,
    GivenToAnother = 2, // Who, what, to whom
    LeftBehind = 3, // Who, what
    NoRoomForGift = 4, // Who, what
    Extras = 5,
    ExtrasTitle = 6,
    Rendering3D = 7,
    SmoothTextures = 8,
    HighlightInteractable = 9,
    DistanceFog = 10,
    BumpMapping = 11,
    Interface = 12,
    Minimap3D = 13,
    ContextMenuReachLimit = 14,
    ClassicMainMenu = 15,
    Gamma = 17, // 16 was a choice that is gone
    On = 18,
    Off = 19,
    Audio = 20,
    Gameplay = 21,
    Display = 22,
    Done = 23,
    UnnamedSave = 24,
    Autosave = 25,
    CannotSaveNow = 26,
    DisplayMode = 27,
    Windowed = 28,
    Fullscreen = 29,
    MapSize = 30,
    MapSizeSmall = 31, // The three in the order of UAlbion.Game.Entities.MapSize
    MapSizeMedium = 32,
    MapSizeOriginal = 33,
    PeopleSize = 34,
    PeopleSizeOriginal = 35, // The three in the order of UAlbion.Game.Entities.PeopleSize
    PeopleSizeLarger = 36,
    PeopleSizeLarge = 37,
    NewerSavedGame = 38, // Its format, the newest one that is known here
    TurnSpeed = 39,
    TurnSpeedNormal = 40, // The three in the order of UAlbion.Game.Entities.Map3D.TurnSpeed
    TurnSpeedFaster = 41,
    TurnSpeedFastest = 42,
    SaveTime = 43, // Not shown, it tells how: day d, month M (MMM = its English name), year yyyy, hour H, minute mm. This year
    SaveTimeWithYear = 44,
    SaveTimeInGame = 45, // Day, time
    NewSavedGame = 46,
    DamagedSavedGame = 47, // Its number
    HdGraphics = 48,
    HdGraphicsWorking = 49,
    DamagedSavedGames = 50, // Their numbers
    SaveFailed = 51, // The number of the place
    SavedWhileInUse = 52,
}