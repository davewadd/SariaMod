float4x4 MatrixTransform;
sampler2D SpriteSampler : register(s0);

struct SpriteInput
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TextureCoordinate : TEXCOORD0;
};

struct SpriteOutput
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TextureCoordinate : TEXCOORD0;
    float Frost : TEXCOORD1;
    float2 FrostPosition : TEXCOORD2;
};

SpriteOutput FrostVertex(SpriteInput input)
{
    SpriteOutput output;
    // Original depths are 0..1, frost retains its existing -depth/-2 tags,
    // heat occupies -3-depth and psychic -5-depth. Restore depth before native
    // projection.
    output.Frost = input.Position.z <= -4.5 ? 3.0 : (input.Position.z <= -3.0 ? 2.0 : (input.Position.z < 0.0 ? 1.0 : 0.0));
    if (output.Frost > 2.5)
        input.Position.z = -input.Position.z - 5.0;
    else if (output.Frost > 1.5)
        input.Position.z = -input.Position.z - 3.0;
    else if (output.Frost > 0.0)
        input.Position.z = input.Position.z == -2.0 ? 0.0 : -input.Position.z;
    output.Position = mul(input.Position, MatrixTransform);
    output.Color = input.Color;
    output.TextureCoordinate = input.TextureCoordinate;
    output.FrostPosition = input.Position.xy;
    return output;
}

float4 FrostPixel(SpriteOutput input) : COLOR0
{
    float4 source = tex2D(SpriteSampler, input.TextureCoordinate);
    float4 original = source * input.Color;
    // Position gradients remove view zoom/rotation without a camera offset.
    // The tag is constant across each sprite primitive (and its helper pixels),
    // so the compiler may safely sink these into the uniform frost-only branch.
    float2 px = ddx(input.FrostPosition), py = ddy(input.FrostPosition);
    float2 ux = ddx(input.TextureCoordinate), uy = ddy(input.TextureCoordinate);
    // Every vertex of a command has the same tag. Ordinary sprites bypass the
    // crystal work while retaining the native texture-times-color result.
    [branch] if (input.Frost < 0.5) return original;
    float determinant = px.x * py.y - px.y * py.x;
    float inverse = (determinant < 0.0 ? -1.0 : 1.0) / max(abs(determinant), 0.000001);
    float2 uvPerX = (ux * py.y - uy * px.y) * inverse;
    float2 uvPerY = (uy * px.x - ux * py.x) * inverse;
    float2 units = rsqrt(max(uvPerX * uvPerX + uvPerY * uvPerY, 0.000000000001));
    // Texture-anchored grain follows the native UVs, including flipped/animated
    // artwork. Its scale is two world pixels, independent of atlas size or zoom.
    float2 p = floor(input.TextureCoordinate * units * 0.5);
    float grain = frac(frac(dot(p, float2(0.06711056, 0.00583715))) * 52.9829189);
    [branch] if (input.Frost > 1.5)
    {
        // Crimson pigment keeps dark engraved artwork dark. Tiny orange flecks
        // follow the source UVs instead of filling the surrounding tile square.
        float heatLuminance = dot(source.rgb, float3(0.2126, 0.7152, 0.0722));
        float heatRelief = saturate(heatLuminance / max(source.a, 0.001));
        float ember = (grain > 0.965) * (heatRelief > 0.16);
        float3 crimson = float3(0.30, 0.025, 0.035) + float3(0.56, 0.12, 0.025) * heatRelief
            + float3(0.06, 0.018, 0.008) * (grain - 0.5);
        float3 hot = lerp(crimson, float3(0.99, 0.32 + 0.12 * heatRelief, 0.025), ember);
        float coverage = lerp(0.58 + grain * 0.14, 0.84, ember);
        float3 emission = max(source.rgb - source.a, 0.0) * float3(1.0, 0.32, 0.08);
        [branch] if (input.Frost > 2.5)
        {
            // The psychic tile surface is the molten material through this same
            // color map, scaled by 0.78 (PsychicFieldTileVisuals.Pink, DrawMaterial).
            float3 pink = saturate(float3(hot.r, hot.g * 0.45 + hot.r * 0.22, hot.b + hot.r * 0.66));
            float3 pinkEmission = saturate(float3(emission.r, emission.g * 0.45 + emission.r * 0.22, emission.b + emission.r * 0.66));
            return float4(pink * source.a * coverage + pinkEmission, source.a * coverage) * 0.78 * input.Color;
        }
        // A heat coat is white times its strength. DEBUG (2026-11-20): one under
        // psychic carries its pink turn as blue below alpha (IceObjectSpriteRenderer.ThermalCoat),
        // so it needs no second, psychic coat. At no turn this is the same as before.
        float turn = saturate(1.0 - input.Color.b / max(input.Color.a, 0.001));
        float4 heat = float4(hot * source.a * coverage + emission, source.a * coverage);
        heat.rgb = lerp(heat.rgb, saturate(float3(heat.r, heat.g * 0.45 + heat.r * 0.22, heat.b + heat.r * 0.66)), turn);
        return heat * input.Color.a;
    }
    float facet = (frac((p.x + p.y * 2.0) / 16.0) < 0.0625)
        * (frac((floor(p.x / 8.0) + floor(p.y / 8.0)) / 2.0) < 0.5);
    float branch = (frac((p.x * 2.0 - p.y) / 16.0) < 0.0625)
        * (frac((p.x + p.y) / 8.0) < 0.375);
    float crystal = max(facet, branch);
    float luminance = dot(source.rgb, float3(0.2126, 0.7152, 0.0722));
    float relief = saturate(luminance / max(source.a, 0.001));
    float3 blue = float3(0.23, 0.49, 0.77) + float3(0.43, 0.34, 0.20) * relief
        + float3(0.08, 0.05, 0.025) * (grain - 0.5);
    float3 ice = lerp(blue, float3(0.88, 0.96, 1.0), crystal);
    float coverage = lerp(0.64 + grain * 0.20, 0.96, crystal);
    // Preserve premultiplication/holes and visible zero-alpha texture emission.
    float3 emission = max(source.rgb - source.a, 0.0) * float3(0.45, 0.75, 1.0);
    float4 coating = float4(ice * source.a * coverage + emission, source.a * coverage) * input.Color;
    return coating;
}

technique IceObjectFrost
{
    pass Frost
    {
        VertexShader = compile vs_3_0 FrostVertex();
        PixelShader = compile ps_3_0 FrostPixel();
    }
}
