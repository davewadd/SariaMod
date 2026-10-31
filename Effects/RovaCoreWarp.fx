float4x4 MatrixTransform;
float2 TextureSize;
float FlowTime;
sampler2D SpriteSampler : register(s0);

struct SpriteVertex
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TextureCoordinate : TEXCOORD0;
};

SpriteVertex WarpVertex(SpriteVertex input)
{
    input.Position = mul(input.Position, MatrixTransform);
    return input;
}

float4 WarpPixel(SpriteVertex input) : COLOR0
{
    float2 local = (input.TextureCoordinate - 0.5) * TextureSize;
    // Slow overlapping waves bend the silhouette by at most two source pixels.
    float2 bend = float2(
        sin(local.y * 0.13 + FlowTime) + 0.45 * sin(local.y * 0.23 - FlowTime * 0.7),
        sin(local.x * 0.14 - FlowTime * 0.85) + 0.45 * sin(local.x * 0.21 + FlowTime));
    float edgeWeight = smoothstep(0.35, 0.78, length(local / (TextureSize * 0.5)));
    float2 uv = input.TextureCoordinate + bend * (1.35 * edgeWeight) / TextureSize;
    return tex2D(SpriteSampler, uv) * input.Color;
}

technique RovaCoreWarp
{
    pass Pass0
    {
        VertexShader = compile vs_3_0 WarpVertex();
        PixelShader = compile ps_3_0 WarpPixel();
    }
}
