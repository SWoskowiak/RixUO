// The water in fountains. It is painted into their stone, deep blue like the sea: here it is clear, over a pale floor with the
// light that comes through it playing on that. Part of WorldLight.fx's composite, after Water.fxh.
float UseFountains;   // over 0.5: there are any in view

// Whether a pixel of a fountain's art is of its water.
bool IsPool(float3 colour)
{
	return colour.b > colour.r * 1.6 && colour.g > colour.r * 1.2 && colour.r < 0.3 && colour.b < 0.7 && colour.b > 0.12;
}

bool IsPoolAt(float2 uv)
{
	float4 surface = tex2Dlod(WorldNormalSampler, float4(uv, 0.0, 0.0));

	return abs(MadeOf(surface) - (STONE * 4.0 + 1.0)) < 0.5 && IsPool(tex2Dlod(WorldSampler, float4(uv, 0.0, 0.0)).rgb);
}

// Bright lines that drift and join: how light falls on the floor under moving water. All of it comes round in WATER_LOOP.
static const float CausticTurns[4] = { -72.0, 50.0, -34.0, 23.0 };

float Caustics(float2 at)
{
	float2 p = at - 6.2831853 * floor(at / 6.2831853) - 250.0, i = p;
	float sum = 1.0;

	[unroll]
	for (int n = 0; n < 4; n++)
	{
		float t = WaterTime * TURNS * CausticTurns[n];
		i = p + float2(cos(t - i.x) + sin(t + i.y), sin(t - i.y) + cos(t + i.x));
		sum += 1.0 / length(float2(p.x / (sin(i.x + t) * 200.0), p.y / (cos(i.y + t) * 200.0)));
	}

	return saturate(pow(abs(1.17 - pow(abs(sum / 4.0), 1.4)), 8.0));
}

void FountainOn(inout float3 colour, float2 uv, float4 surface)
{
	[branch]
	if (abs(MadeOf(surface) - (STONE * 4.0 + 1.0)) < 0.5 && (IsPool(colour) || IsPoolAt(uv + float2(2.0, 0.0) * WetTexel) && IsPoolAt(uv - float2(2.0, 0.0) * WetTexel)
		&& IsPoolAt(uv + float2(0.0, 2.0) * WetTexel) && IsPoolAt(uv - float2(0.0, 2.0) * WetTexel)))
	{
		// The specks the art has in it, too.
		float2 pixel = floor(uv / WetTexel + WaterOrigin);
		float grain = Hash(pixel), grey = IsPool(colour) ? dot(colour, float3(0.299, 0.587, 0.114)) : 0.24;

		// The rim throws its shadow on the water behind it, and the water is deeper toward the middle.
		float rim = 0.0;

		for (int k = 1; k <= 4; k++)
		{
			rim = max(rim, IsPoolAt(uv - float2(k * 0.4, k) * WetTexel) ? 0.0 : 1.25 - k * 0.25);
		}

		float2 bent = float2(Noise(pixel / 13.0 + 5.0), Noise(pixel / 13.0 + 45.0)) - 0.5;
		float light = floor(Caustics(pixel * 0.15 + bent * 2.2) * 3.4 * (1.0 - rim * 0.7) + grain * 0.7);
		float level = floor((grey - 0.24) * 16.0 + (Noise(pixel / 7.0 + 90.0) - 0.5) * 2.4 - rim * 4.0 + grain);
		colour = float3(98.0, 156.0, 164.0) / 255.0 + level * STEP * float3(1.1, 1.0, 0.9) + min(light, 3.0) * STEP * float3(3.4, 2.8, 2.4);
	}
}
