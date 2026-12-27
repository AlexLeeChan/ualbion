#include "SpriteSF.h.frag"
#include "CommonResources.glsl"

vec4 Pal(float color)
{
	if ((uFlags & SKF_ZERO_OPAQUE) != 0 && color == 0)
		return vec4(0, 0, 0, 1.0f);

	float palHeight = textureSize(sampler2D(uDayPalette, uPaletteSampler), 0).y; //! float palHeight = 1;
	vec2 uv = PaletteUv(color, uPaletteFrame, palHeight);
	vec4 day = texture(sampler2D(uDayPalette, uPaletteSampler), uv); //! vec4 day = vec4(0);
	vec4 night = texture(sampler2D(uNightPalette, uPaletteSampler), uv); //! vec4 night = vec4(0);
	return PaletteAtNight(day, night, uPaletteBlend, color);
}

// Shapes in one colour, e.g. somebody who is frozen. See SpriteFlags
vec3 SilhouetteColor(uint flags)
{
	if (flags == SF_SILHOUETTE_ICE) return vec3(0.63f, 0.63f, 1.0f);
	if (flags == SF_SILHOUETTE_GREEN) return vec3(0.5f, 1.0f, 0.5f);
	if (flags == SF_SILHOUETTE_ORANGE) return vec3(1.0f, 0.5f, 0.0f);
	if (flags == SF_SILHOUETTE_PALE) return vec3(0.86f, 0.71f, 0.71f);
	if (flags == SF_SILHOUETTE_FIRE) return vec3(0.63f, 0.0f, 0.0f);
	return vec3(0.0f);
}

void main()
{
    vec2 uv = iTexPosition;

    if ((uFlags & SKF_CLAMP_EDGES) != 0)
		uv = vec2(clamp(uv.x, iUvClamp.x, iUvClamp.z), clamp(uv.y, iUvClamp.y, iUvClamp.w));

    vec4 color = 
		((uFlags & SKF_USE_ARRAY_TEXTURE) != 0)
		? texture(sampler2DArray(uSpriteArray, uSpriteSampler), vec3(uv, iLayer)) //! ? vec4(1.0f)
		: texture(sampler2D(uSprite, uSpriteSampler), uv); //! : vec4(1.0f);

    float paletteIndex = 0.0f;
    if ((uFlags & SKF_USE_PALETTE) != 0)
        paletteIndex = color[0] * 255.0f + 0.5f;
    else if ((uFlags & SKF_SHADE_PALETTE) != 0)
        paletteIndex = color.a * 255.0f + 0.5f;

    if ((uFlags & SKF_USE_PALETTE) != 0)
        color = Pal(color[0]);
    else if ((uFlags & SKF_SHADE_PALETTE) != 0)
        color = ShadePaletteEntry(Pal(color.a), color);

    bool isInWorld = (uFlags & SKF_NO_TRANSFORM) == 0;
    if (isInWorld && (uFlags & (SKF_USE_PALETTE | SKF_SHADE_PALETTE)) == 0)
        color = vec4(AtNight(color.rgb, color.rgb, uPaletteBlend), color.a);
    if (isInWorld && (iFlags & SF_HIGHLIGHT) != 0)
        color = vec4(Highlight(color.rgb), color.a);

    // Things in the world get darker with the distance, or turn grey in the open. Light sources in the pictures stay as they are
    if (uShade.x > 0.0f && isInWorld && (iFlags & SF_UNSHADED) == 0)
    {
        bool isLuminous = paletteIndex >= uShade.w;
        float planeDepth = -(uView * vec4(iWorldPosition, 1)).z;
        if (!isLuminous)
            color = vec4(mix(color.rgb, uShadeColor.rgb, ShadeAmount(uShade, planeDepth, 0.0f)), color.a);
    }

    if ((iFlags & SF_GRADIENT_PIXELS) != 0)
    {
        vec2 subPixelPos = smoothstep(0, 1, 1 - fract(uv * uTexSize));
        color = color * vec4(vec3(subPixelPos.x * subPixelPos.y + 0.4), 1.0);
    }

#ifdef DEBUG
    // Outline
    if ((uEngineFlags & EF_SHOW_BOUNDING_BOXES) != 0 && (iFlags & SF_NO_BOUNDING_BOX) == 0)
    {
        vec2 factor = step(vec2(0.02), min(iNormCoords, 1.0f - iNormCoords));
        color = mix(color, vec4(1.0f), 1.0f - min(factor.x, factor.y));
    }

    if ((uEngineFlags & EF_SHOW_CAMERA_POSITION) != 0)
    {
		vec2 screenCoords = gl_FragCoord.xy / uResolution;
        float dist = length(vec3(screenCoords, 0) - vec3(0.5, 0.5, 0));
        if (dist < 0.01)
            color = mix(color, vec4(1.0f, 0.0f, 0.0f, 1.0f), 0.4f);
    }

    if (!isInWorld && (iFlags & SF_HIGHLIGHT) != 0) color = color * 1.2;
    if ((iFlags & SF_RED_TINT)   != 0) color = vec4(color.x * 1.5f + 0.3f, color.yz * 0.7f,                       color.w);
    if ((iFlags & SF_GREEN_TINT) != 0) color = vec4(color.x * 0.7f,        color.y * 1.5f + 0.3f, color.z * 0.7f, color.w);
    if ((iFlags & SF_BLUE_TINT)  != 0) color = vec4(color.xy * 0.7f,       color.z * 1.5f + 0.3f,                 color.w);
#endif

    float depth = /*(color.w == 0.0f) ? 1.0f : */ gl_FragCoord.z;
    if (color.w == 0.0f) discard;

    if ((iFlags & SF_SILHOUETTE_MASK) != 0)
        color = vec4(SilhouetteColor(iFlags & SF_SILHOUETTE_MASK), 1.0f);

    if ((iFlags & SF_SHINE) != 0)
        color.a *= min(1.0f, (color.r + color.g + color.b) * 0.667f);

    if ((iFlags & SF_DROP_SHADOW) != 0)
        color = vec4(0.0f, 0.0f, 0.0f, 1.0f);

    if ((iFlags & 0xff000000) != 0) // High order byte = opacity
    {
        float opacity = (((iFlags & 0xff000000) >> 24) / 255.0f);
        color = vec4(color.xyz, color.w * opacity);
    }

#ifdef DEBUG
    if ((uEngineFlags & EF_RENDER_DEPTH) != 0)
		color = DepthToColor(depth);
#endif

    oColor = color;
    gl_FragDepth = ((uEngineFlags & EF_FLIP_DEPTH_RANGE) != 0) ? 1.0f - depth : depth;
}

