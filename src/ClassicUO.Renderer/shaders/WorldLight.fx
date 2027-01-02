// The light every pixel gets without a lamp near it: the sky (less indoors), the sun or moon
// (stopped by whatever casts a shadow in the sun's depth map) and lamp light spread around rooms.
// Drawn once over the whole view into the light map, before the lamps. Also here: drawing the
// sun's depth map, working out what the rain has wet, and joining the world with its light.

#include "WorldShading.fxh"

#define SUN_SAMPLER s6
#include "SunShadow.fxh"

float2 GridCentre;      // the world tile positions are relative to

// Sky and sun.
float3 Ambient;         // the hour's light, 1 = full day
float3 SunColour;
float SunShare;         // share of the light coming straight from the sun, 0..1
float3 SunDirection;    // to the sun, in the screen frame, unit length
float3 SunShape;        // Facing's shape for the sun


// Light spread through the tiles.
#define VOLUME_SLOT s4
#define LINK_SLOT s5
#include "Volume.fxh"
float IndoorSky;        // the least sky light any place gets
float Bounce;           // strength of the carried lamp light under the open sky
float BounceIndoor;     // and deep indoors, where walls and ceiling throw it back

float HighRange;        // over 0.5: bright light rolls off instead of clipping
float AddWorld;         // 1: light is added to the lit world (daylight glow), 0: it lights a dark one

sampler WorldSampler : register(s0);      // composite: the world's colours; casters: the art
sampler WorldInfoSampler : register(s3);  // composite: the light map (s1 and s2 hold the client's hues)
sampler PlaceSampler : register(s9);      // composite: the world's positions

// What rain does to the world. While drawing what is wet: the table of materials (r how much darker
// each is now, g how much it gleams, b how sharply). After that: the same for every pixel.
sampler WetSampler : register(s8);
float UseWet;       // over 0.5: some of the world is wet
sampler SnowSampler : register(s10); // composite: how deep the snow lies (SnowPixelShader)
float UseSnow;      // over 0.5: snow lies on some of the world
sampler AirSampler : register(s4);   // composite: what is in the air before the world (falling snow, smoke), times its alpha
float UseAir;       // over 0.5: there is any
float2 WetTexel;    // one pixel of the art, in texture units
float2 PixelOrigin; // where on the endless map of art pixels the view's corner is, within DROP_MAP
float UseGleam;     // over 0.5: the light map's alpha holds the gleam of wet surfaces

struct QUAD
{
	float4 Position : POSITION0;
	float2 Uv       : TEXCOORD0;
};

QUAD QuadVertexShader(QUAD IN)
{
	return IN;
}

// A place seeing this share less of the sky than open ground (1 over it) is fully indoors.
#define INDOORS 2.5

// Rain falls where the sky is open: from full to none between these shares of it, so a doorway is
// damp a step in and a room is dry.
#define DRY_SKY 0.84
#define WET_SKY 0.97

// Upright things and walls are rained on less than what lies flat.
#define UPRIGHT_WET 0.6

// TileMaterial
#define STONE 1.0
#define WOOD 2.0
#define GRASS 5.0
#define METAL 10.0
#define FOLIAGE 11.0
#define DIRT 3.0
#define MUD 4.0
#define SAND 6.0
#define SNOW 7.0
#define WATER 8.0
#define GLASS 13.0
#define LAVA 14.0
#define PAVING 15.0   // stone laid smooth (WorldAnchor.PAVING)

// What shines in a way of its own: 1 what grows, -1 stone ground, 0 all else.
float KindOf(float4 surface)
{
	float material = MaterialOf(surface);
	float stone = (abs(material - STONE) < 0.5 || abs(material - PAVING) < 0.5) && surface.b < WALL_FACE - 0.002 ? 1.0 : 0.0;

	return abs(material - GRASS) < 0.5 || abs(material - FOLIAGE) < 0.5 ? 1.0 : -stone;
}

bool LiesFlat(float4 surface, float3 normal)
{
	return surface.b < WALL_FACE - 0.002 && normal.z > 0.78;
}

// Of whole numbers. Kept whole: fmod may come out a little off, or a whole 512 off, on D3D11, and columns of
// pixels with it.
float Hash(float2 at)
{
	at = floor(at - 512.0 * floor(at / 512.0 + 0.0005) + 0.5);
	float3 p = frac(at.xyx * 0.1031);
	p += dot(p, p.yzx + 33.33);

	return frac((p.x + p.y) * p.z);
}

// Hash of each whole place and of those to the right, below, and both, in rgba (WorldLightRenderer.NoiseTable). Noise is most of
// what snow, rain and water are made of: worked out from Hash each time it takes a weak graphics card twice as long to draw them.
sampler NoiseSampler : register(s6);

// Smooth noise, 0..1, about a step of at across.
float Noise(float2 at)
{
	float2 low = floor(at);
	float2 f = at - low;
	f = f * f * (3.0 - 2.0 * f);
	low -= 512.0 * floor(low / 512.0 + 0.0005);
	float4 four = tex2Dlod(NoiseSampler, float4((low + 0.5) / 512.0, 0.0, 0.0));
	four.xy = lerp(four.xz, four.yw, f.x);

	return lerp(four.x, four.y, f.y);
}

// Weather differs from one area to the next, and goes over from one to the other where they meet
// (WeatherBlend): up to four of them, and the share each has at a place in a map of the land around.
sampler ShareSampler : register(s11);
float Mixed;         // over 0.5: more than one is in view
float4 OneArea;      // else 1 for the one that is
float2 ShareOffset;  // from a position to the map, in tiles

// WeatherBlend.MAP_SIZE and MAP_TILES; and how far the line between two wanders, in tiles.
#define SHARE_MAP 64.0
#define SHARE_TILES 4.0
#define WANDER 12.0

float4 SharesAt(float2 at)
{
	float4 shares = OneArea;

	[branch]
	if (Mixed > 0.5)
	{
		float2 p = at + GridCentre;
		float2 wander = float2(Noise(p / 9.0 + 17.0) * 0.7 + Noise(p / 3.1 + 5.0) * 0.3, Noise(p / 9.0 + 83.0) * 0.7 + Noise(p / 3.1 + 41.0) * 0.3) - 0.5;
		shares = tex2Dlod(ShareSampler, float4(((at + ShareOffset + wander * WANDER) / SHARE_TILES + 0.5) / SHARE_MAP, 0.0, 0.0));
		shares /= max(dot(shares, 1.0), 0.01);
	}

	return shares;
}

// What rain does to the ground at a place: the materials within some 20 pixels of it run together, or a
// patch of dirt in a road, tile by tile in one material or the other, would end in steps.
#define AROUND 13
static const float2 RoundAbout[AROUND] = {
	float2(0.0, 0.0), float2(9.0, 0.0), float2(2.8, 8.6), float2(-7.3, 5.3), float2(-7.3, -5.3), float2(2.8, -8.6),
	float2(21.0, 5.0), float2(11.7, 18.2), float2(-6.4, 20.6), float2(-19.7, 8.8), float2(-19.7, -8.8), float2(-6.4, -20.6), float2(14.6, -15.9)
};

// 1 where another thing lies flat (LiesFlat) and is of a material that is known: for what is looked at many times a pixel.
float IsGround(float3 surface)
{
	float2 lean = surface.rg * 2.0 - 1.0;
	float whole = surface.b * 255.0;

	return whole > 3.5 && whole < 63.5 && dot(lean, lean) < 0.3916 ? 1.0 : 0.0;
}

// What the table says of a surface's material: a row for each area of the weather.
float4 WetMade(float4 surface, float4 shares)
{
	float4 at = IsStatue(surface) ? float4((STONE + 0.5) / MATERIALS, 0.5, 0.0, 0.0) : MaterialUv(surface);
	at.y = dot(OneArea, float4(0.125, 0.375, 0.625, 0.875));
	float4 made;

	[branch]
	if (Mixed > 0.5)
	{
		made = tex2Dlod(WetSampler, float4(at.x, 0.125, 0.0, 0.0)) * shares.x + tex2Dlod(WetSampler, float4(at.x, 0.375, 0.0, 0.0)) * shares.y
			+ tex2Dlod(WetSampler, float4(at.x, 0.625, 0.0, 0.0)) * shares.z + tex2Dlod(WetSampler, float4(at.x, 0.875, 0.0, 0.0)) * shares.w;
	}
	else
	{
		made = tex2Dlod(WetSampler, at);
	}

	return made;
}

// kind: in, its own (KindOf); out, that of the ground around it on the whole.
float4 GroundMade(float2 uv, float4 own, float4 shares, inout float kind)
{
	float kinds = kind * 0.5;
	float4 sum = float4(own.rgb, 1.0) * 0.5;

	[unroll]
	for (int i = 0; i < AROUND; i++)
	{
		float4 there = tex2Dlod(WorldNormalSampler, float4(uv + RoundAbout[i] * WetTexel, 0.0, 0.0));

		// Only other ground, of a material that is known: not who stands on it.
		float counts = IsGround(there.rgb);

		// The table has their kinds, too (WorldLightRenderer.DrawWet).
		float4 made = WetMade(there, shares);
		sum += float4(made.rgb, 1.0) * counts;
		kinds += (made.a * 2.0 - 1.0) * counts;
	}

	kind = kinds / sum.a;

	return sum / sum.a;
}

// Water does not lie evenly on planks and roofs: how much of it there is to shine at a place, FILM_LEAST to 1. In
// soft pools, drawn out a little toward the viewer as reflections are; down walls, in runs. Held to
// the world, by where on the screen a place would be drawn.
#define FILM_LEAST 0.15

float Film(float3 at, bool wall)
{
	float2 p = float2(at.x - at.y, at.x + at.y) * TILE_HALF - float2(0.0, at.z * Z_PIXELS) + 65536.0;
	p.x += wall ? 311.0 : 0.0;
	float pool = Noise(p / float2(83.0, 61.0)) * 0.6 + Noise(p / float2(31.0, 27.0) + 57.0) * 0.4;
	float streak = Noise(p / float2(wall ? 5.0 : 9.0, 64.0) + 91.0);

	return lerp(FILM_LEAST, 1.0, smoothstep(0.36, 0.7, lerp(pool, streak, wall ? 0.6 : 0.36)));
}

// On all else it does, and shows on what stands out (see CompositePixelShader). On what grows it hangs
// in drops besides, a pixel of the art each, on this share of them.
#define EVEN_FILM 0.7
#define PATCH_LEAST 0.25
#define DROPS 0.035
#define DROP_MAP 512.0

float Drop(float2 uv)
{
	return step(1.0 - DROPS, Hash(floor(uv / WetTexel + PixelOrigin)));
}

