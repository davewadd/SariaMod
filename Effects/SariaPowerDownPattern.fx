sampler2D SpriteSampler : register(s0);
sampler2D PatternSampler : register(s1);

float PatternFrameOffset;
float PatternFrameScale;
float4 PatternTint;

float4 SariaPowerDownPatternPixel(float2 texCoord : TEXCOORD0, float4 vertexColor : COLOR0) : COLOR0
{
    float4 source = tex2D(SpriteSampler, texCoord);
    float2 patternCoord = texCoord;
    patternCoord.y = patternCoord.y * PatternFrameScale + PatternFrameOffset;
    float4 pattern = tex2D(PatternSampler, patternCoord);

    float4 outputColor = pattern * PatternTint * vertexColor;
    outputColor.a *= source.a;
    outputColor.rgb *= outputColor.a;
    return outputColor;
}

technique SariaPowerDownPattern
{
    pass Pass0
    {
        PixelShader = compile ps_2_0 SariaPowerDownPatternPixel();
    }
}
