// Swamps: still, murky water one can wade in. Everything here moves by whole pixels and in the art's own few greens.
#define RINGS 24
#define PATH 64
#define WADERS 12
float UsePaths;        // over 0.5: there are any

// Lists, a row each, of LIST places. Too many for the shader's constants.
sampler SwampSampler : register(s5);
#define LIST 64.0
float4 Listed(float place, float row) { return tex2Dlod(SwampSampler, float4((place + 0.5) / LIST, (row + 0.5) / 3.0, 0.0, 0.0)); }
#define Path(i) Listed(i, 0.0)    // the ways people have waded, each from where they are now back: x, y (as the place map), seconds since, 1: goes on to the next, below 0: none
#define Waders(i) Listed(i, 2.0)  // who stands in it: x, y (as the place map), z, 1
float Mist;            // how thick it lies, 0..1
#define BUBBLES 0.7    // in what share of places some come up
#define BUBBLES_EVERY 8.64
#define BUBBLES_ROUND 40.0   // in WATER_LOOP
#define Rings(i) Listed(i, 1.0)   // x, y (as the place map), seconds since, strength: 0.9 and up a step

bool BogAt(float2 uv, out float3 c)
{
	float m = MaterialOf(tex2Dlod(WorldNormalSampler, float4(uv, 0.0, 0.0)));
	c = tex2Dlod(WorldSampler, float4(uv, 0.0, 0.0)).rgb;

	return (abs(m - WATER) < 0.5 || abs(m - GRASS) < 0.5) && IsBogColour(c);
}

// Slow wandering that ends where it began, long after.
float2 Round(float by, float more)
{
	float2 at, on;
	sincos(WaterTime * 43.0 * TURNS + more, at.y, at.x);
	sincos(WaterTime * -27.0 * TURNS + more * 2.0, on.y, on.x);

	return (at * 0.65 + on * 0.5) * by;
}

// A raft of duckweed has its home in each of these, in pixels. How much there is around a place; and how far one has drifted.
#define WEED float2(46.0, 31.0)

float WeedLies(float2 w)
{
	return Noise(w / float2(150.0, 96.0) + 71.0) * 0.6 + Noise(w / float2(61.0, 40.0) + 13.0) * 0.4;
}

float2 WeedDrift(float a, float b, float far)
{
	float turn = WaterTime * floor(17.0 + b * 8.0) * TURNS * (a > 0.5 ? 1.0 : -1.0);
	float2 one, two;
	sincos(turn + b * 6.2831853, one.y, one.x);
	sincos(turn * 2.0 + a * 37.0, two.y, two.x);

	return (one + two * 0.35) * far * float2(1.0, 0.65);
}

// How far from its middle the water is swept clear, some seconds after someone has gone through: a little wider at first, then it closes.
#define SWEPT 9.0
float Swept(float since)
{
	return SWEPT * (1.0 + 0.75 * smoothstep(0.0, 0.7, since)) * (1.0 - smoothstep(0.8, 6.5, since));
}

