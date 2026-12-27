namespace UAlbion.Formats.Assets.Sheets;

public static class PlayerConditionMasks
{
    /// <summary>With any of these a character can neither speak nor react.</summary>
    public const PlayerConditions CannotAct =
        PlayerConditions.Unconscious | PlayerConditions.Paralysed | PlayerConditions.Fleeing | PlayerConditions.Asleep;

    /// <summary>With any of these a character can't lead the party.</summary>
    public const PlayerConditions CannotLead =
        CannotAct | PlayerConditions.Insane | PlayerConditions.Panicking;

    /// <summary>With any of these nobody can have a conversation with him.</summary>
    public const PlayerConditions CannotTalk =
        PlayerConditions.Unconscious | PlayerConditions.Paralysed | PlayerConditions.Insane | PlayerConditions.Asleep;

    public static bool CanAct(ICharacterSheet sheet) => sheet != null && ((sheet.Combat?.Conditions ?? 0) & CannotAct) == 0;
    public static bool CanLead(ICharacterSheet sheet) => sheet != null && ((sheet.Combat?.Conditions ?? 0) & CannotLead) == 0;
}
