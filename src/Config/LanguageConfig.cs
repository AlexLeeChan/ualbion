using System.Text.Json.Serialization;

namespace UAlbion.Config;

public class LanguageConfig
{
    [JsonIgnore] public string Id { get; set; }
    public string DisplayName { get; set; }
    public string ShortName { get; set; }

    /// <summary>The language of everything that isn't there in this one</summary>
    public string Fallback { get; set; }

    /// <summary>
    /// A language of the original game. Its texts have markers with words of their own, and its spelling decides what is one word. The
    /// texts of a translation keep the markers of the language they are translated from.
    /// </summary>
    public bool IsOriginal { get; set; }

    /// <summary>Whose alphabet is used to sort, e.g. "cs-CZ"</summary>
    public string Culture { get; set; }
}