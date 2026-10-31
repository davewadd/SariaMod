float4x4 MatrixTransform;
float2 BeamOrigin;
float2 BeamDirection;
float FlowTime;
float2 TextureSize;
float BodyWidth;
float BodyEnd;
float FadeConnector;
float3 Opacities;
float2 Shimmer0;
float2 Shimmer1;
float2 Shimmer2;
float2 Shimmer3;
sampler2D SpriteSampler : register(s0);

struct SpriteVertex
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TextureCoordinate : TEXCOORD0;
    float2 BeamPosition : TEXCOORD1;
};

SpriteVertex HeatVertex(SpriteVertex input)
{
    input.BeamPosition = input.Position.xy;
    input.Position = mul(input.Position, MatrixTransform);
    return input;
}

float4 SampleLayer(float along, float across, float width, float warp, float phase)
{
    float transverse = across / (BodyWidth * width);
    float wave = sin(along * 0.085 - phase + transverse * 2.0)
        + 0.45 * sin(along * 0.17 + phase * 0.8 - transverse * 3.0);
    float x = 0.5 + transverse + wave * (0.07 * smoothstep(0.18, 0.45, abs(transverse))) * warp;
    float2 uv = float2(x, frac(along / TextureSize.y));
    float edge = warp > 0.5 ? saturate((0.5 - abs(x - 0.5)) * 18.0) : step(0.0, x) * (1.0 - step(1.0, x));
    uv = warp > 0.5 ? uv : (floor(uv * TextureSize) + 0.5) / TextureSize;
    return tex2D(SpriteSampler, uv) * edge;
}

float3 FlameSample(float along, float across, float width, float warp, float phase, float2 offset)
{
    float4 color = SampleLayer(along - offset.x, across - offset.y, width, warp, phase);
    float flame = step(180.0 / 255.0, color.r) * step(95.0 / 255.0, color.g)
        * step(color.g, color.r) * (1.0 - step(color.g, color.b));
    return color.rgb * flame * float3(120, 80, 30) / 1020.0;
}

float4 Layer(float along, float across, float width, float warp, float phase, float opacity)
{
    float4 color = SampleLayer(along, across, width, warp, phase);
    color.rgb += FlameSample(along, across, width, warp, phase, Shimmer0)
        + FlameSample(along, across, width, warp, phase, Shimmer1)
        + FlameSample(along, across, width, warp, phase, Shimmer2)
        + FlameSample(along, across, width, warp, phase, Shimmer3);
    float fade = saturate((BodyEnd - floor(along) - 0.5) / 24.0);
    fade = lerp(1.0, fade * fade * (3.0 - 2.0 * fade), FadeConnector);
    return color * (opacity * fade);
}

float4 HeatPixel(SpriteVertex input) : COLOR0
{
    float2 delta = input.BeamPosition - BeamOrigin;
    float along = dot(delta, BeamDirection);
    float across = dot(delta, float2(BeamDirection.y, -BeamDirection.x));
    float4 outer = Layer(along, across, 2.65, 1.0, FlowTime * 0.73 + 1.3, Opacities.z);
    float4 heat = Layer(along, across, 1.7, 1.0, FlowTime, Opacities.y);
    float4 main = Layer(along, across, 1.0, 0.0, 0.0, Opacities.x);
    float4 background = heat + outer * (1.0 - heat.a);
    return main + background * (1.0 - main.a);
}

technique RovaBeamHeatWarp
{
    pass Pass0
    {
        VertexShader = compile vs_3_0 HeatVertex();
        PixelShader = compile ps_3_0 HeatPixel();
    }
}
