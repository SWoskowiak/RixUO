// Light spread through the tiles (LightVolume): rgb lamp light bounced around, a the sky. Include it after WorldShading.fxh,
// with VOLUME_SLOT and LINK_SLOT naming the samplers it reads.

float UseVolume;
float2 VolumeOffset;    // from a position to its cell
float VolumeSize, VolumeLevels, VolumeBase, LevelHeight;

sampler VolumeSampler : register(VOLUME_SLOT);
sampler LinkSampler : register(LINK_SLOT);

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
	float4 light = VolumeOn(at, level);

	[branch]
	if (share > 0.0 && tex2Dlod(LinkSampler, VolumeUv(floor(at + 0.5), min(level, next))).b >= 0.5)
	{
		light = lerp(light, VolumeOn(at, next), share);
	}

	return light;
}

// How far over a surface, in z, its light is read, and up to 2 more the more it faces up: a little
// over 3 on a floor, clear of the line between two levels that a floor may lie 3 z under.
#define READ_UP 1.3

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
