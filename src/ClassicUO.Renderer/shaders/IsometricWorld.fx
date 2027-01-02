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
float CircleOfTransparencyUnder; // how many pixels under the middle of the target its own is


sampler DrawSampler : register(s0);
sampler HueSampler0 : register(s1);
sampler HueSampler1 : register(s2);

// Each atlas page's relief (Relief.cs): how far its texels lean right (r) and up (g) from the
// plane their sprite stands in, over RELIEF_RANGE. ReliefStrength 0 leaves every surface flat.
sampler ReliefSampler : register(s8);
float ReliefStrength;

// The height floors and roofs are cut away from, over someone indoors; far up when nothing is.
float CutZ;

// The height the land is cut away from, over someone in a cellar: what reaches up through it is a wall of that. Far up else.
float CutLand;
#define RELIEF_RANGE 4.0

// WorldAnchor.FRONT and FACE_TOP.
#define WALL_FRONT 0.05
#define WALL_FACE_TOP 2.5
#define MODE_UPRIGHT 2.0
#define MODE_CORNER 5.0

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
	bool keeps = true;

	// Most of all is as solid as can be.
	[branch]
	if (SnowFades > 0.5 && alpha < SNOW_STAYS)
	{
		bool holds = material > 0.5 && abs(material - 8.0) > 0.5 && (material < 12.5 || abs(material - 14.0) < 0.5) && abs(snow - 2.0) > 0.5;   // not water or glass; lava's number is that of stairs, too
		keeps = !holds || saturate((alpha - SNOW_GONE) / (SNOW_STAYS - SNOW_GONE)) > frac(52.9829 * frac(dot(pixel, float2(0.06711, 0.00584)))) * 0.999;
	}

	return keeps;
}

// A box's top, by how straight up its relief faces.
#define BOX_TOP 0.9
// More tiles than a pixel is ever from the next.
#define FAR 1000000.0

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
	float4 Sway		: TEXCOORD5;	// of trees: how far the top leans (less than 0: a limber one, see Swayed), how high the tree is (0: does not sway), how much its leaves jostle, its phase
	float4 Part		: TEXCOORD6;	// and the width and height of its art, from what height up it is leaves, how far apart its trunks are
	// Of characters in the snow or rain Sway is how snowy, less than 0 by how high they are, how wet, and which flecks they have; Part how
	// far the top of the picture is over their feet, what it is of (BodyStuff; 8 more if they ride), how far right their head is, and their facing.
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
    return tex2Dlod(HueSampler0, float4(xPos, yPos, 0.0, 0.0)).rgb;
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

	return tex2Dlod(HueSampler1, float4(texcoord, 0.0, 0.0)).rgb;
}

// How far snow has rounded off the peaks of mountains, 0..1. Land that takes part says so by a TexCoord.z under 0: by how
// much the corner rises, and how much the land then does for a tile east and one south, in half z (SnowRounding.Pack).
float SnowRounds;

// The wind trees sway in: where in its round all movement is, as an angle (so whole multiples of it go on without a
// break when it starts over), how strong, and how far leaves move in it by themselves, in pixels.
float3 Wind;
#define SWAY_PAGE 4096.0   // the side of the pages of art (UltimaBatcher2D.DrawSwaying)
#define SWAY_PLACES 16384.0
#define TURN 6.2831853

// The whole number packed over the lowest "under" of them, which are left in from.
float Unpack(inout float from, float under)
{
	float over = floor(from / under);
	from -= over * under;

	return over;
}

// How a trunk swings to and fro, -1..1.
float Swing(float phase)
{
	return 0.65 * sin(Wind.x * 31.0 + phase) + 0.35 * sin(Wind.x * 53.0 + phase * 1.7);
}

