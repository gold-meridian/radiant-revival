#include "../common.h"

sampler2D Original : register(s0);
sampler2D LightMap : register(s1);

float4 LightMapTransform;
float4 LightMapBounds;
float GlobalBrightness;

float4 LightTiles(float2 uv : TEXCOORD0) : COLOR0
{
    float2 lightUv = uv * LightMapTransform.xy + LightMapTransform.zw;
    float4 surface = tex2D(Original, uv);
    float3 light = saturate(tex2D(LightMap, lightUv).rgb * GlobalBrightness);

    // TODO: Layer padding may extend past light map.
    bool covered = all(lightUv >= LightMapBounds.xy) && all(lightUv <= LightMapBounds.zw);
    return covered ? float4(light * surface.a, surface.a) : surface;
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(TileLightingShader)
        PIXEL_SHADER(compile ps_3_0 LightTiles())
    END_PASS
END_TECHNIQUE
