#include "FullscreenQuadSF.h.frag"

void main()
{
    // The picture can be larger than the window (GameWindow.GetPictureSize). Four places, so that every pixel of it counts for as much as it covers
    // (up to two and a half times as large, that is in all windows larger than 500 x 330)
    vec2 size = vec2(textureSize(sampler2D(uTexture, uSampler), 0)); //! vec2 size = vec2(1);
    vec2 perPixel = abs(vec2(dFdx(iNormCoords.x), dFdy(iNormCoords.y))) * size;
    vec2 d = max(perPixel - 1.0f, 0.0f) * 0.5f / size;
    vec4 c = 0.25f * (texture(sampler2D(uTexture, uSampler), iNormCoords + d) //! vec4 c = vec4(1);
        + texture(sampler2D(uTexture, uSampler), iNormCoords - d)
        + texture(sampler2D(uTexture, uSampler), iNormCoords + vec2(d.x, -d.y))
        + texture(sampler2D(uTexture, uSampler), iNormCoords + vec2(-d.x, d.y)));

    // #71: optional gamma correction at the final composite. uGamma == 1 leaves the image untouched
    // (the default, so the vanilla look is unchanged); other values brighten/darken the midtones.
    if (uGamma != 1.0f)
        c = vec4(pow(max(c.rgb, vec3(0.0f)), vec3(1.0f / uGamma)), c.a);

    oColor = c;
}
