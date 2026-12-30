#define NONE 0
#define HUED 1
#define PARTIAL_HUED 2
#define HUE_TEXT_NO_BLACK 3
#define HUE_TEXT 4
#define LAND 5
#define LAND_COLOR 6
#define SPECTRAL 7
#define SHADOW 8
#define LIGHTS 9
#define EFFECT_HUED 10
#define GUMP 20

const static float3 LIGHT_DIRECTION = float3(0.0f, 1.0f, 1.0f);

const static float HUE_ROWS = 1024;
const static float HUE_COLUMNS = 16;
const static float HUE_WIDTH = 32;
const static float HUES_PER_TEXTURE = HUE_ROWS * HUE_COLUMNS;

float4x4 MatrixTransform;
float4x4 WorldMatrix;
float2 Viewport;
float Brightlight;
float CircleOfTransparencyRadius;


sampler DrawSampler : register(s0);
sampler HueSampler0 : register(s1);
sampler HueSampler1 : register(s2);

// Each atlas page's relief (Relief.cs): how far its texels lean right (r) and up (g) from the
// plane their sprite stands in, over RELIEF_RANGE. ReliefStrength 0 leaves every surface flat.
sampler ReliefSampler : register(s8);
float ReliefStrength;

// The height floors and roofs are cut away from, over someone indoors; far up when nothing is.
float CutZ;
#define RELIEF_RANGE 4.0

// WorldAnchor.FRONT and FACE_TOP.
#define WALL_FRONT 0.05
#define WALL_FACE_TOP 2.5
#define MODE_UPRIGHT 2.0

// What a sprite is made of, over the rest of its world w (WorldAnchor.W_MATERIAL).
#define W_MATERIAL 16384.0
// How snow lies on it (SnowHold), counted over the materials (WorldAnchor.W_SNOW).
#define W_SNOW_MATERIALS 16.0
// Counted over the kinds of snow: a column on its own (WorldAnchor.W_COLUMN).
#define W_COLUMN_SNOWS 4.0

// Over 0.5: snow lies. It is painted over the world once all of that is drawn, on whatever each pixel says
// it is part of, as if that were solid. So as something snowed on turns see-through (leaves over the
// player, a roof), its pixels go over one by one to what is behind it, instead of its snow staying
// until the end and hiding that.
float SnowFades;
#define SNOW_GONE 0.32   // see-through leaves (Constants.FOLIAGE_ALPHA) have none
#define SNOW_STAYS 0.69  // and what is always a little see-through all of its own

// Whether a pixel seen this strongly (alpha) is still part of its own thing.
bool KeepsSnow(float alpha, float material, float snow, float2 pixel)
{
	bool holds = material > 0.5 && abs(material - 8.0) > 0.5 && material < 12.5 && abs(snow - 2.0) > 0.5;   // not water, glass or lava

	return SnowFades < 0.5 || !holds || saturate((alpha - SNOW_GONE) / (SNOW_STAYS - SNOW_GONE)) > frac(52.9829 * frac(dot(pixel, float2(0.06711, 0.00584)))) * 0.999;
}

// A box's top, by how straight up its relief faces.
#define BOX_TOP 0.9

#include "Occlusion.fxh"

#define SUN_SAMPLER s9
#include "SunShadow.fxh"

struct VS_INPUT
{
	float4 Position : POSITION0;
	float3 Normal	: NORMAL0;
	float3 TexCoord : TEXCOORD0;
	float3 Hue		: TEXCOORD1;
	float4 World	: TEXCOORD2;
};

struct PS_INPUT
{
	float4 Position : POSITION0;
	float3 TexCoord : TEXCOORD0;
	float3 Normal	: TEXCOORD1;
	float3 Hue		: TEXCOORD2;
	float3 PixelPos : TEXCOORD3;
	float4 World	: TEXCOORD4;
};

struct PS_WORLD_OUTPUT
{
	float4 Color : COLOR0;
	float4 Info  : COLOR1;
	float4 Normal : COLOR2;
};

float3 get_rgb(float gray, float hue)
{
    float halfPixelX = (1.0f / (HUE_COLUMNS * HUE_WIDTH)) * 0.5f;
    float hueColumnWidth = 1.0f / HUE_COLUMNS;
    float hueStart = frac(hue / HUE_COLUMNS);
    
    float xPos = hueStart + gray / HUE_COLUMNS;
    xPos = clamp(xPos, hueStart + halfPixelX, hueStart + hueColumnWidth - halfPixelX);
    float yPos = (hue % HUES_PER_TEXTURE) / (HUES_PER_TEXTURE - 1);
    return tex2D(HueSampler0, float2(xPos, yPos)).rgb;
}