// How much shines on stone ground: soft round patches, held to the world as Film is.
float Patches(float3 at)
{
	float2 p = float2(at.x - at.y, at.x + at.y) * TILE_HALF - float2(0.0, at.z * Z_PIXELS) + 65536.0;
	p = float2(p.x * 0.8 + p.y * 0.6, p.y * 0.8 - p.x * 0.6);
	float pool = Noise(p / 78.0) * 0.62 + Noise(p / 29.0 + 57.0) * 0.38;

	return lerp(PATCH_LEAST, 1.0, smoothstep(0.36, 0.7, pool));
}

// Which look it has, in the wet target's alpha: 1 the film of planks and roofs; below that its kind (KindOf),
// from 0 to twice KIND, and DROP more where a drop hangs.
#define KIND 0.2
#define DROP 0.5
#define IS_FILM 0.95

// How sharply someone wet gleams.
#define BODY_SHARP 0.12

// How the rain has left each pixel: r how much darker, g how much it gleams, b how sharply, a its look.
float4 WetPixelShader(QUAD IN) : COLOR0
{
	float4 info = tex2Dlod(WorldInfoSampler, float4(IN.Uv, 0.0, 0.0));
	float4 surface = tex2Dlod(WorldNormalSampler, float4(IN.Uv, 0.0, 0.0));
	float4 wet = float4(0.0, 0.0, 0.0, 1.0);

	if (info.a > 0.5 && UseVolume > 0.5 && !IsCutTop(surface))
	{
		float3 normal = DecodeNormal(surface);
		float2 out2 = float2(normal.x + normal.y, normal.y - normal.x) * 0.7071;
		float open = IsRoof(surface) ? 1.0 : smoothstep(DRY_SKY, WET_SKY, SpreadOn(info.xyz, normal, out2, false).a);
		float4 shares = SharesAt(info.xy);
		float4 made = WetMade(surface, shares);
		float kind = KindOf(surface);
		float4 soaked = WetMade(float4(0.0, 0.0, (METAL + 0.1) * MATERIAL, 0.0), shares);   // wet metal has all the gleam there is

		if (LiesFlat(surface, normal) && MaterialOf(surface) > 0.5)
		{
			made = GroundMade(IN.Uv, made, shares, kind);
		}

		bool film = IsRoof(surface) || abs(MaterialOf(surface) - WOOD) < 0.5;
		float3 place = float3(info.xy + GridCentre, info.z);
		float shine = made.g * (film ? Film(place, IsWallFace(surface)) : lerp(EVEN_FILM, Patches(place), saturate(-kind)));
		float look = film ? 1.0 : (kind + 1.0) * KIND + Drop(IN.Uv) * step(0.5, kind) * DROP;
		wet = float4(float2(made.r, shine) * open * lerp(UPRIGHT_WET, 1.0, normal.z), made.b, look);

		// What shines on someone wet is dark enough already, and gleams softly in the light of lamps.
		[flatten]
		if (IsWetBody(surface))
		{
			wet = float4(0.0, soaked.g * open, BODY_SHARP, KIND);
		}
	}

	return wet;
}

// Snow. It settles in stages as its depth (SnowDepths) goes from 0 to 1. Ground: flecks, then soft patches, then all of
// it. Roofs: a cap on each tile, then the gaps between. Trees: on top of their clumps of leaves.
// Every stage only ever adds to the one before, so nothing it has covered comes bare again as it falls.
// How deep it lies is told by a number, SNOW_LIES where it starts to, and worked out here for each pixel;
// CompositePixelShader draws it.
float4 SnowDepths;  // of each area of the weather
float2 ArtOrigin;   // where on the endless map of art pixels the view's corner is

#define SNOW_LIES 0.5
#define WARM 12
float WarmPlaces;   // how many there are
float4 Warm[WARM];  // where it melts: x, y (from GridCentre), z, and how many tiles around (0 for none; less than 0: only over it)
float UseBogs;      // over 0.5: there may be swamps around

// Snow lies further in under eaves and in doorways than rain wets, but not in rooms.
#define BARE_SKY 0.72
#define SNOW_SKY 0.93

// Of what is between those (0..1): where none lies, and where as much does as in the open.
#define COVERED 0.15
#define ALONG_WALLS 0.75

// A floor is drawn a pixel past its tile, under the walls behind it: read this far inside (tiles).
#define INSIDE 0.12

// A fire warms what is this much higher or lower (z) at most (SnowCover.WARM_HIGH).
#define WARM_HIGH 14.0

// And how much lower than the edge of the roof over it, for one that warms only that: its z is that edge's (SnowFires.WarmFrom).
#define ROOF_EDGE 2.0

// The most that lies on furniture, as a share of all that can: flecks.
#define DUSTING 0.34

// How bright the art of stone furniture is where it starts to face up, and where it does.
#define TOPS_FROM 0.42
#define TOPS_ALL 0.6

// And on logs (SnowHold.Little, "littleSnowWords"), as a depth of snow.
#define LITTLE 0.3

// How much snow lies on stairs in the end, as a depth: about a third of them is covered.
#define STAIR_SNOW 0.02

// How wide a gap between two pieces of a log is, in pixels: art that does not quite meet.
#define LOG_GAP 2.0

// A log, on which only a little lies.
bool IsLog(float4 surface)
{
	return SnowHoldOf(surface) > 2.5 && abs(MaterialOf(surface) - WOOD) < 0.5;
}

// A mountain, up to where it ends in other land (SnowHold.Little too).
bool IsRock(float4 surface)
{
	return SnowHoldOf(surface) > 2.5 && abs(MaterialOf(surface) - WOOD) > 0.5 && abs(MaterialOf(surface) - FOLIAGE) > 0.5 && !IsStatue(surface) && !IsStreetLamp(surface);
}

bool IsLogAt(float2 uv)
{
	return IsLog(tex2Dlod(WorldNormalSampler, float4(uv, 0.0, 0.0)));
}

// The depth of snow at which it starts on the last of the leaves it lies on.
#define LAST_LEAVES 0.55

float Grey(float2 uv)
{
	return dot(tex2Dlod(WorldSampler, float4(uv, 0.0, 0.0)).rgb, float3(0.299, 0.587, 0.114));
}

// How bright the art is at uv; grey where another thing is seen there, or it would leave rings around things.
// Read a dozen times a pixel, so it goes by as little as will do.
// On the ground, another thing is what does not lie flat (LiesFlat), or snow lies on otherwise; else, what is of another make.
float ArtAt(float2 uv, float grey, float4 surface, bool flat)
{
	float3 there = tex2Dlod(WorldNormalSampler, float4(uv, 0.0, 0.0)).rgb;
	float whole = floor(there.b * 255.0 + 0.5);
	bool same;

	if (flat)
	{
		float hold = SnowHoldOf(surface), held = OffStair(whole) < 0.5 ? 2.0 : frac(whole * 0.25) * 4.0;
		same = IsGround(there) > 0.5 && (abs(held - hold) < 0.5 || abs(held - 1.5) > 1.0 && abs(hold - 1.5) > 1.0);
	}
	else
	{
		// Stairs are of the make of what no snow lies on.
		float own = floor(surface.b * 255.0 + 0.5);
		float made = MadeOf(surface);
		float alike = own + (OffStair(made) < 0.5 ? (61.0 - made) * 2.0 + 2.0 - made : 0.0);
		same = abs(whole - own) < 0.5 || abs(whole - alike) < 0.5;
	}

	return same ? Grey(uv) : grey;
}

// The same of the pixels around it too: clumps of leaves, not leaves.
float ClumpAt(float2 uv, float grey, float4 surface)
{
	float2 x = float2(1.6, 0.6) * WetTexel, y = float2(-0.6, 1.2) * WetTexel;

	return (ArtAt(uv + x, grey, surface, false) + ArtAt(uv - x, grey, surface, false) + ArtAt(uv + y, grey, surface, false) + ArtAt(uv - y, grey, surface, false)) * 0.25;
}

// How much sooner than on stone snow lies on a material.
float Holds(float material)
{
	return abs(material - GRASS) < 0.5 || abs(material - SNOW) < 0.5 ? 0.14
		: abs(material - DIRT) < 0.5 ? 0.04
		: abs(material - MUD) < 0.5 ? -0.05
		: abs(material - WOOD) < 0.5 ? 0.06 : 0.0;
}

// Five ways round a pixel.
static const float2 Ring[5] = { float2(1.0, 0.0), float2(0.31, 0.95), float2(-0.81, 0.59), float2(-0.81, -0.59), float2(0.31, -0.95) };

// The face of a bank or dune (SnowHold.Face), drawn with some of the grass over and under it: earth, mud, grass or sand.
bool IsHillFace(float hold, float material)
{
	return abs(hold - 1.0) < 0.5 && material > DIRT - 0.5 && material < GRASS + 1.5;
}

// How much less snow lies for how steep a thing is, by the z of its normal: 0.05 none less, -0.55 hardly any left.
float SlopeHolds(float up)
{
	return lerp(-0.55, 0.05, saturate((up - 0.55) * 3.0));
}

// Roads, for the snow people walk thin on them (RoadMap): red how far in from its edge a tile is, of ROAD_IN tiles; green 1
// for cobbles and planks, 0 for dirt; blue its z.
sampler RoadSampler : register(s12);
float UseRoads;     // over 0.5: there is a map of them
float2 RoadOffset;  // from a position to the map, in tiles

// Whether a road is near enough to a place to matter, and a bank (RoadMap.MarkNear): what comes of them takes long to work out, and
// most places have none.
void WhatIsNear(float2 at, out bool road, out bool bank)
{
	float near = tex2Dlod(RoadSampler, float4((floor(at + RoadOffset) + 0.5) / 192.0, 0.0, 0.0)).a * 3.0;
	bank = near > 1.5;
	road = near - (bank ? 2.0 : 0.0) > 0.5;
}

// RoadMap.SIZE and MOST_IN; and how far over or under a road (z) a thing is no longer on it.
#define ROAD_MAP 192.0
#define ROAD_IN 2.0
#define ROAD_HIGH 8.0

// How the land truly lies (LandMap): red 1 for a bank's face; green how much less snow its slope holds, 0..1; blue the z of
// its corner; alpha 1 where snow lies by this map. With the offset of the map of roads.
sampler LandSampler : register(s13);
float UseLands;     // over 0.5: there is a map of it

// Where the snow has thinned out to grains, as a share of bank around.
#define POWDER_FROM 0.86

// How far (pixels) the edge of the snow wanders from a bank's edge; and what it takes in, for its corners to be round.
#define RAGGED 14.0
#define ROUND 23.0

float LandZ(float2 tile)
{
	return tex2Dlod(LandSampler, float4((tile + 0.5) / ROAD_MAP, 0.0, 0.0)).b * 255.0 - 128.0;
}

