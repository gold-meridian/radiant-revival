#ifndef TILELIGHT_H
#define TILELIGHT_H

sampler2D LightMap : register(s1);
float4 LightMapTransform;
float4 LightMapBounds;
float GlobalBrightness;

float3 ApplyTileLight(float2 uv, float3 original, float3 albedo, float3 independent)
{
    float2 sampleUv = uv * LightMapTransform.xy + LightMapTransform.zw;
    float3 light = saturate(tex2D(LightMap, sampleUv).rgb * GlobalBrightness);

    // Layer padding can extend beyond the export. Keep the original lighting there.
    bool covered = all(sampleUv >= LightMapBounds.xy) && all(sampleUv <= LightMapBounds.zw);
    return covered ? albedo * light + independent : original;
}


#endif // TILELIGHT_H