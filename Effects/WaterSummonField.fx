float4x4 MatrixTransform;
float FieldRadius;
float FlowTime;
float Foreground;
float4 WaterFrame;
float4 WaterEdgeFrame;
float4 SurfaceRipples[8];
float4 AccentPositions[4];
float4 AccentColors[4];
float InnerAuroraIntensity;
float BodyFrame;
texture WaterTexture;
texture BodyTexture;
texture OverlapTexture;
float4 OverlapUv;
float HasOverlap;
sampler2D CausticSampler : register(s0);
sampler2D WaterSampler : register(s1) = sampler_state
{
    Texture = <WaterTexture>;
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = None;
    AddressU = Clamp;
    AddressV = Clamp;
};
sampler2D BodySampler : register(s2) = sampler_state
{
    Texture = <BodyTexture>;
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = None;
    AddressU = Clamp;
    AddressV = Clamp;
};
sampler2D WaterEdgeSampler : register(s3) = sampler_state
{
    Texture = <WaterTexture>;
    MinFilter = Point;
    MagFilter = Point;
    MipFilter = None;
    AddressU = Clamp;
    AddressV = Clamp;
};
sampler2D OverlapSampler : register(s4) = sampler_state
{
    Texture = <OverlapTexture>;
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = None;
    AddressU = Clamp;
    AddressV = Clamp;
};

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
};

SpriteOutput FieldVertex(SpriteInput input)
{
    SpriteOutput output;
    output.Position = mul(input.Position, MatrixTransform);
    output.Color = input.Color;
    output.TextureCoordinate = input.TextureCoordinate;
    return output;
}

float Hash(float2 cell, float seed)
{
    return frac(sin(dot(cell, float2(127.1, 311.7)) + seed * 17.31) * 43758.5453);
}

float4 Over(float4 below, float4 above)
{
    return above + below * (1.0 - above.a);
}

float4 CausticPatch(float2 position, float2 cell, float seed, float direction)
{
    float presence = Hash(cell, seed + 1.0);
    if (presence < 0.16) return 0.0;
    float2 center = (cell + float2(Hash(cell, seed + 2.0), Hash(cell, seed + 3.0))) * (76.0 + seed * 10.0);
    float size = lerp(56.0, 84.0, Hash(cell, seed + 4.0));
    float rotation = (Hash(cell, seed + 5.0) - 0.5) * 0.8;
    float2 offset = position - center;
    float s = sin(rotation), c = cos(rotation);
    float2 uv = float2(offset.x * c - offset.y * s, offset.x * s + offset.y * c) / size + 0.5;
    if (any(uv <= 0.0) || any(uv >= 1.0)) return 0.0;
    if (Hash(cell, seed + 7.0) < 0.5) uv.x = 1.0 - uv.x;
    float patch = smoothstep(0.0, 0.18, uv.x) * smoothstep(0.0, 0.18, 1.0 - uv.x)
        * smoothstep(0.0, 0.18, uv.y) * smoothstep(0.0, 0.18, 1.0 - uv.y);
    float life = frac(FlowTime / lerp(4.8, 7.2, Hash(cell, seed + 8.0)) + Hash(cell, seed + 9.0));
    float visibility = smoothstep(0.0, 0.24, life) * (1.0 - smoothstep(0.62, 1.0, life));
    float frame = frac((FlowTime * direction * 7.5 + Hash(cell, seed + 6.0) * 9.0) / 9.0) * 9.0;
    float2 crop = float2(18.0, 18.0) + uv * 52.0;
    float4 current = tex2Dlod(CausticSampler, float4(
        (crop + float2(0.0, floor(frame) * 88.0)) / float2(88.0, 792.0), 0.0, 0.0));
    float4 next = tex2Dlod(CausticSampler, float4(
        (crop + float2(0.0, fmod(floor(frame) + 1.0, 9.0) * 88.0)) / float2(88.0, 792.0), 0.0, 0.0));
    return lerp(current, next, smoothstep(0.0, 1.0, frac(frame))) * patch * visibility * lerp(0.82, 1.0, presence);
}

