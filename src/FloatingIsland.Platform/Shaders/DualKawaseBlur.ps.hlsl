Texture2D SourceTex : register(t0);
SamplerState LinearClamp : register(s0);

cbuffer BlurParams : register(b0)
{
    float2 TexelSize;     // 1 / srcAllocSize
    float  Offset;
    float  Mode;          // 0 = downsample (5-tap), 1 = upsample (8-tap)
    float  Saturation;    // <= 0.0 means unchanged; otherwise saturation multiplier (e.g. 1.45)
    float  _pad0;
    float2 ActiveUvScale; // srcActiveSize / srcAllocSize
};

struct PSInput
{
    float4 Position : SV_Position;
    float2 UV       : TEXCOORD0;
};

float3 ApplySaturation(float3 color, float sat)
{
    if (sat <= 0.01)
        return color;
    float luma = dot(color, float3(0.2126, 0.7152, 0.0722));
    return saturate(lerp(luma.xxx, color, sat));
}

float4 main(PSInput input) : SV_Target
{
    float2 uv = input.UV * ActiveUvScale;
    float2 minUv = TexelSize * 0.5;
    float2 maxUv = max(minUv, ActiveUvScale - TexelSize * 0.5);
    float2 hp = TexelSize * Offset;
    float3 sum;

    if (Mode < 0.5)
    {
        // Dual Kawase downsample (5-tap)
        sum = SourceTex.Sample(LinearClamp, clamp(uv, minUv, maxUv)).rgb * 4.0;
        sum += SourceTex.Sample(LinearClamp, clamp(uv - hp, minUv, maxUv)).rgb;
        sum += SourceTex.Sample(LinearClamp, clamp(uv + hp, minUv, maxUv)).rgb;
        sum += SourceTex.Sample(LinearClamp, clamp(uv + float2(hp.x, -hp.y), minUv, maxUv)).rgb;
        sum += SourceTex.Sample(LinearClamp, clamp(uv + float2(-hp.x, hp.y), minUv, maxUv)).rgb;
        sum *= (1.0 / 8.0);
    }
    else
    {
        // Dual Kawase upsample (8-tap)
        sum = SourceTex.Sample(LinearClamp, clamp(uv + float2(-hp.x * 2.0, 0.0), minUv, maxUv)).rgb;
        sum += SourceTex.Sample(LinearClamp, clamp(uv + float2(-hp.x, hp.y), minUv, maxUv)).rgb * 2.0;
        sum += SourceTex.Sample(LinearClamp, clamp(uv + float2(0.0, hp.y * 2.0), minUv, maxUv)).rgb;
        sum += SourceTex.Sample(LinearClamp, clamp(uv + float2(hp.x, hp.y), minUv, maxUv)).rgb * 2.0;
        sum += SourceTex.Sample(LinearClamp, clamp(uv + float2(hp.x * 2.0, 0.0), minUv, maxUv)).rgb;
        sum += SourceTex.Sample(LinearClamp, clamp(uv + float2(hp.x, -hp.y), minUv, maxUv)).rgb * 2.0;
        sum += SourceTex.Sample(LinearClamp, clamp(uv + float2(0.0, -hp.y * 2.0), minUv, maxUv)).rgb;
        sum += SourceTex.Sample(LinearClamp, clamp(uv + float2(-hp.x, -hp.y), minUv, maxUv)).rgb * 2.0;
        sum *= (1.0 / 12.0);
    }

    sum = ApplySaturation(sum, Saturation);
    return float4(sum, 1.0);
}
