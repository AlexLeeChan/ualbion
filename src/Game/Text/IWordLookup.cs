using System.Collections.Generic;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Text;

public interface IWordLookup
{
    /// <summary>The word that the player typed. Other forms of it, missing accents and the word of the original language do as well</summary>
    WordId Parse(string s);

    /// <summary>
    /// All the words that the player can have meant, in groups: first those that are written or declined like that, then those that are
    /// when nobody cares for accents, last those of the original language. In a translation several words can share a form: who reads "ovoce"
    /// on a thing doesn't know whether the original says "fruit" or "fruits". It's up to the partner which one he knows.
    /// A language with texts of its own has the way of the original, which is one word or none.
    /// </summary>
    IReadOnlyList<IReadOnlyList<WordId>> ParseAll(string s);

    /// <summary>The word of a marker in a text. The markers keep the words of the original language in all translations</summary>
    WordId ParseMarker(string s);

    /// <summary>
    /// What somebody can mean who chose this word: the words of the original, each with all its numbers. The first one is that of the
    /// word itself. There are more if several words of the original have the same one in a translation, or several words of the English
    /// edition in another one.
    /// </summary>
    IReadOnlyList<IReadOnlyList<WordId>> GetMeanings(WordId word);

    /// <summary>
    /// The number of the word when words with the same spelling are only counted once. Saved games use it
    /// for the memory of conversations. Null if the word is unknown.
    /// </summary>
    ushort? GetMergedIndex(WordId word);
    /// <summary>In capital letters, to compare it</summary>
    string GetText(WordId id, string language);

    /// <summary>As it is written in the list of words</summary>
    string GetShownText(WordId id);
}