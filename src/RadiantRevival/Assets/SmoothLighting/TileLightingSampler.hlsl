#include "../common.h"
#include "TileLight.h"

sampler2D Albedo : register(s0);
sampler2D Independent : register(s2);
sampler2D Original : register(s3);

float4 PixelShaderFunction(float2 uv : TEXCOORD0) : COLOR0
{
    float4 surface = tex2D(Albedo, uv);
    float3 color = ApplyTileLight(uv, tex2D(Original, uv).rgb, surface.rgb, tex2D(Independent, uv).rgb);
    return float4(color, surface.a);
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(TileLightingShader)
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction())
    END_PASS
END_TECHNIQUE
