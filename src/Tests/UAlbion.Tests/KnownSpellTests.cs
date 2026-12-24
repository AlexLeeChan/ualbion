using System;
using System.Collections.Generic;
using System.Linq;
using SerdesNet;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

// Short names like A1 beside the tests number the rules of the original.
[Collection(GameDataCollection.Name)]
public class KnownSpellTests
{
    static List<Base.Spell> Known(CharacterSheet sheet) => sheet.Magic.KnownSpells.Select(x => (Base.Spell)x.Id).Order().ToList();

    [GameDataFact] // G1
    public void EverybodyKnowsHisOwnSpellsTest()
    {
        var game = new HeadlessGame();
        CharacterSheet Load(SheetId id) => game.Assets.LoadSheet(id);
        Assert.Equal([Base.Spell.ViewOfLife, Base.Spell.FrostSplinter, Base.Spell.LightHealing], Known(Load(Base.PartySheet.Sira)));
        Assert.Equal([Base.Spell.SmallFireball, Base.Spell.HealingD, Base.Spell.Boasting], Known(Load(Base.PartySheet.Mellthas)));
        Assert.Equal([Base.Spell.MapView, Base.Spell.HealingDC, Base.Spell.QuickWithdrawal, Base.Spell.Recuperation], Known(Load(Base.PartySheet.Harriet)));
        Assert.Equal([Base.Spell.Fireball, Base.Spell.LightningStrike, Base.Spell.FireRain, Base.Spell.Thunderbolt], Known(Load(Base.PartySheet.Khunag)));

        // Who made the game gave a strength to each spell that a monster knows, and only to those of its own school
        int count = 0;
        foreach (var id in Enum.GetValues<Base.MonsterSheet>())
        {
            var magic = Load(id).Magic;
            count += magic.KnownSpells.Count;
            Assert.All(magic.KnownSpells, x =>
            {
                Assert.True(magic.SpellStrengths.TryGetValue(x, out var strength) && strength > 0, $"{id}: {x}");
                Assert.NotEqual(0, (int)(magic.SpellClasses & game.Assets.LoadSpell(x).Class.ToFlag()));
            });
        }

        Assert.True(count > 40);
    }

    [GameDataFact] // G1
    public void ScriptsCountTheSpellsFromOneTest()
    {
        var game = new HeadlessGame();
        game.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
        game.Do("add_party_member PartyMember.Sira");
        var sira = (CharacterSheet)game.State.GetSheet(Base.PartySheet.Sira);
        game.Do("change_spells PartyMember.Sira DjiKas 13 SetToMaximum");
        Assert.Contains(Base.Spell.SleepSpores, Known(sira));
        Assert.Equal(5000, sira.Magic.SpellStrengths[Base.Spell.SleepSpores]); // That was in her data all the time
        game.Do("change_spells PartyMember.Sira DjiKas 6 SetToMinimum");
        Assert.DoesNotContain(Base.Spell.FrostSplinter, Known(sira));

        var action = EventAction.ForSpell(ActionType.CastSpell, game.Assets.LoadSpell(Base.Spell.ThornSnare), Base.PartyMember.Sira, null);
        Assert.Equal(1, action.Block);
    }

    [GameDataFact] // G1
    public void TheBitsInTheFileTest()
    {
        var game = new HeadlessGame();
        var sheet = game.Assets.LoadSheet(Base.PartySheet.Sira);
        using var writer = AlbionSerdes.CreateWriter();
        CharacterSheet.Serdes(sheet.Id, sheet, AssetMapping.Global, writer, game.Exchange.Resolve<ISpellManager>());
        var bytes = writer.GetMemory().Span;
        Assert.Equal(1u << 5 | 1u << 6 | 1u << 9, BitConverter.ToUInt32(bytes[0xF2..])); // The numbers of the original
    }

    // ------------------------------------------------------------------ saved games of our older versions

