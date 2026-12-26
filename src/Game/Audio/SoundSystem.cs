using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;

namespace UAlbion.Game.Audio;

/// <summary>What the rest of the game has to know about the sound</summary>
public interface ISoundSystem
{
    /// <summary>The kind of music that belongs to the map now. Events can change it, and it is saved.</summary>
    int MapMusic { get; }
}

/// <summary>
/// Which song is played, and which sounds. The rules are those of the original (SOUND.C, Set_music, Sound_event), see
/// <see cref="SoundMixer"/> for the sounds. Without an <see cref="ISoundOutput"/> it stays silent.
/// </summary>
public class SoundSystem : GameServiceComponent<ISoundSystem>, ISoundSystem
{
    const float SecondsPerUpdate = 1.0f / 20;
    static readonly SongId FightSong = new((AssetId)(SongId)Base.Song.CombatMusic2);
    static readonly SongId GameOverSong = new((AssetId)(SongId)Base.Song.HalfBrokenMidi);

    readonly NpcVoices _voices;
    SoundMixer _mixer;
    ISoundOutput _output;
    float _elapsed;
    bool _areEffectsOn = true; // Unless a script, the end or silence has switched them off
    bool _isPaused; // By the main menu or a film, which know nothing about that

    public int MapMusic { get; private set; }
    public SongId Song { get; private set; }
    public SongId Ambient { get; private set; }
    public SoundMixer Mixer => _mixer;

    public SoundSystem()
    {
        _voices = AttachChild(new NpcVoices(() => Prepare() ? _mixer : null));

        On<SoundEvent>(Play);
        On<SoundEffectEvent>(Play);
        On<SongEvent>(e => SetMusic(e.SongId.Id));
        On<AmbientEvent>(e => PlayAmbient(e.SongId));
        On<SetMapMusicEvent>(e => MapMusic = e.Music);
        On<PlayMapMusicEvent>(_ => SetMusic(MapMusic));
        On<FightMusicEvent>(OnFight);
        On<GameOverMusicEvent>(_ =>
        {
            PlaySong(GameOverSong);
            PlayAmbient(SongId.None);
            SwitchEffects(false); // Until the next map. From then on the places can be heard again too
            if (_mixer != null)
                _mixer.LocatedOn = true;
        });
        On<SoundFxOffEvent>(_ => SwitchEffects(false));
        On<PauseSoundEvent>(e =>
        {
            if (!Prepare()) return;
            _output.IsPaused = _isPaused = e.IsPaused;
            SwitchEffects(_areEffectsOn);
        });
        On<MuteEvent>(_ => Silence());
        On<SessionEndingEvent>(_ =>
        {
            Silence();
            if (_mixer != null)
                _mixer.LocatedOn = true; // A fight may be over with it
        });
        On<UnloadMapEvent>(_ =>
        {
            _voices.Forget();
            _mixer?.ClearLocated();
        });
        On<MapInitEvent>(_ => SwitchEffects(true));
        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
    }

    bool Prepare()
    {
        if (_mixer != null)
            return true;

        _output = TryResolve<ISoundOutput>();
        var random = TryResolve<IRandom>();
        if (_output == null || random == null)
            return false;

        _mixer = new SoundMixer(_output, random);
        return true;
    }

    void SwitchEffects(bool on)
    {
        _areEffectsOn = on;
        if (Prepare())
            _mixer.SwitchEffects(on && !_isPaused);
    }

    void Silence()
    {
        PlaySong(SongId.None);
        PlayAmbient(SongId.None);
        _voices.Forget();
        _mixer?.ClearLocated();
        SwitchEffects(false);
    }

    /// <summary>Music that is already playing goes on, as well when the number doesn't stand for anything</summary>
    void SetMusic(int music)
    {
        var table = Assets.LoadMapMusic();
        if (table == null)
        {
            Warn("The lists of songs were not found in MAIN.EXE");
            return;
        }

        if (!table.TryGet(music, out int song, out int ambient))
            return;

        PlaySong(song == 0 ? SongId.None : new SongId(AssetType.Song, song));
        PlayAmbient(ambient == 0 ? SongId.None : new SongId(AssetType.Song, ambient));
    }

