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


// Light spread through the tiles (LightVolume): rgb lamp light bounced around, a the sky.
float UseVolume;
float2 VolumeOffset;    // from a position to its cell
float VolumeSize, VolumeLevels, VolumeBase, LevelHeight;
float IndoorSky;        // the least sky light any place gets
float Bounce;           // strength of the carried lamp light under the open sky
float BounceIndoor;     // and deep indoors, where walls and ceiling throw it back

float HighRange;        // over 0.5: bright light rolls off instead of clipping
float AddWorld;         // 1: light is added to the lit world (daylight glow), 0: it lights a dark one

sampler WorldSampler : register(s0);      // composite: the world's colours; casters: the art
sampler WorldInfoSampler : register(s3);  // composite: the light map (s1 and s2 hold the client's hues)
sampler PlaceSampler : register(s9);      // composite: the world's positions
sampler VolumeSampler : register(s4);
sampler LinkSampler : register(s5);

// What rain does to the world. While drawing what is wet: the table of materials (r how much darker
// each is now, g how much it gleams, b how sharply). After that: the same for every pixel.
sampler WetSampler : register(s8);
float UseWet;       // over 0.5: some of the world is wet
sampler SnowSampler : register(s10); // composite: how deep the snow lies (SnowPixelShader)
float UseSnow;      // over 0.5: snow lies on some of the world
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

float4 VolumeUv(float2 cell, float level)
{
	return float4((cell.x + 0.5) / VolumeSize, (level * VolumeSize + cell.y + 0.5) / (VolumeSize * VolumeLevels), 0.0, 0.0);
}

// The spread light at a place on one level, blended between the four tiles around it but never
// across a wall: only tiles open to the one it is on count.
float4 VolumeOn(float2 at, float level)
{
	float2 low = floor(at);
	float2 f = at - low;
	float2 home = step(0.5, f);
	float2 away = abs(f - home);

	float2 open00 = tex2Dlod(LinkSampler, VolumeUv(low, level)).rg;
	float east01 = tex2Dlod(LinkSampler, VolumeUv(low + float2(0.0, 1.0), level)).r;
	float south10 = tex2Dlod(LinkSampler, VolumeUv(low + float2(1.0, 0.0), level)).g;

	float x = lerp(open00.r, east01, home.y);
	float y = lerp(open00.g, south10, home.x);
	float round = max(x * lerp(south10, open00.g, home.x), y * lerp(east01, open00.r, home.y));

	float4 weight = float4((1.0 - away.x) * (1.0 - away.y), away.x * (1.0 - away.y) * step(0.5, x), (1.0 - away.x) * away.y * step(0.5, y), away.x * away.y * step(0.5, round));

	float2 h = low + home;
	float2 o = low + 1.0 - home;
	float4 sum = tex2Dlod(VolumeSampler, VolumeUv(h, level)) * weight.x
		+ tex2Dlod(VolumeSampler, VolumeUv(float2(o.x, h.y), level)) * weight.y
		+ tex2Dlod(VolumeSampler, VolumeUv(float2(h.x, o.y), level)) * weight.z
		+ tex2Dlod(VolumeSampler, VolumeUv(o, level)) * weight.w;

	return sum / dot(weight, 1.0);
}

// How close to the next level, as a share of a level's height, light starts to blend into that one's.
// What lies on a floor is read this far over it.
#define LEVEL_BLEND 0.3

// The spread light at p. Levels run into each other, unless a floor lies between them: a hard
// step would draw a level line across whatever stands through it.
float4 Volume(float3 p)
{
	float2 at = clamp(p.xy + VolumeOffset, 1.0, VolumeSize - 2.0);
	float z = clamp((p.z - VolumeBase) / LevelHeight, 0.0, VolumeLevels - 0.001);
	float level = floor(z);
	float within = z - level;
	float next = clamp(level + (within > 0.5 ? 1.0 : -1.0), 0.0, VolumeLevels - 1.0);
	float share = 0.5 * saturate(1.0 - min(within, 1.0 - within) / LEVEL_BLEND);
	share *= step(0.5, tex2Dlod(LinkSampler, VolumeUv(floor(at + 0.5), min(level, next))).b);

	return lerp(VolumeOn(at, level), VolumeOn(at, next), share);
}

// How far over a surface, in z, its light is read, and up to 2 more the more it faces up: a little
// over 3 on a floor, clear of the line between two levels that a floor may lie 3 z under.
#define READ_UP 1.3

// A place seeing this share less of the sky than open ground (1 over it) is fully indoors.
#define INDOORS 2.5

