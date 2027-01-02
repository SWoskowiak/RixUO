// Fades roofs and floors out over someone who goes indoors, and in again behind them (CutFadeRenderer): not each
// piece by itself, but the finished picture, with its light, snow and all, over the one after it. Only where
// one of the two shows what is hidden or shown again: the rest is never seen twice.

#include "WorldShading.fxh"

// s1 and s2 hold the client's hues, bound once for good. What the pixels are part of is in WorldNormalSampler (s7).
sampler ShownSampler : register(s0);   // keep: the picture last shown; fade: the one kept
sampler InfoSampler : register(s3);    // that picture's world positions; fade: those of the new one
sampler GlowSampler : register(s4);    // what glows in it, put over it
sampler KeptSampler : register(s5);    // keep: the picture kept before that, still fading

float HiddenFrom;   // the height from which things are hidden, or were
float HidesRoofs;   // over 0.5: and roofs at any height
float UseGlow;
float UseKept;
float Strength;     // of the picture kept, 0..1
float2 Move;        // from a place on this picture to the same place on the one kept
float2 Scale;

// Who was in the picture last shown: x, y (as InfoSampler has them) and z of their feet, and over 0.5 whether there is anyone.
#define PEOPLE 8
float4 People[PEOPLE];
float2 Aside;       // how far to go to the side at once to look for what is behind them
#define ASIDE 24

struct QUAD
{
	float4 Position : POSITION0;
	float2 Uv       : TEXCOORD0;
};

QUAD QuadVertexShader(QUAD IN)
{
	return IN;
}

float Hides(float2 uv)
{
	float4 info = tex2Dlod(InfoSampler, float4(uv, 0.0, 0.0));
	float4 surface = tex2Dlod(WorldNormalSampler, float4(uv, 0.0, 0.0));
	float high = step(HiddenFrom - 0.25, info.z);
	float roof = HidesRoofs > 0.5 && IsRoof(surface) ? 1.0 : 0.0;

	return step(0.5, info.a) * max(high, roof);
}

float Inside(float2 uv)
{
	return all(abs(uv - 0.5) <= 0.5) ? 1.0 : 0.0;
}

// Whether someone is at uv. All of them stands over one place, their feet.
bool IsSomeone(float2 uv)
{
	float4 info = tex2Dlod(InfoSampler, float4(uv, 0.0, 0.0));
	float found = 0.0;

	[unroll]
	for (int i = 0; i < PEOPLE; i++)
	{
		float2 off = abs(info.xy - People[i].xy);
		float up = info.z - People[i].z;
		found += max(off.x, off.y) < 0.045 && up > -0.5 && up < 40.0 ? People[i].w : 0.0;
	}

	return found > 0.5 && info.a > 0.5;
}

float3 Shown(float2 uv)
{
	return tex2Dlod(ShownSampler, float4(uv, 0.0, 0.0)).rgb + tex2Dlod(GlowSampler, float4(uv, 0.0, 0.0)).rgb * UseGlow;
}

// The picture as it was shown, and in its alpha where it is to fade. Without people: they go on while it fades, and would leave
// another of them standing there. What is to both sides of them takes their place.
float4 KeepPixelShader(QUAD IN) : COLOR0
{
	float3 shown = Shown(IN.Uv);

	[branch]
	if (IsSomeone(IN.Uv))
	{
		float2 left = IN.Uv, right = IN.Uv;
		float lefts = 0.0, rights = 0.0;

		[loop]
		for (int i = 0; i < ASIDE && IsSomeone(left); i++)
		{
			left -= Aside;
			lefts += 1.0;
		}

		[loop]
		for (int j = 0; j < ASIDE && IsSomeone(right); j++)
		{
			right += Aside;
			rights += 1.0;
		}

		shown = lerp(Shown(left), Shown(right), lefts / max(lefts + rights, 1.0));
	}

	float2 before = IN.Uv * Scale + Move;
	float fading = tex2Dlod(KeptSampler, float4(before, 0.0, 0.0)).a * Inside(before) * UseKept;

	return float4(saturate(shown), max(Hides(IN.Uv), fading));
}

float4 FadePixelShader(QUAD IN) : COLOR0
{
	float2 before = IN.Uv * Scale + Move;
	float4 kept = tex2Dlod(ShownSampler, float4(before, 0.0, 0.0));
	float share = Strength * max(kept.a, Hides(IN.Uv)) * Inside(before);

	return float4(kept.rgb * share, share);
}

float4 GlowPixelShader(QUAD IN) : COLOR0
{
	return float4(tex2Dlod(GlowSampler, float4(IN.Uv, 0.0, 0.0)).rgb, 0.0);
}

technique KeepTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 QuadVertexShader();
		PixelShader = compile ps_3_0 KeepPixelShader();
	}
}

technique FadeTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 QuadVertexShader();
		PixelShader = compile ps_3_0 FadePixelShader();
	}
}

technique GlowTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 QuadVertexShader();
		PixelShader = compile ps_3_0 GlowPixelShader();
	}
}