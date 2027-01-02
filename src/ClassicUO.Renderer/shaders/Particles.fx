// Instanced particle / dynamic light shader.
//
// Stream 0 (per vertex):   quad corner in [0,1]^2
// Stream 1 (per instance): position/rotation, atlas rect, size/flags/brightness, colour
//
// Positions are in the same "draw space" as the rest of the world (UO screen pixels,
// before the camera transform), so the camera zoom keeps the pixel-art scale intact.
// Depth uses the same convention as UltimaBatcher2D (larger depth = nearer).

float4x4 MatrixTransform;
float2 Viewport;
float2 AtlasSize;
float PixelSnap;

sampler AtlasSampler : register(s0);

#define LAMP_MAPS
#include "Occlusion.fxh"

#define VOLUME_SLOT s11
#define LINK_SLOT s12
#include "Volume.fxh"

// Added up in an instance's flags (ParticleInstance).
#define FLAG_DITHER 1.0
#define FLAG_WEATHER 2.0

// The least share of the sky that is seen from out of doors (LightVolume: one step in it is 0.82), and by the outer wall of a
// house, under its eaves.
#define OUTDOORS 0.9
#define OUTDOORS_WALL 0.75

struct VS_INPUT
{
	float2 Corner    : POSITION0;
	float4 PosRot    : TEXCOORD0;   // x, y, depth, rotation (radians)
	float4 UV        : TEXCOORD1;   // atlas x, y, w, h (pixels)
	float4 SizeFlags : TEXCOORD2;   // scale x, scale y, flags, brightness
	float4 Color     : COLOR0;
};

struct PS_INPUT
{
	float4 Position  : POSITION0;
	float2 TexCoord  : TEXCOORD0;
	float4 Color     : TEXCOORD1;
	float2 ArtPixel  : TEXCOORD2;
	float2 Flags     : TEXCOORD3;   // dither, brightness
};

PS_INPUT VertexShaderFunction(VS_INPUT IN)
{
	PS_INPUT OUT;

	float2 size = max(float2(1.0, 1.0), IN.UV.zw * IN.SizeFlags.xy);
	float2 local;

	if (PixelSnap > 0.5 && IN.PosRot.w == 0.0)
	{
		// Keep sprites on the art-pixel grid: integer size, integer top-left.
		size = max(float2(1.0, 1.0), floor(size + 0.5));
		float2 topLeft = floor(IN.PosRot.xy - size * 0.5 + 0.5);
		local = topLeft + IN.Corner * size;
	}
	else
	{
		float2 offset = (IN.Corner - 0.5) * size;
		float s = sin(IN.PosRot.w);
		float c = cos(IN.PosRot.w);
		local = IN.PosRot.xy + float2(offset.x * c - offset.y * s, offset.x * s + offset.y * c);
	}

	OUT.Position = mul(float4(local, IN.PosRot.z, 1.0), MatrixTransform);
	OUT.Position.x -= 0.5 / Viewport.x;
	OUT.Position.y += 0.5 / Viewport.y;

	OUT.TexCoord = (IN.UV.xy + IN.Corner * IN.UV.zw) / AtlasSize;
	OUT.Color = IN.Color;
	OUT.ArtPixel = local;
	OUT.Flags = float2(IN.SizeFlags.z - FLAG_WEATHER * step(FLAG_WEATHER, IN.SizeFlags.z), IN.SizeFlags.w);

	return OUT;
}

// Ordered (Bayer) threshold in [0,1), computed arithmetically so no lookup texture is needed.
float bayer2(float2 a)
{
	a = floor(a);
	return frac(a.x * 0.5 + a.y * a.y * 0.75);
}

float bayer4(float2 a)
{
	// The pattern repeats every 4 pixels. World positions run to 200,000 and more, and their
	// squares are far beyond what a float holds exactly, so only the place in the pattern is used.
	a = floor(a);
	a -= 4.0 * floor(a * 0.25);

	return bayer2(0.5 * a) * 0.25 + bayer2(a);
}

float4 Shade(PS_INPUT IN)
{
	float4 tex = tex2D(AtlasSampler, IN.TexCoord);
	float a = tex.a * IN.Color.a;

	if (a <= 0.0)
		discard;

	if (IN.Flags.x >= FLAG_DITHER)
	{
		// Dithered fade: pixels are either fully on or off, so the sprite keeps
		// hard pixel-art edges while still fading out over its lifetime.
		if (a <= bayer4(IN.ArtPixel))
			discard;

		a = 1.0;
	}

	float3 rgb = tex.rgb * IN.Color.rgb * IN.Flags.y;

	// Premultiplied output: additive pass uses (One, One), alpha pass uses (One, InvSrcAlpha).
	return float4(rgb * a, a);
}