// Whether snow lies on a tile by this map: of mountains only where they end, on the half that is ground.
bool IsMappedLand(float2 at)
{
	return tex2Dlod(LandSampler, float4((floor(at + RoadOffset) + 0.5) / ROAD_MAP, 0.0, 0.0)).a > 0.5;
}

// How bare a place on the land is, 0..1: by how much of a bank is around it on the screen. It reads the map, not what is
// drawn, and is the same from both sides of the line where two tiles meet. on: whether the place is on the land at all.
float BareLand(float3 place, float2 p, bool near, out float slope, out bool on)
{
	float2 at = place.xy + RoadOffset, tile = floor(at), f = at - tile;
	float4 own = tex2Dlod(LandSampler, float4((tile + 0.5) / ROAD_MAP, 0.0, 0.0));
	float z = own.b * 255.0 - 128.0, east = LandZ(tile + float2(1.0, 0.0)), south = LandZ(tile + float2(0.0, 1.0)), both = LandZ(tile + 1.0);
	float2 rise = float2(lerp(east - z, both - south, f.y), lerp(south - z, both - east, f.x));
	float height = lerp(lerp(z, east, f.x), lerp(south, both, f.x), f.y);

	// A tile is drawn as two triangles, off by up to this from one plane bent through its corners.
	on = own.a > 0.5 && abs(place.z - height) < 2.0 + abs(z + both - east - south) * 0.27;

	// From pixels to tiles on this slope: 22 to the side and down for a tile, and 4 up for each z it rises.
	float2 down = 22.0 - 4.0 * rise;
	float whole = max(down.x + down.y, 4.0);
	float2 side = float2(down.y, -down.x) / (whole * 22.0), under = 1.0 / whole;

	slope = -0.55 * tex2Dlod(LandSampler, float4(at / ROAD_MAP, 0.0, 0.0)).g;
	float bared = 0.0;

	// No bank is near, nor does what follows reach farther than that, as it does on steep land.
	[branch]
	if (near || whole < 22.0)
	{
		float2 wander = float2(Noise(p / float2(19.0, 15.0) + 45.0), Noise(p / float2(19.0, 15.0) + 91.0)) * 1.5 + float2(Noise(p / 7.0 + 9.0), Noise(p / 7.0 + 77.0)) * 0.7 - 1.1;
		wander *= RAGGED;
		float bare = 0.0, counted = 0.01;

		[unroll]
		for (int i = 0; i < 16; i++)
		{
			// Evenly over a round patch.
			float2 way;
			sincos(i * 2.39996, way.y, way.x);
			way = way * sqrt((i + 0.5) / 16.0) * ROUND + wander;
			float4 there = tex2Dlod(LandSampler, float4((floor(at + side * way.x + under * way.y) + 0.5) / ROAD_MAP, 0.0, 0.0));

			// Not water at the foot of a bank.
			bare += there.r * there.a;
			counted += there.a;
		}

		// Where all around is water, as the place itself.
		bared = counted > 0.5 ? bare / counted : own.r;
	}

	return bared;
}

// Mountains (RockMap): red how far up a place is from where they are bare to where they are white, from -0.5 to 1.5; green how
// many tiles into what is rock all over, of ROCK_IN; blue how much snow may lie for that, 0 at its foot; alpha, for the first corner of each tile and not its middle, 0 where ground lies
// at it and 1 where only what goes up the mountain does. With the offset of the map of roads.
sampler RockSampler : register(s14);
float RockClimb;    // how far up from the ground its snow reaches, 0..1
#define ROCK_IN 8.0

// How dark the sides of ridges in the snow are that face away from the light.
#define RIDGE_SHADE 0.5

// From where on the colour of the art is that of soil or grass and not of rock, by how strong it is, and where all of it is.
#define SOIL_FROM 0.22
#define SOIL_ALL 0.5

// How much of the land painted here is rock, 0..1: at its foot the art of a mountain runs over into what is around it.
float PaintedRock(float2 uv)
{
	float3 colour = 0.0;

	for (int i = 0; i < 5; i++)
	{
		colour += tex2Dlod(WorldSampler, float4(uv + Ring[i] * 2.5 * WetTexel, 0.0, 0.0)).rgb;
	}

	float most = max(colour.r, max(colour.g, colour.b)), least = min(colour.r, min(colour.g, colour.b));

	return 1.0 - smoothstep(SOIL_FROM, SOIL_ALL, (most - least) / max(most, 0.02));
}

// The few flecks on rock that is bare, on what stands out.
float Flecks(float2 p, float stands, float powder, out float blown)
{
	blown = Noise(p / float2(26.0, 19.0) + 51.0) - 0.5;

	return -0.2 + blown * 0.16 + powder * 0.36 + stands * 0.3;
}

// How deep snow lies on ground that may be where a mountain begins: only a little way up it. Some of that is painted as rock and
// some as grass, and tiles beside it are pulled up in points, so it goes by how far up from the ground a place is and not by looks.
float BelowRock(float depth, float3 place, float2 p, float grain, float stands, float powder, inout float soft)
{
	float up = tex2Dlod(RockSampler, float4((place.xy + RoadOffset + 0.5) / ROAD_MAP, 0.0, 0.0)).a;

	[branch]
	if (up > 0.004)
	{
		float blown, flecks = Flecks(p, stands, powder, blown);
		up += ((Noise(p / float2(13.0, 10.0) + 35.0) - 0.5) * 0.24 + grain * 0.1) * saturate(up * 8.0);

		// It thins out to powder.
		float dust = min((RockClimb + 0.06 - up) * 1.5 + powder * 0.7 + stands * 0.25, 0.18);
		float over = smoothstep(RockClimb - 0.2, RockClimb, up) * step(0.004, up);
		soft = max(soft, over);
		depth = lerp(depth, min(depth, max(dust, flecks)), over);
	}

	return depth;
}

float Ridge(float2 q) { return 1.0 - abs(Noise(q) * 2.0 - 1.0); }

// Ridges that run down a mountain and branch, by their height, 0..1. The land's own relief is no more than tiles that jump up
// and down.
float Ridges(float2 q)
{
	return Ridge(float2(q.x + q.y * 0.25, q.y) / float2(120.0, 210.0) + 5.0) * 0.56
		+ Ridge(float2(q.x - q.y * 0.45, q.y) / float2(56.0, 96.0) + 31.0) * 0.29
		+ Ridge(float2(q.x + q.y * 0.3, q.y) / float2(25.0, 42.0) + 77.0) * 0.15;
}

// How deep snow lies at a pixel of a mountain, where it would lie this deep (depth) on the ground beside it: bare rock at the
// foot, white above a ragged line. s: how much has fallen; the rest as for the ground. shade: how dark the snow is there.
float OnRock(float depth, float s, float3 place, float2 uv, float2 p, float pool, float grain, float stands, float powder, inout float soft, out float shade)
{
	float4 rock = tex2Dlod(RockSampler, float4((place.xy + RoadOffset) / ROAD_MAP, 0.0, 0.0));
	float wide = Noise(p / float2(190.0, 130.0) + 3.0) * 0.65 + Noise(p / float2(70.0, 50.0) + 19.0) * 0.35 - 0.5;
	float high = smoothstep(0.0, 1.0, rock.r * 2.0 - 0.5 + wide * 0.48);

	// Over 0 on the side of a ridge towards the light, from the upper left.
	float2 bent = p + (float2(Noise(p / 47.0 + 3.0), Noise(p / 47.0 + 63.0)) - 0.5) * 46.0 + (float2(Noise(p / 13.0 + 23.0), Noise(p / 13.0 + 83.0)) - 0.5) * 11.0;
	float ridge = Ridges(bent);
	float lit = clamp((Ridges(bent + float2(7.0, 6.0)) - ridge) * 5.5, -1.0, 1.0);

	float on = high * 1.25 - 0.62 + (ridge - 0.5) * 0.5 + lit * 0.42 + grain * 0.12 + stands * 0.12;

	// Its foot stays bare on all sides, for its outline to be seen and mined: a few flecks on what stands out, and the snow thins out to it.
	float blown, flecks = Flecks(p, stands, powder, blown);
	float comes = saturate(rock.b + (blown * 0.5 + grain * 0.2) * saturate(rock.b * 6.0) * saturate((1.0 - rock.b) * 6.0));
	on = min(on, lerp(flecks, on, smoothstep(0.0, 1.0, comes)));
	on = lerp(-0.5, on, saturate(s * 1.6));

	// Where the rock begins is painted into the land. Further in all of it is rock, whatever its colour.
	float low = smoothstep(0.0, 1.0, saturate(PaintedRock(uv) * 1.9 - 0.8 + grain * 0.08 + pool * 0.3));
	low = max(low, smoothstep(0.35, 0.9, rock.g * ROCK_IN));
	shade = saturate(-lit) * high * low * RIDGE_SHADE;
	soft = lerp(max(soft, saturate(low * (1.0 - low) * 5.0)), max(0.25, 1.0 - smoothstep(0.0, 0.3, on)), low);

	return lerp(depth, on, low);
}

// How deep snow lies at a pixel of the ground if people walk there, where it would lie this deep (depth) if not.
// p: where on the map of art pixels; pool, grain, stands: as for the rest of the ground.
float Trodden(float depth, float3 place, float2 p, float pool, float grain, float stands, float powder, inout float soft)
{
	// Not in straight lines.
	float2 wander = float2(Noise(p / float2(31.0, 23.0) + 11.0), Noise(p / float2(31.0, 23.0) + 61.0)) - 0.5;
	float4 road = tex2Dlod(RoadSampler, float4((place.xy + RoadOffset + wander * 0.7) / ROAD_MAP, 0.0, 0.0));
	float into = road.r * ROAD_IN;
	float edge = (Noise(p / float2(9.0, 7.0) + 5.0) - 0.5) * 0.3 + grain * 0.15;
	float walked = abs(place.z - (road.b * 255.0 - 128.0)) < ROAD_HIGH ? smoothstep(0.1, 0.75, into + edge * saturate(into * 4.0)) : 0.0;

	// Cobbles and planks: packed so thin that they show through.
	float cobbles = 0.05 + grain * 0.05 - stands * 0.1 + pool * 0.09;

	// Dirt: the same at its sides, and worn through in the middle.
	float worn = saturate(into / 1.6) * 0.62 + pool * 0.75 + (Noise(p / float2(15.0, 11.0) + 21.0) - 0.5) * 0.4 + grain * 0.12 + 0.12;
	float dirt = 0.075 + grain * 0.04 - stands * 0.08 + pool * 0.05 - smoothstep(0.35, 0.75, worn) * 0.2;

	// In between, powder.
	float between = walked * (1.0 - walked) * 4.0;
	soft = max(soft, between);

	return lerp(depth, min(depth, lerp(dirt, cobbles, road.g)), walked) + powder * between * 0.3;
}

