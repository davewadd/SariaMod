float4x4 MatrixTransform;
float2 AtlasSize;
float4 BlueRingBounds;
sampler2D SpriteSampler : register(s0);

struct PsychicVertex
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 Local : TEXCOORD0;
    float4 Bounds : TEXCOORD1;
    float4 Parameters : TEXCOORD2;
    float2 Blur : TEXCOORD3;
};

PsychicVertex PsychicVertexShader(PsychicVertex input)
{
    input.Position = mul(input.Position, MatrixTransform);
    return input;
}

float4 SampleShape(float2 local, float4 bounds, float4 parameters, uniform bool exactCoverage)
{
    float inside = step(0, local.x) * step(0, local.y) * step(local.x, 1) * step(local.y, 1);
    // The specialized SM3 program must keep coverage exactly zero or one.
    if (exactCoverage) inside = all(local >= 0) && all(local <= 1) ? 1.0 : 0.0;
    float4 sample = tex2D(SpriteSampler, bounds.xy + saturate(local) * bounds.zw);
    float value = max(sample.r, max(sample.g, sample.b));
    sample.rgb = lerp(value.xxx, sample.rgb, parameters.w);
    float2 p = (local - 0.5) * bounds.zw * AtlasSize;
    if (parameters.x > 1.5)
    {
        float coordinate = p.x * cos(parameters.y * 0.22) + p.y * sin(parameters.y * 0.22);
        float left = smoothstep(0, 1, saturate((11 - coordinate) / 22));
        float4 blue = tex2D(SpriteSampler, BlueRingBounds.xy + saturate(local) * BlueRingBounds.zw);
        float blueValue = max(blue.r, max(blue.g, blue.b));
        sample = float4(lerp(blueValue * float3(65, 85, 255) / 255,
                            value * float3(255, 40, 222) / 255, left), lerp(blue.a, sample.a, left));
        float wave = sin(atan2(p.y, p.x) * 2 - parameters.y * 0.64);
        sample *= 0.35 + 0.65 * wave * wave;
    }
    else if (parameters.x > 0.5)
    {
        float inner = smoothstep(0, 1, saturate((25 - length(p)) / 9));
        sample *= 1 - inner * parameters.y;
    }
    return sample * inside;
}

float4 PsychicPixelShaderCore(PsychicVertex input, uniform bool exactCoverage)
{
    if (input.Parameters.x > 3.5)
    {
        // One traveling wave in the eruption, not a posterization of the scene.
        float2 p = (input.Local - 0.5) * 88.0 / 27.0;
        float2 grain = floor(p * 35.0) / 35.0;
        float bend = sin(grain.x * 11.0 + grain.y * 7.0) * sin(grain.y * 14.0 - grain.x * 5.0) * 0.055;
        bend += sin(grain.x * 27.0 - grain.y * 19.0) * 0.022;
        float distance = length(p) + bend - lerp(0.06, 1.28, input.Parameters.y);
        float aa = max(fwidth(distance) * 0.65, 0.007);
        float coverage = smoothstep(-0.32 - aa, -0.32 + aa, distance)
            * (1.0 - smoothstep(0.055 - aa, 0.055 + aa, distance));
        float4 shape = tex2D(SpriteSampler, input.Bounds.xy + saturate(input.Local) * input.Bounds.zw);
        float opacity = coverage * shape.a * input.Color.a;
        float3 pink = float3(229, 177, 214) / 255.0;
        float3 violetPink = float3(190, 126, 185) / 255.0;
        float3 white = float3(255, 246, 250) / 255.0;
        float3 color = lerp(pink, white, smoothstep(-0.24 - aa, -0.24 + aa, distance));
        color = lerp(color, violetPink, smoothstep(-0.14 - aa, -0.14 + aa, distance));
        color = lerp(color, white, smoothstep(-0.045 - aa, -0.045 + aa, distance));
        return float4(color * opacity, opacity);
    }
    if (input.Parameters.x > 2.5)
        return float4(input.Color.rgb * input.Color.a * input.Parameters.z, 0);
    float4 sample;
    if (input.Blur.x > 0)
    {
        // The soft halo uses the same masked artwork, so clearing the center
        // and blending the colored halves also affect their glow.
        float2 d = input.Blur * 1.5;
        sample = SampleShape(input.Local, input.Bounds, input.Parameters, exactCoverage) * 0.25;
        sample += SampleShape(input.Local + float2(d.x, 0), input.Bounds, input.Parameters, exactCoverage) * 0.125;
        sample += SampleShape(input.Local - float2(d.x, 0), input.Bounds, input.Parameters, exactCoverage) * 0.125;
        sample += SampleShape(input.Local + float2(0, d.y), input.Bounds, input.Parameters, exactCoverage) * 0.125;
        sample += SampleShape(input.Local - float2(0, d.y), input.Bounds, input.Parameters, exactCoverage) * 0.125;
        sample += SampleShape(input.Local + d, input.Bounds, input.Parameters, exactCoverage) * 0.0625;
        sample += SampleShape(input.Local - d, input.Bounds, input.Parameters, exactCoverage) * 0.0625;
        sample += SampleShape(input.Local + float2(d.x, -d.y), input.Bounds, input.Parameters, exactCoverage) * 0.0625;
        sample += SampleShape(input.Local + float2(-d.x, d.y), input.Bounds, input.Parameters, exactCoverage) * 0.0625;
    }
    else sample = SampleShape(input.Local, input.Bounds, input.Parameters, exactCoverage);
    return float4(sample.rgb * input.Color.rgb * input.Color.a * input.Parameters.z, sample.a * input.Color.a);
}

float4 PsychicPixelShader(PsychicVertex input) : COLOR0
{
    return PsychicPixelShaderCore(input, false);
}

technique PsychicSprites
{
    pass Pass0
    {
        VertexShader = compile vs_3_0 PsychicVertexShader();
        PixelShader = compile ps_3_0 PsychicPixelShader();
    }
}

float4 PsychicUnblurredPixelShader(PsychicVertex input) : COLOR0
{
    input.Blur = float2(0, 0);
    return PsychicPixelShaderCore(input, true);
}

technique PsychicUnblurredSprites
{
    pass Pass0
    {
        VertexShader = compile vs_3_0 PsychicVertexShader();
        PixelShader = compile ps_3_0 PsychicUnblurredPixelShader();
    }
}
