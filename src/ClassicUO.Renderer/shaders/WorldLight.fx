// The light every pixel gets without a lamp near it: the sky (less indoors), the sun or moon
// (stopped by whatever casts a shadow in the sun's depth map) and lamp light spread around rooms.
// Drawn once over the whole view into the light map, before the lamps. Also here: drawing the
// sun's depth map, and joining the world with its light.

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
sampler VolumeSampler : register(s4);
sampler LinkSampler : register(s5);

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

float4 SkyPixelShader(QUAD IN) : COLOR0
{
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
			// Where a roof or floor is cut away, the tops of the walls under it are lit as the rooms
			// they stand between: from whichever side is further indoors, and has more light.
			spread = Volume(cutTop ? float3(info.xy, info.z - 3.0) : float3(info.xy + out2 * 0.3, info.z + READ_UP + normal.z * 2.0));

			if (cutTop)
			{
				float4 front = Volume(float3(info.xy + 0.6, info.z - 3.0));
				spread = float4(max(spread.rgb, front.rgb), min(spread.a, front.a));
			}
		}

		if (UseSunMap > 0.5)
		{
			float3 p = float3(info.xy + out2 * 0.12, info.z * Z_TILES + normal.z * 0.1);
			sun *= SunReaching(p, surface.b > 0.5 ? 0.45 : 0.25);

			// What was on them keeps the sun off, evenly.
			sun = cutTop ? 0.0 : sun;
		}

		float sky = lerp(IndoorSky, 1.0, spread.a) * lerp(0.92, 1.0, normal.z);
		// The less sky a place sees, the more walls and ceiling round it throw its light back.
		float bounce = lerp(Bounce, BounceIndoor, saturate((1.0 - spread.a) * INDOORS));
		light = Ambient * (sky * (1.0 - SunShare) + sun * SunShare * SunColour) + spread.rgb * bounce;
	}

	return float4(light, 1.0);
}

float4 CompositePixelShader(QUAD IN) : COLOR0
{
	float4 world = tex2Dlod(WorldSampler, float4(IN.Uv, 0.0, 0.0));
	float3 light = tex2Dlod(WorldInfoSampler, float4(IN.Uv, 0.0, 0.0)).rgb + AddWorld;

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

	return float4(world.rgb * light, world.a);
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