float4 PixelShaderFunction(PS_INPUT IN) : COLOR0
{
	return Shade(IN);
}

// Emissive pass: bound as (world, emissive) so the world's depth buffer still hides
// particles behind walls, while the colour goes to the emissive target. That target is
// added after the light map, so glowing particles keep their brightness at night.
struct PS_EMISSIVE_OUTPUT
{
	float4 World    : COLOR0;
	float4 Emissive : COLOR1;
};

PS_EMISSIVE_OUTPUT EmissivePixelShader(PS_INPUT IN)
{
	PS_EMISSIVE_OUTPUT OUT;
	OUT.World = float4(0.0, 0.0, 0.0, 0.0);
	OUT.Emissive = Shade(IN);

	return OUT;
}

// What is in the air, with rooms in view whose roofs are cut away: what falls from the sky is left out over them, as it is
// over the black around a cellar.
struct PS_AIR_INPUT
{
	float4 Position : POSITION0;
	float2 TexCoord : TEXCOORD0;
	float4 Color    : TEXCOORD1;
	float2 ArtPixel : TEXCOORD2;
	float3 Flags    : TEXCOORD3;   // dither, brightness, whether it is weather
	float2 Screen   : TEXCOORD4;   // where it is on screen, in texture units
};

PS_AIR_INPUT AirVertexShader(VS_INPUT IN)
{
	PS_INPUT o = VertexShaderFunction(IN);
	PS_AIR_INPUT OUT;
	OUT.Position = o.Position;
	OUT.TexCoord = o.TexCoord;
	OUT.Color = o.Color;
	OUT.ArtPixel = o.ArtPixel;
	OUT.Flags = float3(o.Flags, step(FLAG_WEATHER, IN.SizeFlags.z));
	OUT.Screen = float2(o.Position.x * 0.5 + 0.5, 0.5 - o.Position.y * 0.5);

	return OUT;
}

PS_EMISSIVE_OUTPUT AirPixelShader(PS_AIR_INPUT IN)
{
	float seen = 1.0;

	[branch]
	if (IN.Flags.z > 0.5)
	{
		float4 info = tex2Dlod(WorldInfoSampler, float4(IN.Screen, 0.0, 0.0));
		float4 surface = tex2Dlod(WorldNormalSampler, float4(IN.Screen, 0.0, 0.0));
		float3 normal = DecodeNormal(surface);
		float open = SpreadOn(info.xyz, normal, float2(normal.x + normal.y, normal.y - normal.x) * 0.7071, IsCutTop(surface)).a;
		seen = info.a > 0.5 && (IsRoof(surface) || open > (IsWallFace(surface) ? OUTDOORS_WALL : OUTDOORS)) ? 1.0 : 0.0;
	}

	PS_INPUT p;
	p.Position = float4(0.0, 0.0, 0.0, 0.0);
	p.TexCoord = IN.TexCoord;
	p.Color = IN.Color;
	p.ArtPixel = IN.ArtPixel;
	p.Flags = IN.Flags.xy;

	PS_EMISSIVE_OUTPUT OUT;
	OUT.World = float4(0.0, 0.0, 0.0, 0.0);
	OUT.Emissive = Shade(p) * seen;

	return OUT;
}

// Effect lights stopped by walls: each light instance also carries its world position.
struct VS_LIGHT_INPUT
{
	float2 Corner    : POSITION0;
	float4 PosRot    : TEXCOORD0;
	float4 UV        : TEXCOORD1;
	float4 SizeFlags : TEXCOORD2;
	float4 Color     : COLOR0;
	float4 World     : TEXCOORD3;   // light x, y, z in tiles; w its ceiling (Occlusion.fxh Ceiling)
	float2 Core      : TEXCOORD5;   // of a light drawn with its smaller, brighter pool in it (0 without): how much smaller that is, and its strength
	float4 Flame     : TEXCOORD4;   // of a flame (0 for other lights) xyz: how its rim wavers, to one side and all round; w: how wide it is, in tiles
	float4 Map       : TEXCOORD6;   // LampMap
};

struct PS_LIGHT_INPUT
{
	float4 Position  : POSITION0;
	float2 TexCoord  : TEXCOORD0;
	float4 Color     : TEXCOORD1;
	float2 ArtPixel  : TEXCOORD2;
	float2 Flags     : TEXCOORD3;
	float4 World     : TEXCOORD4;
	float3 PixelPos  : TEXCOORD5;
	float4 Flame     : TEXCOORD6;
};