// Where planks lie right beside cobbles, dirt or grass (JointMap): red how far from the joint a place is, from -JOINT_FAR to JOINT_FAR
// tiles, over 0 on the planks; green its z; blue how far from a house, of JOINT_FAR; alpha 1 where a joint is near. With the offset of
// the map of roads.
sampler JointSampler : register(s9);
float UseJoints;    // over 0.5: there are any

// JointMap.FAR; how far over or under the joint (z) a thing is no longer at it; and how much higher (z) ground that dips to the deck
// beside it is taken to lie, or it would count as under that deck.
#define JOINT_FAR 2.5
#define JOINT_HIGH 10.0
#define JOINT_LIFT 5.0

float4 JointNear(float3 place)
{
	float4 joint = tex2Dlod(JointSampler, float4((place.xy + RoadOffset) / ROAD_MAP, 0.0, 0.0));
	joint.r = (joint.r * 2.0 - 1.0) * JOINT_FAR;
	joint.a = abs(place.z - (joint.g * 255.0 - 128.0)) < JOINT_HIGH ? joint.a : 0.0;

	return joint;
}

// How deep snow lies where planks meet the ground, where it would lie this deep (depth) if they did not: heaped along the wall of a
// house, and from there ever thinner to the joint and out over it. loose: how deep it would lie if nobody walked there either, which
// it never lies deeper than; s: how much has fallen; the rest as for the ground.
float Joint(float depth, float loose, float s, float3 place, float2 p, float grain, float stands, float powder, inout float soft)
{
	// Not in straight lines.
	float2 big = float2(Noise(p / float2(37.0, 27.0) + 11.0), Noise(p / float2(37.0, 27.0) + 61.0)) - 0.5;
	float2 small = float2(Noise(p / float2(9.0, 7.0) + 31.0), Noise(p / float2(9.0, 7.0) + 81.0)) - 0.5;
	float4 joint = tex2Dlod(JointSampler, float4((place.xy + RoadOffset + big * 0.8 + small * 0.25) / ROAD_MAP, 0.0, 0.0));
	float from = (joint.r * 2.0 - 1.0) * JOINT_FAR, house = joint.b * JOINT_FAR;
	float patchy = Noise(p / float2(58.0, 42.0) + 7.0) * 0.55 + Noise(p / float2(21.0, 16.0) + 47.0) * 0.45 - 0.5;

	// So thin that what is under it shows through, and the heap by the wall.
	float thin = 0.05 + grain * 0.07 - stands * 0.1 + patchy * 0.12;
	float heap = 1.0 - smoothstep(0.15, 0.7, house + patchy * 0.6 + grain * 0.15);
	float mixed = min(lerp(thin, -0.1 + s * 0.5 + grain * 0.05, heap), loose);

	float across = (1.0 - smoothstep(1.2, 2.0, abs(from))) * saturate(joint.a * 2.0);
	float between = across * heap * (1.0 - heap);
	soft = max(soft, across * max(heap * (1.0 - heap) * 4.0, 0.2));

	return lerp(depth, from > 0.0 ? min(depth, mixed) : mixed, across) + powder * between;
}

// The steps before doors (DoorMap): red 1 where a tile is kept clear, green how far up in its layer its door stands times that. There
// is a layer for each storey, one under the other.
sampler DoorSampler : register(s15);
float UseDoors;     // over 0.5: there are any
float2 DoorOffset;  // from a position to the map, in tiles

// DoorMap.SIZE, LAYERS and STOREY; and how far under its door (z) a step may be, and how far over it: together less than a storey.
#define DOOR_MAP 72.0
#define DOOR_LAYERS 13.0
#define DOOR_STOREY 20.0
#define DOOR_LOW 12.0
#define DOOR_HIGH 6.0

float DoorLayer(float z)
{
	return clamp(floor((z + 128.0) / DOOR_STOREY), 0.0, DOOR_LAYERS - 1.0);
}

// How clear a place this high (z) is kept for the doors of a layer. at: where on the map, in tiles.
float SweptFor(float layer, float2 at, float z)
{
	float2 uv = float2(at.x, clamp(at.y, 0.5, DOOR_MAP - 0.5) + layer * DOOR_MAP) / float2(DOOR_MAP, DOOR_MAP * DOOR_LAYERS);
	float2 door = tex2Dlod(DoorSampler, float4(uv, 0.0, 0.0)).rg;
	float over = z - ((layer + door.g / max(door.r, 0.01)) * DOOR_STOREY - 128.0);

	return over > -DOOR_LOW && over < DOOR_HIGH ? door.r : 0.0;
}

// Whether a door on any storey is near (DoorMap.Tiles, blue).
bool IsDoorNear(float2 at)
{
	float2 tile = clamp(floor(at + DoorOffset) + 0.5, 0.5, DOOR_MAP - 0.5);

	return tex2Dlod(DoorSampler, float4(tile / float2(DOOR_MAP, DOOR_MAP * DOOR_LAYERS), 0.0, 0.0)).b > 0.5;
}

// The same before a door, where it is swept.
float Doorstep(float depth, float3 place, float2 p, float pool, float grain, float stands, float powder, inout float soft)
{
	// Not in straight lines.
	float2 wander = float2(Noise(p / float2(17.0, 13.0) + 15.0), Noise(p / float2(17.0, 13.0) + 65.0)) - 0.5;
	float2 at = place.xy + DoorOffset + wander * 0.4;

	// Its door may stand on the next layer.
	float low = DoorLayer(place.z - DOOR_HIGH), high = DoorLayer(place.z + DOOR_LOW);
	float swept = SweptFor(low, at, place.z) + (high > low ? SweptFor(high, at, place.z) : 0.0);
	swept = smoothstep(0.24, 0.62, swept + grain * 0.2 * saturate(swept * 4.0));
	float between = swept * (1.0 - swept) * 4.0;
	soft = max(soft, between);

	return lerp(depth, min(depth, -0.03 + grain * 0.07 - stands * 0.08 + pool * 0.05), swept) + powder * between * 0.3;
}

// From low to high while so much snow falls that s goes from one to the other.
float Grows(float s, float from, float to, float low, float high)
{
	return lerp(low, high, saturate((s - from) / (to - from)));
}

// Whether a pixel of a tree drawn in one piece is of its leaves: green, or too dark to tell and not brown.
bool IsLeaf(float3 colour)
{
	return colour.g > max(colour.r, colour.b) + 0.004 || max(colour.r, max(colour.g, colour.b)) < 0.14 && colour.r <= colour.g + 0.004;
}

// The water of swamps: dark, bluer than any leaf, with next to no red. Some is painted into the growth along its edges.
bool IsBogColour(float3 colour) { return colour.r < colour.g * 0.35 && colour.b > colour.g * 0.42 && colour.b < colour.g * 0.9 && colour.g < 0.4; }
bool IsBog(float2 uv) { return IsBogColour(tex2Dlod(WorldSampler, float4(uv, 0.0, 0.0)).rgb); }

// r: how deep the snow lies, SNOW_LIES where it starts to. g: 1 where it thins out to powder, with no edge of its own. b: on what:
// 0 most things, 0.5 trees, 1 furniture. a: 1 where it can, less by RIDGE_DARK where it is in the shade of a ridge.
#define RIDGE_DARK 0.45

// On statues: caps of a few pixels on what is up, the head, shoulders and arms, and more down the side they turn away. Their faces and
// most of their clothes stay clear. faces: which way they look on screen, 1 right, -1 left, 0 neither.
float OnStatue(float2 uv, float faces, float fallen, float pool, float grain, float stands, float powder)
{
	float cap = 0.0, back = 0.0;

	[unroll]
	for (int k = 1; k <= 6; k++)
	{
		cap = max(cap, IsStatue(tex2Dlod(WorldNormalSampler, float4(uv - float2(0.0, k) * WetTexel, 0.0, 0.0))) ? 0.0 : (7.0 - k) / 6.0);
	}

	[unroll]
	for (int b = 1; b <= 4; b++)
	{
		float2 beside = uv + float2(-faces, -0.4) * b * 1.5 * WetTexel;
		back = max(back, IsStatue(tex2Dlod(WorldNormalSampler, float4(beside, 0.0, 0.0))) ? 0.0 : (5.0 - b) / 4.0);
	}

	return min(cap * 0.55 + back * abs(faces) * 0.34 + fallen * 0.62 - 0.76 + pool * 0.16 + grain * 0.26 + powder * 0.16 + max(stands, 0.0) * 0.55, 0.3);
}

// On street lamps: a cap on the roof of the lamp, and a little on its foot and scrolls, by how few pixels they are under what is not
// lamp any more. Their panes stay clear: they are bright and yellow, the rest dark iron.
#define LAMP_CAP 8

float OnStreetLamp(float2 uv, float3 colour, float fallen, float grain, float powder)
{
	float cap = 0.0;

	[unroll]
	for (int k = 1; k <= LAMP_CAP; k++)
	{
		cap = max(cap, IsStreetLamp(tex2Dlod(WorldNormalSampler, float4(uv - float2(0.0, k) * WetTexel, 0.0, 0.0))) ? 0.0 : (LAMP_CAP + 1.0 - k) / LAMP_CAP);
	}

	float pane = smoothstep(0.15, 0.3, colour.r - colour.b);

	return min(cap * 0.75 + fallen * 0.62 - 0.76 + grain * 0.22 + powder * 0.12, 0.34) - pane;
}

