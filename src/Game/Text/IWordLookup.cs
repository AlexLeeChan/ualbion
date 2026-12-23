using System.Collections.Generic;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Text;

public interface IWordLookup
{
    WordId Parse(string s);
    IEnumerable<WordId> GetHomonyms(WordId word);

    /// <summary>
    /// The number of the word when words with the same spelling are only counted once. Saved games use it
    /// for the memory of conversations. Null if the word is unknown.
    /// </summary>
    ushort? GetMergedIndex(WordId word);
    string GetText(WordId id, string language);
}