#include "SkyBoxSF.h.frag"
#include "CommonResources.glsl"

vec4 Pal(float color)
{
	float u = (color * 255.0f/256.f) + (0.5f/256.0f);
    float v = fract((uPaletteFrame + 0.5f) / textureSize(sampler2D(uDayPalette, uPaletteSampler), 0).y); //! float v = 0; 
    vec2 uv = vec2(u, v);

	vec4 day = texture(sampler2D(uDayPalette, uPaletteSampler), uv); //! vec4 day = vec4(0);
	vec4 night = texture(sampler2D(uNightPalette, uPaletteSampler), uv); //! vec4 night = vec4(0);
	return PaletteAtNight(day, night, uPaletteBlend, color);
}

void main()
{
	vec2 slope = vec2(iTexPosition.x, uFrame.z - iTexPosition.y) / uFrame.xy;
	vec2 uv = vec2((uYaw + atan(slope.x)) * uPicturesPerRadian, uHorizonRow + slope.y * uPicturesPerSlope);
	vec4 color = texture(sampler2D(uTexture, uSampler), uv); //! vec4 color;

	if (uColourMode == SKY_PALETTE)
		oColor = Pal(color[0]);
	else if (uColourMode == SKY_SHADE_PALETTE)
		oColor = ShadePaletteEntry(Pal(color.a), color);
	else
		oColor = vec4(AtNight(color.rgb, color.rgb, uPaletteBlend), color.a);

	if (uv.y < 0.0f || uv.y > 1.0f)
		oColor = vec4(Pal(uOutside.x).rgb, 1.0f);

	gl_FragDepth = 1.0f;
}

