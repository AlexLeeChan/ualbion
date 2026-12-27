#include "ExtrudedTileMapSV.h.vert"

void main()
{
	uint textureType = TF_TEXTURE_TYPE_WALL;
	if (gl_VertexIndex < 4) textureType = TF_TEXTURE_TYPE_FLOOR;
	else if (gl_VertexIndex < 8) textureType = TF_TEXTURE_TYPE_CEILING;

	oTexCoords = (textureType == TF_TEXTURE_TYPE_WALL)
		? iTexCoords * iWallSize
		: iTexCoords;

	oTextures = iTextures;
	oFlags = (iFlags & ~TF_TEXTURE_TYPE_MASK) | textureType;

	if (   (textureType == TF_TEXTURE_TYPE_FLOOR   && ((oTextures & 0x000000ffU) == 0))
		|| (textureType == TF_TEXTURE_TYPE_CEILING && ((oTextures & 0x0000ff00U) == 0))
		|| (textureType == TF_TEXTURE_TYPE_WALL    && ((oTextures & 0x00ff0000U) == 0))
	)
	{
		gl_Position = vec4(0, 1e12, 0, 1); // Inactive faces/vertices get relegated to waaaay above the origin
		oViewDepth = 0;
		oPlaneDepth = 0;
		oShadeOffset = 0;
		oFaceDepth = -1;
		return;
	}

	uint side = gl_VertexIndex < 12 ? TF_BACK_NORTH : gl_VertexIndex < 16 ? TF_BACK_SOUTH : gl_VertexIndex < 20 ? TF_BACK_WEST : TF_BACK_EAST;
	uint backSides = iFlags & TF_BACK_MASK;
	{
		float cosX = cos(uRotation.x);
		float sinX = sin(uRotation.x);
		mat3 instanceRotX = mat3(
			1, 0, 0,
			0, cosX, -sinX,
			0, sinX, cosX);

		float cosY = cos(uRotation.y);
		float sinY = sin(uRotation.y);
		mat3 instanceRotY = mat3(
			cosY, 0, sinY,
			0, 1, 0,
			-sinY, 0, cosY);

		mat3 mScale = mat3(uScale.x, 0, 0, 0, uScale.y, 0, 0, 0, uScale.z);
		mat3 mWorld = instanceRotX * instanceRotY * mScale;

		uint index = iFlags >> 16; // See EtmWindow
		uint j = index / uWidth;
		uint i = index - j * uWidth;
		
		vec3 instPos = uOrigin.xyz + i * uHorizontalSpacing.xyz + j * uVerticalSpacing.xyz;
		vec3 worldSpace = mWorld * iPosition + instPos;
		vec4 viewSpace = uView * vec4(worldSpace, 1);

		if (textureType == TF_TEXTURE_TYPE_WALL && (iFlags & TF_TRANSPARENT) != 0U && uShade.x > 0.0f)
		{
			vec3 outwards = side == TF_BACK_NORTH ? vec3(0, 0, -0.5f) : side == TF_BACK_SOUTH ? vec3(0, 0, 0.5f) : side == TF_BACK_WEST ? vec3(-0.5f, 0, 0) : vec3(0.5f, 0, 0);
			vec3 middle = (uView * vec4(mWorld * outwards + instPos, 1)).xyz;
			bool isFacingUs = dot(mat3(uView) * outwards, middle) < 0.0f;
			if (backSides == 0U ? !isFacingUs : (isFacingUs || (backSides & side) == 0U))
				viewSpace = vec4(0, 0, 1e6, 1); // Behind the camera
		}
		else if (backSides != 0U)
			viewSpace = vec4(0, 0, 1e6, 1);

		oViewDepth = length(viewSpace.xyz); // #39: radial distance from camera (sign-agnostic)
		oPlaneDepth = -viewSpace.z;
		gl_Position = uProjection * viewSpace;

		// The walls that one sees to the north are the southern sides of the blocks, and so on
		oShadeOffset = 0;
		if (textureType == TF_TEXTURE_TYPE_WALL)
		{
			bool isFromInside = backSides != 0U; // Then one looks in the opposite direction
			oShadeOffset = side == TF_BACK_NORTH ? (isFromInside ? uShadeWalls.x : uShadeWalls.z)
				: side == TF_BACK_SOUTH ? (isFromInside ? uShadeWalls.z : uShadeWalls.x)
				: side == TF_BACK_WEST ? (isFromInside ? uShadeWalls.w : uShadeWalls.y)
				: (isFromInside ? uShadeWalls.y : uShadeWalls.w);
		}

		// The original draws one wall after the other, from the back to the front, sorted by the distance of their middle. Upright pictures
		// that stick in a wall are in front of all of it or behind it. That's why the whole wall gets the same depth.
		oFaceDepth = -1;
		if (textureType == TF_TEXTURE_TYPE_WALL && uShade.x > 0.0f)
		{
			vec3 normal = gl_VertexIndex < 12 ? vec3(0, 0, -0.5f) : gl_VertexIndex < 16 ? vec3(0, 0, 0.5f) : gl_VertexIndex < 20 ? vec3(-0.5f, 0, 0) : vec3(0.5f, 0, 0);
			vec3 along = vec3(normal.z, 0, normal.x);
			const float nearest = 40.0f; // What is closer is cut off
			float z1 = max(nearest, -(uView * vec4(mWorld * (normal + along) + instPos, 1)).z);
			float z2 = max(nearest, -(uView * vec4(mWorld * (normal - along) + instPos, 1)).z);
			float z = (oFlags & TF_TRANSPARENT) != 0U ? max(z1, z2) : (z1 + z2) / 2;
			vec4 middle = uProjection * vec4(0, 0, -z, 1);
			oFaceDepth = middle.z / middle.w;
		}
	}
}
