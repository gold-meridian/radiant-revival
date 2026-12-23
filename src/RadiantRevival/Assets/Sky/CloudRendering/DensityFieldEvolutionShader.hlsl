#include "../../common.h"
#include "cloudSampling.h"

sampler2D previousData : register(s0);
sampler3D noiseTexture : register(s1);
sampler2D humidityTarget : register(s2);
sampler2D temperatureTarget : register(s3);

float densityGrowthCoefficient;
float densityDecayCoefficient;
float condensationCoefficient;
float noiseInjectionQuantity;
float time;
float horizontalScrollSpeed;
float evaporationTemperature;
float edgeErosionIntensity;
float2 globalAtlasGridSize;
float3 volumeSize;

float4 PixelShaderFunction(float4 sampleColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float3 p = AtlasUvTo3D(uv, globalAtlasGridSize, volumeSize);
    
    float3 h = 1 / volumeSize;
    float leftDensity = Sample3D(previousData, p + float3(-h.x, 0, 0), globalAtlasGridSize, volumeSize, true).w;
    float rightDensity = Sample3D(previousData, p + float3(h.x, 0, 0), globalAtlasGridSize, volumeSize, true).w;
    float upDensity = Sample3D(previousData, p + float3(0, -h.y, 0), globalAtlasGridSize, volumeSize, true).w;
    float downDensity = Sample3D(previousData, p + float3(0, h.y, 0), globalAtlasGridSize, volumeSize, true).w;
    float backwardDensity = Sample3D(previousData, p + float3(0, 0, -h.z), globalAtlasGridSize, volumeSize, true).w;
    float forwardDensity = Sample3D(previousData, p + float3(0, 0, h.z), globalAtlasGridSize, volumeSize, true).w;
    float averageDensity = (leftDensity + rightDensity + upDensity + downDensity + backwardDensity + forwardDensity) / 6;
    float3 densityGradient = float3(rightDensity - leftDensity, downDensity - upDensity, forwardDensity - backwardDensity) / (h * 2);
    
    float4 originalData = tex2D(previousData, uv);
    float originalDensity = saturate(originalData.w);
    float densityGrowth = 0;
    float densityLoss = 0;
    
    float spaceInterpolant = 1 - p.y;
    float topOfWorldInterpolant = smoothstep(0.7, 0.98, spaceInterpolant);
    float horizonInterpolant = smoothstep(0.03, 0, spaceInterpolant);
    
    // Determine how much the clouds should condensate
    // based on proximity from a saturation humidity value.
    float humidity = tex2D(humidityTarget, uv).x;
    float temperature = tex2D(temperatureTarget, uv).x;
    float saturationHumidity = exp(-condensationCoefficient * temperature);
    float condensationPotential = pow(saturate(humidity - saturationHumidity), 1.75);
    
    // Determine how much the clouds should evaporate
    // based on distance from an equilibrium temperature.
    // In the general sense, this influences overall cloud
    // size and permeation.
    float evaporation = saturate(temperature - evaporationTemperature) * 0.01;
    
    // Enforce condensation and aforementioned evaporation over time.
    densityGrowth += densityGrowthCoefficient * condensationPotential;
    densityLoss += densityDecayCoefficient * evaporation;
    
    // Inject tiny amounts of noise over time as needed.
    float noiseInjection = 0;
    for (int i = 0; i < 3; i++)
    {
        float s = pow(2, i);
        noiseInjection += tex3D(noiseTexture, (p + time * 0.25) * float3(4, 1.56, 3) * s * 1.6 + noiseInjection * 2.2).x / s * 0.75;
    }
    noiseInjection = saturate(1 - abs(noiseInjection * 2 - 1) * 2);
    densityGrowth += (noiseInjection - 0.5) * noiseInjectionQuantity * 0;
    
    // Chip away at and gently sculpt the surfaces
    // of clouds based on noise.
    // This effect is stronger the lower the humidity is.
    float dryAirInterpolant = pow(1 - humidity, 2);
    float billowNoiseA = tex3D(noiseTexture, p * float3(5.2, 2.3, 1) * 2.6 + float3(0.5, 0.96, 0.32) * time).x;
    float billowNoiseB = tex3D(noiseTexture, p.zyx * 13.1 + float3(2, 0.6, 0.48) * time).x;
    float billowNoise = (1 - abs(billowNoiseA * 2 - 1)) * 0.67 + (1 - abs(billowNoiseB * 2 - 1)) * 0.33;
    float edgeInterpolant = smoothstep(0.02, 0.27, originalDensity) * smoothstep(0.72, 0.33, originalDensity);
    densityLoss += billowNoise * edgeInterpolant * dryAirInterpolant * edgeErosionIntensity;
    
    // Dissipate rapidly near the vertical borders of the
    // field so as to not show any awkward texture seams
    // when rendering this.
    densityLoss += topOfWorldInterpolant * 0.04;
    densityLoss += horizonInterpolant * 0.024;
    
    // Make density growth taper off if density
    // is already high, so as to negate a runaway growth.
    float densityGrowthAttenuation = sqrt(1.001 - sqrt(originalDensity));
    densityGrowth *= densityGrowthAttenuation;
    
    // Make density loss taper off if density is
    // already low, so as to make more subtle changes.
    // This, unlike the growth attenuation, is limited
    // and loss will eventually reach zero.
    float densityLossAttenuation = lerp(0.6, 1, sqrt(originalDensity + 0.001));
    densityLoss *= densityLossAttenuation;
    
    // Combine the density growth and loss influences together
    // to determine how much density should change
    // at this point in space.
    // Each respective term cannot be negative, so as
    // to keep the math intuitive and sane (e.g. not having to
    // reason about 'growth' actually stripping away density
    // due to holding negative values).
    float dDensity = max(0, densityGrowth) - max(0, densityLoss);
    
    return float4(originalData.xyz, saturate(originalDensity + dDensity));
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass)
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction())
    END_PASS
END_TECHNIQUE