PS_LIGHT_INPUT LightVertexShader(VS_LIGHT_INPUT IN)
{
	VS_INPUT v;
	v.Corner = IN.Corner;
	v.PosRot = IN.PosRot;
	v.UV = IN.UV;
	v.SizeFlags = IN.SizeFlags;
	v.Color = IN.Color;

	PS_INPUT o = VertexShaderFunction(v);
	PS_LIGHT_INPUT OUT;
	OUT.Position = o.Position;
	OUT.TexCoord = o.TexCoord;
	OUT.Color = o.Color;
	OUT.ArtPixel = o.ArtPixel;
	OUT.Flags = o.Flags;
	OUT.World = IN.World;
	OUT.PixelPos = o.Position.xyz;
	OUT.Flame = IN.Flame;

	return OUT;
}

float4 LightPixelShader(PS_LIGHT_INPUT IN) : COLOR0
{
	PS_INPUT p;
	p.Position = float4(0.0, 0.0, 0.0, 0.0);
	p.TexCoord = IN.TexCoord;
	p.Color = IN.Color;
	p.ArtPixel = IN.ArtPixel;
	p.Flags = IN.Flags;

	// Occlusion before Shade: fxc fails to compile them the other way round (Shade discards).
	FlameWidth = IN.Flame.w;
	float lit = Occlusion(IN.World, IN.PixelPos);

	return Shade(p) * lit;
}

// The same lights read by true distance and by how surfaces face them (WorldShading.fxh). The quad
// is taller than the sprite: what stands behind a light rises further on screen than it is away.
#define WORLD_LIGHT_TALL 1.45

// From how far out on a flame's light, as a share of the way, it wavers: the middle is steady. And how much deeper its
// colour gets out to its rim.
#define FLAME_STEADY 0.3
#define FLAME_DEEPENS 0.7

struct PS_WORLD_LIGHT_INPUT
{
	float4 Position : POSITION0;
	float4 Middle   : TEXCOORD0;   // the sprite's middle on the atlas; half its size in atlas pixels
	float4 Color    : TEXCOORD1;
	float2 Scale    : TEXCOORD2;   // atlas pixels a world pixel
	float2 Flags    : TEXCOORD3;
	float4 World    : TEXCOORD4;
	float3 PixelPos : TEXCOORD5;
	float4 Flame    : TEXCOORD6;
	float2 Core     : TEXCOORD7;
	float4 Map      : TEXCOORD8;
};

PS_WORLD_LIGHT_INPUT WorldLightVertexShader(VS_LIGHT_INPUT IN)
{
	PS_WORLD_LIGHT_INPUT OUT;
	float2 size = max(float2(1.0, 1.0), IN.UV.zw * IN.SizeFlags.xy);
	float2 local = IN.PosRot.xy + (IN.Corner - 0.5) * size * float2(1.0, WORLD_LIGHT_TALL);
	OUT.Position = mul(float4(local, IN.PosRot.z, 1.0), MatrixTransform);
	OUT.Position.x -= 0.5 / Viewport.x;
	OUT.Position.y += 0.5 / Viewport.y;
	OUT.Middle = float4(IN.UV.xy + IN.UV.zw * 0.5, IN.UV.zw * 0.5);
	OUT.Color = IN.Color;
	OUT.Scale = IN.UV.zw / size;
	OUT.Flags = float2(IN.SizeFlags.z, IN.SizeFlags.w);
	OUT.World = IN.World;
	OUT.PixelPos = OUT.Position.xyz;
	OUT.Flame = IN.Flame;
	OUT.Core = IN.Core;
	OUT.Map = IN.Map;

	return OUT;
}

// What is dimmer than this is not seen: less than half a step of a colour.
#define LIGHT_LEAST 0.0015

// The light of one pool, this far out on its sprite (in its pixels).
float4 Pool(PS_WORLD_LIGHT_INPUT IN, float2 offset, float strength)
{
	float3 colour = IN.Color.rgb;

	[branch]
	if (IN.Flame.w > 0.0)
	{
		float2 out2 = offset / IN.Middle.zw;
		float far = length(out2);
		offset *= 1.0 + (dot(out2 / max(far, 0.001), IN.Flame.xy) + IN.Flame.z) * smoothstep(FLAME_STEADY, 1.0, far);
		colour = pow(max(colour, 0.001), 1.0 + FLAME_DEEPENS * saturate(far));
	}

	float inside = all(abs(offset) < IN.Middle.zw - 0.5) ? 1.0 : 0.0;
	float4 light = tex2Dlod(AtlasSampler, float4((IN.Middle.xy + offset * inside) / AtlasSize, 0.0, 0.0)) * inside;
	light.a *= IN.Color.a;

	return float4(light.rgb * colour * strength * light.a, light.a);
}

