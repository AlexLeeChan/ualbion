using System;
using UAlbion.Api.Eventing;
using UAlbion.Config.Properties;
using UAlbion.Core;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

public class CombatManager : GameServiceComponent<ICombatManager>, ICombatManager
{
    /*
    CombatManager
    |--Battle
      |--List<Mob> _mobs
      |--Mob[] _tiles
      |--Sprite (background)
      |-- Mobs contain a Monster, created by the Battle
    |--CombatDialog (owned by DialogManager, but CombatManager asks for it to be created)


     */
    public CombatManager()
    {
        OnAsync<EncounterEvent>(Fight);
        OnAsync<EndCombatEvent>(OnCombatEnded);

        OnAsync<GameOverEvent>(_ => PartyWipedAsync());
        // A load / new game / scenario warp mid-combat must tear the battle down — the old
        // battle otherwise survives with stale sheet references and eats every combat event.
        On<SessionEndingEvent>(_ => AbortActiveBattle());
    }

    public bool IsFighting { get; private set; }
    Battle _currentBattle;
    IScene _battleScene;
    CombatResult _lastResult;

    // The rest of the event chain has to wait for the end of the fight: it usually depends on who won. If the leader
    // didn't make it, it also has to wait until the player has chosen a new one.
    async AlbionTask Fight(EncounterEvent e)
    {
        var context = Context as EventContext;
        if (context != null)
            context.LastEventResult = false;

        var done = new AlbionTaskCore("CombatManager.Fight");
        _lastResult = CombatResult.Retreat;
        if (!BeginCombat(e.GroupId, e.BackgroundId, done.Complete))
            return;

        IsFighting = true;
        await done.UntypedTask; // Never completes when another game begins
        _currentBattle = null;
        var result = _lastResult;
        if (result != CombatResult.PartyKilled)
            await RaiseA(new CheckLeaderEvent());
        IsFighting = false;

        if (context != null)
            context.LastEventResult = result is CombatResult.Victory or CombatResult.Surrender;
    }

    // The battle just vanishes, its scene is replaced by that of the next game
    void AbortActiveBattle()
    {
        IsFighting = false;
        if (_currentBattle == null)
            return;
        Info("[Combat] aborting live battle (load/new game supersedes it)");
        _currentBattle.Abort();
        _battleScene.Remove(_currentBattle);
        _currentBattle = null;
    }

    const int Evening = 19;
    const int Morning = 4;

    /// <summary>Four landscapes have a picture with colours of its own for the night (Enter_Combat). The others look as by day</summary>
    public static SpriteId AtHour(SpriteId background, int? hour)
    {
        if (hour is null or >= Morning and < Evening)
            return background;

        (Base.CombatBackground Day, Base.CombatBackground Night)[] pictures =
        [
            (Base.CombatBackground.Desert, Base.CombatBackground.DesertNight),
            (Base.CombatBackground.Forest, Base.CombatBackground.ForestNight),
            (Base.CombatBackground.Town, Base.CombatBackground.TownNight),
            (Base.CombatBackground.Plains2, Base.CombatBackground.ForestNight2)
        ];

        foreach (var (day, night) in pictures)
            if (background == (SpriteId)(CombatBackgroundId)day)
                return (SpriteId)(CombatBackgroundId)night;

        return background;
    }

