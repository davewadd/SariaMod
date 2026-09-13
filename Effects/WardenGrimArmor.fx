sampler2D uImage0 : register(s0);
sampler2D uImage1 : register(s1);

float3 uColor;
float3 uSecondaryColor;
float uOpacity;
float uSaturation;
float uRotation;
float uTime;
float4 uSourceRect;
float2 uWorldPosition;
float uDirection;
float3 uLightSource;
float2 uImageSize0;
float2 uImageSize1;
float2 uTargetPosition;
float4 uLegacyArmorSourceRect;
float2 uLegacyArmorSheetSize;

float3 SampleGrimPalette(float3 sourceColor)
{
    float3 lookup = saturate(sourceColor) * 15.0;
    float3 lower = floor(lookup);
    float3 upper = min(lower + float3(1.0, 1.0, 1.0), float3(15.0, 15.0, 15.0));
    float3 blend = lookup - lower;

    float2 lowerSlice = float2(
        lower.z - floor(lower.z * 0.25) * 4.0,
        floor(lower.z * 0.25));
    float2 upperSlice = float2(
        upper.z - floor(upper.z * 0.25) * 4.0,
        floor(upper.z * 0.25));
    float2 lowerOrigin = (lowerSlice * 16.0 + 0.5) / 64.0;
    float2 upperOrigin = (upperSlice * 16.0 + 0.5) / 64.0;
    float2 lowerBase = lowerOrigin + float2(lower.x, lower.y) / 64.0;
    float2 upperBase = upperOrigin + float2(upper.x, upper.y) / 64.0;
    float2 xOffset = float2((upper.x - lower.x) / 64.0, 0.0);
    float2 yOffset = float2(0.0, (upper.y - lower.y) / 64.0);

    float3 lowerLeft = tex2D(uImage1, lowerBase).rgb;
    float3 lowerRight = tex2D(uImage1, lowerBase + xOffset).rgb;
    float3 lowerLeftUpper = tex2D(uImage1, lowerBase + yOffset).rgb;
    float3 lowerRightUpper = tex2D(uImage1, lowerBase + xOffset + yOffset).rgb;
    float3 upperLeft = tex2D(uImage1, upperBase).rgb;
    float3 upperRight = tex2D(uImage1, upperBase + xOffset).rgb;
    float3 upperLeftUpper = tex2D(uImage1, upperBase + yOffset).rgb;
    float3 upperRightUpper = tex2D(uImage1, upperBase + xOffset + yOffset).rgb;

    float3 lowerColor = lerp(
        lerp(lowerLeft, lowerRight, blend.x),
        lerp(lowerLeftUpper, lowerRightUpper, blend.x),
        blend.y);
    float3 upperColor = lerp(
        lerp(upperLeft, upperRight, blend.x),
        lerp(upperLeftUpper, upperRightUpper, blend.x),
        blend.y);
    return lerp(lowerColor, upperColor, blend.z);
}

float4 WardenGrimTexture(float4 vertexColor : COLOR0, float2 texCoord : TEXCOORD0) : COLOR0
{
    float4 source = tex2D(uImage0, texCoord);
    if (source.a <= 0.0)
        return source;

    float3 corrected = SampleGrimPalette(source.rgb);

    float4 outputColor = float4(corrected, source.a) * vertexColor;
    outputColor.rgb *= outputColor.a;
    return outputColor;
}

technique WardenGrimArmor
{
    pass WardenGrimTexture
    {
        PixelShader = compile ps_2_0 WardenGrimTexture();
    }
}