// The spread light on a surface.
float4 SpreadOn(float3 at, float3 normal, float2 out2, bool cutTop)
{
	// Where a roof or floor is cut away, the tops of the walls under it are lit as the rooms
	// they stand between: from whichever side is further indoors, and has more light.
	float4 spread = Volume(cutTop ? float3(at.xy, at.z - 3.0) : float3(at.xy + out2 * 0.3, at.z + READ_UP + normal.z * 2.0));

	if (cutTop)
	{
		float4 front = Volume(float3(at.xy + 0.6, at.z - 3.0));
		spread = float4(max(spread.rgb, front.rgb), min(spread.a, front.a));
	}

	return spread;
}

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
#define FOLIAGE 11.0
#define DIRT 3.0
#define MUD 4.0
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

// Smooth noise, 0..1, about a step of at across.
float Noise(float2 at)
{
	float2 low = floor(at);
	float2 f = at - low;
	f = f * f * (3.0 - 2.0 * f);

	return lerp(lerp(Hash(low), Hash(low + float2(1.0, 0.0)), f.x), lerp(Hash(low + float2(0.0, 1.0)), Hash(low + 1.0), f.x), f.y);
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

// What the table says of a surface's material: a row for each area of the weather.
float4 WetMade(float4 surface, float4 shares)
{
	float4 at = MaterialUv(surface);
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

	for (int i = 0; i < AROUND; i++)
	{
		float4 there = tex2Dlod(WorldNormalSampler, float4(uv + RoundAbout[i] * WetTexel, 0.0, 0.0));

		// Only other ground, of a material that is known: not who stands on it.
		float counts = LiesFlat(there, DecodeNormal(there)) && MaterialOf(there) > 0.5 ? 1.0 : 0.0;
		sum += float4(WetMade(there, shares).rgb, 1.0) * counts;
		kinds += KindOf(there) * counts;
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

		if (LiesFlat(surface, normal) && MaterialOf(surface) > 0.5)
		{
			made = GroundMade(IN.Uv, made, shares, kind);
		}

		bool film = IsRoof(surface) || abs(MaterialOf(surface) - WOOD) < 0.5;
		float3 place = float3(info.xy + GridCentre, info.z);
		float shine = made.g * (film ? Film(place, IsWallFace(surface)) : lerp(EVEN_FILM, Patches(place), saturate(-kind)));
		float look = film ? 1.0 : (kind + 1.0) * KIND + Drop(IN.Uv) * step(0.5, kind) * DROP;
		wet = float4(float2(made.r, shine) * open * lerp(UPRIGHT_WET, 1.0, normal.z), made.b, look);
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
float WarmPlaces;   // over 0.5: there are any
float4 Warm[WARM];  // where it melts: x, y (from GridCentre), z, and how many tiles around (0 for none)

// Snow lies further in under eaves and in doorways than rain wets, but not in rooms.
#define BARE_SKY 0.72
#define SNOW_SKY 0.93

// A fire warms what is this much higher or lower (z) at most (SnowCover.WARM_HIGH).
#define WARM_HIGH 14.0

// The most that lies on furniture, as a share of all that can: flecks.
#define DUSTING 0.34

// And on the foot and the steep sides of mountains (SnowHold.Little), as a depth of snow.
#define LITTLE 0.3

// The depth of snow at which it starts on the last of the leaves it lies on.
#define LAST_LEAVES 0.55

float Grey(float2 uv)
{
	return dot(tex2Dlod(WorldSampler, float4(uv, 0.0, 0.0)).rgb, float3(0.299, 0.587, 0.114));
}

// How bright the art is at uv; grey where another thing is seen there, or it would leave rings around things.
// Read a dozen times a pixel, so it goes by as little as will do.
float ArtAt(float2 uv, float grey, float4 surface, bool flat)
{
	float4 there = tex2Dlod(WorldNormalSampler, float4(uv, 0.0, 0.0));
	float material = MaterialOf(there);
	float held = SnowHoldOf(there), hold = SnowHoldOf(surface);
	bool same = floor(there.b * 255.0 / 64.0 + 0.01) == floor(surface.b * 255.0 / 64.0 + 0.01) && (held == hold || flat && fmod(held, 3.0) + fmod(hold, 3.0) < 0.5)
		&& (flat ? material > 0.5 && LiesFlat(there, DecodeNormal(there)) : abs(material - MaterialOf(surface)) < 0.5);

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

// How much of a face is bare earth or sand around a pixel, by how green it is: under 0.04, grass over 0.2.
float BareEarth(float2 uv, float3 colour)
{
	for (int i = 0; i < 5; i++)
	{
		colour += tex2Dlod(WorldSampler, float4(uv + Ring[i] * 2.0 * WetTexel, 0.0, 0.0)).rgb;
	}

	return 1.0 - smoothstep(0.05, 0.13, (colour.g - (colour.r + colour.b) * 0.5) / (colour.r + colour.g + colour.b + 0.01));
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

// r: how deep the snow lies, SNOW_LIES where it starts to. b: on what: 0 most things, 0.5 trees, 1 furniture. a: 1 where it can.
float4 SnowPixelShader(QUAD IN) : COLOR0
{
	float2 uv = IN.Uv;
	float4 info = tex2Dlod(WorldInfoSampler, float4(uv, 0.0, 0.0));
	float4 surface = tex2Dlod(WorldNormalSampler, float4(uv, 0.0, 0.0));
	float material = MaterialOf(surface);
	float hold = SnowHoldOf(surface);
	bool bare = material < 0.5 || abs(material - WATER) < 0.5 || abs(material - GLASS) < 0.5 || abs(material - LAVA) < 0.5;

	[branch]
	if (info.a < 0.5 || UseVolume < 0.5 || bare || abs(hold - 2.0) < 0.5 || IsWallFace(surface) || IsCutTop(surface))
	{
		return float4(0.0, 0.0, 0.0, 0.0);
	}

	float3 normal = DecodeNormal(surface);
	float2 out2 = float2(normal.x + normal.y, normal.y - normal.x) * 0.7071;
	bool face = IsHillFace(hold, material);
	bool roof = IsRoof(surface), flat = LiesFlat(surface, normal), furniture = abs(hold - 1.0) < 0.5 && !face;
	float open = roof ? 1.0 : smoothstep(BARE_SKY, SNOW_SKY, SpreadOn(info.xyz, normal, out2, false).a);

	float3 colour = tex2Dlod(WorldSampler, float4(uv, 0.0, 0.0)).rgb;

	[branch]
	if (open <= 0.0 || hold > 2.5 && abs(material - FOLIAGE) < 0.5 && !IsLeaf(colour))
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
		for (int w = 0; w < WARM; w++)
		{
			float away = length(info.xy - Warm[w].xy) / max(Warm[w].w, 0.01);
			warmth = max(warmth, abs(info.z - Warm[w].z) < WARM_HIGH ? 1.0 - away : 0.0);
		}

		float ragged = (Noise(p / float2(19.0, 14.0) + 33.0) - 0.5) * 0.9 + pool * 0.6 + grain * 0.3;
		warmth = warmth > 0.0 ? smoothstep(0.0, 1.0, warmth * 1.4 + ragged * saturate(warmth * 4.0)) : 0.0;
	}

	float s = dot(SnowDepths, SharesAt(info.xy)) * (1.0 - warmth);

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
	float depth;

	[branch]
	if (abs(material - FOLIAGE) < 0.5)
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

		if (flat && !furniture)
		{
			// Ground of more than one kind runs together, as it does wet (GroundMade).
			float counted = 1.0;

			for (int r = 6; r < AROUND; r += 2)
			{
				float4 there = tex2Dlod(WorldNormalSampler, float4(uv + RoundAbout[r] * 1.4 * WetTexel, 0.0, 0.0));
				float counts = LiesFlat(there, DecodeNormal(there)) && MaterialOf(there) > 0.5 ? 1.0 : 0.0;
				holds += Holds(MaterialOf(there)) * counts;
				counted += counts;
			}

			holds /= counted;
		}

		// Where a mountain keeps only a little, that runs out into the snow around it, not along the edges of tiles.
		float little = hold > 2.5 ? 1.0 : 0.0, asked = 1.0;

		for (int l = 1; l < AROUND; l += 2)
		{
			float4 there = tex2Dlod(WorldNormalSampler, float4(uv + RoundAbout[l] * 1.7 * WetTexel, 0.0, 0.0));
			float counts = abs(SnowHoldOf(there) - 2.0) > 0.5 ? 1.0 : 0.0;
			little += SnowHoldOf(there) > 2.5 && abs(MaterialOf(there) - FOLIAGE) > 0.5 ? 1.0 : 0.0;
			asked += counts;
		}

		float ragged = (Noise(p / float2(15.0, 11.0) + 21.0) - 0.5) * 0.8 + grain * 0.35 - stands * 0.3;
		little = furniture ? 0.0 : smoothstep(0.1, 0.9, little / asked + ragged * (little > 0.5 && little < asked - 0.5 ? 1.0 : 0.0));
		s = furniture ? min(s * 0.7, DUSTING) : lerp(s, min(s * 0.7, LITTLE), little);

		// Little stays on what stands upright; but a dusting clings to the steepest rock.
		float slope = flat ? 0.0 : lerp(-0.55, 0.05, saturate((normal.z - 0.55) * 3.0));
		holds += lerp(slope, max(slope, -0.07) + 0.09 * saturate(s / LITTLE), little) - 0.48;
		float flecks = Grows(s, 0.0, 0.3, 0.04, 0.36) + holds + pool * 0.22 + grain * 0.36 + stands * 0.22;
		float patches = Grows(s, 0.1, 0.5, 0.05, 0.47) + Grows(s, 0.5, 1.0, 0.0, 0.51) + holds + pool * 0.85 + grain * 0.12 - stands * 0.17;
		depth = max(flecks, patches * 0.6);

		// Bare earth stays bare, for the edges of the land to be seen.
		[branch]
		if (face)
		{
			depth -= BareEarth(uv, colour) * 1.5;
		}
	}

	depth = min(depth, lerp(-0.5, 0.6, open)) - (1.0 - open) * 0.12;

	return float4(saturate(depth + SNOW_LIES), 0.0, furniture ? 1.0 : abs(material - FOLIAGE) < 0.5 ? 0.5 : 0.0, 1.0);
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
			gleam = day * (Gleam(normal, SunDirection, gloss) * saturate(sun) * SunShare * SUN_GLEAM + gloss.x * min(mirrored * SHEEN / 0.7, SHEEN_MOST));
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
	cover = smoothstep(0.0, SNOW_SOFT, depth) * (snow.b > 0.75 ? SNOW_HIDES_LESS : SNOW_HIDES);

	// Shaded as if lit from the upper left, by how its depth runs.
	float2 way = float2(1.0, 1.5) * WetTexel;
	float over = (SnowBy(uv - way, snow) + SnowBy(uv - way * 2.0, snow)) * 0.5;
	float under = (SnowBy(uv + way, snow) + SnowBy(uv + way * 2.0, snow)) * 0.5;
	float slope = clamp((under - over) * 1.1, -0.3, 0.16);

	// The thinner, the more what is under it shows. Never full white: it would blind, and hide names.
	float thin = saturate(1.0 - depth * 2.2);
	float tone = 0.8 + slope + (dot(colour, float3(0.299, 0.587, 0.114)) - 0.35) * 0.35 * lerp(0.25, 1.0, thin);
	float3 white = lerp(float3(0.70, 0.80, 0.98), float3(1.0, 1.0, 1.0), saturate(tone * 1.6 - 0.55)) * clamp(tone, 0.42, 0.95);
	float shade = (1.0 - cover) * smoothstep(SNOW_LIES, SNOW_LIES + 0.1, over) * SNOW_EDGE * snow.a;

	return lerp(colour * (1.0 - shade), white, cover);
}

float4 CompositePixelShader(QUAD IN) : COLOR0
{
	float4 world = tex2Dlod(WorldSampler, float4(IN.Uv, 0.0, 0.0));
	float4 map = tex2Dlod(WorldInfoSampler, float4(IN.Uv, 0.0, 0.0));
	float3 light = map.rgb + AddWorld;
	float3 gleam = float3(0.0, 0.0, 0.0);

	if (UseWet > 0.5)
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
		world.rgb = max(lerp(grey.xxx, world.rgb, 1.0 + wet * 0.6), 0.0) * (1.0 - wet);

		// What it mirrors has the light's colour more than its own, and nears full brightness but never passes it.
		float3 own = lerp(float3(1.0, 1.0, 1.0), world.rgb / max(max(world.r, world.g), max(world.b, 0.02)), OWN_COLOUR);
		gleam = COOL * own * light / max(max(light.r, light.g), max(light.b, 0.0001)) * (1.0 - exp(-max(map.a, 0.0) * stands)) * step(0.5, UseGleam);
	}

	if (UseSnow > 0.5)
	{
		float cover;
		world.rgb = UnderSnow(world.rgb, IN.Uv, cover) * world.a;
		gleam *= 1.0 - cover;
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

technique SnowTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 QuadVertexShader();
		PixelShader = compile ps_3_0 SnowPixelShader();
	}
}

technique CompositeTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 QuadVertexShader();
		PixelShader = compile ps_3_0 CompositePixelShader();
	}
}

technique CasterTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 CasterVertexShader();
		PixelShader = compile ps_3_0 CasterPixelShader();
	}
}
