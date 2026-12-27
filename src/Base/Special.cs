// ReSharper disable InconsistentNaming
// ReSharper disable UnusedMember.Global
namespace UAlbion.Base;

public enum Special : ushort
{
    SoundBank = 0,
    SystemStrings,
    UAlbionStrings,
    Words1,
    Words2,
    Words3,
    DummyObject,
    GameConfig,
    InputConfig,
    ItemNamesMultiLang,
    ItemNamesSingleLang,
    TiledNpcsLarge,
    TiledNpcsSmall,
    MapMusic,
    WordForms, // Other forms of the words of conversations, only in translations
    CharacterNames, // Only in translations and corrections, otherwise the names are in the sheets
    WordCorrections // Words of conversations that are shown in another way than the edition was published
}