namespace UAlbion.Game;

public interface IScreenFade
{
    /// <summary>True while a scene has faded the screen out, i.e. the player can't see the map.</summary>
    bool IsDark { get; }
}
