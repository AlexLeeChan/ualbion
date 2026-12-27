#include "SkyBoxSV.h.vert"

void main()
{
	gl_Position = vec4(iPosition, 0, 1);
	oTexPosition = iPosition; // The rest depends on the angle and is done for every pixel
	oNormCoords = iTexCoords;
	oWorldPosition = vec3(iPosition, 0);
}

