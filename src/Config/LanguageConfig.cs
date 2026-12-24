using System.Text.Json.Serialization;

namespace UAlbion.Config;

public class LanguageConfig
{
    [JsonIgnore] public string Id { get; set; }
    public string DisplayName { get; set; }
    public string ShortName { get; set; }

    /// <summary>The language of everything that isn't translated. Null for the languages of the original game, those are complete</summary>
    public string Fallback { get; set; }

    /// <summary>Whose alphabet is used to sort, e.g. "cs-CZ"</summary>
    public string Culture { get; set; }
}