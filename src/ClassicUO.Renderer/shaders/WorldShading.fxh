// Lighting in the world: which way each pixel faces, and how a light falls on it by its true
// distance and direction. Shared by the light passes and the sky and sun pass.
//
// Directions are in the "screen frame": x to the right of the screen, y along the ground toward
// the viewer, z up, all in the same measure (a tile step is 31.1 pixels on screen in every ground
// direction, one z of height is 4). A ground step (dx, dy) in tiles is ((dx - dy), (dx + dy)) * 22.
//
// The world pass writes each pixel's direction beside its position (RenderTargets.WorldNormal):
// rg the x and y of its normal (0..1 for -1..1; z is what is left, never down), b 1 on a roof and
// CUT_TOP on the top of a wall whose roof or floor above is cut away, WALL_FACE on a wall's face.

#define TILE_HALF 22.0
#define Z_PIXELS 4.0
#define CUT_TOP 0.4
#define WALL_FACE 0.15

sampler WorldNormalSampler : register(s7);

float3 DecodeNormal(float4 texel)
{
	float2 xy = texel.rg * 2.0 - 1.0;

	return normalize(float3(xy, sqrt(saturate(1.0 - dot(xy, xy))) + 0.0001));
}

bool IsWallFace(float4 texel)
{
	return abs(texel.b - WALL_FACE) < 0.1;
}

bool IsCutTop(float4 texel)
{
	return abs(texel.b - CUT_TOP) < 0.2;
}

// A step in tiles and z, in the screen frame.
float3 ToFrame(float3 d)
{
	return float3((d.x - d.y) * TILE_HALF, (d.x + d.y) * TILE_HALF, d.z * Z_PIXELS);
}

// The brightness of a surface facing normal, lit from direction dir, against flat ground lit from
// there: 1 on the ground, so light pools keep the shape they were drawn with; more on a wall
// facing the light, less on one turned away. shape: how far light wraps round, darkest, brightest.
float Facing(float3 normal, float3 dir, float3 shape)
{
	float surface = saturate((dot(normal, dir) + shape.x) / (1.0 + shape.x));
	float ground = saturate((dir.z + shape.x) / (1.0 + shape.x));

	return clamp(surface / max(ground, 0.5), shape.y, shape.z);
}