float4 Caustics(float2 local, float seed, float direction)
{
    float angle = seed > 0.0 ? 3.14159265 : 0.0;
    float sine = sin(angle), cosine = cos(angle);
    local += FlowTime * direction * float2(8.0, -6.0);
    float2 p = float2(local.x * cosine - local.y * sine, local.x * sine + local.y * cosine);
    p += seed * float2(31.0, 19.0);
    float2 cell = floor(p / (76.0 + seed * 10.0));
    float4 result = 0.0;
    // Cells only index nearby patches. Centers, bounds and overlap are independent
    // of those lookup boundaries, so the visible patches do not form tile rows.
    [loop]
    for (int y = -1; y <= 1; y++)
    {
        [loop]
        for (int x = -1; x <= 1; x++)
            result = Over(result, CausticPatch(p, cell + float2(x, y), seed, direction));
    }
    return result;
}

float4 BodySample(float2 source, float feather)
{
    float2 atlas = float2(88.0, 352.0);
    float4 body = tex2D(BodySampler, source / atlas);
    if (feather > 0.0)
    {
        body *= 0.36;
        body += tex2D(BodySampler, (source + float2(feather, 0.0)) / atlas) * 0.16;
        body += tex2D(BodySampler, (source - float2(feather, 0.0)) / atlas) * 0.16;
        body += tex2D(BodySampler, (source + float2(0.0, feather)) / atlas) * 0.16;
        body += tex2D(BodySampler, (source - float2(0.0, feather)) / atlas) * 0.16;
    }
    return body;
}

float RollingBodyAt(float2 local, float phaseOffset, float radius, float period, float startScale, float endScale, float feather)
{
    float cycle = frac(FlowTime / period + phaseOffset);
    float weight = sin(cycle * 3.14159265);
    weight *= weight;
    float rotation = FlowTime * 0.065 + phaseOffset * 2.1;
    float s = sin(rotation), c = cos(rotation);
    float2 rolling = float2(local.x * c - local.y * s, local.x * s + local.y * c);
    float2 bodyUv = (rolling / (max(radius, 1.0) * lerp(startScale, endScale, cycle)) + 1.0) * 0.5;
    float bounds = smoothstep(0.0, 0.08, bodyUv.x) * smoothstep(0.0, 0.08, 1.0 - bodyUv.x)
        * smoothstep(0.0, 0.08, bodyUv.y) * smoothstep(0.0, 0.08, 1.0 - bodyUv.y);
    bodyUv = saturate(bodyUv);
    float frame = fmod(BodyFrame + phaseOffset * 4.0, 4.0);
    float2 source = float2(16.0, 16.0 + floor(frame) * 88.0) + bodyUv * 56.0;
    float2 nextSource = float2(source.x, 16.0 + fmod(floor(frame) + 1.0, 4.0) * 88.0 + bodyUv.y * 56.0);
    float4 body = lerp(BodySample(source, feather), BodySample(nextSource, feather),
        smoothstep(0.0, 1.0, frac(frame)));
    float3 original = body.rgb / max(body.a, 0.001);
    return saturate((0.82 - original.g) / 0.30) * body.a * bounds * weight;
}

float RollingBody(float2 local, float phaseOffset)
{
    return RollingBodyAt(local, phaseOffset, FieldRadius, 6.0, 0.86, 1.18, 0.0);
}