float get_light(float3 norm)
{
	float3 light = normalize(LIGHT_DIRECTION);
	float3 normal = normalize(norm);
	float base = (max(dot(normal, light), 0.0f) / 2.0f) + 0.5f;

	// At 45 degrees (the angle the flat tiles are lit at) it must come out
	// to (cos(45) / 2) + 0.5 or 0.85355339...
	return base + ((Brightlight * (base - 0.85355339f)) - (base - 0.85355339f));
}

float3 get_colored_light(float shader, float gray)
{
	float2 texcoord = float2(gray, (shader - 0.5) / 63);

	return tex2D(HueSampler1, texcoord).rgb;
}

PS_INPUT VertexShaderFunction(VS_INPUT IN)
{
	PS_INPUT OUT;
	
	OUT.Position = mul(mul(IN.Position, WorldMatrix), MatrixTransform);
	
	OUT.Position.x -= 0.5 / Viewport.x;
	OUT.Position.y += 0.5 / Viewport.y;

	OUT.TexCoord = IN.TexCoord;
	OUT.Normal = IN.Normal;
	OUT.Hue = IN.Hue;
	OUT.PixelPos = OUT.Position.xyz;
	OUT.World = IN.World;

	return OUT;
}

float4 Shade(PS_INPUT IN)
{	
	float4 color = tex2D(DrawSampler, IN.TexCoord.xy);
		
	if (color.a == 0.0f)
		discard;

	int mode = int(IN.Hue.y);
	float alpha = IN.Hue.z;

	bool useTrans = false;
	if (alpha > 1.0f)
	{
		useTrans = true;
		alpha -= 1.0f;
	}

	if (alpha == 0.0f)
		discard;

	float hue = IN.Hue.x;

	if (mode >= GUMP)
	{
		mode -= GUMP;

		if (color.r < 0.02f)
		{
			hue = 0;
		}
	}

	if (mode == HUED || (mode == PARTIAL_HUED && color.r == color.g && color.r == color.b))
	{
		color.rgb = get_rgb(color.r, hue);
	}
	else if (mode == HUE_TEXT_NO_BLACK)
	{
		if (color.r > 0.04f || color.g > 0.04f || color.b > 0.04f)
		{
			color.rgb = get_rgb(1.0f, hue);
		}
	}
	else if (mode == HUE_TEXT)
	{
		// 31 is max red, so this is just selecting the color of the darkest pixel in the hue
		color.rgb = get_rgb(1.0f, hue);
	}
	else if (mode == LAND)
	{
		color.rgb *= get_light(IN.Normal);
	}
	else if (mode == LAND_COLOR)
	{
		color.rgb = get_rgb(color.r, hue) * get_light(IN.Normal);
	}
	else if (mode == SPECTRAL)
	{
		alpha = 1.0f - (color.r * 1.5f);
		color.r = 0;
		color.g = 0;
		color.b = 0;
	}
	else if (mode == SHADOW)
	{
		// The vertex alpha scales the shadow: 1 is the classic darkness.
		alpha = 0.4f * alpha;
		color.r = 0;
		color.g = 0;
		color.b = 0;
	}
	else if (mode == LIGHTS)
	{
		color.rgb = get_colored_light(IN.Hue.x - 1, color.r);
	}
	else if (mode == EFFECT_HUED)
	{
		color.rgb = get_rgb(color.g, hue);
	}

	if (useTrans && CircleOfTransparencyRadius > 0)
	{
		float2 pixelDist = IN.PixelPos.xy * Viewport * 0.5;
		float ratio = length(pixelDist) / CircleOfTransparencyRadius;

		if (ratio < 0.85f)
			discard;

		if (ratio < 1.0f)
		{
			float t = (ratio - 0.85f) / 0.15f;
			alpha *= t * t * t;

			if (alpha < 0.02f)
				discard;
		}
	}

	return color * alpha;
}