    void PlaySong(SongId id)
    {
        if (Song == id)
            return;

        Song = id;
        if (Prepare())
            _output.PlaySong(id);
    }

    void PlayAmbient(SongId id)
    {
        if (Ambient == id)
            return;

        Ambient = id;
        if (Prepare())
            _output.PlayAmbientSong(id);
    }

    void OnFight(FightMusicEvent e)
    {
        if (Prepare())
            _mixer.LocatedOn = !e.IsFighting;

        if (e.IsFighting)
        {
            PlayAmbient(SongId.None);
            PlaySong(FightSong);
        }
        else SetMusic(MapMusic);
    }

    void Play(ISoundEvent e)
    {
        switch (e.Mode)
        {
            case SoundMode.MapMusic:
                const int thatOfTheMap = 255;
                if (e.SoundId.Id != thatOfTheMap)
                    MapMusic = e.SoundId.Id;
                SetMusic(MapMusic);
                break;

            case SoundMode.Jingle:
                if (Prepare())
                    _output.PlayJingle(new SongId(AssetType.Song, e.SoundId.Id));
                break;

            case SoundMode.GlobalOneShot:
                if (!e.SoundId.IsNone && Prepare())
                    _mixer.Play(e.SoundId, e.Priority, e.Volume, e.RestartProbability, e.FrequencyOverride);
                break;

            case SoundMode.LocalLoop:
                if (Context is not EventContext { Source: { AssetId.Type: AssetType.Map } source } || !Prepare())
                    break;

                var (x, y) = (source.X + 0.5f, source.Y + 0.5f);
                if (e.SoundId.IsNone)
                    _mixer.RemoveLocatedAt(x, y);
                else
                    _mixer.AddLocated(e.SoundId, e.Priority, e.Volume, e.RestartProbability, e.FrequencyOverride, x, y);
                break;
        }
    }

    void Update(float seconds)
    {
        _elapsed += seconds;
        if (_elapsed < SecondsPerUpdate || !Prepare())
            return;

        _elapsed = Math.Min(_elapsed - SecondsPerUpdate, SecondsPerUpdate);
        MoveListener();
        _mixer.Update();
    }

    /// <summary>While the party isn't on the map, for example in the inventory, everything is heard from its last place</summary>
    void MoveListener()
    {
        var scene = TryResolve<ISceneManager>()?.ActiveSceneId;
        var map = TryResolve<IMapManager>()?.Current;
        if (map == null)
            return;

        if (scene == SceneId.World3D)
        {
            if (TryResolve<ICameraProvider>()?.Camera is not { } camera)
                return;

            _mixer.ListenerX = camera.Position.X / map.TileSize.X;
            _mixer.ListenerY = camera.Position.Z / map.TileSize.Z;
            _mixer.ListenerAngle = MathF.Atan2(camera.LookDirection.X, -camera.LookDirection.Z);
        }
        else if (scene == SceneId.World2D && TryResolve<IParty>()?.Leader is { } leader)
        {
            Vector3 position = leader.GetPosition();
            (_mixer.ListenerX, _mixer.ListenerY, _mixer.ListenerAngle) = (position.X, position.Y, 0);
        }

        _mixer.Range = SoundPlacement.RangeOf(map.MapType);
    }
}

/// <summary>Remembers which music belongs to the map, without playing it</summary>
public class SetMapMusicEvent(int music) : GameEvent { public int Music { get; } = music; }
public class PlayMapMusicEvent : GameEvent;
public class FightMusicEvent(bool isFighting) : GameEvent { public bool IsFighting { get; } = isFighting; }
public class GameOverMusicEvent : GameEvent;

/// <summary>Everything is silent in the main menu and during a film with sound. The songs go on afterwards.</summary>
public class PauseSoundEvent(bool isPaused) : GameEvent { public bool IsPaused { get; } = isPaused; }
