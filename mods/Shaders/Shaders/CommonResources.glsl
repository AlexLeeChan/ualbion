//!#version 450
//#extension GL_KHR_vulkan_glsl: enable

#define DEPTH_COLOR(depth) (vec4(       \
    (int((depth) * 1024) % 10) / 10.0f, \
	20 * (max((depth), 0.95) -0.95),    \
	20 *  min((depth), 0.05), 1.0f))

uint Oscillate(uint x, uint frameCount)
{
	if (frameCount < 2) return 0;
	const uint period = 2 * (frameCount - 1);
	const uint y = x % period;
	return (y >= frameCount) ? period - y : y;
}

uint Cycle(uint x, uint frameCount)
{
	return x % frameCount;
}

vec4 NumToColor(uint num)
{
	const uint nibble1 = (num & 0xff0000) >> 16;
	const uint nibble2 = (num & 0xff00) >> 8;
	const uint nibble3 = num & 0xff;
	return vec4(nibble1 / 255.0f, nibble2 / 255.0f, nibble3 / 255.0f, 1.0f);
}

vec4 DepthToColor(float depth)
{
	return NumToColor(512 * uint((1.0f - depth) * 4095));
}

vec2 PaletteUv(float color, uint paletteFrame, float paletteHeight)
{
	const float u = (color * 255.0f/256.f) + (0.5f/256.0f);
    const float v = 1.0f - fract((paletteFrame + 0.5f) / paletteHeight); //! float v = 0; 
    return vec2(u, v);
}

// See PaletteShadedTexture: rgb of the texel is relative to the palette entry: (entry + 16) * value / 128 - 16
vec4 ShadePaletteEntry(vec4 entry, vec4 texel)
{
	const float bias = 16.0f / 255.0f;
	return vec4(clamp((entry.rgb + bias) * texel.rgb * (255.0f / 128.0f) - bias, 0.0f, 1.0f), entry.a);
}

float FilledRect(vec2 pos, float left, float top, float right, float bottom)
{
	vec4 dims = vec4(left, top, right, bottom);
	float t;
	t = step(dims.y, pos.y) - step(dims.w, pos.y);
	t *= step(dims.x, pos.x) - step(dims.z, pos.x);
	return t;
}

float EmptyRect(vec2 pos, float left, float top, float right, float bottom, float thickness)
{
	vec4 dims = vec4(left, top, right, bottom);
	vec4 innerDims = dims + vec4(thickness, thickness, -thickness, -thickness);
	float outer =
		(step(dims.x, pos.x) - step(dims.z, pos.x))
		*
		(step(dims.y, pos.y) - step(dims.w, pos.y))
		;

	float inner = 1.0 -
		(step(innerDims.x, pos.x) - step(innerDims.z, pos.x))
		*
		(step(innerDims.y, pos.y) - step(innerDims.w, pos.y))
		;

	return outer * inner;
}

// See DepthShading. 'shade' = factor, start, slope, first luminous palette entry. Returns how much of the colour is replaced.
float ShadeAmount(vec4 shade, float distance, float offset)
{
	float index = clamp(floor(distance * shade.x), 0.0f, 1023.0f);
	float level = clamp(floor((index - shade.y) / max(shade.z, 1.0f)), 0.0f, 63.0f);
	level = clamp(level + offset, 0.0f, 63.0f);
	return level >= 63.0f ? 1.0f : level / 64.0f;
}

// See Daylight.Blend: 0 = day, 1 = night, 2 = black
vec3 AtNight(vec3 day, vec3 night, float blend) { return mix(day, night, min(blend, 1.0f)) * (1.0f - max(blend - 1.0f, 0.0f)); }

// The colours of the interface are the same at any hour, and so is entry 0
vec4 PaletteAtNight(vec4 day, vec4 night, float blend, float color)
{
	float index = floor(color * 255.0f + 0.5f);
	return (index < 1.0f || index > 191.0f) ? mix(day, night, min(blend, 1.0f)) : vec4(AtNight(day.rgb, night.rgb, blend), day.a);
}

// Things in the world that stand out. As if a lamp shone on them, so before it gets darker with the distance
vec3 Highlight(vec3 color) { return min(color * 1.4f + vec3(0.06f, 0.05f, 0.02f), vec3(1.0f)); }

bool flag(uint x, uint y) { return (x & y) != 0; }

