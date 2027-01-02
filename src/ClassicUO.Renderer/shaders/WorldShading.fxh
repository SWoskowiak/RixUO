// Lighting in the world: which way each pixel faces, and how a light falls on it by its true
// distance and direction. Shared by the light passes and the sky and sun pass.
//
// Directions are in the "screen frame": x to the right of the screen, y along the ground toward
// the viewer, z up, all in the same measure (a tile step is 31.1 pixels on screen in every ground
// direction, one z of height is 4). A ground step (dx, dy) in tiles is ((dx - dy), (dx + dy)) * 22.
//
// The world pass writes each pixel's direction beside its position (RenderTargets.WorldNormal):
// rg the x and y of its normal (0..1 for -1..1; z is what is left, never down), b what it is part of,
// ROOF, CUT_TOP (the top of a wall whose roof or floor above is cut away), WALL_FACE (a wall's face) or
// 0, plus MATERIAL times what it is made of (TileMaterial, 0..15), plus how snow lies on it (0..3, in 255ths).

#define TILE_HALF 22.0
#define Z_PIXELS 4.0
#define WALL_FACE (64.0 / 255.0)
#define CUT_TOP (128.0 / 255.0)
#define ROOF (192.0 / 255.0)
#define MATERIAL (4.0 / 255.0)
#define MATERIALS 16.0

// To the viewer, in the screen frame.
#define TO_VIEWER float3(0.0, 0.7071, 0.7071)

sampler WorldNormalSampler : register(s7);

float3 DecodeNormal(float4 texel)
{
	float2 xy = texel.rg * 2.0 - 1.0;

	return normalize(float3(xy, sqrt(saturate(1.0 - dot(xy, xy))) + 0.0001));
}

bool IsWallFace(float4 texel)
{
	return abs(texel.b - WALL_FACE - 0.118) < 0.122;
}

bool IsCutTop(float4 texel)
{
	return abs(texel.b - CUT_TOP - 0.118) < 0.122;
}

bool IsRoof(float4 texel)
{
	return texel.b > ROOF - 0.008;
}

// A piece of stairs: lava's number with a kind of snow lava never has, 57 for those of wood and 59 for stone (WorldAnchor.MadeOf).
float OffStair(float made)
{
	return abs(abs(made - 58.0) - 1.0);
}

float MadeOf(float4 texel)
{
	float whole = floor(texel.b * 255.0 + 0.5);

	return whole - 64.0 * floor(whole / 64.0);
}

bool IsStair(float4 texel)
{
	return OffStair(MadeOf(texel)) < 0.5;
}

// What it is made of (TileMaterial), 0..15.
float MaterialOf(float4 texel)
{
	float made = MadeOf(texel);

	return OffStair(made) < 0.5 ? (61.0 - made) * 0.5 : floor(made / 4.0);
}

// How snow lies on it (SnowHold): 0 as it falls, 1 a dusting at most, or none where it is soil (the face of a hill), or thick and smooth where it is a tree (an evergreen), 2 none, 3 less where it is a tree (any other), or a little at most where it is not (some of a mountain).
// Stairs, which have a snow of their own, count as having none.
float SnowHoldOf(float4 texel)
{
	float made = MadeOf(texel);

	return OffStair(made) < 0.5 ? 2.0 : fmod(made, 4.0);
}

// A statue: cloth's number with a kind of snow cloth never has (WorldAnchor.STATUE).
bool IsStatue(float4 texel)
{
	return abs(MadeOf(texel) - 39.0) < 0.5;
}

// A street lamp: metal with the kind of snow mountains have (SnowHold.Little), which no other metal has.
bool IsStreetLamp(float4 texel)
{
	return abs(MadeOf(texel) - 43.0) < 0.5;
}

// Where someone who is wet shines: of no known material, with a kind of snow nothing else like that has (WorldAnchor.MadeOf).
bool IsWetBody(float4 texel)
{
	return abs(MadeOf(texel) - 3.0) < 0.5;
}

// Its place in a table with a column for each material.
float4 MaterialUv(float4 texel)
{
	return float4((MaterialOf(texel) + 0.5) / MATERIALS, 0.5, 0.0, 0.0);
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

// How brightly a wet surface facing normal gleams in a light from direction dir: where it would
// mirror the light to the viewer. gloss: how much it gleams, and how sharply (0..1). The gleam of a
// sharp one is smaller and brighter. It is drawn out toward the viewer, as a lamp's is on a wet road.
float Gleam(float3 normal, float3 dir, float2 gloss)
{
	float3 off = (normal - normalize(dir + TO_VIEWER)) * float3(1.0, 0.6, 1.0);

	return gloss.x * lerp(1.0, 2.6, gloss.y) * exp(-dot(off, off) * lerp(4.0, 32.0, gloss.y)) * saturate(dot(normal, dir) * 4.0);
}