float4 SnowPixelShader(QUAD IN, uniform bool rocks) : COLOR0
{
	float2 uv = IN.Uv;
	float4 info = tex2Dlod(WorldInfoSampler, float4(uv, 0.0, 0.0));
	float4 surface = tex2Dlod(WorldNormalSampler, float4(uv, 0.0, 0.0));
	float material = MaterialOf(surface);
	float hold = SnowHoldOf(surface);
	bool stair = IsStair(surface);
	bool bare = material < 0.5 || abs(material - WATER) < 0.5 || abs(material - GLASS) < 0.5 || abs(material - LAVA) < 0.5;

	[branch]
	if (info.a < 0.5 || UseVolume < 0.5 || bare || abs(hold - 2.0) < 0.5 && !stair || IsWallFace(surface) || IsCutTop(surface))
	{
		return float4(0.0, 0.0, 0.0, 0.0);
	}

	float3 normal = DecodeNormal(surface);
	float2 out2 = float2(normal.x + normal.y, normal.y - normal.x) * 0.7071;
	bool face = IsHillFace(hold, material);
	// Stairs have a snow of their own, over their steps and what is between them alike.
	bool roof = IsRoof(surface), flat = LiesFlat(surface, normal) && !stair, furniture = abs(hold - 1.0) < 0.5 && !face;
	float4 joint = UseJoints > 0.5 && !roof && hold < 0.5 ? JointNear(info.xyz) : 0.0;
	float lift = joint.a > 0.5 && joint.r > -1.6 && joint.r < 0.25 ? JOINT_LIFT : 0.0;
	float open = roof ? 1.0 : smoothstep(BARE_SKY, SNOW_SKY, SpreadOn(info.xyz + (flat ? float3(INSIDE, INSIDE, lift) : float3(0.0, 0.0, lift)), normal, flat ? 0.0 : out2, false).a);

	// The rim of the floor inside can show, a pixel or two of it, between a wall and the one on top of it or the doorway under it.
	[branch]
	if (flat && open > 0.0 && IsWallFace(tex2Dlod(WorldNormalSampler, float4(uv - float2(0.0, 2.0) * WetTexel, 0.0, 0.0))))
	{
		float4 below = float4(uv + float2(0.0, 3.0) * WetTexel, 0.0, 0.0), under = tex2Dlod(WorldNormalSampler, below);
		open = IsWallFace(under) || IsCutTop(under) || tex2Dlod(WorldInfoSampler, below).z < info.z - 3.0 ? 0.0 : open;
	}

	float3 colour = tex2Dlod(WorldSampler, float4(uv, 0.0, 0.0)).rgb;

	// The water in a fountain is part of its stone art.
	bool stone = furniture && abs(material - STONE) < 0.5, basin = stone && colour.b > colour.r * 1.3;

	[branch]
	if (open <= 0.0 || basin || hold > 2.5 && abs(material - FOLIAGE) < 0.5 && !IsLeaf(colour))
	{
		return float4(0.0, 0.0, 0.0, 1.0);
	}

	// Drifts, and flecks, held to the world.
	float2 p = uv / WetTexel + ArtOrigin;
	float pool = Noise(p / float2(90.0, 64.0)) * 0.6 + Noise(p / float2(34.0, 25.0) + 57.0) * 0.4 - 0.5;
	float grain = Noise(p / 2.3 + 13.0) * 0.6 + Noise(p / 5.0 + 71.0) * 0.4 - 0.5;

	// Less of it around fires, down to none beside them.
	float warmth = 0.0;

	[branch]
	if (WarmPlaces > 0.5)
	{
		[loop]
		for (int w = 0; w < WARM; w++)
		{
			// They come first.
			if (w >= WarmPlaces)
			{
				break;
			}

			float away = length(info.xy - Warm[w].xy) / max(abs(Warm[w].w), 0.01), over = info.z - Warm[w].z;
			warmth = max(warmth, over < WARM_HIGH && over > (Warm[w].w < 0.0 ? -ROOF_EDGE : -WARM_HIGH) ? 1.0 - away : 0.0);
		}

		float ragged = (Noise(p / float2(19.0, 14.0) + 33.0) - 0.5) * 0.9 + pool * 0.6 + grain * 0.3;
		warmth = warmth > 0.0 ? smoothstep(0.0, 1.0, warmth * 1.4 + ragged * saturate(warmth * 4.0)) : 0.0;
	}

	float s = dot(SnowDepths, SharesAt(info.xy)) * (1.0 - warmth), fallen = s;

	// What stands out of the art around, over 0, and what lies between.
	float grey = Grey(uv), near = 0.0, wide = 0.0;

	for (int i = 0; i < 5; i++)
	{
		wide += ArtAt(uv + Ring[i] * 7.0 * WetTexel, grey, surface, flat) / 5.0;
	}

	for (int n = 0; n < 3; n++)
	{
		near += ArtAt(uv - Ring[n * 2] * 3.0 * WetTexel, grey, surface, flat) / 3.0;
	}

	float stands = clamp((grey * 0.6 + near * 0.4 - wide) / (wide + 0.05), -0.8, 0.8);
	float depth, soft = 0.0, shade = 0.0;
	bool ground = false, roadNear, bankNear;
	WhatIsNear(info.xy, roadNear, bankNear);
	float powder = Noise(p / 1.4 + 37.0) * 0.55 + Hash(p + 19.0) * 0.45 - 0.5;

	[branch]
	if (stair)
	{
		// Blown into the corners of the steps, in patches: never more, or one step could not be told from the next.
		float riser = ArtAt(uv - float2(0.0, 5.0) * WetTexel, grey, surface, flat) * 0.6 + ArtAt(uv - float2(0.0, 3.0) * WetTexel, grey, surface, flat) * 0.4;
		float corner = clamp((wide - riser) / (wide + 0.05), -0.5, 0.5);
		float drift = Noise(p / float2(13.0, 8.0) + 83.0) - 0.5;
		depth = min(Grows(fallen, 0.0, 1.0, -0.34, STAIR_SNOW) + drift * 0.5 + pool * 0.16 + grain * 0.24 + corner * 0.5, 0.2);
		soft = 0.35;
	}
	else if (IsStatue(surface))
	{
		// Which way it looks is in its place: a little off the middle of its tile (WorldAnchors.LOOKS).
		float2 off = info.xy + GridCentre;
		off -= floor(off + 0.5);
		depth = OnStatue(uv, step(0.06, off.x) - step(0.06, off.y), fallen, pool, grain, stands, powder);
		soft = 0.5;
	}
	else if (IsStreetLamp(surface))
	{
		depth = OnStreetLamp(uv, colour, fallen, grain, powder);
	}
	else if (abs(material - FOLIAGE) < 0.5)
	{
		// On what is bright over dark, and where nothing of the tree is over it. Less on brown leaves, and twigs among them.
		float self = ClumpAt(uv, grey, surface);
		float over = ClumpAt(uv - float2(0.0, 5.0) * WetTexel, self, surface);
		float under = ClumpAt(uv + float2(0.0, 4.0) * WetTexel, self, surface);
		float top = clamp((under * 0.3 + self * 0.7 - over) / (wide + 0.05), -0.9, 0.9);
		float edge = 0.0;

		for (int j = 1; j <= 3; j++)
		{
			float2 off = abs(tex2Dlod(WorldInfoSampler, float4(uv - float2(0.0, j * 3.0) * WetTexel, 0.0, 0.0)).xy - info.xy);
			edge += off.x + off.y > 0.02 ? 0.18 : 0.0;
		}

		float bark = saturate((colour.r - colour.g) * 14.0) * saturate(1.0 - (grey - 0.35) * 4.0);

		// How deep it lies in the end. The deeper, the sooner it starts there; and everywhere it starts from
		// nothing, slowly, or it would pop up all at once on the tops of trees and on small plants.
		float most = top * 0.75 + clamp((self - wide) / (wide + 0.05), -0.8, 0.8) * 0.55 + edge + grain * 0.12 + pool * 0.2 - bark * 0.35 + 0.3;
		float since = max(s - LAST_LEAVES * saturate(1.0 - most / 0.9), 0.0);
		depth = min(most, since * (0.4 + since * 0.7));
	}
	else if (roof)
	{
		float caps = Grows(s, 0.0, 0.5, -0.12, 0.55) + pool * 0.25 + grain * 0.16 + stands * 0.9;
		float all = Grows(s, 0.4, 1.0, -0.15, 0.86) + pool * 0.35 + grain * 0.1 + stands * 0.3;
		depth = max(caps, all) - 0.38;
	}
	else
	{
		float holds = Holds(material);
		bool rock = IsRock(surface);

		if ((flat || hold < 1.5 || rock) && !furniture)
		{
			// Ground of more than one kind runs together, as it does wet (GroundMade).
			float counted = 1.0;

			[unroll]
			for (int r = 6; r < AROUND; r += 2)
			{
				float4 there = tex2Dlod(WorldNormalSampler, float4(uv + RoundAbout[r] * 1.4 * WetTexel, 0.0, 0.0));
				float counts = (SnowHoldOf(there) < 1.5 || IsRock(there)) && !IsWallFace(there) && MaterialOf(there) > 0.5 ? 1.0 : 0.0;
				holds += Holds(MaterialOf(there)) * counts;
				counted += counts;
			}

			holds /= counted;
		}

		bool log = IsLog(surface);
		s = furniture ? min(s * 0.7, DUSTING) : log ? min(s * 0.7, LITTLE) : s;

		// Little stays on what stands upright. Mountains have rules of their own (OnRock), but for the ground at their foot.
		float slope = flat || rock ? 0.0 : SlopeHolds(normal.z);

		// Land: by how it truly lies.
		float bareLand = 0.0, landSlope = 0.0;
		bool land = false;

		[branch]
		if (UseLands > 0.5 && !furniture && abs(material - WOOD) > 0.5 && (hold < 1.5 || rock && IsMappedLand(info.xy)))
		{
			bareLand = BareLand(info.xyz, p, bankNear, landSlope, land);
			// A bank drawn a pixel over the water at its foot, too.
			bareLand = land || rock ? bareLand : face ? 1.0 : 0.0;
			slope = land || rock ? landSlope : slope;
			ground = land || rock;
		}

		holds += slope - 0.48;
		float flecks = Grows(s, 0.0, 0.3, 0.04, 0.36) + holds + pool * 0.22 + grain * 0.36 + stands * 0.22;
		float patches = Grows(s, 0.1, 0.5, 0.05, 0.47) + Grows(s, 0.5, 1.0, 0.0, 0.51) + holds + pool * 0.85 + grain * 0.12 - stands * 0.17;
		depth = max(flecks, patches * 0.6);

		// Flecks on a log, the same on all its pieces, however they are drawn.
		depth = log ? Grows(s, 0.0, LITTLE, -0.3, -0.1) + grain * 0.32 + stands * 0.25 : depth;

		// Banks stay bare, for the edges of the land to be seen. The snow thins out to them, and a powder of it blows over
		// the edge: grains, fewer the further down, first on what stands out.
		float drifted = Noise(p / float2(11.0, 9.0) + 27.0) - 0.5;

		[branch]
		if (bareLand > 0.0)
		{
			float thin = POWDER_FROM - bareLand + drifted * 0.3;
			float dust = min(thin * 0.6 + powder * 0.7 + stands * 0.25, 0.18) - smoothstep(0.8, 1.0, bareLand) * 0.38;
			depth = lerp(depth, min(depth, dust), smoothstep(0.38, 0.74, bareLand + drifted * 0.25 + grain * 0.2));
			soft = smoothstep(0.08, 0.35, bareLand);
		}

		// So does the growth at the edge of a swamp, and none lies on the water painted into it.
		[branch]
		if (UseBogs > 0.5 && flat && hold < 0.5 && abs(material - GRASS) < 0.5)
		{
			float bog = 0.0;

			for (int b = 1; b < AROUND; b++)
			{
				float2 beside = uv + RoundAbout[b] * WetTexel;
				float of = MaterialOf(tex2Dlod(WorldNormalSampler, float4(beside, 0.0, 0.0)));
				bog += IsBog(beside) && (abs(of - GRASS) < 0.5 || abs(of - WATER) < 0.5) ? 1.0 / (AROUND - 1.0) : 0.0;
			}

			float shore = smoothstep(0.02, 0.4, bog);
			depth = lerp(depth, min(depth, 0.16 - bog * 0.75 + drifted * 0.35 + powder * 0.55 + stands * 0.25), shore);
			depth = IsBog(uv) ? lerp(depth, -0.5, smoothstep(0.1, 0.25, bog)) : depth;
			soft = max(soft, shore);
		}

		// Benches and fountains of stone: powder on what faces up, which their art has lighter than their sides. Drifts held to
		// the world, for it to run on from one of their pieces to the next.
		float up = smoothstep(TOPS_FROM, TOPS_ALL, grey * 0.4 + near * 0.6);
		float dusting = Grows(fallen, 0.0, 1.0, -0.42, -0.2) + up * 0.33 + pool * 0.34 + grain * 0.22 + powder * 0.22 + stands * 0.1;
		depth = stone ? min(dusting, 0.22) : depth;
		soft = stone ? 1.0 : soft;
	}

	float loose = depth;

	[branch]
	if (UseRoads > 0.5 && roadNear && hold < 0.5 && normal.z > 0.6 && material < GRASS + 0.5)
	{
		depth = Trodden(depth, info.xyz, p, pool, grain, stands, powder, soft);
	}

	if (rocks)
	{
		[branch]
		if (ground || IsRock(surface))
		{
			depth = BelowRock(depth, info.xyz, p, grain, stands, powder, soft);
		}

		[branch]
		if (IsRock(surface))
		{
			depth = OnRock(depth, fallen, info.xyz, uv, p, pool, grain, stands, powder, soft, shade);
		}
	}

	[branch]
	if (joint.a > 0.0 && !furniture && !stair && (flat || ground))
	{
		depth = Joint(depth, loose, fallen, info.xyz, p, grain, stands, powder, soft);
	}

	[branch]
	if (UseDoors > 0.5 && IsDoorNear(info.xy) && !roof && !furniture && (flat && abs(material - FOLIAGE) > 0.5 || stair))
	{
		depth = Doorstep(depth, info.xyz, p, pool, grain, stands, powder, soft);
	}

	// The ground seen between two pieces of a log would be a white line through it.
	[branch]
	if (flat && hold < 0.5)
	{
		float2 gap = LOG_GAP * WetTexel, other = float2(gap.x, -gap.y);
		bool first = IsLogAt(uv - gap), second = IsLogAt(uv - other);

		[branch]
		if (first || second)
		{
			depth = first && IsLogAt(uv + gap) || second && IsLogAt(uv + other) ? -0.5 : depth;
		}
	}

	// Less under cover, but as much along the outside of walls as elsewhere: they too take some of the sky, and it would thin out in
	// a straight line beside them. Where it does thin out, it has no ridge.
	float lee = saturate((1.0 - open) * 5.0);
	open = smoothstep(COVERED, ALONG_WALLS, open + ((Noise(p / float2(21.0, 16.0) + 47.0) - 0.5) * 0.3 + grain * 0.15) * lee * open);
	soft = max(soft, lee);
	depth = min(depth, lerp(-0.5, 0.6, open)) - (1.0 - open) * 0.12;

	return float4(saturate(depth + SNOW_LIES), soft, furniture || IsLog(surface) || IsStatue(surface) ? 1.0 : abs(material - FOLIAGE) < 0.5 ? 0.5 : 0.0, 1.0 - shade * RIDGE_DARK);
}

