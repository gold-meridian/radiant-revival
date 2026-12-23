#include "../../common.h"
#include "cloudSampling.h"

sampler3D noiseTexture : register(s1);

float surfaceTemperature;
float spaceTemperature;
float time;
float upperAtmosphereTemperatureDropoff;
float2 globalAtlasGridSize;
float3 volumeSize;
float4 temperatureBandFrequencies;
float4 temperatureBandAmplitudes;

float GaussianDistribution(float x, float sigma, float mu)
{
    float normalizationCoefficient = 1 / (sigma * sqrt(6.283));
    float exponent = -(pow(x - mu, 2) / (sigma * sigma * 2));
    return exp(exponent) * normalizationCoefficient;
}

// It is assumed that everything here operates in Kelvin.
float CalculateTemperature(float3 p, float spaceInterpolant)
{
    float baseTemperature = lerp(surfaceTemperature, spaceTemperature, pow(spaceInterpolant, 2));
    
    // Apply temperature variance with noise.
    // This applies most strongly in the middle atmosphere, but
    // permeates universally.
    float varianceIntensity = GaussianDistribution(spaceInterpolant, 0.5, 0.54) * 1.2 + 0.25;
    float noiseVariance = 0;
    
    float previousNoise = 0;
    for (int i = 0; i < 4; i++)
    {
        float frequency = temperatureBandFrequencies[i];
        float amplitude = temperatureBandAmplitudes[i];
        noiseVariance += tex3D(noiseTexture, (p + time * 0.45 / (i + 1) + previousNoise * 0.0167) * frequency).x * amplitude;
    }
    
    baseTemperature -= smoothstep(0.45, 0.56, spaceInterpolant) * upperAtmosphereTemperatureDropoff;
    
    return baseTemperature + noiseVariance * varianceIntensity;
}

float4 PixelShaderFunction(float4 sampleColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float3 p = AtlasUvTo3D(uv, globalAtlasGridSize, volumeSize);
    
    return CalculateTemperature(p, 1 - p.y);
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass)
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction())
    END_PASS
END_TECHNIQUE