// Of a bunch of leaves: how much farther than its trunk it swings and how far it is behind it, both 0..1, and where in its own slow
// movement up and down it is, -1..1.
float3 Bunch(float2 bunch, float tree)
{
	float3 own = frac(sin(dot(bunch, float2(12.9898, 78.233)) + tree) * float3(437.585, 222.453, 931.719));

	return float3(own.xy, sin(Wind.x * floor(28.0 + own.x * 24.0) + own.z * TURN));
}

// How much farther leaves swing than their trunk, as a share of Wind.z: the least and the most; how late they are at most, as an
// angle; how far they move up and down; and over how much height above where the leaves start all that sets in.
#define LEAVES_SWING float2(0.5, 1.5)
#define LEAVES_LATE 0.9
#define LEAVES_RISE 0.6
#define LEAVES_SET_IN 24.0

// How far the pixel of a tree at place.xy of its art (right of its left edge, up from its foot), which is place.z across the map, has
// moved: trunks by any part of a pixel, leaves by whole ones, as so much detail would blur. gap: where there is one between two trunks.
// Limber trees bend from the foot up, others are stiff below. All trunks of a tree swing the same way at the same time, or the leaves
// between them would be seen to stretch: each only goes a little farther or less far, by up to this share of the way.
#define TRUNKS_VARY 0.125
#define BENDS_FROM 14.0
#define BENDS_LIMBER 4.0

float2 Swayed(float3 place, float4 sway, float4 part, float gap)
{
	float2 moved = 0.0;
	bool limber = sway.x < 0.0;
	float from = limber ? BENDS_LIMBER : BENDS_FROM;

	// Which trunk it goes with, and what is over the gap between two in between: leaves from one trunk to the next. Of a tree cut into
	// its trunks (TreeParts) each part says.
	float trunk = gap * 0.25;

	if (part.w > 0.0)
	{
		float right = place.x - gap, n = floor(right / part.w + 0.5), width = sway.z > 0.0 ? part.w * 0.5 : min(12.0, part.w * 0.3);
		trunk = n + smoothstep(-width, width, right - n * part.w);
	}

	// Gusts pass from tree to tree; what is higher leans more, the foot not at all.
	float across = frac(place.z / SWAY_PLACES) * TURN;
	float phase = sway.w;
	float gust = 0.7 + 0.3 * sin(Wind.x * 11.0 - across * 8.0);
	gust *= 1.0 + TRUNKS_VARY * sin(Wind.x * 19.0 + sway.w + trunk * 2.4);
	float bend = pow(saturate((place.y - from) / (sway.y - from)), limber ? 1.05 : 1.6);
	moved.x = abs(sway.x) * Wind.y * gust * bend * Swing(phase);

	// The leaves go with it, in bunches: each swings on a little farther and later, and slowly rises and falls by itself. What is
	// between two does something in between.
	if (sway.z > 0.0 && place.y > part.z)
	{
		float2 at = float2(place.z - moved.x, place.y);
		at += float2(4.0 * sin(at.y * 0.31 + sway.w), 3.0 * sin(at.x * 0.27));
		at.y /= 13.0;
		at.x /= 19.0;
		float2 bunch = floor(at), share = smoothstep(0.0, 1.0, at - bunch);
		float3 own = lerp(
			lerp(Bunch(bunch, sway.w), Bunch(bunch + float2(1.0, 0.0), sway.w), share.x),
			lerp(Bunch(bunch + float2(0.0, 1.0), sway.w), Bunch(bunch + 1.0, sway.w), share.x), share.y);
		float2 besides = float2(lerp(LEAVES_SWING.x, LEAVES_SWING.y, own.x) * gust * Swing(phase - own.y * LEAVES_LATE), LEAVES_RISE * own.z);
		moved = floor(moved + besides * (sway.z * Wind.z * saturate((place.y - part.z) / LEAVES_SET_IN)) + 0.5);
	}

	return moved;
}

