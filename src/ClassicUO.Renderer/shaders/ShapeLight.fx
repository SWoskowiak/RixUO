// Shape lighting: shades a round sprite (a keg, a barrel) by the lights around it.
//
// Drawn over the sprite after the world, at the sprite's own depth, testing but not writing
// depth, so only the sprite's own visible pixels are touched. The blend multiplies the world by
// twice the output (destination * source * 2), so 0.5 leaves a pixel unchanged.
//
// The normal map holds, per texel, the surface normal in rgb (x right, y towards the viewer,
// z up) and the height above the sprite's base, plus one, in alpha (0 = empty).
//
// Lights are given relative to the sprite's base in the same frame, in screen pixels:
// x right, y towards the viewer on the ground, z up (one z is 4 pixels).

#define MAX_LIGHTS 8

float4x4 MatrixTransform;

// x, y, z: light position relative to the base; w: radius in pixels.
float4 LightPos[MAX_LIGHTS];
// x: intensity (0 for an unused slot).
float4 LightPower[MAX_LIGHTS];

// x: ambient light level, y: shadow brightness, z: highlight brightness, w: bands (0 = smooth).
float4 Shading;

sampler NormalSampler : register(s0);

struct VS_INPUT
{
	float3 Position : POSITION0;   // draw space x, y and depth
	float2 TexCoord : TEXCOORD0;
	float2 Local    : TEXCOORD1;   // x: pixels right of the base
};

struct PS_INPUT
{
	float4 Position : POSITION0;
	float2 TexCoord : TEXCOORD0;
	float2 Local    : TEXCOORD1;
};

PS_INPUT VertexShaderFunction(VS_INPUT IN)
{
	PS_INPUT OUT;
	OUT.Position = mul(float4(IN.Position, 1.0), MatrixTransform);
	OUT.TexCoord = IN.TexCoord;
	OUT.Local = IN.Local;

	return OUT;
}

float Band(float t)
{
	float bands = Shading.w;

	if (bands >= 2.0)
	{
		t = min(floor(t * bands), bands - 1.0) / (bands - 1.0);
	}

	return t;
}

float4 PixelShaderFunction(PS_INPUT IN) : COLOR0
{
	float4 texel = tex2D(NormalSampler, IN.TexCoord);
	clip(texel.a - 0.5 / 255.0);

	float3 normal = normalize(texel.rgb * 2.0 - 1.0);
	float height = texel.a * 255.0 - 1.0;
	float3 p = float3(IN.Local.x, 0.0, height);

	float lit = Shading.x;
	float shaded = Shading.x;

	[unroll]
	for (int i = 0; i < MAX_LIGHTS; i++)
	{
		float3 toLight = LightPos[i].xyz - p;
		float d = length(toLight.xy) / max(LightPos[i].w, 1.0);
		float falloff = saturate(1.0 - d);
		float power = LightPower[i].x * falloff;

		float facing = dot(normal, normalize(toLight + float3(0.0, 0.0, 0.001)));
		float brightness = lerp(Shading.y, Shading.z, Band(saturate(facing * 0.5 + 0.5)));

		lit += power;
		shaded += power * brightness;
	}

	float f = shaded / max(lit, 0.0001);

	return float4(f * 0.5, f * 0.5, f * 0.5, 1.0);
}

technique ShapeLightTechnique
{
	pass p0
	{
		VertexShader = compile vs_3_0 VertexShaderFunction();
		PixelShader = compile ps_3_0 PixelShaderFunction();
	}
}
