using System;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Save;

namespace UAlbion.Game.State;

/// <summary>
/// Versions of ours that wrote the mark 1 into a saved game counted the spells of a school from 0. Everything that somebody has
/// learned there gets its right number, exactly, because the file says who has written it. Games without any mark are read like
/// those of the original: they may be from one of our first versions, but nothing in them would prove it.
/// </summary>
public static class SpellNumberRepair
{
    const int CountedFromZero = 1;

    /// <returns>What was done, or null if there was nothing to do</returns>
    public static string Repair(SavedGame game, IAssetManager assets, ISpellManager spellManager)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(assets);
        if (game.Mark != CountedFromZero)
            return null;

        int count = 0;
        foreach (var (id, sheet) in game.Sheets)
            count += sheet.MoveLearnedSpells(assets.LoadSheet(id), spellManager);

        game.Mark = SavedGame.CurrentMark;
        return count > 0 ? $"This saved game is from an older version: {count} spells that were learned there got their right numbers" : null;
    }
}
