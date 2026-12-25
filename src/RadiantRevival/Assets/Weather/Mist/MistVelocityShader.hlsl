#include "../../common.h"

sampler2D previousDataTexture : register(s0);

float samplingDistance;
float speed;

TEXTURE_SIZE(TargetSize, 0)

float4 PixelShaderFunction(float2 uv : TEXCOORD0, float4 sampleColor : COLOR0) : COLOR0
{
    float2 h = samplingDistance / TargetSize;
    float4 data = tex2D(previousDataTexture, uv);
    
    float left = tex2D(previousDataTexture, uv + float2(-h.x, 0)).y;
    float right = tex2D(previousDataTexture, uv + float2(h.x, 0)).y;
    float up = tex2D(previousDataTexture, uv + float2(0, -h.y)).y;
    float down = tex2D(previousDataTexture, uv + float2(0, h.y)).y;
    float2 potentialGradient = float2(right - left, down - up) / (h * 2);
    float2 curl = float2(-potentialGradient.y, potentialGradient.x);
    
    return float4(curl * speed, 0, 1);
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass) 
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction()) 
    END_PASS
END_TECHNIQUE