    bool BeginCombat(MonsterGroupId groupId, SpriteId backgroundId, Action onEnded)
    {
        // Guard against empty/missing monster groups — e.g. a saved NPC slot typed MonsterGroup but
        // set to MonsterGroup.Empty (seen on Jirinaar save loads), or an encounter referencing a
        // group that doesn't load. Without this we'd push the combat scene, flash it, then instantly
        // "win" against nobody (Battle logs an error and ends). There is nothing to fight — bail.
        if (groupId.IsNone || Assets.LoadMonsterGroup(groupId) == null)
        {
            Warn($"Ignoring encounter with empty/missing monster group {groupId}");
            return false;
        }

        if (backgroundId.IsNone)
            backgroundId = Resolve<IMapManager>().Current.MapData.CombatBackgroundId;

        // The original engine asserts fatally when no combat background loads (combat.c:419
        // in MAIN.EXE fcn.0004ac00) — every original fight supplies one, and the combat
        // PALETTE is looked up from the background index. Monster combat gfx are painted
        // for the combat palettes (default pal.24 DungeonCombat), so without this fallback
        // any map lacking a CombatBackgroundId renders the monsters in the map palette
        // (e.g. all-white in Jirinaar). Deliberate deviation (ledger §8): Dungeon chosen as
        // the generic fallback because it uses the monster gfx default palette; the original
        // has no fallback at all (it fatally asserts) — fail-soft is strictly better here.
        if (backgroundId.IsNone)
            backgroundId = (SpriteId)(CombatBackgroundId)Base.CombatBackground.Dungeon;

        backgroundId = AtHour(backgroundId, TryResolve<IGameState>()?.Time.Hour);
        Raise(new PushSceneEvent(SceneId.Combat));

        // Combat music (docs/re/RE_COMBATAUDIO.md, fcn.0004ac00): entry stops music AND the ambient
        // bed, then plays the FIXED battle track Song 26 (CombatMusic2) — no terrain/background
        // selection exists in the original. Exit restores both via SetMapMusic (0x4ae1a).
        Raise(new Audio.FightMusicEvent(true));

        PaletteId paletteId = Assets.GetAssetProperty(backgroundId, AssetProps.Palette);
        if (!paletteId.IsNone)
            Raise(new LoadPaletteEvent(paletteId));

        var scene = Resolve<ISceneManager>().ActiveScene;
        var battle = new Battle(groupId, backgroundId);
        scene.Add(battle);
        _currentBattle = battle;
        _battleScene = scene;

        Raise(new DialogManager.CombatDialogEvent(battle));

        battle.Complete += () =>
        {
            scene.Remove(battle);
            Raise(new PopSceneEvent());
            if (_lastResult == CombatResult.PartyKilled)
            {
                // The film belongs to the scene behind the fight, otherwise its colours and its music vanish together with the fight
                Raise(new GameOverEvent()); // Doesn't come back to us
                onEnded();
                _ = PartyWipedAsync();
                return;
            }

            // Restore music + ambient like the original's SetMapMusic on combat exit.
            Raise(new Audio.FightMusicEvent(false));
            onEnded();
        };

        return true;
    }

    // Drive the post-combat sequence on EndCombatEvent. PartyKilled → play the GameOver
    // video then bounce back to the main menu (matches the original Albion's behaviour on
    // total-party-kill). Victory / Retreat fall through to whatever the Battle hooked up
    // via its Complete callback in BeginCombat.
    AlbionTask OnCombatEnded(EndCombatEvent e)
    {
        _lastResult = e.Result;
        if (e.Result == CombatResult.PartyKilled && _currentBattle == null) // Otherwise as soon as the fight has been cleared away
        {
            Raise(new GameOverEvent()); // Doesn't come back to us
            return PartyWipedAsync();
        }

        // When the last enemy gives up nothing special happens here: the event chain of its map goes on, shows the
        // films and leads to the last map.
        return AlbionTask.CompletedTask;
    }

    async AlbionTask PartyWipedAsync()
    {
        // Game-over music (fcn.00035541 plays Song 43 with ambient + samples stopped).
        Raise(new StopClockEvent());
        Raise(new Audio.GameOverMusicEvent());
        await RaiseA(new PlayAnimationEvent(Base.Video.GameOver, 0, 0, 1, 3, 0, 0));
        await RaiseA(new ShowMessageEvent(Base.SystemText.Misc_DeathEndsTheJourneyEveryoneInThePartyIsFatallyWoundedTheyDieSoonAfterwards));
        Raise(new ShowMapEvent()); // Takes the last picture of the film away, it would lie over that of the menu
        Raise(new PushSceneEvent(SceneId.MainMenu));
    }

}