// Where what floats here now came from: it was shoved aside, off the way of whoever waded by, and drifts back after.
// Outside of the swept water nothing is lost: what lay in it is crowded along its edge (pile).
float2 Shoved(float2 w, float2 s, out float swept, out float pile)
{
	// Ragged: here it is thrown further than there, and closes sooner.
	float2 swirl = float2(Noise(w / 13.0 + 5.0), Noise(w / 13.0 + 65.0)) - 0.5, wisp = float2(Noise(w / 5.0 + 25.0), Noise(w / 5.0 + 95.0)) - 0.5;
	float uneven = Noise(w / float2(27.0, 21.0) + 47.0);
	float least = 1000000.0, reach = 0.0;
	float2 off = float2(0.0, 1.0);

	for (int i = 0; i < PATH - 1; i++)
	{
		float4 a = Path(i), b = Path(i + 1);

		// All there are come first.
		[branch]
		if (a.w < -0.5)
		{
			break;
		}
		float2 from = float2(a.x - a.y, a.x + a.y) * 22.0 - float2(0.0, 4.0), to = float2(b.x - b.y, b.x + b.y) * 22.0 - float2(0.0, 4.0);
		float2 way = (to - from) * float2(1.0, 1.5) * a.w, here = (s - from) * float2(1.0, 1.5) + swirl * 11.0 + wisp * 5.0;
		float along = saturate(dot(here, way) / max(dot(way, way), 0.01));
		float wide = a.w > -0.5 ? Swept(lerp(a.z, b.z, along * a.w) * (0.75 + 0.7 * uneven)) * (0.62 + 0.76 * uneven) : 0.0;
		float2 away = here - way * along;
		float left = dot(away, away) - wide * wide;

		if (wide > 0.05 && left < least)
		{
			least = left;
			off = away;
			reach = wide;
		}
	}

	float far = max(length(off), 0.01), was = sqrt(max(far * far - reach * reach * smoothstep(64.0, 24.0, far), 0.0));
	swept = reach > 0.05 && far < reach ? 1.0 : 0.0;
	pile = reach > 0.05 ? saturate(1.0 - (far - reach) / 11.0) * saturate(reach / SWEPT) : 0.0;

	return w - floor(off / far * (far - was) * float2(1.0, 0.6667) + 0.5);
}

