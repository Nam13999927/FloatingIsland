Texture2D SourceTex : register(t0);
SamplerState LinearClamp : register(s0);

struct PSInput
{
    float4 Position : SV_Position;
    float2 UV       : TEXCOORD0;
};

float4 main(PSInput input) : SV_Target
{
    float totalLuma = 0.0;
    [unroll]
    for (int y = 0; y < 4; ++y)
    {
        [unroll]
        for (int x = 0; x < 4; ++x)
        {
            float2 sampleUv = (float2(x, y) + 0.5) * 0.25;
            float3 rgb = SourceTex.Sample(LinearClamp, sampleUv).rgb;
            totalLuma += dot(rgb, float3(0.2126, 0.7152, 0.0722));
        }
    }

    float avg = saturate(totalLuma / 16.0);
    return float4(avg, avg, avg, 1.0);
}