// Which of a wall's surfaces a pixel is on, as WorldAnchor.Surface: its south face, its east face (on
// a corner piece, or the end of a south wall), or its top, seen from above over the face. The sprite's
// position runs over one plane; here it is moved to the true one, staying under the same pixel of the
// screen: a tile back along x and y together is 11 z down. world.w holds the wall's top, whether
// something rests on it (then b is CUT_TOP), whether x - y is odd and whether it is a chimney going
// up through the floors, and is left holding the surface's anchor mode. A chimney's part over the
// height floors are cut away from is lit as the room it stands in: that floor would hide it.
// Of a box, which stays upright, only its top is read here, into boxTop.
float WallSurface(inout float4 world, out float boxTop)
{
	float cut = 0.0;
	boxTop = 100000.0;
	float code = floor((world.w + 0.5) / 8.0);
	float mode = floor(world.w + 0.5) - code * 8.0;

	if (code > 0.5 && mode < MODE_UPRIGHT + 0.5)
	{
		boxTop = code - 128.0;
	}
	else if (code > 0.5)
	{
		float chimney = step(1023.5, code);
		code -= chimney * 1024.0;
		float odd = step(511.5, code);
		code -= odd * 512.0;
		float covered = step(255.5, code);
		float top = code - covered * 256.0 - 128.0;

		// A chimney with no top to tell from its face (NO_TOP) stays on its one plane.
		float plane = step(126.5, top);

		// How far right of the wall's front corner, in tiles across the screen.
		float d = world.x - world.y;
		float right = d - (2.0 * floor((d - odd) * 0.5 + 0.5) + odd);
		float back = mode > 4.5 ? abs(right) - WALL_FRONT : 2.0 * max(mode < 3.5 ? right : -right, 0.0);
		back *= 1.0 - plane;
		mode = plane > 0.5 ? mode : right > 0.0 ? 4.0 : 3.0;
		world.xyz -= back * float3(0.5, 0.5, 5.5);

		float over = world.z - top;
		float end = chimney > 0.5 ? min(top, CutZ) : top;

		if (over > 0.0)
		{
			world.xyz = float3(world.xy - over / 11.0, end);
			mode = 1.0;
			cut = max(covered, step(end + 0.5, top)) * CUT_TOP;
		}
		else
		{
			world.z = min(world.z, end - WALL_FACE_TOP);
		}
	}

	world.w = mode;

	return cut;
}

// Which way a pixel of the world faces, in the screen frame (WorldShading.fxh): by how its sprite
// stands (its anchor mode), leaning as its relief says.
float3 WorldNormal(PS_INPUT IN, float mode, int hueMode)
{
	float2 lean = tex2D(ReliefSampler, IN.TexCoord.xy).rg * RELIEF_RANGE * ReliefStrength;
	float3 normal = float3(0.0, 0.7071, 0.7071);   // upright: toward the viewer and a little up
	float3 right = float3(1.0, 0.0, 0.0);
	float3 up = float3(0.0, 0.0, 1.0);

	// A roof's slope is in its position (WorldAnchor.Slope): the ground turned as it rises.
	float3 along = ToFrame(ddx(IN.World.xyz));
	float3 down = ToFrame(ddy(IN.World.xyz));
	float3 slope = cross(along, down);
	slope *= slope.z < 0.0 ? -1.0 : 1.0;

	// A sprite drawn mirrored leans the other way.
	lean.x *= ddx(IN.TexCoord.x) < 0.0 ? -1.0 : 1.0;

	if (hueMode == LAND || hueMode == LAND_COLOR)
	{
		// Sloped land: its texture lies along the tile's edges.
		normal = normalize(IN.Normal);
		lean.x = abs(lean.x) * sign(tex2D(ReliefSampler, IN.TexCoord.xy).r);
		right = float3(0.7071, 0.7071, 0.0);
		up = float3(0.7071, -0.7071, 0.0);
	}
	else if (mode < 1.5 || mode > 6.5)
	{
		normal = mode > 6.5 ? normalize(slope + float3(0.0, 0.0, 0.000001)) : float3(0.0, 0.0, 1.0);
		up = float3(0.0, -1.0, 0.0);
	}
	else if (mode > 2.5 && mode < 3.5)
	{
		normal = float3(-0.7071, 0.7071, 0.0);
		right = float3(0.7071, 0.7071, 0.0);
	}
	else if (mode > 3.5 && mode < 4.5)
	{
		normal = float3(0.7071, 0.7071, 0.0);
		right = float3(0.7071, -0.7071, 0.0);
	}

	normal = normalize(normal + right * lean.x + up * lean.y);

	// What is seen never faces down or away by much; its z is worked out from the rest.
	return normalize(float3(normal.xy, max(normal.z, 0.0)) + float3(0.0, 0.0, 0.0001));
}

