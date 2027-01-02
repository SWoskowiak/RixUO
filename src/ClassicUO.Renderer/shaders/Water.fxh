// The water of the world: one moving surface, which its colour and its foam both come from, in the grain and the colours of
// the art. Part of WorldLight.fx's composite; what it is given: Game.Water.WaterView.
sampler ShoreSampler : register(s14);   // distance to the waterline in tiles (land below 0), how little of a beach the shore is, 1 for cliffs and banks (below 0: a swamp), z of the water, waves away from land (in rivers: how far thrown up by what stands there, below 0: how slack): ShoreMap
sampler WaveSampler : register(s15);    // height, how far carried (tiles), foam: WaveField
sampler KindSampler : register(s12);    // what the water is like at each tile: height of the waves, foam, breakers, how still (WaterKinds)
sampler BandSampler : register(s11);    // the light and dark bands that drift down rivers: RiverBands
sampler FlowSampler : register(s13);    // which way a river flows, and by its length how much of one it is: ShoreMap
float WaterTime;      // seconds, from 0 to WATER_LOOP
float WaterStorm;     // 0..1: how far a storm drives the sea
float ShoreTiles;     // side of the shore map and of that of kinds
float2 ShoreOffset;   // from a position to them, in tiles
float2 WaterOrigin;   // where on the endless map of art pixels the view's corner is

// In this time (Game.Water.WaterView.LOOP) all that moves here comes round a whole number of times.
#define WATER_LOOP 345.6
#define TURNS (6.2831853 / WATER_LOOP)

// Side of the patch of waves, in tiles, which repeats (WaveField.TILES).
#define PATCH 32.0

// One step of the art's colours.
#define STEP (8.0 / 255.0)

float4 Shore(float2 at) { return tex2Dlod(ShoreSampler, float4((at + ShoreOffset) / ShoreTiles, 0.0, 0.0)); }
float4 Wave(float2 p) { return tex2Dlod(WaveSampler, float4(frac(p / PATCH), 0.0, 0.0)); }

// Swell comes in to every coast, one wave after another. The shore map has how many waves away the land is: they are
// long out at sea and crowd together as they slow down in the shallows. A crest is where this is whole; the same in ShoreMap.
#define WAVE_TIME 5.4
#define CYCLE 64.0   // waves in WATER_LOOP
// The water in sight ends this far from where a cliff meets it: tiles, and waves.
#define FOOT 0.5
#define FOOT_WAVES 0.21
float Phase(float2 p, float away, float t)
{
	return away + t / WAVE_TIME + 0.24 * sin(p.x * 0.23 + p.y * 0.11) + 0.15 * sin(p.y * 0.37 - p.x * 0.19 + 2.0);
}

// The number of a wave, the same after WATER_LOOP.
float Turn(float number) { return number - CYCLE * floor(number / CYCLE + 0.001); }

// How strong one wave is at a place: some stretches of it are high, others hardly there.
float Strength(float2 p, float number)
{
	return saturate(Noise(p * 0.19 + Turn(number) * 17.3 + 4.0) * 1.7 - 0.30);
}

// The chop, turned to run the way the swell does there: the patch at the two nearest eighths of a turn.
void Chop(float2 p, float2 way, out float4 wave, out float lit)
{
	float turn = atan2(way.y, way.x) - 0.6435, eighth = turn / 0.785398, low = floor(eighth + 0.0001), part = smoothstep(0.15, 0.85, eighth - low);
	wave = 0.0; lit = 0.0;

	for (int k = 0; k < 2; k++)
	{
		float s, c, share = k == 0 ? 1.0 - part : part;
		sincos((low + k) * 0.785398, s, c);
		float2 q = float2(c * p.x + s * p.y, c * p.y - s * p.x), up = float2(c + s, c - s) * 0.16;
		float4 w = Wave(q);
		wave += float4(w.x, c * w.y - s * w.z, s * w.y + c * w.z, w.w) * share;
		lit += (Wave(q - up).x - Wave(q + up).x) * share;
	}
	float even = 1.0 / sqrt(part * part + (1.0 - part) * (1.0 - part));
	wave.xyz *= even; lit *= even;
}

