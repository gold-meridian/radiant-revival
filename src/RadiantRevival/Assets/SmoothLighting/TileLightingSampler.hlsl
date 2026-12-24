#include "../common.h"

sampler2D Albedo : register(s0);
sampler2D LightMap : register(s1);
sampler2D Independent : register(s2);
sampler2D Original : register(s3);

float4 LightMapTransform;
float4 LightMapBounds;
float GlobalBrightness;

float4 LightTiles(float2 uv : TEXCOORD0) : COLOR0
{
    float2 lightUv = uv * LightMapTransform.xy + LightMapTransform.zw;
    float4 surface = tex2D(Albedo, uv);
    float3 light = saturate(tex2D(LightMap, lightUv).rgb * GlobalBrightness);
    float3 color = surface.rgb * light + tex2D(Independent, uv).rgb;

    // Keep Original where layer the layer extends beyond the light map.  This
    // should only happen for off-screen padding, but may appear in consumers of
    // resulting render targets.
    bool covered = all(lightUv >= LightMapBounds.xy) && all(lightUv <= LightMapBounds.zw);
    return covered ? float4(color, surface.a) : tex2D(Original, uv);
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(TileLightingShader)
        PIXEL_SHADER(compile ps_3_0 LightTiles())
    END_PASS
END_TECHNIQUE
