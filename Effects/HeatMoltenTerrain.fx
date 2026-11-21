// The molten heat glow drawn by the graphics card (Tiles/TileGlow/HeatMoltenTerrain.Gpu.cs).
// The CPU used to work out nine colors per heated tile on every other frame. Here the
// tiles' quads are made once per heat publish (every 8 ticks), the heat itself is a
// small texture with one texel per 8 pixels, and every color is worked out per pixel
// from the same palette (a lookup texture filled from the C# palette functions) and
// the same wave formulas as HeatMoltenTerrain.Palette.cs.

float4x4 MatrixTransform;   // world pixels to clip space
float2 CoverageOrigin;      // world pixel of coverage texel (0, 0)
float2 CoverageTexel;       // 1 / coverage texture size
float CoverageStep = 0.125; // texels per world pixel: 1/8 for one per 8 px corner, 1/16 for one per tile
float Blend;                // previous to current heat, as HeatVisualBlend
float Tick;
float3 HighlightRed;

sampler2D TileSampler : register(s0);
sampler2D CoverageSampler : register(s1);
sampler2D PaletteSampler : register(s2);

struct MoltenInput
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TextureCoordinate : TEXCOORD0;
};

struct MoltenOutput
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TextureCoordinate : TEXCOORD0;
    float2 World : TEXCOORD1;
};

MoltenOutput MoltenVertex(MoltenInput input)
{
    MoltenOutput output;
    output.Position = mul(float4(input.Position.xy, 0.0, 1.0), MatrixTransform);
    output.Color = input.Color;
    output.TextureCoordinate = input.TextureCoordinate;
    output.World = input.Position.xy;
    return output;
}

float Coverage(float2 world)
{
    float2 uv = ((world - CoverageOrigin) * CoverageStep + 0.5) * CoverageTexel;
    float2 heat = tex2D(CoverageSampler, uv).rg;
    return saturate(lerp(heat.r, heat.g, Blend));
}

// Rows: 0 foundation, 1 relief (alpha: hot), 2 emission color (alpha: melt).
float4 Palette(float coverage, float row)
{
    return tex2D(PaletteSampler, float2(coverage * (255.0 / 256.0) + 0.5 / 256.0, (row + 0.5) * 0.25));
}

// PsychicFieldTileVisuals.Pink, turned by the vertex color's red channel.
float3 PinkTurn(float3 color, float amount)
{
    float3 pink = float3(color.r, min(1.0, color.g * 0.45 + color.r * 0.22), min(1.0, color.b + color.r * 0.66));
    return lerp(color, pink, amount);
}

// The molten foundation at this coverage and world pixel, before any pink turn.
float4 MoltenFoundation(float coverage, float2 world)
{
    float4 foundation = Palette(coverage, 0.0);
    float hot = Palette(coverage, 1.0).a;
    float4 emission = Palette(coverage, 2.0);
    float x = world.x, y = world.y;
    float pulse = 0.94 + sin(Tick * 0.035 + x * 0.009 + y * 0.007) * 0.06;
    float3 fill = emission.rgb * ((0.08 + hot * 0.22) * coverage * pulse);
    float flow = sin(x * 0.055 + sin(y * 0.043 + Tick * 0.018) * 1.7 + Tick * 0.022);
    float crest = saturate((flow - 0.70) / 0.30);
    float3 highlight = HighlightRed * (0.075 * emission.a * crest * crest * coverage);
    return float4(min(foundation.rgb + fill + highlight, 1.0), foundation.a);
}

float4 FoundationPixel(MoltenOutput input) : COLOR0
{
    float4 foundation = MoltenFoundation(Coverage(input.World), input.World);
    return float4(PinkTurn(foundation.rgb, input.Color.r), foundation.a);
}

// The tile's own pixels add red light; zero alpha leaves what is under them.
float4 ReliefPixel(MoltenOutput input) : COLOR0
{
    float3 relief = PinkTurn(Palette(Coverage(input.World), 1.0).rgb, input.Color.r);
    return tex2D(TileSampler, input.TextureCoordinate) * float4(relief, 0.0);
}

// A buried heated tile drawn in Terraria's place: its texture times its light.
float4 NativePixel(MoltenOutput input) : COLOR0
{
    return tex2D(TileSampler, input.TextureCoordinate) * input.Color;
}

// The psychic tile surface (Tiles/TileGlow/PsychicFieldTileVisuals.Gpu.cs): the same
// molten material, its coverage carried by each quad's corners (a tile's own coverage,
// scaled where fire or ice takes it over), turned fully pink and drawn at 78%.
static const float PsychicScale = 0.78;

struct PsychicInput
{
    float4 Position : POSITION0;
    float2 TextureCoordinate : TEXCOORD0;
    float Coverage : TEXCOORD1;
};

struct PsychicOutput
{
    float4 Position : POSITION0;
    float2 TextureCoordinate : TEXCOORD0;
    float2 World : TEXCOORD1;
    float Coverage : TEXCOORD2;
};

PsychicOutput PsychicVertex(PsychicInput input)
{
    PsychicOutput output;
    output.Position = mul(float4(input.Position.xy, 0.0, 1.0), MatrixTransform);
    output.TextureCoordinate = input.TextureCoordinate;
    output.World = input.Position.xy;
    output.Coverage = input.Coverage;
    return output;
}

// The foundation and, on top, the tile's own pixels lit by the relief color. The
// relief has no alpha, so it adds to the foundation exactly as its own pass after it
// did; a tile with no texture is drawn with a transparent one.
float4 PsychicPixel(PsychicOutput input) : COLOR0
{
    float coverage = saturate(input.Coverage);
    float4 foundation = MoltenFoundation(coverage, input.World);
    float3 relief = PinkTurn(Palette(coverage, 1.0).rgb, 1.0) * PsychicScale;
    float4 tile = tex2D(TileSampler, input.TextureCoordinate);
    return float4(PinkTurn(foundation.rgb, 1.0), foundation.a) * PsychicScale + float4(tile.rgb * relief, 0.0);
}

technique HeatMoltenTerrain
{
    pass Foundation
    {
        VertexShader = compile vs_3_0 MoltenVertex();
        PixelShader = compile ps_3_0 FoundationPixel();
    }
    pass Relief
    {
        VertexShader = compile vs_3_0 MoltenVertex();
        PixelShader = compile ps_3_0 ReliefPixel();
    }
    pass Native
    {
        VertexShader = compile vs_3_0 MoltenVertex();
        PixelShader = compile ps_3_0 NativePixel();
    }
    pass Psychic
    {
        VertexShader = compile vs_3_0 PsychicVertex();
        PixelShader = compile ps_3_0 PsychicPixel();
    }
}