// Foam as lace: 0 along its strings, 1 in the middle of its holes.
float Lace(float2 p)
{
	float a = Noise(p * 2.1 + 7.0) * 0.62 + Noise(p * 4.7 + 31.0) * 0.38, b = Noise(p * 3.3 + 57.0) * 0.6 + Noise(p * 7.1 + 11.0) * 0.4;

	return saturate(min(abs(a - 0.5) * 4.6, abs(b - 0.5) * 6.0 + 0.10));
}

float3 Foamed(float3 colour, float amount, float2 p, float grain)
{
	float over = amount - (0.10 + 0.80 * Lace(p)) - (grain - 0.5) * 0.24;
	float tone = floor(over * 5.0 + grain * 1.1);
	float3 foam = tone < 1.0 ? float3(49.0, 99.0, 120.0) : tone < 2.0 ? float3(90.0, 136.0, 152.0) : tone < 3.0 ? float3(140.0, 173.0, 184.0) : float3(190.0, 208.0, 214.0);

	return over > 0.0 && amount > 0.02 ? foam / 255.0 : colour;
}

// Tiles a river's bands go in WATER_LOOP: near its banks, and in the middle.
#define FLOW_SLOW 128.0
#define FLOW_FAST 256.0

// The bands, for one of the eighths of a turn a river can flow (RiverBands: LONG and WIDE tiles to the patch).
float Bands(float2 p, float eighth, float tiles)
{
	float s, c;
	sincos(eighth * 0.785398, s, c);
	float across = c * p.y - s * p.x + (Noise(p * 0.13 + 5.0) - 0.5) * 2.6;
	float along = c * p.x + s * p.y - WaterTime / WATER_LOOP * tiles;

	return tex2Dlod(BandSampler, float4(frac(float2(along / 64.0, across / 40.0)), 0.0, 0.0)).r;
}

// A calm river: light and dark bands drift down it, slower by its banks. Between two eighths there is some of both.
float River(float2 p, float2 way, float d)
{
	float turn = atan2(way.y, way.x) / 0.785398, low = floor(turn + 0.0001), part = smoothstep(0.25, 0.75, turn - low), mid = smoothstep(0.4, 2.6, d);
	float fast = smoothstep(0.35, 0.65, mid + (Noise(p * 0.8 + 3.0) - 0.5) * 0.5);
	float slowly = lerp(Bands(p, low, FLOW_SLOW), Bands(p, low + 1.0, FLOW_SLOW), part);
	float band = lerp(slowly, lerp(Bands(p, low, FLOW_FAST), Bands(p, low + 1.0, FLOW_FAST), part), fast);

	return (band - 0.5) * 2.9 * lerp(0.6, 1.0, mid);
}

// What a river shows of its flow where a bridge stands in it. The lines of a wake stay where they are (ShoreMap has them), and
// short streaks of light run through them down the river, with a little foam where they are strongest.
float Wake(float2 p, float2 way, float wake, float grain, out float foam)
{
	float turn = atan2(way.y, way.x) / 0.785398, low = floor(turn + 0.0001), part = smoothstep(0.25, 0.75, turn - low);
	float streak = lerp(Bands(p * 4.0, low, FLOW_FAST * 4.0), Bands(p * 4.0, low + 1.0, FLOW_FAST * 4.0), part);
	float fleck = smoothstep(0.60, 0.72, streak), slack = max(-wake, 0.0);
	float white = wake > 0.0 ? wake * (0.45 + 1.3 * smoothstep(0.40, 0.72, streak)) : slack * 1.4 * fleck;
	foam = white - 0.42 - 0.30 * Noise(p * 9.0 + 3.0) - (grain - 0.5) * 0.3;

	return wake > 0.0 ? wake * (2.1 + 3.9 * smoothstep(0.35, 0.70, streak)) : slack * (4.8 * fleck - 3.3 + 1.5 * streak);
}

#include "Swamp.fxh"

// What the sea washes over: bare ground and rock, but no planks or slabs, nor whoever stands there.
bool IsShore(float material)
{
	return abs(material - STONE) < 0.5 || material > DIRT - 0.5 && material < SNOW + 0.5;
}

