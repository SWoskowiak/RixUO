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

#include "Occlusion.fxh"

#define FLAG_DITHER 1.0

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
	OUT.Flags = float2(IN.SizeFlags.z, IN.SizeFlags.w);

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

// Effect lights stopped by walls: each light instance also carries its world position.
struct VS_LIGHT_INPUT
{
	float2 Corner    : POSITION0;
	float4 PosRot    : TEXCOORD0;
	float4 UV        : TEXCOORD1;
	float4 SizeFlags : TEXCOORD2;
	float4 Color     : COLOR0;
	float4 World     : TEXCOORD3;   // light x, y, z in tiles; w its ceiling (Occlusion.fxh Ceiling)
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
	float lit = Occlusion(IN.World, IN.PixelPos);

	return Shade(p) * lit;
}

// The same lights read by true distance and by how surfaces face them (WorldShading.fxh). The quad
// is taller than the sprite: what stands behind a light rises further on screen than it is away.
#define WORLD_LIGHT_TALL 1.45

struct PS_WORLD_LIGHT_INPUT
{
	float4 Position : POSITION0;
	float4 Middle   : TEXCOORD0;   // the sprite's middle on the atlas; half its size in atlas pixels
	float4 Color    : TEXCOORD1;
	float2 Scale    : TEXCOORD2;   // atlas pixels a world pixel
	float2 Flags    : TEXCOORD3;
	float4 World    : TEXCOORD4;
	float3 PixelPos : TEXCOORD5;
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

	return OUT;
}

float4 WorldLightPixelShader(PS_WORLD_LIGHT_INPUT IN) : COLOR0
{
	float facing, gleam;
	float2 offset = LightOffset(IN.World, IN.PixelPos, facing, gleam) * IN.Scale;
	float inside = all(abs(offset) < IN.Middle.zw - 0.5) ? 1.0 : 0.0;
	float lit = facing * inside;

	if (lit > 0.0)
	{
		lit *= Occlusion(IN.World, IN.PixelPos);
	}

	PS_INPUT p;
	p.Position = float4(0.0, 0.0, 0.0, 0.0);
	p.TexCoord = (IN.Middle.xy + offset * inside) / AtlasSize;
	p.Color = IN.Color;
	p.ArtPixel = float2(0.0, 0.0);
	p.Flags = float2(0.0, IN.Flags.y);

	return WithGleam(Shade(p) * lit, gleam);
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
