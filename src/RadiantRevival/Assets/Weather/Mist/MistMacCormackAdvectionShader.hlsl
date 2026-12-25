#include "../../common.h"

sampler2D baseTexture : register(s0);
sampler2D nextTexture : register(s1);
sampler2D velocityTexture : register(s2);

float fakeSmoothingInterpolant;

TEXTURE_SIZE(TargetSize, 0)

void CalculateDepartureBounds(float2 p, out float4 minData, out float4 maxData)
{
    float2 volumePoint = frac(p) * TargetSize - 0.5;
    float2 gridStart = floor(volumePoint);
    float2 gridEnd = gridStart + 1;
    
    gridStart = (gridStart + 0.5) / TargetSize;
    gridEnd = (gridEnd + 0.5) / TargetSize;
    
    float4 a = tex2D(baseTexture, gridStart);
    float4 b = tex2D(baseTexture, float2(gridEnd.x, gridStart.y));
    float4 c = tex2D(baseTexture, float2(gridStart.x, gridEnd.y));
    float4 d = tex2D(baseTexture, gridEnd);
    
    minData = min(min(a, b), min(c, d));
    maxData = max(max(a, b), max(c, d));
}

float4 PixelShaderFunction(float4 sampleColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 velocity = tex2D(velocityTexture, uv).xy / TargetSize;
    
    float2 departurePoint = uv - velocity;
    float2 reversePoint = uv + velocity;
    
    float4 originalData = tex2D(baseTexture, uv);
    float4 advectedData = tex2D(nextTexture, uv);
    float4 backwardsEstimate = tex2D(nextTexture, reversePoint);
    
    float correctedData = advectedData + (originalData - backwardsEstimate) * 0.5;
    
    float4 minData = 0;
    float4 maxData = 0;
    CalculateDepartureBounds(departurePoint, minData, maxData);
    
    float4 newData = clamp(correctedData, minData, maxData);
    
    // Fake, but looks better.
    newData = lerp(newData, advectedData, fakeSmoothingInterpolant);
    
    return newData;
}

BEGIN_TECHNIQUE(Technique1) 
    BEGIN_PASS(AutoloadPass) 
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction()) 
    END_PASS
END_TECHNIQUE