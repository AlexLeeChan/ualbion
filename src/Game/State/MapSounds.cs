using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;

namespace UAlbion.Game.State;

/// <summary>
/// Remembers which sounds the scripts have placed on the current map, so that they can be saved and started again
/// after loading.
/// </summary>
public class MapSounds : GameComponent
{
    const int TileSize2D = 16;
    readonly List<(int X, int Y, SoundEvent Event)> _sounds = [];

    public MapSounds()
    {
        On<UnloadMapEvent>(_ => _sounds.Clear());
        On<SoundEvent>(e =>
        {
            if (e.Mode != SoundMode.LocalLoop || Context is not EventContext { Source: { AssetId.Type: AssetType.Map } source })
                return;

            if (e.SoundId.IsNone) // Makes the place silent
                _sounds.RemoveAll(x => x.X == source.X && x.Y == source.Y);
            else if (e.RestartProbability != 0 && _sounds.Count < SavedGame.MaxSounds) // Zero = only once
                _sounds.Add((source.X, source.Y, e));
        });
    }

    int GetTileSize(IMapData map) => map is MapData3D map3d
        ? Assets.LoadLabyrinthData(map3d.LabDataId)?.EffectiveWallWidth ?? 512
        : TileSize2D;

    public void Save(SavedGame save, IMapData map)
    {
        int tileSize = GetTileSize(map);
        for (int i = 0; i < SavedGame.MaxSounds; i++)
        {
            save.Sounds[i] = null;
            if (i >= _sounds.Count)
                continue;

            var (x, y, e) = _sounds[i];
            save.Sounds[i] = SavedSound.Build(e.SoundId.ToDisk(AssetMapping.Global), e.Priority, e.Volume, e.RestartProbability, e.FrequencyOverride, x, y, tileSize);
        }
    }

    public void Restore(SavedGame save, IMapData map)
    {
        // The original also saves the voices of the people on the map there. We start those by ourselves.
        var fromScripts = new HashSet<SampleId>();
        foreach (var node in map.Events)
            if (node.Event is SoundEvent { Mode: SoundMode.LocalLoop } e)
                fromScripts.Add(e.SoundId);

        int tileSize = GetTileSize(map);
        var oldContext = Context;
        foreach (var sound in save.Sounds)
        {
            if (sound is not { IsUsed: true, Probability: > 0 })
                continue;

            var id = SampleId.FromDisk(sound.SampleNumber, AssetMapping.Global);
            if (!fromScripts.Contains(id))
                continue;

            var e = new SoundEvent(id, (byte)sound.Priority, (byte)sound.Volume, (byte)sound.Probability, sound.Frequency, SoundMode.LocalLoop);
            var (x, y) = (sound.X / tileSize, sound.Y / tileSize);
            _sounds.Add((x, y, e));

            // Where a sound comes from is part of the context
            Context = new EventContext(new EventSource(map.Id, TriggerType.MapInit, x, y), null);
            Raise(e);
        }

        Context = oldContext;
    }
}
