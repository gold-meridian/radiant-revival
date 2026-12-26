#ifndef TILELIGHT_H
#define TILELIGHT_H

sampler2D LightMap : register(s1);
float4 LightMapTransform;
float4 LightMapBounds;
float4 LightGrid;
float GlobalBrightness;
float SliceBlend;

static const float CellsPerTile = 8;

float3 SliceLight(float2 tilePos)
{
    float2 slicePos = floor(tilePos * 2 + 0.5) * 0.5; // (floor(tilePosition * 4) + 0.5) / 4
    float2 sliceUv = clamp(slicePos * LightGrid.zw, LightMapBounds.xy, LightMapBounds.zw);
    return saturate(tex2D(LightMap, sliceUv).rgb * GlobalBrightness);
}

float3 ApplyTileLight(float2 uv, float3 original, float3 albedo, float3 independent)
{
    float2 lightUv = uv * LightMapTransform.xy + LightMapTransform.zw;
    float2 lightCell = floor(lightUv * LightGrid.xy * CellsPerTile);
    float2 tilePos = (lightCell + 0.5) / CellsPerTile;
    float2 sampleUv = tilePos * LightGrid.zw;
    float3 light = saturate(tex2D(LightMap, sampleUv).rgb * GlobalBrightness);

    if (SliceBlend > 0.0)
    {
        // Bias away from blending into darker tiles since vanilla lighting may
        // treat it far too dark and give some ugly bleed.
        float amount = SliceBlend * saturate(max(light.r, max(light.g, light.b)) * 4);
        {
            light = lerp(light, SliceLight(tilePos), amount);
        }
    }

    // Layer padding can extend beyond the export.  Keep the original lighting
    // there.
    bool covered = all(sampleUv >= LightMapBounds.xy) && all(sampleUv <= LightMapBounds.zw);
    return covered ? albedo * light + independent : original;
}

#endif // TILELIGHT_H
