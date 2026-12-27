using UAlbion.Api.Visual;

namespace UAlbion.Core.Visual;

/// <summary>Pictures that stay on the graphics card although nobody shows them now, so that they can be shown at once</summary>
public interface ICardPictures
{
    /// <summary>If it isn't there yet it is sent in small pieces, a few with every frame. As soon as somebody shows it the rest comes at once</summary>
    void Keep(ITexture texture);
    void Forget(ITexture texture);

    /// <summary>All of it is there</summary>
    bool IsThere(ITexture texture);

    /// <summary>How much the card has, in bytes</summary>
    long Capacity { get; }
}
