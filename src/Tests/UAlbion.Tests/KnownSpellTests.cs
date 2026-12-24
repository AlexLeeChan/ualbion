using System;
using System.Collections.Generic;
using System.Linq;
using SerdesNet;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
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
}
