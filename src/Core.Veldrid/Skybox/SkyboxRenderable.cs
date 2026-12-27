using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using Veldrid;
using VeldridGen.Interfaces;

namespace UAlbion.Core.Veldrid.Skybox;

public sealed class SkyboxRenderable : Component, ISkybox
{
    readonly SkyboxManager _manager;
    readonly SingleBuffer<SkyboxUniformInfo> _uniformBuffer;

    internal SkyboxRenderable(ITextureHolder texture, SkyboxColourMode colourMode, ISamplerHolder sampler, SkyboxManager manager, ICamera camera, float height)
    {
        ArgumentNullException.ThrowIfNull(texture);
        ArgumentNullException.ThrowIfNull(sampler);
        _manager = manager;
        ColourMode = colourMode;

        _uniformBuffer = new SingleBuffer<SkyboxUniformInfo>(new SkyboxUniformInfo(), BufferUsage.UniformBuffer, "SpriteUniformBuffer");
        ResourceSet = new SkyboxResourceSet
        {
            Name = $"RS_Sky:{texture.Name}",
            Texture = texture,
            Sampler = sampler,
            Uniform = _uniformBuffer
        };

        AttachChild(_uniformBuffer);
        AttachChild(ResourceSet);

        On<EngineUpdateEvent>(_ =>
        {
            // The picture is part of the horizon, so it has to follow the angles of the view and not the pixels
            var projection = camera.ProjectionMatrix;
            float up = projection.M22 < 0 ? -1 : 1;
            var place = Placement ?? new SkyPlacement(12, height * 0.94f, 429, 0, 0);

            _uniformBuffer.Data = new SkyboxUniformInfo
            {
                uYaw = place.Offset - camera.Yaw,
                uPicturesPerRadian = place.PicturesPerTurn / MathF.Tau,
                uHorizonRow = place.HorizonRow / height,
                uPicturesPerSlope = place.FocalHeight / height,
                uFrame = new Vector4(projection.M11, projection.M22 * up, -projection.M32 * up, 0),
                uOutside = new Vector4(place.Colour / 255.0f, 0, 0, 0),
                uColourMode = ColourMode
            };
        });

    }

    public SkyPlacement Placement { get; set; }
    public bool IsVisible { get; set; } = true;
    public string Name => ResourceSet.Texture.Name;
    public DrawLayer RenderOrder => DrawLayer.Background;
    public SkyboxColourMode ColourMode { get; }
    internal SkyboxResourceSet ResourceSet { get; }

    public void Dispose()
    {
        _uniformBuffer?.Dispose();
        ResourceSet?.Dispose();
        _manager.DisposeSkybox(this);
    }
}