PS_INPUT VertexShaderFunction(VS_INPUT IN)
{
	PS_INPUT OUT;
	OUT.Sway = OUT.Part = 0.0;

	if (IN.TexCoord.z < 0.0)
	{
		float rises = floor(-IN.TexCoord.z / 65536.0), left = -IN.TexCoord.z - rises * 65536.0;
		float east = floor(left / 256.0), south = left - east * 256.0;
		rises = (rises - 128.0) * 0.5 * SnowRounds;
		east = (east - 128.0) * 2.0;    // in pixels
		south = (south - 128.0) * 2.0;
		IN.Position.y -= rises * 4.0;
		IN.World.z += rises;

		// A tile east is 22 pixels right and 22 down, one south 22 left and 22 down.
		float3 rounded = normalize(float3(south - east, -south - east, 44.0));
		IN.Normal = lerp(normalize(IN.Normal), rounded, SnowRounds);
		IN.TexCoord.z = 0.0;
	}
	else if (IN.Normal.z > 1000.0)
	{
		// A tree that sways (Sway.Pack). What is left in the normal is where the corner is, for Swayed.
		float height = Unpack(IN.Normal.z, 32768.0), b = Unpack(IN.Normal.y, 1024.0), a = Unpack(IN.Normal.x, 1024.0);
		float leaves = Unpack(a, 256.0), lean = Unpack(b, 64.0);
		lean = lean > 127.5 ? 128.0 - lean : lean;
		float gap = Unpack(IN.TexCoord.z, 32768.0), spacing = Unpack(IN.TexCoord.z, 1024.0), phase = Unpack(IN.TexCoord.z, 16.0);
		IN.Normal -= float3(64.0, 16.0, 64.0);
		OUT.Sway = float4(lean / 16.0, b * 8.0, floor(IN.TexCoord.z * 0.5) / 7.0, phase * (TURN / 64.0));
		OUT.Part = float4(a, height, leaves * 8.0, spacing * 4.0);
		IN.TexCoord.z = (gap - 64.0) * 4.0;
	}
	else if (IN.Normal.z < -999.0 && IN.TexCoord.z > 0.5)
	{
		// A character with snow or wet on it (BodyLook). What is left in the normal is where the corner is from its feet.
		float code = -1000.0 - IN.Normal.z, look = IN.TexCoord.z - 1.0;
		float facing = Unpack(code, 1048576.0), height = Unpack(code, 4096.0), wet = Unpack(code, 64.0);
		float rides = Unpack(look, 8388608.0), flecks = Unpack(look, 131072.0), head = Unpack(look, 4096.0) - 16.0;
		float kind = Unpack(look, 512.0) + 8.0 * rides;
		OUT.Sway = float4(code / 63.0, -height, wet / 63.0, flecks);
		OUT.Part = float4(look, kind, head, facing);
		IN.Normal.z = 1.0;
		IN.TexCoord.z = 0.0;
	}
	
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

float Hash(float2 at)
{
	at = floor(at - 512.0 * floor(at / 512.0 + 0.0005) + 0.5);
	float3 p = frac(at.xyx * 0.1031);
	p += dot(p, p.yzx + 33.33);

	return frac((p.x + p.y) * p.z);
}

// How much a wet pixel has to shine for lamps to gleam on it in their own colour (WorldShading.fxh IsWetBody).
#define GLEAMS 0.1

// How much of its shine a wet head keeps: hair, skin and cloth, but not a metal helmet.
#define HEAD_SHINE 0.25

// A character's pixel with the snow and the wet on it. at: right of its feet and up, in whole pixels; lean: how its relief leans;
// gleams: whether it is one that shines.
float3 Weathered(float3 colour, float2 at, float2 uv, float4 body, float4 picture, float2 lean, out bool gleams)
{
	gleams = false;
	// Which flecks of snow it has, and how many of them have melted, in sevenths.
	float share = at.y / -body.y, melted = floor((body.w + 0.5) / 8.0), flecks = floor(body.w + 0.5) - 8.0 * melted;
	bool rides = picture.y > 7.5;
	float stuff = floor(picture.y + 0.5) - (rides ? 8.0 : 0.0);
	bool lying = stuff > 5.5;
	bool beast = lying || abs(stuff - 1.0) < 0.5, metal = stuff > 3.5 && !lying, cloth = stuff > 1.5 && stuff < 3.5;
	bool hat = abs(stuff - 3.0) < 0.5 || stuff > 4.5 && !lying;

	// Which column of its skin this is, counted round the body: so what is on it turns as the character does. Half a column more keeps
	// the whole numbers in the middle from falling to either side.
	float around = beast ? 128.0 : 72.0, radius = around / 6.2831853;
	float across = clamp(at.x / radius, -1.0, 1.0);
	float column = floor(around * (0.5 - asin(across) / 6.2831853 - (picture.w + 1.0) / 8.0) - at.x + across * radius + 0.5);
	float2 skin = float2(column - around * floor(column / around + 0.001), at.y);

	// Wet: darker and deeper in colour, and glossy where it looks up at the sky, with a glint here and there. More so higher up;
	// cloth soaks from its hem up, the further the wetter, while metal shines all over but for the feet.
	[branch]
	if (body.z > 0.0)
	{
		float grey = dot(colour, float3(0.3, 0.59, 0.11));
		float facing = saturate(lean.y * 1.3 - abs(lean.x + 0.35) * 0.45 + 0.22);
		float sheen = facing * facing * 0.9 + smoothstep(0.22, 0.62, grey) * 0.32;
		float n = Hash(skin * float2(3.0, 7.0) + flecks);
		float glint = n > (metal ? 0.96 : 0.975) ? saturate(sin(Wind.x * 24.0 + n * 754.0)) * 0.35 : 0.0;

		float hem = rides ? 22.0 : 0.0;
		float rise = saturate((at.y - hem) / (-body.y - hem)), upper = smoothstep(0.3, 0.9, rise);
		float turned = skin.x * 6.2831853 / around;
		float soaks = 0.14 + 0.38 * body.z + 0.035 * sin(turned * 3.0 + flecks) + 0.025 * sin(turned * 7.0 + flecks * 2.0);
		float soaked = cloth ? 1.0 - smoothstep(soaks - 0.3, soaks + 0.12, rise)
			: metal ? 0.8 - 0.8 * smoothstep(0.05, 0.17, rise)
			: 0.3 - 0.3 * smoothstep(0.0, 0.5, rise);
		float shine = metal ? 1.25 - 1.25 * soaked : cloth ? (0.3 + 1.35 * upper) * (1.0 - 0.7 * soaked) : 0.55 + 0.45 * upper;
		shine *= metal || beast ? 1.0 : lerp(HEAD_SHINE, 1.0, smoothstep(0.14, 0.2, (-body.y - 1.0 - at.y) / -body.y));
		float wet = body.z * (1.6 - 0.6 * body.z);   // light rain shows, too

		colour = lerp(grey, colour, 1.0 + 0.25 * wet) * (1.0 - ((metal ? 0.16 : 0.24) + 0.34 * soaked) * wet);
		colour += float3(0.62, 0.72, 0.82) * wet * shine * (sheen * (0.2 + 0.8 * grey) + glint * (0.25 + facing));
		gleams = wet * shine * sheen * (0.2 + 0.8 * grey) > GLEAMS;
	}

	// Snow: along what is on top, of the head and shoulders or of the back, and flecks all over. Not on the face, where that is seen.
	[branch]
	if (body.x > 0.0)
	{
		float3 over = float3(
			tex2Dlod(DrawSampler, float4(uv - float2(0.0, 1.0) / SWAY_PAGE, 0.0, 0.0)).a,
			tex2Dlod(DrawSampler, float4(uv - float2(0.0, 2.0) / SWAY_PAGE, 0.0, 0.0)).a,
			tex2Dlod(DrawSampler, float4(uv - float2(0.0, 3.0) / SWAY_PAGE, 0.0, 0.0)).a);
		over *= step(float3(0.5, 1.5, 2.5), picture.x - 1.0 - at.y);   // nothing over its first row
		float cap = over.x < 0.5 ? 1.0 : over.y < 0.5 ? 0.62 : over.z < 0.5 ? 0.3 : 0.0;
		float down = (-body.y - 1.0 - at.y) / -body.y, beside = abs(at.x - picture.z);
		bool seen = picture.w > 0.5 && picture.w < 5.5;
		bool face = seen && !hat && !beast && down > 0.05 && down < 0.2 && beside < 6.5;
		float crown = 1.0 - smoothstep(0.035, 0.07, down);
		float shoulders = smoothstep(0.13, 0.17, down) * smoothstep(0.5, 0.72, share) * (seen ? smoothstep(3.5, 5.5, beside) : 1.0);
		float high = beast ? smoothstep(0.35, 0.6, share) : hat ? 1.0 : max(crown, shoulders);
		float some = lying ? cap * 0.75 + saturate(0.5 + lean.y * 0.9) * lerp(0.55, 1.0, share) : high * cap * 1.5;
		float lies = saturate(body.x * some - Hash(skin + flecks * float2(17.0, 5.0)) * 0.55);
		float n = Hash(skin + flecks * float2(3.0, 11.0) + float2(91.0, 37.0)), most = body.x * (1.0 - melted / 7.0) * 0.05 * (0.3 + 0.7 * share);
		float fleck = n < most && !face ? 0.75 - 0.5 * n / most : 0.0;
		colour = lerp(colour, float3(0.86, 0.9, 0.96), max(lies * 0.9, fleck));
	}

	return saturate(colour);
}

// The colour of a pixel whose texel is this one. seen: whether there is anything of it at all.
float4 Shaded(PS_INPUT IN, float4 color, out bool seen)
{
	int mode = int(IN.Hue.y);
	float alpha = IN.Hue.z;
	seen = color.a != 0.0f && alpha != 0.0f;

	bool useTrans = false;
	if (alpha > 1.0f)
	{
		useTrans = true;
		alpha -= 1.0f;
	}

	float hue = IN.Hue.x;

	// Most art is drawn as it is, and most land.
	[branch]
	if (mode == LAND)
	{
		color.rgb *= get_light(IN.Normal);
	}
	else if (mode != NONE)
	{
		if (mode >= GUMP)
		{
			mode -= GUMP;

			if (color.r < 0.02f)
			{
				hue = 0;
			}
		}

		[branch]
		if (mode == HUED || (mode == PARTIAL_HUED && color.r == color.g && color.r == color.b))
		{
			color.rgb = get_rgb(color.r, hue);
		}
		else if (mode == HUE_TEXT_NO_BLACK)
		{
			[branch]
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
	}

	if (useTrans && CircleOfTransparencyRadius > 0)
	{
		float2 pixelDist = IN.PixelPos.xy * Viewport * 0.5 + float2(0.0, CircleOfTransparencyUnder);
		float ratio = length(pixelDist) / CircleOfTransparencyRadius;

		seen = seen && ratio >= 0.85f;

		if (ratio < 1.0f)
		{
			float t = (ratio - 0.85f) / 0.15f;
			alpha *= t * t * t;
			seen = seen && alpha >= 0.02f;
		}
	}

	return color * alpha;
}

float4 Shade(PS_INPUT IN)
{
	bool seen;
	float4 color = Shaded(IN, tex2Dlod(DrawSampler, float4(IN.TexCoord.xy, 0.0, 0.0)), seen);

	if (!seen)
		discard;

	return color;
}

// Which of a wall's surfaces a pixel is on, as WorldAnchor.Surface: its south face, its east face (on
// a corner piece, or the end of a south wall), or its top, seen from above over the face. The sprite's
// position runs over one plane; here it is moved to the true one, staying under the same pixel of the
// screen: a tile back along x and y together is 11 z down. world.w holds the wall's top, whether
// something rests on it (then b is CUT_TOP), whether x - y is odd and whether it is a chimney going
// up through the floors, and is left holding the surface's anchor mode. A chimney's part over the
// height floors are cut away from is lit as the room it stands in: that floor would hide it.
// Of a box, which stays upright, only its top is read here, into boxTop.
// stairs: 0, or for stairs and blocks (then mode is 0) what OnStairs needs.
float WallSurface(inout float4 world, out float boxTop, out float stairs)
{
	float cut = 0.0;
	stairs = 0.0;
	boxTop = 100000.0;
	float behind = step(0.125, world.w - floor(world.w + 0.5));   // on the back half of its tile (WorldAnchor.W_BACK)
	float code = floor((world.w + 0.5) / 8.0);
	float mode = floor(world.w + 0.5) - code * 8.0;

	[branch]
	if (code > 0.5 && mode < 0.5)
	{
		stairs = code;
		mode = MODE_CORNER;
	}
	else if (code > 0.5 && mode < MODE_UPRIGHT + 0.5)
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

		// That corner is half a tile back along one side; a piece with two sides has two of them.
		right -= behind * (mode > 4.5 ? (right > 0.0 ? 0.5 : -0.5) : mode < 3.5 ? 0.5 : -0.5);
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
			cut = max(covered, max(step(end + 0.5, top), step(CutLand + 0.5, top))) * CUT_TOP;
		}
		else
		{
			world.z = min(world.z, end - WALL_FACE_TOP);
		}
	}

	world.w = mode;

	return cut;
}