float3 InnerAurora(float2 local)
{
    float radius = min(FieldRadius * 0.54, 168.0);
    [branch]
    if (dot(local, local) >= radius * radius) return 0.0;
    float2 drift = float2(sin(local.y * 0.018 - FlowTime * 0.34),
        cos(local.x * 0.016 + FlowTime * 0.27)) * 6.0;
    float2 rolling = local + drift;
    float layers = RollingBodyAt(rolling, 0.0, radius, 12.0, 0.34, 1.0, 1.7)
        + RollingBodyAt(rolling, 0.5, radius, 12.0, 0.34, 1.0, 1.7);
    float edgeFade = 1.0 - smoothstep(radius * 0.42, radius, length(local));
    float pink = 0.5 + 0.5 * sin(local.x * 0.024 + local.y * 0.015 - FlowTime * 0.25);
    float mint = pow(0.5 + 0.5 * sin(local.y * 0.022 - local.x * 0.014 + FlowTime * 0.19), 3.0);
    float3 hue = lerp(float3(0.25, 0.60, 1.0), float3(1.0, 0.55, 1.0), pink);
    hue = lerp(hue, float3(0.50, 1.0, 0.72), mint * 0.28);
    return hue * layers * edgeFade * InnerAuroraIntensity * 0.23;
}

float SurfaceOffset(float angle)
{
    float waveCount = max(4.0, floor(6.2831853 * FieldRadius / 72.0));
    float offset = sin(angle * waveCount - FlowTime * 2.7) * 1.6
        + sin(angle * (waveCount + 7.0) + FlowTime * 3.9) * 0.8;
    [unroll]
    for (int i = 0; i < 8; i++)
    {
        float4 ripple = SurfaceRipples[i];
        float arc = abs(frac((angle - ripple.x) / 6.2831853 + 0.5) - 0.5) * 6.2831853 * FieldRadius;
        float spread = max(1.0, ripple.y + ripple.w * 1.2);
        float damping = saturate(1.0 - ripple.w / 48.0);
        offset += cos(arc * 0.12 - ripple.w * 0.36) * exp(-arc * arc / (spread * spread))
            * ripple.z * damping * damping;
    }
    return clamp(offset, -6.0, 4.0) * saturate(FieldRadius / 40.0);
}

