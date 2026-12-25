Texture2D SourceTex : register(t0);
SamplerState LinearClamp : register(s0);

cbuffer LumaParams : register(b0)
{
    float2 ActiveUvScale;
    float2 _pad;
};

struct PSInput
{
    float4 Position : SV_Position;
    float2 UV       : TEXCOORD0;
};

float4 main(PSInput input) : SV_Target
{
    float2 minUv = float2(0.001, 0.001);
    float2 maxUv = max(minUv, ActiveUvScale - float2(0.001, 0.001));
    float totalLuma = 0.0;
    [unroll]
    for (int y = 0; y < 4; ++y)
    {
        [unroll]
        for (int x = 0; x < 4; ++x)
        {
            float2 sampleUv = clamp((float2(x, y) + 0.5) * 0.25 * ActiveUvScale, minUv, maxUv);
            float3 rgb = SourceTex.Sample(LinearClamp, sampleUv).rgb;
            totalLuma += dot(rgb, float3(0.2126, 0.7152, 0.0722));
        }
    }

    float avg = saturate(totalLuma / 16.0);
    return float4(avg, avg, avg, 1.0);
}