// How much of the sky's own light a wet surface shows: on flat ground, and where it mirrors it best.
#define SHEEN 0.21
#define SHEEN_MOST 0.36

// How brightly the sun (or moon) gleams, against a lamp.
#define SUN_GLEAM 0.8

float4 SkyPixelShader(QUAD IN) : COLOR0
{
	float gleam = 0.0;
	float4 info = tex2Dlod(WorldInfoSampler, float4(IN.Uv, 0.0, 0.0));
	float4 surface = tex2Dlod(WorldNormalSampler, float4(IN.Uv, 0.0, 0.0));
	float3 light = Ambient * lerp(1.0, SunColour, SunShare);

	if (info.a > 0.5)
	{
		float3 normal = DecodeNormal(surface);
		float2 out2 = float2(normal.x + normal.y, normal.y - normal.x) * 0.7071;   // the normal's ground part, in tiles
		float4 spread = float4(0.0, 0.0, 0.0, 1.0);
		float sun = Facing(normal, SunDirection, SunShape);
		bool cutTop = IsCutTop(surface);

		if (UseVolume > 0.5)
		{
			spread = SpreadOn(info.xyz, normal, out2, cutTop);
		}

		if (UseSunMap > 0.5)
		{
			float3 p = float3(info.xy + out2 * 0.12, info.z * Z_TILES + normal.z * 0.1);
			sun *= SunReaching(p, IsRoof(surface) ? 0.45 : 0.25);

			// What was on them keeps the sun off, evenly.
			sun = cutTop ? 0.0 : sun;
		}

		float sky = lerp(IndoorSky, 1.0, spread.a) * lerp(0.92, 1.0, normal.z);
		// The less sky a place sees, the more walls and ceiling round it throw its light back.
		float bounce = lerp(Bounce, BounceIndoor, saturate((1.0 - spread.a) * INDOORS));
		light = Ambient * (sky * (1.0 - SunShare) + sun * SunShare * SunColour) + spread.rgb * bounce;

		if (UseWet > 0.5)
		{
			float2 gloss = tex2Dlod(WetSampler, float4(IN.Uv, 0.0, 0.0)).gb;
			float mirrored = saturate(2.0 * dot(normal, TO_VIEWER) * normal.z - TO_VIEWER.z);
			float day = max(Ambient.r, max(Ambient.g, Ambient.b));
			gleam = day * (Gleam(normal, SunDirection, gloss) * saturate(sun) * SunShare * SUN_GLEAM + gloss.x * (IsWetBody(surface) ? 0.0 : min(mirrored * SHEEN / 0.7, SHEEN_MOST)));
		}
	}

	return float4(light, UseWet > 0.5 ? gleam : 1.0);
}

// How much of the gleam shows where the art is smooth, where it is rough, and on its brightest edges.
#define SMOOTH_SHINE 1.25
#define ROUGH_SHINE 0.3
#define EDGE_SHINE 2.6

// The same off planks and roofs: where it is even; on the upper edges of stones; and on a drop.
#define EVEN_SHINE 0.2
#define RIM_SHINE 3.0
#define DROP_SHINE 5.0

// Off someone wet: where they are even, besides, and all of it.
#define BODY_EVEN 0.6
#define BODY_SHINE 1.3

// And how much of that shows: it is there to be seen, not to hide them, as a lantern in their own hand would.
#define BODY_GLEAMS 0.3

// In the patches on stone ground: where it is smooth, and where it is rough; its upper edges shine besides.
#define PATCH_SMOOTH 0.97
#define PATCH_ROUGH 0.27

// How much of that edge shine slabs and tiles have: their joints are drawn as thin dark lines, and
// would all be lined in white.
#define PAVED_RIM 0.2

#define NEAR 8
static const float2 NearBy[NEAR] = {
	float2(3.0, 0.0), float2(-3.0, 0.0), float2(0.0, 3.0), float2(0.0, -3.0), float2(4.0, 4.0), float2(-4.0, 4.0), float2(4.0, -4.0), float2(-4.0, -4.0)
};

// How much of a thing's own colour its gleam has: wet grass gleams green, not white.
#define OWN_COLOUR 0.45

// The sky's reflection is a little cooler than its light.
#define COOL float3(0.95, 0.99, 1.05)

// Whether what lies on the ground is ground itself: not wood, cloth, metal, thatch or glass, nor a person (0).
bool IsEarth(float material)
{
	return (material > 0.5 && material < 8.5 && abs(material - WOOD) > 0.5) || material > 13.5;
}

// How bright the art is at uv, for telling what stands out beside a pixel (grey) of a surface; as bright
// as that where another thing is seen there. The dark boots of someone on a pale floor are no crack in it.
float Beside(float2 uv, float grey, float3 place, float4 surface, float3 normal)
{
	float4 there = tex2Dlod(WorldNormalSampler, float4(uv, 0.0, 0.0));
	float3 off = abs(tex2Dlod(PlaceSampler, float4(uv, 0.0, 0.0)).xyz - place);
	float material = MaterialOf(surface), other = MaterialOf(there);
	bool flat = LiesFlat(surface, normal);

	// Of the same make, and the same part of a building: roof, wall or neither.
	bool same = floor(there.b * 255.0 / 64.0 + 0.01) == floor(surface.b * 255.0 / 64.0 + 0.01)
		&& (abs(material - other) < 0.5 || (flat && IsEarth(material) && IsEarth(other)));

	// Ground goes on at its own height, more or less where it slopes; else, no further off or nearer.
	float slope = length(normal.xy) / max(normal.z, 0.2);
	same = same && (flat ? LiesFlat(there, DecodeNormal(there)) && off.z < 1.5 + 12.0 * slope : dot(off.xy, 1.0) < 1.1 + 2.0 * slope);

	return same ? dot(tex2Dlod(WorldSampler, float4(uv, 0.0, 0.0)).rgb, float3(0.299, 0.587, 0.114)) : grey;
}

// Over how much depth snow goes from none to hiding what is under it, and how well it does: less on furniture.
#define SNOW_SOFT 0.12
#define SNOW_HIDES 0.94
#define SNOW_HIDES_LESS 0.75

// How dark the shadow is that it throws where it ends.
#define SNOW_EDGE 0.32

// How deep snow lies at uv, or on this pixel where that is another thing.
float SnowBy(float2 uv, float4 snow)
{
	float4 there = tex2Dlod(SnowSampler, float4(uv, 0.0, 0.0));

	return min(there.a > 0.5 && abs(there.b - snow.b) < 0.1 ? there.r : snow.r, 0.8);
}