float4 WorldLightPixelShader(PS_WORLD_LIGHT_INPUT IN) : COLOR0
{
	float facing, gleam;
	float2 offset = LightOffset(IN.World, IN.PixelPos, facing, gleam) * IN.Scale;
	FlameWidth = IN.Flame.w;
	LampMap = IN.Map;

	float4 light = Pool(IN, offset, IN.Flags.y);

	[branch]
	if (IN.Core.x > 0.0)
	{
		light += Pool(IN, offset * IN.Core.x, IN.Core.y);
	}

	light *= facing;

	// Only where some of it falls does it matter what stands in between.
	[branch]
	if (max(light.r, max(light.g, light.b)) > LIGHT_LEAST)
	{
		light *= Occlusion(IN.World, IN.PixelPos);
	}
	else
	{
		light = 0.0;
	}

	return WithGleam(light, gleam);
}

// A lamp's square of the page of maps (LampMapSampler): all it lights is looked at once, in LAMP_LOOKS layers that are added up, LAMP_A_LEVEL
// for each channel: from five places of a cell at three heights, and from wherever the flame may sway to.
float4 LampAt;      // where it is, over GridCentre, and how wide its flame is
float4 LampCells;   // the place of the first cell's corner over GridCentre (xy), tiles a cell, and the height the lowest channel starts at
float LampSways;    // tiles, to any side

#define LAMP_A_LEVEL 15.0   // LampMaps.A_LEVEL

struct LAMP_QUAD
{
	float4 Position : POSITION0;
	float3 Cell     : TEXCOORD0;   // z: the layer
};

LAMP_QUAD LampMapVertexShader(float3 corner : POSITION0)
{
	LAMP_QUAD OUT;
	OUT.Position = float4(corner.x * 2.0 - 1.0, 1.0 - corner.y * 2.0, 0.0, 1.0);
	OUT.Cell = float3(corner.xy * LAMP_CELLS, corner.z);

	return OUT;
}

// What counts as all or nothing of its light: nobody sees the rest.
#define LAMP_ALL 0.996
#define LAMP_NONE 0.004

float4 LampMapPixelShader(LAMP_QUAD IN) : COLOR0
{
	float layer = floor(IN.Cell.z + 0.5);
	float level = floor(layer / LAMP_A_LEVEL), look = layer - level * LAMP_A_LEVEL;
	float high = floor(look / 5.0), place = look - high * 5.0;
	float2 side = place > 3.5 ? 0.0 : float2(frac(place * 0.5) > 0.25 ? 1.0 : -1.0, place > 1.5 ? 1.0 : -1.0);
	FlameWidth = LampAt.w;

	// Each corner is seen from both where the flame sways toward it and where it sways away.
	float3 from = float3(LampAt.xy + (abs(high - 1.0) > 0.5 ? side : -side) * LampSways, LampAt.z);
	float3 to = float3(LampCells.xy + (floor(IN.Cell.xy) + 0.5 + side * 0.48) * LampCells.z, LampCells.w + (level + 0.5 + (high - 1.0) * 0.48) * LAMP_LEVEL);
	float lit = Transmission(from, to);

	// Only where it is all in every layer do they make 1, only where it is nothing in all of them 0.
	lit = lit > LAMP_ALL ? 1.0 : lit < LAMP_NONE ? 0.0 : 0.5;

	return lit / LAMP_A_LEVEL * (abs(level - float4(0.0, 1.0, 2.0, 3.0)) < 0.5 ? 1.0 : 0.0);
}

technique LampMapTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 LampMapVertexShader();
		PixelShader = compile ps_3_0 LampMapPixelShader();
	}
}

technique ParticleTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 VertexShaderFunction();
		PixelShader = compile ps_3_0 PixelShaderFunction();
	}
}

technique EmissiveTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 VertexShaderFunction();
		PixelShader = compile ps_3_0 EmissivePixelShader();
	}
}

technique AirTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 AirVertexShader();
		PixelShader = compile ps_3_0 AirPixelShader();
	}
}

technique OccludedLightTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 LightVertexShader();
		PixelShader = compile ps_3_0 LightPixelShader();
	}
}

technique WorldLightTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 WorldLightVertexShader();
		PixelShader = compile ps_3_0 WorldLightPixelShader();
	}
}