void SwampOn(inout float3 colour, float2 uv, float4 surface, float4 info, float4 shore)
{
	float material = MaterialOf(surface), high = info.z - shore.z;
	float2 pixel = floor(uv / WetTexel + WaterOrigin);
	float grain = Hash(pixel);
	// Where on the water, in pixels: the same under things that stand in it.
	float2 w = pixel + float2(0.5, 0.5 + shore.z * 4.0);
	float2 s = w - float2(GridCentre.x - GridCentre.y, GridCentre.x + GridCentre.y) * 22.0;
	float3 own;
	bool open = info.a > 0.5 && BogAt(uv, own);

	[branch]
	if (open)
	{
		// The light on it wanders by a pixel, here and there.
		float n1 = Noise(w / float2(38.0, 24.0) + Round(0.32, 0.0)), n2 = Noise(w / float2(30.0, 21.0) + 40.0 + Round(0.32, 2.0));
		float2 by = float2(step(0.62, n1) - step(n1, 0.38), step(0.62, n2) - step(n2, 0.38));
		float3 moved;
		colour = BogAt(uv - by * WetTexel, moved) ? moved : colour;
		bool lit = colour.g > 0.27;

		// Murk in slow clouds, and in places the lines catch the light.
		float murk = Noise(w / float2(130.0, 86.0) + Round(0.10, 1.0)) * 0.6 + Noise(w / float2(47.0, 31.0) + 9.0 + Round(0.25, 3.0)) * 0.4;
		float level = floor(clamp((murk - 0.5) * 5.0, -1.2, 1.2) + grain);
		colour += level * STEP * (level > 0.0 ? float3(0.45, 0.62, 0.10) : float3(0.1, 0.62, 0.42));
		float glint = smoothstep(0.54, 0.74, Noise(w / float2(72.0, 44.0) + 23.0 + Round(0.45, 4.0)));
		colour += lit ? glint * STEP * float3(0.7, 2.4, 1.9) : -0.3 * STEP * float3(0.0, 1.0, 0.6);

		// Dark under what floats and stands in it.
		float shade = 0.0;
		for (int k = 1; k <= 3; k++)
		{
			float2 up = uv - float2(k * 0.7, k * 1.7) * WetTexel;
			float4 what = tex2Dlod(PlaceSampler, float4(up, 0.0, 0.0));
			float3 c;
			shade = max(shade, !BogAt(up, c) && what.a > 0.5 && abs(what.z - shore.z) < 3.0 && dot(abs(what.xy - info.xy), 1.0) < 1.6 && abs(MaterialOf(tex2Dlod(WorldNormalSampler, float4(up, 0.0, 0.0))) - GRASS) > 0.5 ? 1.0 - (k - 1.0) * 0.28 : 0.0);
		}
		colour *= 1.0 - 0.42 * shade;

		// Rings, thin and broken; a step makes two.
		float crest = 0.0, hollow = 0.0;
		for (int r = 0; r < RINGS; r++)
		{
			float4 ring = Rings(r);
			float2 off = (s - float2(ring.x - ring.y, ring.x + ring.y) * 22.0) * float2(1.0, 1.55);
			float away = length(off), wide = (4.0 + 20.0 * (1.0 - exp(-ring.z * 1.3))) * (0.55 + 0.45 * ring.w), lives = saturate(1.0 - ring.z / 1.9) * step(0.05, ring.w);
			float gap = Hash(floor(float2(atan2(off.y, off.x) * 3.0 + 30.0, r * 7.0 + 3.0)));
			float seen = step(gap, 0.25 + lives) * lives;
			crest = max(crest, abs(away - wide) < 0.8 ? seen : 0.0);
			crest = max(crest, ring.w > 0.9 && abs(away - wide * 0.55) < 0.8 ? seen * 0.7 : 0.0);
			hollow = max(hollow, away < wide - 0.8 && away > wide - 2.8 ? seen : 0.0);
		}

		// Bubbles come up, a few at a time, and end in a small ring.
		{
			float2 cell = floor(w / float2(92.0, 68.0));
			float turn = WaterTime / BUBBLES_EVERY + Hash(cell + 91.0), age = frac(turn) * BUBBLES_EVERY;

			// Somewhere else each time.
			cell += (floor(turn) - BUBBLES_ROUND * floor(turn / BUBBLES_ROUND + 0.001)) * float2(7.0, 11.0);
			float h = Hash(cell + 5.0);
			float2 site = floor((floor(w / float2(92.0, 68.0)) + 0.5) * float2(92.0, 68.0) + (float2(Hash(cell + 17.0), Hash(cell + 33.0)) - 0.5) * float2(56.0, 38.0));
			float3 c;

			[branch]
			if (h < BUBBLES && age < 3.4 && BogAt(uv + (site - w) * WetTexel, c))
			{
				float2 off = floor(w - site + 0.5);
				for (int b = 0; b < 3; b++)
				{
					float2 at = off - floor((float2(Hash(cell + b * 9.0 + 1.0), Hash(cell + b * 9.0 + 2.0)) - 0.5) * float2(11.0, 7.0));
					float from = b * 0.4 + 0.1, till = from + 0.7 + b * 0.15;
					bool there = age > from && age < till;
					crest = there && abs(at.x) < 1.5 && at.y > -0.5 && at.y < 0.5 || there && abs(at.x) < 0.5 && abs(at.y) < 1.5 ? 0.95 : crest;
					crest = there && dot(abs(at + float2(0.0, 1.0)), 1.0) < 0.5 ? 1.9 : crest;
				}
				float since = age - 1.5, away = length(off * float2(1.0, 1.55)), wide = 3.0 + 11.0 * (1.0 - exp(-since * 1.5)), lives = saturate(1.0 - since / 1.9) * step(0.0, since);
				crest = max(crest, abs(away - wide) < 0.75 ? min(lives * 1.5, 1.0) : 0.0);
			}
		}
		colour = lerp(colour, float3(28.0, 104.0, 76.0) / 255.0, saturate(crest) * 0.75) + saturate(crest - 1.0) * float3(0.15, 0.25, 0.2);
		colour *= 1.0 - 0.22 * hollow;

		// Duckweed: small rafts of specks, each drifting its own way, so that they come together, part and close up again;
		// and loose specks between them.
		{
			float swept = 0.0, pile = 0.0;
			float2 q = w;

			[branch]
			if (UsePaths > 0.5)
			{
				q = Shoved(w, s, swept, pile);
			}
			float2 cell = floor(q / WEED);
			float on = 0.0, tone = 0.0, much = 0.0;

			for (int y = -1; y <= 1; y++)
			{
				for (int x = -1; x <= 1; x++)
				{
					float2 of = cell + float2(x, y);
					float a = Hash(of + 11.0), b = Hash(of + 57.0), c = Hash(of + 101.0);
					float2 home = (of + 0.5 + (float2(b, c) - 0.5) * 0.8) * WEED;
					float lies = WeedLies(home) + (a - 0.5) * 0.16;
					float2 local = floor(q - home - WeedDrift(a, b, 2.5 + 5.0 * c) + 0.5);
					float size = (9.0 + 21.0 * a) * saturate((lies - 0.44) * 6.5);
					float in01 = 1.0 - length(local * float2(1.0, 1.5)) / max(size, 0.01);

					[branch]
					if (size > 3.0 && in01 > -0.6)
					{
						in01 += (Noise(local / float2(8.0, 6.0) + b * 90.0) - 0.5) * 1.3 + (Noise(local / float2(19.0, 13.0) + c * 90.0) - 0.5) * 0.7;
						float speck = Hash(local + floor(b * 200.0) + 256.0);
						bool here = speck < smoothstep(0.0, 0.9, in01 + pile * 0.35) * (0.72 + 0.2 * pile);
						tone = here ? Hash(local + floor(c * 200.0) + 300.0) + in01 * 0.16 : tone;
						on = here ? 1.0 : on;
					}
				}
			}

			// One in each small cell at most, that never leaves it.
			float2 small = floor(q / float2(13.0, 11.0));
			float l = Hash(small + 7.0), m = Hash(small + 83.0);
			float2 at = floor((small + 0.5) * float2(13.0, 11.0) + (float2(m, frac(m * 7.3)) - 0.5) * 4.0 + WeedDrift(l, m, 3.5));
			bool loose = l < saturate((WeedLies(q) - 0.40) * 3.2) && all(abs(floor(q) - at) < 0.5);
			tone = loose && on < 0.5 ? m : tone;
			on = loose ? 1.0 : on;

			float3 green = tone < 0.35 ? float3(24.0, 57.0, 8.0) : tone < 0.68 ? float3(41.0, 74.0, 8.0) : tone < 0.92 ? float3(57.0, 90.0, 16.0) : float3(90.0, 115.0, 33.0);
			colour = on > 0.5 && swept < 0.5 ? green / 255.0 * (1.0 - 0.35 * shade) : colour;
		}
		colour = max(colour, 0.0);
	}
	else if (info.a > 0.5 && material < 0.5 && shore.x > 0.3 && high < 2.0 && high > -1.0)
	{
		// Whoever wades in it is seen through the murk up to the shins; what lies here is not.
		float wades = 0.0;
		for (int i = 0; i < WADERS; i++)
		{
			float4 who = Waders(i);
			wades = who.w > 0.5 && all(abs(info.xy - who.xy) < 0.3) ? 1.0 : wades;
		}
		float under = 1.45 + 0.5 * (Noise(float2(w.x / 3.0, 7.0)) - 0.5);
		colour = wades > 0.5 && high < under ? lerp(colour, float3(0.0, 47.0, 32.0) / 255.0, high < under - 0.8 ? 0.86 : 0.66) : colour;
		colour = wades > 0.5 && abs(high - under) < 0.13 && Hash(float2(pixel.x, 3.0)) > 0.25 ? float3(20.0, 88.0, 64.0) / 255.0 : colour;
	}

	// Mist lies low and thin, in slow banks.
	[branch]
	if (Mist > 0.0 && info.a > 0.5 && shore.x > -1.5 && high < 14.0)
	{
		float2 m = w / float2(210.0, 96.0) + Round(0.12, 0.5);
		float bank = Noise(m) * 0.6 + Noise(m * 2.3 + 17.0 + Round(0.2, 2.5)) * 0.4;
		float thick = smoothstep(0.46, 0.86, bank) * Mist * (open ? 1.0 : saturate(1.0 - high / 14.0)) * saturate((shore.x + 1.5) / 2.0);
		thick = floor(thick * 7.0 + grain * 0.9) / 7.0;
		colour = lerp(colour, float3(118.0, 140.0, 132.0) / 255.0, thick * 0.36);
	}
}
