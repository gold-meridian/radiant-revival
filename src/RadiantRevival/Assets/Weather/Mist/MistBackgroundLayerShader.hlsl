#include "../../common.h"

sampler2D baseTexture : register(s0);
sampler2D noiseTexture : register(s1);

float time;
float2 parallax;
float2 zoom;
float2 sunDirection;
float4 ambientLight;

SCREEN_SIZE(ScreenSize)
SCREEN_POSITION(ScreenPosition)

float SampleNoise(float2 p)
{
    p.x += tex2D(noiseTexture, p * 1) * 0.07;
    p.y += tex2D(noiseTexture, p * 4) * 0.08;
    
    float result = 0;
    float amplitude = 0.5;
    float frequency = 1;
    for (int i = 0; i < 5; i++)
    {
        result += tex2D(noiseTexture, (p + result * 0.1 + time / frequency * 0.1) * frequency).x * amplitude;
        amplitude *= 0.5;
        frequency *= 2;
    }
    
    return result;
}

float4 PixelShaderFunction(float2 uv : TEXCOORD0, float4 sampleColor : COLOR0, float2 position : SV_Position) : COLOR0
{
    float2 worldStableUv = (uv - 0.5) / zoom + 0.5 + ScreenPosition / ScreenSize;
    float2 worldPosition = worldStableUv * ScreenSize;
    float altitudeInterpolant = smoothstep(9700, 1900, worldPosition.y);
    
    float noise = SampleNoise(worldStableUv);
    noise = lerp(noise, 1, 0.8);
    float opacity = saturate(pow(1 - altitudeInterpolant, 4) * 4);
    
    return smoothstep(0.1, 1, noise) * sampleColor * opacity;
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass) 
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction()) 
    END_PASS
END_TECHNIQUE