    /// <summary>Save a game with these bits for Sira's spells and this mark, as another version would have written it</summary>
    static SavedGame Rewrite(HeadlessGame game, int mark, uint siraBits)
    {
        var spells = game.Exchange.Resolve<ISpellManager>();
        var before = new SavedGame { Name = "old", MapId = Base.Map.Jirinaar };
        foreach (var id in new SheetId[] { Base.PartySheet.Tom, Base.PartySheet.Sira, Base.PartySheet.Mellthas })
            before.Sheets[id] = game.Assets.LoadSheet(id);
        before.Mark = mark;
        using var writer = AlbionSerdes.CreateWriter();
        SavedGame.Serdes(before, AssetMapping.Global, writer, spells);

        // Sira is the only one with exactly these spells
        var bytes = writer.GetMemory().ToArray();
        var known = BitConverter.GetBytes(SirasBits);
        int at = bytes.AsSpan().IndexOf(known);
        Assert.Equal(-1, bytes.AsSpan(at + 1).IndexOf(known));
        BitConverter.GetBytes(siraBits).CopyTo(bytes, at);
        using var reader = AlbionSerdes.CreateReader(bytes);
        return SavedGame.Serdes(null, AssetMapping.Global, reader, spells);
    }

    const uint SirasBits = 1 << 5 | 1 << 6 | 1 << 9;

    [GameDataFact]
    public void SpellsLearnedInOurOlderVersionsTest()
    {
        var game = new HeadlessGame();
        var spells = game.Exchange.Resolve<ISpellManager>();
        Base.Spell[] initial = [Base.Spell.ViewOfLife, Base.Spell.FrostSplinter, Base.Spell.LightHealing];

        // There Thorn snare, the first one, had bit 0, and Light healing, the ninth, bit 8. She knows that one already
        var ours = Rewrite(game, 1, SirasBits | 1 << 0 | 1 << 3 | 1 << 8);
        Assert.Equal(1, ours.Mark);
        Assert.Contains("3 spells", SpellNumberRepair.Repair(ours, game.Assets, spells), StringComparison.Ordinal);
        Assert.Equal([Base.Spell.ThornSnare, Base.Spell.Hurry, .. initial], Known(ours.Sheets[Base.PartySheet.Sira]));
        Assert.Equal(SavedGame.CurrentMark, ours.Mark);
        Assert.Null(SpellNumberRepair.Repair(ours, game.Assets, spells)); // Only once
        Assert.Equal([Base.Spell.ThornSnare, Base.Spell.Hurry, .. initial], Known(ours.Sheets[Base.PartySheet.Sira]));

        // The original, and those who count like it
        foreach (int mark in new[] { 0, SavedGame.CurrentMark })
        {
            var right = Rewrite(game, mark, SirasBits | 1 << 1);
            Assert.Null(SpellNumberRepair.Repair(right, game.Assets, spells));
            Assert.Equal([Base.Spell.ThornSnare, .. initial], Known(right.Sheets[Base.PartySheet.Sira]));
            Assert.Equal(mark, right.Mark);
        }
    }

    [GameDataFact]
    public void NewGamesHaveTheMarkTest()
    {
        var game = new HeadlessGame();
        game.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
        Assert.Equal(2, new SavedGame().Mark);
        Assert.StartsWith("AlbionHD 2", System.Text.Encoding.ASCII.GetString(new SavedGame().UnkCC), StringComparison.Ordinal);

        // A game without a mark gets the newest one, and nobody touches its spells
        var original = Rewrite(game, 0, SirasBits | 1 << 1);
        SpellNumberRepair.Repair(original, game.Assets, game.Exchange.Resolve<ISpellManager>());
        MapFlagRepair.Repair(original, game.Assets);
        Assert.Equal(SavedGame.CurrentMark, original.Mark);
        Assert.Contains(Base.Spell.ThornSnare, Known(original.Sheets[Base.PartySheet.Sira]));
    }
}
