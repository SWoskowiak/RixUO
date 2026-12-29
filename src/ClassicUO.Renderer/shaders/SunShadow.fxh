// The sun's shadow map: where in the world the sun is kept off. Shared by the sky pass and, for the
// shadows of characters, the world pass. SUN_SAMPLER names the slot the map is in.
//
// The sun's view: x, y across its map and z toward it, in tiles from SunCentre.

float3 SunRight, SunUp, SunToward; // world tiles; z in tiles too
float3 SunCentre;       // relative to GridCentre
float SunExtent;        // half the map's side, in tiles
float SunRange;         // half the depth held, in tiles
float SunTexel;         // one texel of the map, 0..1
float SunSoftness;      // penumbra, in texels
float UseSunMap;        // over 0.5: there is a map
#define Z_TILES 0.12856

sampler SunSampler : register(SUN_SAMPLER);

// Share of the sun reaching p (tiles, z in tiles, relative to GridCentre): 0 in shadow.
float SunReaching(float3 p, float bias)
{
	float3 d = p - SunCentre;
	float2 across = float2(dot(d, SunRight), dot(d, SunUp)) / SunExtent;
	float depth = 0.5 + (dot(d, SunToward) + bias) / (2.0 * SunRange);
	float2 uv = float2(across.x * 0.5 + 0.5, 0.5 - across.y * 0.5);
	float lit = 0.0;

	[unroll]
	for (int i = 0; i < 4; i++)
	{
		[unroll]
		for (int j = 0; j < 4; j++)
		{
			float2 o = (float2(i, j) - 1.5) * SunTexel * SunSoftness;
			lit += step(tex2Dlod(SunSampler, float4(uv + o, 0.0, 0.0)).r, depth);
		}
	}

	lit /= 16.0;

	// Outside the map nothing is known to cast a shadow.
	return any(abs(across) > 0.98) ? 1.0 : lit;
}