// The world's colour under the snow that lies on it; cover: how much it hides.
float3 UnderSnow(float3 colour, float2 uv, out float cover)
{
	float4 snow = tex2Dlod(SnowSampler, float4(uv, 0.0, 0.0));
	float depth = snow.r - SNOW_LIES;
	cover = smoothstep(0.0, SNOW_SOFT * (1.0 + snow.g * 1.5), depth) * (snow.b > 0.75 ? SNOW_HIDES_LESS : SNOW_HIDES);

	// Shaded as if lit from the upper left, by how its depth runs.
	float2 way = float2(1.0, 1.5) * WetTexel;
	float over = (SnowBy(uv - way, snow) + SnowBy(uv - way * 2.0, snow)) * 0.5;
	float under = (SnowBy(uv + way, snow) + SnowBy(uv + way * 2.0, snow)) * 0.5;
	float slope = clamp((under - over) * 1.1, -0.3, 0.16) * (1.0 - snow.g * 0.85);

	// The thinner, the more what is under it shows. Never full white: it would blind, and hide names.
	float thin = saturate(1.0 - depth * 2.2);
	float tone = 0.8 + slope - (snow.a > 0.5 ? (1.0 - snow.a) * 0.9 : 0.0) + (dot(colour, float3(0.299, 0.587, 0.114)) - 0.35) * 0.35 * lerp(0.25, 1.0, thin);
	float3 white = lerp(float3(0.70, 0.80, 0.98), float3(1.0, 1.0, 1.0), saturate(tone * 1.6 - 0.55)) * clamp(tone, 0.42, 0.95);
	float shade = (1.0 - cover) * smoothstep(SNOW_LIES, SNOW_LIES + 0.1, over) * SNOW_EDGE * snow.a * (1.0 - snow.g * 0.9);

	return lerp(colour * (1.0 - shade), white, cover);
}

#include "Water.fxh"
#include "Fountain.fxh"

// Snow by a lamp glitters: this share of its pixels is a crystal that may catch the light, each for a part of its turn. They turn slowly by
// themselves (Twinkle, 0..1 once round), and as the viewer goes past.
#define CRYSTALS 0.016
#define CRYSTAL_TURNS float2(0.0061, 0.0087)
#define CRYSTAL_CATCHES 0.2

// How soon they shine as the lamp gets brighter, how bright at most, and how much they take its colour: the rest is white.
#define CRYSTAL_SOON 3.5
#define CRYSTAL_SHINE 0.5
#define CRYSTAL_COLOUR 0.6

float Twinkle;

// What they add at uv, where the world gets so much light; that of the sky alone makes none glitter.
float3 Glitter(float2 uv, float3 light)
{
	float3 lamps = max(light - Ambient * 1.15, 0.0);
	float bright = max(lamps.r, max(lamps.g, lamps.b));
	float3 shine = 0.0;

	[branch]
	if (bright > 0.02)
	{
		float2 at = uv / WetTexel, p = floor(at + PixelOrigin);

		[branch]
		if (Hash(p + 211.0) > 1.0 - CRYSTALS)
		{
			float turn = frac(Hash(p + 97.0) + Twinkle + dot(at, CRYSTAL_TURNS));
			float catches = smoothstep(CRYSTAL_CATCHES, 0.0, abs(turn - 0.5));
			shine = lerp(1.0, lamps / bright, CRYSTAL_COLOUR) * catches * (1.0 - exp(-bright * CRYSTAL_SOON)) * CRYSTAL_SHINE;
		}
	}

	return shine;
}

float UseSea;   // over 0.5: there is water around besides that in fountains

float4 CompositePixelShader(QUAD IN, uniform bool wets, uniform bool waters) : COLOR0
{
	float4 world = tex2Dlod(WorldSampler, float4(IN.Uv, 0.0, 0.0));
	float4 map = tex2Dlod(WorldInfoSampler, float4(IN.Uv, 0.0, 0.0));
	float3 light = map.rgb + AddWorld;
	float3 gleam = float3(0.0, 0.0, 0.0);

	if (wets)
	{
		// Water in a surface makes it darker and its colours deeper.
		// Less so in the dark, where little enough can be seen.
		float4 rain = tex2Dlod(WetSampler, float4(IN.Uv, 0.0, 0.0));
		float wet = rain.r;
		wet *= lerp(0.35, 1.0, saturate(max(light.r, max(light.g, light.b)) * 1.6));
		float grey = dot(world.rgb, float3(0.299, 0.587, 0.114));

		// Water shines on what stands out, the tops of stones and blades of grass, not in the cracks
		// between: on what is brighter than the art around it.
		// Smooth things, slabs and planks, mirror all over instead.
		float4 surface = tex2Dlod(WorldNormalSampler, float4(IN.Uv, 0.0, 0.0));
		float3 normal = DecodeNormal(surface);
		float3 place = tex2Dlod(PlaceSampler, float4(IN.Uv, 0.0, 0.0)).xyz;
		float around = 0.0, square = 0.0;

		[unroll]
		for (int i = 0; i < NEAR; i++)
		{
			float near = Beside(IN.Uv + NearBy[i] * WetTexel, grey, place, surface, normal);
			around += near / NEAR;
			square += near * near / NEAR;
		}

		float rough = sqrt(max(square - around * around, 0.0)) / (around + 0.06);
		float even = lerp(SMOOTH_SHINE, ROUGH_SHINE, smoothstep(0.08, 0.38, rough));
		float stands = lerp(even, EDGE_SHINE, smoothstep(0.05, 0.85, (grey - around) / (around + 0.06)));

		if (rain.a < IS_FILM)
		{
			float drop = step(DROP - 0.02, rain.a);
			float kind = (rain.a - drop * DROP) / KIND - 1.0;

			// Glints all over; stones and clods shine along the edge that is turned up to the sky, just
			// under a darker gap, and leaves and grass where drops hang.
			float over = Beside(IN.Uv + float2(-1.0, -2.0) * WetTexel, grey, place, surface, normal);
			float rim = RIM_SHINE * smoothstep(0.25, 0.9, (grey - over) / (around + 0.06)) * (1.0 - saturate(kind));
			rim *= abs(MaterialOf(surface) - PAVING) < 0.5 ? PAVED_RIM : 1.0;
			float patches = lerp(PATCH_SMOOTH, PATCH_ROUGH, smoothstep(0.08, 0.38, rough)) + rim;
			stands = max(lerp(EVEN_SHINE, EDGE_SHINE, smoothstep(0.05, 0.85, (grey - around) / (around + 0.06))), rim) + drop * DROP_SHINE;
			stands = lerp(stands, patches, saturate(-kind));
		}

		// Water painted into the edge of a swamp is as wet as ever.
		float dry = abs(MaterialOf(surface) - GRASS) < 0.5 && IsBog(IN.Uv) ? 0.0 : 1.0;
		wet *= dry;
		stands *= dry;
		world.rgb = max(lerp(grey.xxx, world.rgb, 1.0 + wet * 0.6), 0.0) * (1.0 - wet);

		// What it mirrors has the light's colour more than its own, and nears full brightness but never passes it.
		float3 own = lerp(float3(1.0, 1.0, 1.0), world.rgb / max(max(world.r, world.g), max(world.b, 0.02)), OWN_COLOUR);
		float3 shone = light / max(max(light.r, light.g), max(light.b, 0.0001));
		float most = 1.0;

		// On someone wet, in the colour of the lamp by them more than of all the light there is.
		[flatten]
		if (IsWetBody(surface))
		{
			shone *= shone * shone;
			stands = (stands + BODY_EVEN) * BODY_SHINE;
			most = BODY_GLEAMS;
		}

		gleam = COOL * own * shone * (1.0 - exp(-max(map.a, 0.0) * stands)) * step(0.5, UseGleam) * most;
	}

	if (waters)
	{
		float4 made = tex2Dlod(WorldNormalSampler, float4(IN.Uv, 0.0, 0.0));

		[branch]
		if (UseSea > 0.5)
		{
			WaterOn(world.rgb, IN.Uv, made);
		}

		[branch]
		if (UseFountains > 0.5)
		{
			FountainOn(world.rgb, IN.Uv, made);
		}
	}

	if (UseSnow > 0.5)
	{
		float cover;
		world.rgb = UnderSnow(world.rgb, IN.Uv, cover) * world.a;
		gleam *= 1.0 - cover;
		gleam += Glitter(IN.Uv, map.rgb) * smoothstep(0.35, 0.8, cover);
	}

	if (UseAir > 0.5)
	{
		float4 air = tex2Dlod(AirSampler, float4(IN.Uv, 0.0, 0.0));
		world = air + world * (1.0 - air.a);
		gleam *= 1.0 - air.a;
	}

	if (HighRange > 0.5)
	{
		// Straight up to the knee, then ever less, toward the most: 1 stays 1, and lamps over
		// each other go on brightening instead of ending in a flat patch. By the brightest
		// channel, so coloured light keeps its colour.
		const float knee = 0.8, most = 1.4;
		const float one = 0.9701;   // the curve at 1
		float peak = max(max(light.r, light.g), max(light.b, 0.0001));
		float rolled = peak <= knee ? peak : knee + (most - knee) * (1.0 - exp((knee - peak) / (most - knee)));
		light *= rolled * lerp(1.0, 1.0 / one, saturate(peak)) / peak;
	}

	return float4(world.rgb * light + gleam * world.a, world.a);
}

// The sun's depth map: the art itself stood up in the world and seen from the sun.
// Rain leaves a film of water on stone ground, heavy rain the most, that mirrors what stands behind it: people, walls, lamps. Rough stone and the
// drops falling in it smear that, down toward the viewer most. Made of the finished picture (WorldSampler here), all in pixels of
// the art.
float4 Pools;        // how much water stands in each area of the weather, 0..1
float2 Ripple;       // how far the ripples have moved on

// How much of it shows at most; how far up the screen it looks for what it mirrors, in steps of so many pixels, and how far
// it may miss by; of how many places its smear is made; and how brightly lamps glow in it.
#define MIRRORS 0.68
#define LOOKS 52
#define LOOK_STEP 5.5
#define SMEARS 12
#define LAMP_GLOW 3.2

// How far over itself a pixel finds the foot of a fountain or a bench of stone that still shows in it: whole to the first, no more
// past the second.
#define FOOT_WHOLE 8.0
#define FOOT_LAST 36.0

// What stands over the top of the picture, drawn for this alone (GameScene.DrawOverTop) and as if nothing shone on it: its colours,
// places and surfaces as the world's, its last row right over the picture's first; and the light map, for the light up there.
sampler OverSampler : register(s12);
sampler OverPlaceSampler : register(s13);
sampler OverNormalSampler : register(s14);
sampler OverLightSampler : register(s15);
float OverScale;     // how many times as high as that the picture is; without it so many that nothing of it is ever reached

// How dark rain makes walls and roofs, which up there is not worked out.
#define OVER_WET 0.85

float4 OverUv(float2 uv)
{
	return float4(uv.x, 1.0 + uv.y * OverScale, 0.0, 0.0);
}

// Where what is at uv is in the world, as PlaceSampler, also over the top.
float4 PlaceAt(float2 uv)
{
	float4 over = OverUv(uv), place;

	[branch]
	if (uv.y >= 0.0)
	{
		place = tex2Dlod(PlaceSampler, float4(uv, 0.0, 0.0));
	}
	else
	{
		place = tex2Dlod(OverPlaceSampler, over) * step(0.0, over.y);
	}

	return place;
}

