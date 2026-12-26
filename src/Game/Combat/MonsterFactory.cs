using System;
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

        // No two monsters are quite the same. In the original only the life points really vary: the attributes and
        // skills should as well, but a mistake in keeping them within their limits puts them back to the maximum.
        // The speed never varies: a few points less would cost most monsters a whole step in every round.
        bool onlyLifePoints = ReadVar(V.User.Debug.OriginalFaults);
        foreach (var attribute in sheet.Attributes.Enumerate())
            Vary(attribute, onlyLifePoints || attribute == sheet.Attributes.Speed, true);

        foreach (var skill in sheet.Skills.Enumerate())
            Vary(skill, onlyLifePoints, true);

        Vary(sheet.Combat.LifePoints, false, false);
        sheet.Magic.SpellPoints.Max = sheet.Magic.SpellPoints.Current;
        return new Monster(sheet, position);
    }

    void Vary(CharacterAttribute attribute, bool isFixed, bool isLimited)
    {
        attribute.Max = attribute.Current;
        var percentage = ReadVar(V.Game.Combat.StatRandomisationPercentage);
        int value = attribute.Current * (100 - percentage / 2 + Resolve<IRandom>().Generate(percentage + 1)) / 100;
        if (!isFixed)
            attribute.Current = (ushort)Math.Clamp(value, 0, isLimited ? attribute.Max : short.MaxValue);
    }
}
