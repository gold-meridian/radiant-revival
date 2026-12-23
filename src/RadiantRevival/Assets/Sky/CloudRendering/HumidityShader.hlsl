#include "../../common.h"
#include "cloudSampling.h"

sampler3D noiseTexture : register(s1);

float humidityBase;
float humidityHeightFalloff;
float time;
float2 noiseFrequencies;
float2 noiseAmplitudeVariances;
float2 globalAtlasGridSize;
float3 volumeSize;

float4 PixelShaderFunction(float4 sampleColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float3 p = AtlasUvTo3D(uv, globalAtlasGridSize, volumeSize);
    float spaceInterpolant = 1 - p.y;

    // Exponentially taper off humidity the more in
    // space the current point is.
    float humidity = humidityBase * exp(-humidityHeightFalloff * spaceInterpolant);
    
    // Apply a low and high frequency noise pass
    // to the humidity field.
    // This guides the emergent formation of clouds
    // considerably.
    float noise = tex3D(noiseTexture, p * noiseFrequencies.x + time * 0.07);
    humidity += noise * noiseAmplitudeVariances.x;
    
    noise = tex3D(noiseTexture, p * noiseFrequencies.y - time * 0.02 + noise * 0.174);
    humidity += noise * humidity * noiseAmplitudeVariances.y;
    
    return humidity;
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass)
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction())
    END_PASS
END_TECHNIQUE