float4 SurfaceAt(float2 uv)
{
	float4 surface;

	[branch]
	if (uv.y >= 0.0)
	{
		surface = tex2Dlod(WorldNormalSampler, float4(uv, 0.0, 0.0));
	}
	else
	{
		surface = tex2Dlod(OverNormalSampler, OverUv(uv));
	}

	return surface;
}

// How high what is at uv stands over a height, in pixels; nothing there: far under it.
float StandsOver(float2 uv, float z)
{
	float4 place = PlaceAt(uv);

	return place.a > 0.5 ? (place.z - z) * Z_PIXELS : -1000.0;
}

// Whether what is at uv stands up (or is a roof): going up the screen its place stays the same, where that of ground moves on, and from
// one thing to the next it leaps. Ground further up a slope is no mirror image in that further down.
bool IsUpright(float2 uv)
{
	float moves = abs(dot(PlaceAt(uv - float2(0.0, 4.0) * WetTexel).xy - PlaceAt(uv).xy, 1.0));

	return moves < 0.09 || moves > 0.35 || IsRoof(SurfaceAt(uv));
}

// Fountains, and benches and the like of stone. They are put together of pieces, each with heights of its own, that leap from one
// to the next: mirrored by those they come out in blocks.
bool IsPieced(float2 uv, float z)
{
	float high = StandsOver(uv, z);

	return abs(MadeOf(SurfaceAt(uv)) - (STONE * 4.0 + 1.0)) < 0.5 && high > -6.0 && high < 60.0;
}

float4 MirrorPixelShader(QUAD IN) : COLOR0
{
	float4 lit = tex2Dlod(WorldSampler, float4(IN.Uv, 0.0, 0.0));
	float4 surface = tex2Dlod(WorldNormalSampler, float4(IN.Uv, 0.0, 0.0));
	float4 place = tex2Dlod(PlaceSampler, float4(IN.Uv, 0.0, 0.0));
	float gloss = tex2Dlod(WetSampler, float4(IN.Uv, 0.0, 0.0)).g;

	[branch]
	if (place.a > 0.5 && gloss > 0.01 && KindOf(surface) < -0.5 && LiesFlat(surface, DecodeNormal(surface)))
	{
		float deep = dot(Pools, SharesAt(place.xy)) * smoothstep(0.0, 0.2, gloss);

		[branch]
		if (deep > 0.01 && !IsPieced(IN.Uv, place.z))
		{
			float2 p = floor(IN.Uv / WetTexel + PixelOrigin);
			float waver = Noise(p / float2(9.0, 3.5) + Ripple) * 2.0 - 1.0;
			float jitter = Hash(p);
			float found = -1.0, shows = 1.0;
			bool pieced = false;

			// Something h over the ground is mirrored as far under its foot: it is 2 h up the screen from there.
			[loop]
			for (int i = 0; i < LOOKS; i++)
			{
				// In longer steps further up, where things are larger than what it may miss by.
				float look = i + 0.3 + jitter * 0.7, up = floor(look * LOOK_STEP + max(look - 36.0, 0.0) * 5.0);
				float2 uv = IN.Uv + float2(floor(0.5 + waver * min(up * 0.016, 1.1)), -up) * WetTexel;
				float high = StandsOver(uv, place.z), off = high - up * 0.5;

				[branch]
				if (high > 1.5 && off > -3.0 && off < 7.0 && IsUpright(uv))
				{
					found = up;
				}

				// What is in pieces is turned over at its foot instead, and only a band along that shows, which so is as round as it.
				[branch]
				if (up < FOOT_LAST + LOOK_STEP && IsPieced(uv, place.z))
				{
					[loop]
					for (int k = 0; k < 6 && IsPieced(uv + float2(0.0, WetTexel.y), place.z); k++)
					{
						uv.y += WetTexel.y;
						up -= 1.0;
					}

					pieced = true;
					shows = 1.0 - smoothstep(FOOT_WHOLE, FOOT_LAST, up);
					found = up * 2.0 - 1.0;
				}

				if (found > 0.0)
				{
					break;
				}
			}

			[branch]
			if (found > 0.0)
			{
				float3 sum = 0.0, glow = 0.0, over = 0.0;
				float all = 0.0, most = 0.0, top = IN.Uv.y - found * WetTexel.y;

				// The light over the top is as that just under it.
				[branch]
				if (top < 0.25)
				{
					[unroll]
					for (int l = 0; l < 4; l++)
					{
						over += min(tex2Dlod(OverLightSampler, float4(IN.Uv.x + (l - 1.5) * 7.0 * WetTexel.x, (2.0 + l * 6.0) * WetTexel.y, 0.0, 0.0)).rgb, 1.2) * (0.25 * OVER_WET);
					}
				}

				[loop]
				for (int j = 0; j < SMEARS; j++)
				{
					float t = (j + jitter) / SMEARS * 2.0 - 1.0, weight = 1.0 - t * t * 0.75;
					float side = frac(j * 0.618 + jitter * 0.37) * 2.0 - 1.0;
					float up = floor(found + t * (6.0 + min(found, 200.0) * 0.22));
					float2 uv = IN.Uv + float2(floor(0.5 + waver * min(up * 0.016, 1.1) + side * (0.7 + found * 0.022)), -up) * WetTexel;
					float high = StandsOver(uv, place.z);
					bool same = pieced ? IsPieced(uv, place.z) : high > 1.5 && high > up * 0.5 - 14.0;
					float on = up > 0.5 && same ? weight : 0.0;
					float3 there;

					[branch]
					if (uv.y >= 0.0)
					{
						there = tex2Dlod(WorldSampler, float4(uv, 0.0, 0.0)).rgb;
					}
					else
					{
						there = tex2Dlod(OverSampler, OverUv(uv)).rgb * over;
					}

					sum += there * on;
					glow += there * on * smoothstep(0.5, 0.95, max(there.r, max(there.g, there.b)));
					all += on;
					most += weight;
				}

				sum /= max(all, 0.001);
				glow = min(glow / most * LAMP_GLOW, 0.75);

				// Less in the joints, and more where the water stands in patches (Patches).
				const float3 grey = float3(0.299, 0.587, 0.114);
				float self = dot(lit.rgb, grey), near = 0.0;

				[unroll]
				for (int n = 0; n < 4; n++)
				{
					near += dot(tex2Dlod(WorldSampler, float4(IN.Uv + NearBy[n] * WetTexel, 0.0, 0.0)).rgb, grey) * 0.25;
				}

				float amount = MIRRORS * deep * shows * smoothstep(0.0, 0.55, all / most) * (1.0 - smoothstep(170.0, 340.0, found)) * smoothstep(-1.0, -0.8, top * OverScale)
					* lerp(0.35, 1.0, smoothstep(-0.45, 0.05, (self - near) / (near + 0.06)))
					* lerp(0.55, 1.0, saturate((gloss - 0.21) / 0.64));
				lit.rgb = lerp(lit.rgb, sum * 0.95 + lit.rgb * 0.12, amount) + glow * amount;
			}
		}
	}

	return lit;
}

struct CASTER
{
	float3 World : POSITION0;    // tiles, z in tiles, absolute
	float2 Uv    : TEXCOORD0;
	float4 Shape : TEXCOORD1;    // x: tiles sideways, turned to face the sun; y, z: place on a window (0..1 across and up); w: 0 by its art, 1 solid, 2 a window
};

struct CASTER_PIXEL
{
	float4 Position : POSITION0;
	float2 Uv       : TEXCOORD0;
	float3 Shape    : TEXCOORD1;
	float Depth     : TEXCOORD2;
};

float2 CasterOrigin;     // the world tile of GridCentre, taken off here

CASTER_PIXEL CasterVertexShader(CASTER IN)
{
	CASTER_PIXEL OUT;
	float3 p = float3(IN.World.xy - CasterOrigin, IN.World.z) + SunRight * IN.Shape.x - SunCentre;
	float depth = 0.5 + dot(p, SunToward) / (2.0 * SunRange);
	OUT.Position = float4(dot(p, SunRight) / SunExtent, dot(p, SunUp) / SunExtent, 1.0 - depth, 1.0);
	OUT.Uv = IN.Uv;
	OUT.Shape = IN.Shape.yzw;
	OUT.Depth = depth;

	return OUT;
}

float4 CasterPixelShader(CASTER_PIXEL IN) : COLOR0
{
	float alpha = tex2D(WorldSampler, IN.Uv).a;

	if (IN.Shape.z > 0.5)
	{
		alpha = 1.0;
	}

	if (IN.Shape.z > 1.5)
	{
		// Panes are painted opaque: the light comes through all but the bars between them.
		float2 pane = abs(IN.Shape.xy - float2(0.5, 0.55));
		alpha = pane.x < 0.26 && pane.y < 0.22 && pane.x > 0.03 && pane.y > 0.025 ? 0.0 : 1.0;
	}

	clip(alpha - 0.5);

	return float4(IN.Depth, 0.0, 0.0, 1.0);
}

technique SkyTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 QuadVertexShader();
		PixelShader = compile ps_3_0 SkyPixelShader();
	}
}

technique WetTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 QuadVertexShader();
		PixelShader = compile ps_3_0 WetPixelShader();
	}
}

// What is not around (mountains, rain, water) is left out altogether, not passed over: a weak graphics card has room for fewer pixels
// at a time the more a shader could have to do.
technique SnowTechnique { pass p0 { VertexShader = compile vs_3_0 QuadVertexShader(); PixelShader = compile ps_3_0 SnowPixelShader(false); } }
technique SnowRocksTechnique { pass p0 { VertexShader = compile vs_3_0 QuadVertexShader(); PixelShader = compile ps_3_0 SnowPixelShader(true); } }
technique CompositeTechnique { pass p0 { VertexShader = compile vs_3_0 QuadVertexShader(); PixelShader = compile ps_3_0 CompositePixelShader(false, false); } }
technique CompositeWetTechnique { pass p0 { VertexShader = compile vs_3_0 QuadVertexShader(); PixelShader = compile ps_3_0 CompositePixelShader(true, false); } }
technique CompositeWaterTechnique { pass p0 { VertexShader = compile vs_3_0 QuadVertexShader(); PixelShader = compile ps_3_0 CompositePixelShader(false, true); } }
technique CompositeWetWaterTechnique { pass p0 { VertexShader = compile vs_3_0 QuadVertexShader(); PixelShader = compile ps_3_0 CompositePixelShader(true, true); } }

technique MirrorTechnique { pass p0 { VertexShader = compile vs_3_0 QuadVertexShader(); PixelShader = compile ps_3_0 MirrorPixelShader(); } }

technique CasterTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 CasterVertexShader();
		PixelShader = compile ps_3_0 CasterPixelShader();
	}
}