void WaterOn(inout float3 colour, float2 uv, float4 surface)
{
	float4 info = tex2Dlod(PlaceSampler, float4(uv, 0.0, 0.0));
	float material = MaterialOf(surface);
	bool water = abs(material - WATER) < 0.5 && info.a > 0.5;
	float2 p = info.xy + GridCentre, pixel = floor(uv / WetTexel + WaterOrigin);
	float t = WaterTime;
	float4 shore = Shore(info.xy);

	[branch]
	if (shore.y < -0.5)
	{
		SwampOn(colour, uv, surface, info, shore);

		return;
	}

	float4 kind = tex2Dlod(KindSampler, float4((info.xy + ShoreOffset) / ShoreTiles, 0.0, 0.0));
	float d = shore.x, cliff = saturate(shore.y), high = info.z - shore.z;
	float breaks = kind.z, still = kind.w, storm = WaterStorm * breaks;
	float swell = kind.x * (1.0 + 0.4 * storm), much = lerp(kind.y, 1.0, storm);
	float grain = Hash(pixel);

	// All that comes of the coast is this much of itself: water between a coast and a lake has some.
	bool coast = breaks > 0.004;

	// The nearest crest: how much of a wave behind it this is (before it: below 0), and its number.
	float2 bent = p + float2(Noise(p * 0.8 + 41.0) - 0.5, Noise(p * 0.8 + 77.0) - 0.5) * 0.7 * saturate(d * 0.6);
	float away = coast ? Shore(bent - GridCentre).w : 20.0;
	float x = Phase(p, away, t), number = floor(x + 0.5), u = x - number;
	float strong = coast ? Strength(p, number) : 0.0, before = coast ? Strength(p, number - 1.0) : 0.0;

	[branch]
	if (water && abs(high) < 3.0)
	{
		d = max(d, 0.0);
		float gust = 0.65 + 0.7 * Noise(p * 0.07 + 3.0);
		float4 wave;
		float lit;
		float2 way = float2(0.8, 0.6), flow = tex2Dlod(FlowSampler, float4((info.xy + ShoreOffset) / ShoreTiles, 0.0, 0.0)).xy;
		float run = length(flow);
		way = normalize(lerp(way, flow / max(run, 0.001), saturate(run * 2.0)) + float2(0.0001, 0.0));
		run = saturate(run * 1.1);
		float swells = 0.0;

		if (coast)
		{
			// Toward land, up to some way out; from there on it is the wind's.
			float2 grad = float2(Shore(info.xy - float2(1.0, 0.0)).w - Shore(info.xy + float2(1.0, 0.0)).w, Shore(info.xy - float2(0.0, 1.0)).w - Shore(info.xy + float2(0.0, 1.0)).w);
			swells = (1.0 - smoothstep(7.0, 16.0, d)) * breaks;
			way = normalize(lerp(way, grad / max(length(grad), 0.001), saturate(swells * 1.6)) + float2(0.0001, 0.0));
		}
		Chop(p, way, wave, lit);
		float tall = swell * gust * lerp(lerp(0.45, 1.0, saturate(d / 4.0)), lerp(1.0, 0.62, swells), breaks);
		lit *= tall;

		// A wave grows and steepens as the water gets shallow, until it breaks; the strong ones do so further out.
		float sand = 1.0 - cliff;
		float grows = swells * (0.55 + 1.15 * smoothstep(9.0, 2.2, d)) * (0.35 + 0.85 * strong);
		grows *= lerp(0.72, 1.0, sand);
		float steep = smoothstep(8.0, 2.0, d) * lerp(0.7, 1.0, sand);
		float where = 0.7 + 2.9 * strong, broke = smoothstep(where + 0.45, where - 0.35, d) * step(0.05, strong) * sand;
		grows *= 1.0 - 0.45 * broke * saturate(1.0 - d / where);
		float front = lerp(0.21, 0.075, steep), rear = lerp(0.21, 0.26, steep);
		float s = u < 0.0 ? u / front : u / rear, top = exp(-s * s);
		float rise = grows * (top * 1.75 - 0.45);
		float facing = dot(way, float2(-0.7071, -0.7071));
		lit += (u < 0.0 ? 1.0 : -0.45) * top * abs(s) * grows * facing * 1.1;

		// What a cliff throws back goes out again, lower and lower.
		if (coast && cliff > 0.05)
		{
			float back = frac(t / WAVE_TIME + Phase(p, 0.0, 0.0) - away * 1.1 + 2.0 * FOOT_WAVES) - 0.5, r = back / 0.10;
			rise += cliff * exp(-d * 0.45) * (exp(-r * r) * 0.8 - 0.2) * swells * Noise(p * 0.5 + 60.0);
		}
		float height = wave.x * tall + rise;

		// The art goes with the surface: a wave carries it forward at its top and back in its hollow.
		float2 by = wave.yz * tall * 0.9 + way * rise * 0.10;
		float2 move = floor(float2(by.x - by.y, by.x + by.y) * 22.0 - float2(0.0, height * 2.0) + 0.5) * WetTexel;
		float4 there = tex2Dlod(WorldNormalSampler, float4(uv - move, 0.0, 0.0));
		colour = abs(MaterialOf(there) - WATER) < 0.5 ? tex2Dlod(WorldSampler, float4(uv - move, 0.0, 0.0)).rgb : colour;

		// Deep and dark in the hollows; near the tops, and on the side to the light, light comes through.
		float through = saturate(height * 0.55 - 0.25) * (0.55 + 0.45 * saturate(0.5 + lit)) + saturate(1.0 - d / 1.6) * sand * (1.0 - still) * 0.45;
		through += 0.22 * top * steep * grows * (1.0 - broke) * step(u, 0.05);
		through = lerp(through, min(through * lerp(1.0, 0.62 + 0.5 * Noise(p * 1.9 + 13.0), swells), 0.72), breaks);
		float level = height * 0.62 + lit * 0.95 + (Noise(p * 0.21 + 9.0) - 0.5) * 1.2 * (1.0 - still);
		level = floor(clamp(level, -2.4, 2.6) + grain);
		float glow = floor(through * 4.0 + grain * 0.9);
		colour += level * STEP * float3(0.10, 0.75, 0.85) + glow * STEP * float3(0.25, 1.15, 0.80);
		colour += float3(0.0, STEP * 0.5, -STEP * 0.5) * still;
		colour = max(colour, 0.0);

		// Foam of the chop; near land the swell has taken its place.
		float amount = saturate(wave.w * saturate(gust * 1.4 - 0.25) - (1.0 - much) * 0.55) * lerp(0.80, 1.12, saturate(much * 2.0 - 1.0)) * saturate(much * 2.0) * (1.0 - 0.85 * swells);

		if (coast)
		{
			// The white water rolls along the front of a broken wave, and leaves lace that thins out until the next.
			float lumps = 0.7 + 0.6 * Noise(p * 1.7 + Turn(number) * 3.0);
			float roll = u < 0.0 ? saturate(1.0 + u / (0.035 + 0.03 * strong)) : saturate(1.0 - (u - 0.05) / (0.10 * lumps));
			float left = u < 0.0 ? 0.0 : 0.74 * exp(-u * 3.4);
			amount = max(amount, breaks * broke * (0.55 + 0.45 * strong) * lumps * max(roll * 1.12, left));
			float whereOld = 0.7 + 2.9 * before, old = smoothstep(whereOld + 0.45, whereOld - 0.35, d) * step(0.05, before) * sand;
			amount = max(amount, breaks * old * (0.55 + 0.45 * before) * lumps * 0.74 * exp(-(u + 1.0) * 3.4));

			// The first white, in patches, along the lip as it starts to go.
			float lip = saturate(1.0 - abs(u + 0.01) / 0.03) * smoothstep(where + 1.6, where + 0.2, d) * strong * sand * breaks;
			amount = max(amount, lip * (Noise(p * 1.1 + Turn(number) * 5.0 + 9.0) * 1.7 - 0.35));

			// Under a cliff it boils as the wave comes against it, and drifts off slowly.
			float come = Phase(p, FOOT_WAVES, t), beat = frac(come), hard = Strength(p, floor(come)), off = max(d - FOOT, 0.0);
			float boil = smoothstep(0.0, 0.05, beat) * exp(-beat * 2.3) * (0.45 + 0.65 * hard);
			float wide = 0.14 + (0.28 + 0.75 * smoothstep(0.0, 0.5, beat)) * (0.35 + 0.65 * hard) * (0.55 + 0.9 * Noise(p * 0.9 + 3.0));
			amount = max(amount, breaks * cliff * saturate(1.15 - off / wide) * boil * 1.25);
		}
		amount = max(amount, saturate(1.0 - d / (0.10 + 0.22 * breaks)) * lerp(0.30, 0.50, breaks) * (1.0 - still * 0.6));
		colour = Foamed(colour, amount * (1.0 - run), p - by * 0.35, grain);

		[branch]
		if (run > 0.02)
		{
			float flows = River(p, way, d), wake = coast ? 0.0 : clamp(shore.w, -1.0, 1.0) * run, foam = -1.0;

			[branch]
			if (abs(wake) > 0.02)
			{
				flows += Wake(p, way, wake, grain, foam);
			}
			colour += floor(flows * run + grain) * STEP * float3(0.10, 0.75, 0.85);
			colour = foam > 0.0 ? (foam < 0.22 ? float3(49.0, 99.0, 120.0) : foam < 0.5 ? float3(90.0, 136.0, 152.0) : float3(140.0, 173.0, 184.0)) / 255.0 : max(colour, 0.0);
		}
	}
	else if (breaks > 0.2 && info.a > 0.5 && !IsRoof(surface) && !IsWallFace(surface) && d < 0.9 && high > -14.0 && (cliff > 0.4 ? high < 9.0 && IsShore(material) : d < 0.4 && high < 6.5 && abs(material - SAND) < 0.5))
	{
		// The wave that has come in here last.
		float inland = max(-d, 0.0), y = Phase(p, FOOT_WAVES * step(0.4, cliff), t), wash = frac(y), which = Turn(floor(y)), force = Strength(p, which) * breaks;

		if (cliff < 0.4)
		{
			// Sand: it slides up as a thin sheet with foam at its edge, drains back, and leaves the sand dark. Less and less where the beach ends.
			float far = 0.10 * breaks + 0.50 * force + 0.22 * breaks * Noise(p * 1.9 + which * 3.0);
			far *= 1.0 - smoothstep(0.08, 0.38, cliff);
			float edge = far * (wash < 0.2 ? smoothstep(0.0, 0.2, wash) : 1.0 - smoothstep(0.2, 0.9, wash));
			float damp = saturate((far * 1.15 - inland) / 0.14 + (grain - 0.5) * 0.7);
			colour *= lerp(1.0, 0.80, damp);

			if (inland < edge + (grain - 0.5) * 0.03)
			{
				float deep = saturate((edge - inland) / 0.35);
				colour = lerp(colour, float3(16.0, 90.0, 112.0) / 255.0 + (floor(grain * 3.0) - 1.0) * STEP * float3(0.0, 0.7, 0.7), 0.45 + 0.4 * deep);
				colour = Foamed(colour, max(saturate(1.0 - (edge - inland) / 0.13) * 1.05, 0.62 * (1.0 - wash)), p, grain);
			}
		}
		else
		{
			// Rock: the water laps at its foot, white, no higher than a few pixels. Counted in pixels from the water in sight below.
			float foot = 20.0;
			for (int k = 1; k <= 6; k++)
			{
				float4 below = tex2Dlod(WorldNormalSampler, float4(uv + float2(0.0, k) * WetTexel, 0.0, 0.0));
				foot = min(foot, abs(MaterialOf(below) - WATER) < 0.5 ? k : 20.0);
			}
			float lump = 0.25 + 1.0 * Noise(p * 1.5 + which * 7.0) + 0.35 * (Noise(p * 5.0 + 3.0) - 0.5);
			float heave = (1.0 * breaks + 4.5 * force * lump) * smoothstep(0.0, 0.06, wash) * (1.0 - smoothstep(0.07, 0.40, wash));
			float wet = saturate((1.5 * breaks + 5.0 * force * lump - foot) / 2.0 + (grain - 0.5) * 0.8) * (1.0 - wash * 0.7);
			colour *= 1.0 - 0.30 * wet;
			colour = Foamed(colour, saturate((heave - foot) / 4.0 + 0.25 * step(foot, heave)) * 1.1, p, grain);
		}
	}
}
