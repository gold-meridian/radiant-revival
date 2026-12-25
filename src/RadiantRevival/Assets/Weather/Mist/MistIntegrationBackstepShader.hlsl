#include "../../common.h"

sampler2D baseTexture : register(s0);
sampler2D velocityTexture : register(s1);

TEXTURE_SIZE(TargetSize, 0)

float4 PixelShaderFunction(float4 sampleColor : sampleOLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 velocity = tex2D(velocityTexture, uv).xy / TargetSize;
    float4 backsteppedResult = tex2D(baseTexture, uv);
    
    return backsteppedResult;
}

BEGIN_TECHNIQUE(Technique1) 
    BEGIN_PASS(AutoloadPass) 
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction()) 
    END_PASS
END_TECHNIQUE