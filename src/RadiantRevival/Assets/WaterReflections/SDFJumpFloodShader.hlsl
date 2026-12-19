#include "../common.h"

sampler2D baseTexture : register(s0);

float stepSize;
float offsetCount;
float2 originalTextureSize;
float2 offsets[8];

float4 PixelShaderFunction(float4 sampleColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 color = tex2D(baseTexture, uv);

    float2 bestSeed = tex2D(baseTexture, uv).xy;
    float bestDistance = (bestSeed.x < 0) ? 99999999 : length(uv - bestSeed);
    
    for (int k = 0; k < min(8, offsetCount); ++k)
    {
        float2 offset = offsets[k] * stepSize;
        float2 potentialSeed = tex2D(baseTexture, uv + offset / originalTextureSize).xy;
        if (potentialSeed.x >= 0)
        {
            float d = length(uv - potentialSeed);
            if (d < bestDistance)
            {
                bestDistance = d;
                bestSeed = potentialSeed;
            }
        }
    }
    
    return float4(bestSeed, 0, 0);
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass)
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction())
    END_PASS
END_TECHNIQUE