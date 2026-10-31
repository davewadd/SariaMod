// =============================================================================
// LocatorTails.fx - psychic pellet tails drawn by the graphics card.
// Compiled by Tools/Assets/BuildLocatorTails.ps1 into Effects/LocatorTails.xnb.
// Used by Items/Strange/LocatorTrailRenderer.GpuTails.cs (DEBUG aggressive mode).
//
// The CPU tail is 9 vertices per sample point, one per colour band, each with
// its own colour. Here the CPU sends only the two outer edges of the tail per
// sample point, and the pixel shader rebuilds the 9-band colour pattern for
// every pixel from how far that pixel is from the tail's centre line.
// =============================================================================

// ---- Parameters: values C# sets on the effect before drawing ----------------

// Turns a vertex's screen position into the -1..1 "clip space" the graphics
// card draws in. C# sets it to (game view matrix) x (orthographic projection),
// exactly what the old BasicEffect computed from World and Projection.
float4x4 MatrixTransform;

// The tail is symmetric, so only the centre band and the four bands on one
// side are needed. Each colour already includes its band strength (rgb), the
// same numbers as LocatorTrailRenderer's band colours x band strengths.
float4 BandColors[5];

// Distance of bands 1..4 from the centre line, in the same units as the CPU
// band offsets (2.4, 6, 14, 24). BandEdges.w is the tail's half width.
float4 BandEdges;

// ---- Vertex data ------------------------------------------------------------
// The "semantics" after the colons tell the graphics card which part of the
// C# vertex (VertexPositionColorTexture) goes where.
struct TailVertex
{
    float4 Position : POSITION0; // edge of the tail, in screen pixels
    float4 Color : COLOR0;       // r = how strong this part of the tail is (fade x opacity)
    float2 Across : TEXCOORD0;   // x = -1 on one edge, +1 on the other
};

// What the vertex shader hands to the pixel shader. The graphics card blends
// these values smoothly between the vertices of each triangle, so a pixel
// halfway across the tail receives Across.x = 0.
struct TailPixel
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 Across : TEXCOORD0;
};

// ---- Vertex shader: runs once per vertex --------------------------------------
TailPixel TailVertexShader(TailVertex input)
{
    TailPixel output;
    output.Position = mul(input.Position, MatrixTransform);
    output.Color = input.Color;
    output.Across = input.Across;
    return output;
}

// ---- Pixel shader: runs once per pixel the tail covers ------------------------
// The CPU tail's colour changes in straight lines between bands (the graphics
// card blends vertex colours linearly). Adding one straight-line step per band,
// each clamped with saturate() to 0..1, gives exactly that shape with no ifs.
float4 TailPixelShader(TailPixel input) : COLOR0
{
    float d = abs(input.Across.x) * BandEdges.w; // distance from the centre line
    float3 colour = BandColors[0].rgb;
    colour += (BandColors[1].rgb - BandColors[0].rgb) * saturate(d / BandEdges.x);
    colour += (BandColors[2].rgb - BandColors[1].rgb) * saturate((d - BandEdges.x) / (BandEdges.y - BandEdges.x));
    colour += (BandColors[3].rgb - BandColors[2].rgb) * saturate((d - BandEdges.y) / (BandEdges.z - BandEdges.y));
    colour += (BandColors[4].rgb - BandColors[3].rgb) * saturate((d - BandEdges.z) / (BandEdges.w - BandEdges.z));
    // Alpha 0 with premultiplied AlphaBlend adds the colour on top, like the
    // CPU tail's band colours (which all have alpha 0).
    return float4(colour * input.Color.r, 0);
}

// ---- Technique: which shaders to use, and for which shader model ----------------
technique LocatorTails
{
    pass Tail
    {
        VertexShader = compile vs_2_0 TailVertexShader();
        PixelShader = compile ps_2_0 TailPixelShader();
    }
}
