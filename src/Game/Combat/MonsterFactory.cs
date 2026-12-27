using System;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Combat;

public class MonsterFactory : ServiceComponent<IMonsterFactory>, IMonsterFactory
{
    public Monster BuildMonster(MonsterId mobId, int position)
    {
        var assets = Resolve<IAssetManager>();
        var sheet = assets.LoadSheet(mobId).DeepClone(Resolve<ISpellManager>());

        // No two monsters are quite the same, but only in their life points. The original means to vary the attributes and skills as well and
        // draws a number for each of them, but keeping them within their limits always puts them back to the full value.
        foreach (var value in sheet.Attributes.Enumerate().Concat(sheet.Skills.Enumerate()))
            Vary(value);

        var life = sheet.Combat.LifePoints;
        life.Current = (ushort)Math.Clamp(Vary(life), 0, short.MaxValue);
        sheet.Magic.SpellPoints.Max = sheet.Magic.SpellPoints.Current;
        return new Monster(sheet, position);
    }

    /// <summary>From here on the present value is the most there can be. Returns up to five in a hundred more or less</summary>
    int Vary(CharacterAttribute value)
    {
        value.Max = value.Current;
        var percentage = ReadVar(V.Game.Combat.StatRandomisationPercentage);
        return value.Current * (100 - percentage / 2 + Resolve<IRandom>().Generate(percentage + 1)) / 100;
    }
}
