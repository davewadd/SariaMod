// The frost on terrain drawn by the graphics card (Tiles/TileGlow/IceTileSpriteRenderer.Gpu.cs).
// The CPU used to blend every frosted tile's nine opacities between the last two frost
// pictures and submit its quads on every frame. Here the quads are made once per frost
// picture (every 6 ticks) with both pictures' opacities at each corner, and the blend
// between them happens here.

float4x4 MatrixTransform;   // world pixels to clip space
float Blend;                // previous to current frost picture, as TileGlowManager.VisualFrameBlend

sampler2D FrostSampler : register(s0);

struct FrostInput
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;              // the frost tint: white, or turned toward pink under psychic
    float2 TextureCoordinate : TEXCOORD0;
    float2 Opacity : TEXCOORD1;         // this corner's opacity in the previous and current picture
};

struct FrostOutput
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TextureCoordinate : TEXCOORD0;
};

FrostOutput FrostVertex(FrostInput input)
{
    FrostOutput output;
    output.Position = mul(float4(input.Position.xy, 0.0, 1.0), MatrixTransform);
    output.Color = input.Color * lerp(input.Opacity.x, input.Opacity.y, Blend);
    output.TextureCoordinate = input.TextureCoordinate;
    return output;
}

// The frost material atlas times the tint and opacity, as the tile batch drew it.
float4 FrostPixel(FrostOutput input) : COLOR0
{
    return tex2D(FrostSampler, input.TextureCoordinate) * input.Color;
}

technique IceFrostTerrain
{
    pass Frost
    {
        VertexShader = compile vs_3_0 FrostVertex();
        PixelShader = compile ps_3_0 FrostPixel();
    }
}