// Where a pixel of stairs is (WorldAnchor.Rise): their sprite's position runs along the slope of their steps, or over the top of
// a block. What faces south or east is a riser on that slope, if they go down to that side; else it is their side, or a block's
// front, on the edge of the tile: moved there, staying under the same pixel. code: 1, and 2 where x - y is odd, 4 where
// they go down to the south, 8 to the east.
float3 OnStairs(float3 at, float code, float3 normal)
{
	float east = step(7.5, code);
	code -= east * 8.0;
	float south = step(3.5, code);
	code -= south * 4.0;
	float odd = step(1.5, code);

	if (abs(normal.x) > 0.25 && (normal.x > 0.0 ? east : south) < 0.5)
	{
		float d = at.x - at.y, sum = at.x + at.y;
		float right = d - (2.0 * floor((d - odd) * 0.5 + 0.5) + odd);
		float tile = 2.0 * floor((sum - odd + 0.05) * 0.5) + odd;
		at -= (sum - tile - 1.0 - 2.0 * WALL_FRONT + abs(right)) * float3(0.5, 0.5, 5.5);
	}

	return at;
}

// Which way a pixel of the world faces, in the screen frame (WorldShading.fxh): by how its sprite
// stands (its anchor mode), leaning as its relief says. along, down: how its place in the world changes over the screen; mirrored:
// whether it is drawn so.
float3 WorldNormal(PS_INPUT IN, float mode, int hueMode, float3 along, float3 down, bool mirrored)
{
	float2 relief = tex2Dlod(ReliefSampler, float4(IN.TexCoord.xy, 0.0, 0.0)).rg;
	float2 lean = relief * RELIEF_RANGE * ReliefStrength;
	float3 normal = float3(0.0, 0.7071, 0.7071);   // upright: toward the viewer and a little up
	float3 right = float3(1.0, 0.0, 0.0);
	float3 up = float3(0.0, 0.0, 1.0);

	// A sprite drawn mirrored leans the other way.
	lean.x *= mirrored ? -1.0 : 1.0;

	[branch]
	if (hueMode == LAND || hueMode == LAND_COLOR)
	{
		// Sloped land: its texture lies along the tile's edges.
		normal = normalize(IN.Normal);
		lean.x = abs(lean.x) * sign(relief.r);
		right = float3(0.7071, 0.7071, 0.0);
		up = float3(0.7071, -0.7071, 0.0);
	}
	else if (mode < 1.5 || mode > 6.5)
	{
		normal = float3(0.0, 0.0, 1.0);
		up = float3(0.0, -1.0, 0.0);

		[branch]
		if (mode > 6.5)
		{
			// A roof's slope is in its position (WorldAnchor.Slope): the ground turned as it rises.
			float3 slope = cross(ToFrame(along), ToFrame(down));
			normal = normalize(slope * (slope.z < 0.0 ? -1.0 : 1.0) + float3(0.0, 0.0, 0.000001));
		}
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
	OUT.Color = OUT.Info = OUT.Normal = float4(0.0, 0.0, 0.0, 0.0);
	float4 texel = tex2D(DrawSampler, IN.TexCoord.xy);

	// These can only be told where every pixel gets. The compiler moves them to where they are used, next to pixels that never
	// get there, unless something out here needs them: nothing in the world is FAR.
	float3 along = ddx(IN.World.xyz), down = ddy(IN.World.xyz);
	float across = ddx(IN.TexCoord.x);
	bool mirrored = across < 0.0;
	bool seen = false;

	// How much of the pixel it covers.
	float cover = 1.0;

	// Of a tree in the wind another pixel of its art is here, if any, or parts of two side by side.
	[branch]
	if (IN.Sway.y > 0.0)
	{
		float2 here = floor(IN.Normal.xy);
		float3 place = float3(here + 0.5, IN.Normal.z - IN.Normal.x + here.x + 0.5);
		float2 from = here - Swayed(place, IN.Sway, IN.Part, IN.TexCoord.z);
		float most = floor(from.x + 0.5), right = from.x - floor(from.x);

		// Past its side goes its last column on: where the strips of a big tree meet, each pixel is all of one of them.
		float2 columns = clamp(float2(floor(from.x), floor(from.x) + 1.0), 0.0, IN.Part.x - 1.0);
		float2 corner = IN.TexCoord.xy + float2(-IN.Normal.x, IN.Normal.y) / SWAY_PAGE;   // the left of its foot
		float2 across2 = corner.x + (columns + 0.5) / SWAY_PAGE;
		float row = corner.y - (from.y + 0.5) / SWAY_PAGE;
		float4 one = tex2Dlod(DrawSampler, float4(across2.x, row, 0.0, 0.0)), other = tex2Dlod(DrawSampler, float4(across2.y, row, 0.0, 0.0));
		texel = lerp(one, other, right);
		texel *= most > -0.5 && from.y > -0.5 && most < IN.Part.x - 0.5 && from.y < IN.Part.y - 0.5 ? 1.0 : 0.0;
		IN.TexCoord.xy = float2(other.a * right > one.a * (1.0 - right) ? across2.y : across2.x, row);

		// Coloured as if it covered all of the pixel.
		cover = texel.a;
		texel = cover > 0.08 ? float4(texel.rgb / cover, 1.0) : 0.0;
	}

	// Half of what is drawn of most art is empty: that is done with here.
	[branch]
	if (texel.a != 0.0 && dot(abs(along) + abs(down), 1.0) + across < FAR)
	{
		OUT.Color = Shaded(IN, texel, seen);
		int hueMode = int(IN.Hue.y);
		bool gleams = false;

		[branch]
		if (IN.Sway.y < 0.0 && OUT.Color.a > 0.01 && hueMode != SHADOW && hueMode != SPECTRAL)
		{
			float2 lean = tex2Dlod(ReliefSampler, float4(IN.TexCoord.xy, 0.0, 0.0)).rg * RELIEF_RANGE * ReliefStrength;
			lean.x *= mirrored ? -1.0 : 1.0;
			OUT.Color.rgb = Weathered(OUT.Color.rgb / OUT.Color.a, floor(IN.Normal.xy), IN.TexCoord.xy, IN.Sway, IN.Part, lean, gleams) * OUT.Color.a;
		}

		// Not for what has no place in the world, as all windows and gumps.
		[branch]
		if (IN.World.w > 0.5 || hueMode == SHADOW)
		{
			float boxTop, stairs;
			float material = floor((IN.World.w + 0.5) / W_MATERIAL);
			IN.World.w -= material * W_MATERIAL;

			// OpenGL and D3D11 get 1 / W_MATERIAL in too few digits, and come out one short for the largest numbers.
			float one = step(W_MATERIAL - 0.5, IN.World.w);
			material += one;
			IN.World.w -= one * W_MATERIAL;
			float snow = floor(material / W_SNOW_MATERIALS);
			material -= snow * W_SNOW_MATERIALS;
			float column = floor(snow / W_COLUMN_SNOWS);
			snow -= column * W_COLUMN_SNOWS;
			snow = gleams && material < 0.5 ? 3.0 : snow;
			float cut = WallSurface(IN.World, boxTop, stairs);

			// Light comes at a column from all round: its sides are lit as a thing standing there, with no snow
			// on them (SnowHold.None).
			if (column > 0.5 && IN.World.w > MODE_UPRIGHT + 0.5)
			{
				IN.World.w = MODE_UPRIGHT;
				snow = 2.0;
			}
			float3 normal = WorldNormal(IN, IN.World.w, hueMode, along, down, mirrored);

			[branch]
			if (stairs > 0.5)
			{
				IN.World.xyz = OnStairs(IN.World.xyz, stairs, normal);
			}

			// A box's top is flat: all of it at one height, not rising up the screen as an upright thing does.
			IN.World.z = boxTop < 1000.0 && normal.z > BOX_TOP ? boxTop : min(IN.World.z, boxTop);

			// A character's shadow from the sun: none where the sun does not reach already.
			[branch]
			if (hueMode == SHADOW && IN.Hue.x > 0.0 && UseSunMap > 0.5)
			{
				float lit = SunReaching(float3(IN.World.xy - GridCentre, IN.World.z * Z_TILES + 0.1), 0.25);
				OUT.Color *= lerp(1.0, lit, IN.Hue.x);
			}

			if (IN.World.w > 0.5 && (IN.World.w < ANCHOR_LIGHT - 0.5 || IN.World.w > ANCHOR_UNOCCLUDED - 0.5) && hueMode != SHADOW
				&& cover > 0.5   // else the pixel is rather part of what is behind: the snow there
				&& KeepsSnow(OUT.Color.a, material, snow, floor(IN.PixelPos.xy * Viewport * 0.5)))
			{
				OUT.Info = float4(IN.World.xy - GridCentre, IN.World.z, 1.0);
				float kind = IN.World.w > 2.5 && IN.World.w < 4.5 ? WALL_FACE : cut;
				kind = IN.World.w > ANCHOR_UNOCCLUDED - 0.5 ? ROOF : kind;
				OUT.Normal = float4(normal.xy * 0.5 + 0.5, kind + material * MATERIAL + snow / 255.0, 1.0);
			}
		}
	}

	clip(seen ? 1.0 : -1.0);
	OUT.Color *= cover;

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
	IN.TexCoord.xy = IN.Normal.xy + offset * inside * IN.Normal.z;

	// The corners of its sprite are empty.
	lit *= dot(tex2Dlod(DrawSampler, float4(IN.TexCoord.xy, 0.0, 0.0)), 1.0) > 0.0 ? 1.0 : 0.0;

	[branch]
	if (lit > 0.0)
	{
		lit *= Occlusion(IN.World, IN.PixelPos);
	}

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