// The world: colour, plus each pixel's world position and direction for the light pass. Pixels
// without one (and shadows, which lie on what is under them) write nothing there: all zero adds
// nothing under every blend the world uses.
PS_WORLD_OUTPUT PixelShader_Hue(PS_INPUT IN)
{
	PS_WORLD_OUTPUT OUT;
	int hueMode = int(IN.Hue.y);
	float boxTop;
	float material = floor((IN.World.w + 0.5) / W_MATERIAL);
	IN.World.w -= material * W_MATERIAL;
	float snow = floor(material / W_SNOW_MATERIALS);
	material -= snow * W_SNOW_MATERIALS;
	float column = floor(snow / W_COLUMN_SNOWS);
	snow -= column * W_COLUMN_SNOWS;
	float cut = WallSurface(IN.World, boxTop);

	// Light comes at a column from all round: its sides are lit as a thing standing there, with no snow
	// on them (SnowHold.None).
	if (column > 0.5 && IN.World.w > MODE_UPRIGHT + 0.5)
	{
		IN.World.w = MODE_UPRIGHT;
		snow = 2.0;
	}
	float3 normal = WorldNormal(IN, IN.World.w, hueMode);

	// A box's top is flat: all of it at one height, not rising up the screen as an upright thing does.
	IN.World.z = boxTop < 1000.0 && normal.z > BOX_TOP ? boxTop : min(IN.World.z, boxTop);
	OUT.Color = Shade(IN);

	// A character's shadow from the sun: none where the sun does not reach already.
	if (hueMode == SHADOW && IN.Hue.x > 0.0 && UseSunMap > 0.5)
	{
		float lit = SunReaching(float3(IN.World.xy - GridCentre, IN.World.z * Z_TILES + 0.1), 0.25);
		OUT.Color *= lerp(1.0, lit, IN.Hue.x);
	}

	if (IN.World.w > 0.5 && (IN.World.w < ANCHOR_LIGHT - 0.5 || IN.World.w > ANCHOR_UNOCCLUDED - 0.5) && hueMode != SHADOW
		&& KeepsSnow(OUT.Color.a, material, snow, floor(IN.PixelPos.xy * Viewport * 0.5)))
	{
		OUT.Info = float4(IN.World.xy - GridCentre, IN.World.z, 1.0);
		float kind = IN.World.w > 2.5 && IN.World.w < 4.5 ? WALL_FACE : cut;
		kind = IN.World.w > ANCHOR_UNOCCLUDED - 0.5 ? ROOF : kind;
		OUT.Normal = float4(normal.xy * 0.5 + 0.5, kind + material * MATERIAL + snow / 255.0, 1.0);
	}
	else
	{
		OUT.Info = float4(0.0, 0.0, 0.0, 0.0);
		OUT.Normal = float4(0.0, 0.0, 0.0, 0.0);
	}

	return OUT;
}

// A light, dimmed where walls stand between it and what is under each of its pixels. Every
// vertex of a light carries the light's world position (anchor mode ANCHOR_LIGHT).
float4 PixelShader_Light(PS_INPUT IN) : COLOR0
{
	float4 color = Shade(IN);

	if (IN.World.w > ANCHOR_LIGHT - 0.5 && IN.World.w < ANCHOR_LIGHT + 0.5 || IN.World.w > LIGHT_BAND_BASE * 0.5)
	{
		color *= Occlusion(IN.World, IN.PixelPos);
	}

	return color;
}

// A light in the world (UltimaBatcher2D.DrawWorldLight): its sprite read by true distance from
// the light, on surfaces by how they face it. Normal: the sprite's middle on its page and page
// units a pixel; TexCoord.z: half its width plus 4096 times half its height, in pixels.
float4 PixelShader_WorldLight(PS_INPUT IN) : COLOR0
{
	float facing, gleam;
	float2 offset = LightOffset(IN.World, IN.PixelPos, facing, gleam);
	float halfHeight = floor(IN.TexCoord.z / 4096.0);
	float2 halfSize = float2(IN.TexCoord.z - halfHeight * 4096.0, halfHeight);

	float inside = all(abs(offset) < halfSize - 0.5) ? 1.0 : 0.0;
	float lit = facing * inside;

	if (lit > 0.0)
	{
		lit *= Occlusion(IN.World, IN.PixelPos);
	}

	IN.TexCoord.xy = IN.Normal.xy + offset * inside * IN.Normal.z;

	return WithGleam(Shade(IN) * lit, gleam);
}

technique HueTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 VertexShaderFunction();
		PixelShader = compile ps_3_0 PixelShader_Hue();
	}
}

technique LightTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 VertexShaderFunction();
		PixelShader = compile ps_3_0 PixelShader_Light();
	}
}

technique WorldLightTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 VertexShaderFunction();
		PixelShader = compile ps_3_0 PixelShader_WorldLight();
	}
}