float4 FieldPixel(SpriteOutput input) : COLOR0
{
    float2 local = (input.TextureCoordinate * 2.0 - 1.0) * FieldRadius;
    float distance = length(local);
    float angle = atan2(local.y, local.x);
    float offset = 0.0;
    [branch]
    if (distance > FieldRadius - 24.0) offset = SurfaceOffset(angle);
    float surface = max(0.0, FieldRadius - min(5.0, FieldRadius * 0.12) + offset);
    float depth = surface - distance;
    float mask = smoothstep(0.0, min(8.0, FieldRadius * 0.2), depth);
    if (mask <= 0.0) return 0.0;

    float overlap = tex2D(OverlapSampler, OverlapUv.xy + input.TextureCoordinate * OverlapUv.zw).r * HasOverlap;
    float joined = smoothstep(0.03, 0.90, overlap);
    float bodyMask = lerp(mask, smoothstep(0.0, min(40.0, FieldRadius * 0.6), depth), joined);
    float tintBlend = lerp(1.0, 0.45, joined);

    float2 flowing = local + float2(FlowTime * 3.0, -FlowTime * 2.0);
    flowing += float2(sin(local.y * 0.065 + FlowTime * 2.0), cos(local.x * 0.058 - FlowTime * 1.7)) * 2.0;
    // Mirroring meets at the same texel on both sides, with no repeated tile-edge border.
    float2 mirrored = 1.0 - abs(frac(flowing / 32.0) * 2.0 - 1.0);
    float4 water = tex2D(WaterSampler, WaterFrame.xy + mirrored * WaterFrame.zw);
    float3 lightBlue = float3(43.0, 214.0, 239.0) / 255.0;
    float3 whiteWater = float3(224.0, 252.0, 255.0) / 255.0;
    float3 waterColor = lerp(water.rgb / max(water.a, 0.001), lightBlue, 0.28);
    float glow = pow(saturate(1.0 - abs(distance / max(FieldRadius, 1.0) - 0.80) / 0.28), 2.0);
    waterColor = lerp(waterColor, lightBlue, glow * 0.45);
    float opacity = lerp(0.23, 0.17, Foreground) * bodyMask * tintBlend;
    float4 result = float4(waterColor * opacity, opacity);
    if (Foreground < 0.5)
    {
        float darkPatch = RollingBody(local, 0.0) + RollingBody(local, 0.5);
        float broadOuterBody = smoothstep(0.24, 0.58, distance / max(FieldRadius, 1.0));
        float deepOpacity = (0.10 + darkPatch * 0.58) * broadOuterBody * bodyMask * lerp(1.0, 0.35, joined);
        float3 deepBlue = float3(6.0, 126.0, 144.0) / 255.0;
        result = Over(float4(deepBlue * deepOpacity, deepOpacity), result);
    }
    if (Foreground > 0.5)
    {
        float causticMask = bodyMask * lerp(1.0, 0.65, joined);
        result = Over(result, Caustics(local, 1.0, -1.0) * (0.075 * causticMask));
        result = Over(result, Caustics(local, 2.0, -1.0) * (0.12 * causticMask));
        result = Over(result, Caustics(local, 0.0, 1.0) * (0.72 * causticMask));
        float halo = exp(-depth * depth / 110.0) * 0.22 * mask * (1.0 - joined);
        result = Over(result, float4(lightBlue * halo, halo));
        float repeats = max(1.0, floor(6.2831853 * FieldRadius / 16.0));
        float2 edgeUv = float2(frac((angle / 6.2831853 + 0.5) * repeats + FlowTime * 0.2), saturate(depth / 16.0));
        float4 edge = tex2D(WaterEdgeSampler, WaterEdgeFrame.xy + edgeUv * WaterEdgeFrame.zw);
        float highlight = saturate((edge.g / max(edge.a, 0.001) - 126.0 / 255.0) / (88.0 / 255.0));
        float edgeOpacity = highlight * edge.a * 0.91 * smoothstep(0.0, 0.75, depth)
            * (1.0 - smoothstep(10.0, 16.0, depth)) * (1.0 - joined);
        float3 edgeColor = lerp(lightBlue, whiteWater, pow(highlight, 1.5));
        result = Over(result, float4(edgeColor * edgeOpacity, edgeOpacity));
    }
    // Broad flowing light tails share the water's mask. Sum their colors before
    // tinting so overlapping tails blend instead of stacking circular patches.
    float3 illumination = 0.0;
    float illuminationWeight = 0.0;
    [unroll]
    for (int accent = 0; accent < 4; accent++)
    {
        float4 spot = AccentPositions[accent];
        float2 drift = float2(sin(local.y * 0.013 - FlowTime * 0.24 + accent),
            cos(local.x * 0.011 + FlowTime * 0.21 + accent)) * 14.0;
        float2 delta = (local - spot.xy + drift) / max(spot.z, 1.0);
        delta *= float2(0.84, 1.08);
        float falloff = exp(-dot(delta, delta) * 1.65)
            * (1.0 - smoothstep(1.5, 2.2, length(delta)));
        float strength = falloff * spot.w;
        illumination += AccentColors[accent].rgb * strength;
        illuminationWeight += strength;
    }
    float3 hue = illumination / max(illuminationWeight, 0.001);
    float strength = min(illuminationWeight, 1.3) * bodyMask * tintBlend;
    float brightness = dot(result.rgb, float3(0.2126, 0.7152, 0.0722));
    result.rgb = lerp(result.rgb, hue * brightness * 1.32, saturate(strength * 0.62));
    result.rgb += hue * strength * lerp(0.075, 0.11, Foreground);
    if (Foreground < 0.5 && InnerAuroraIntensity > 0.0)
        result.rgb += InnerAurora(local) * bodyMask * tintBlend;
    return result * input.Color;
}

technique WaterSummonField
{
    pass Water
    {
        VertexShader = compile vs_3_0 FieldVertex();
        PixelShader = compile ps_3_0 FieldPixel();
    }
}
