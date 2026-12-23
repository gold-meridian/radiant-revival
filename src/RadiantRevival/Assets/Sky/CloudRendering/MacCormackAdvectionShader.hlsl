#include "../../common.h"
#include "cloudSampling.h"

sampler2D densityVelocityFieldTexture : register(s0);
sampler2D nextDensityVelocityFieldTexture : register(s1);
sampler2D vorticityTarget : register(s2);

float vorticityConfinementStrength;
float2 globalAtlasGridSize;
float3 volumeSize;

float4 Sample3DDirect(sampler2D s, float3 p)
{
    p = frac(p);
    
    float3 texelPosition = p * volumeSize - 0.5;
    float3 baseIndex = floor(texelPosition);
    float3 interpolants = texelPosition - baseIndex;
    
    float3 indexA = fmod(baseIndex + volumeSize, volumeSize);
    float3 indexB = fmod(baseIndex + 1.0 + volumeSize, volumeSize);
    
    float2 uvA = (indexA.xy + 0.5) / volumeSize.xy;
    float2 uvB = (indexB.xy + 0.5) / volumeSize.xy;
    
    float4 sample000 = tex2Dlod(s, float4(SliceToAtlasUv(uvA, indexA.z, globalAtlasGridSize, volumeSize), 0, 0));
    float4 sample100 = tex2Dlod(s, float4(SliceToAtlasUv(float2(uvB.x, uvA.y), indexA.z, globalAtlasGridSize, volumeSize), 0, 0));
    float4 sample010 = tex2Dlod(s, float4(SliceToAtlasUv(float2(uvA.x, uvB.y), indexA.z, globalAtlasGridSize, volumeSize), 0, 0));
    float4 sample110 = tex2Dlod(s, float4(SliceToAtlasUv(uvB, indexA.z, globalAtlasGridSize, volumeSize), 0, 0));
    
    float4 sample001 = tex2Dlod(s, float4(SliceToAtlasUv(uvA, indexB.z, globalAtlasGridSize, volumeSize), 0, 0));
    float4 sample101 = tex2Dlod(s, float4(SliceToAtlasUv(float2(uvB.x, uvA.y), indexB.z, globalAtlasGridSize, volumeSize), 0, 0));
    float4 sample011 = tex2Dlod(s, float4(SliceToAtlasUv(float2(uvA.x, uvB.y), indexB.z, globalAtlasGridSize, volumeSize), 0, 0));
    float4 sample111 = tex2Dlod(s, float4(SliceToAtlasUv(uvB, indexB.z, globalAtlasGridSize, volumeSize), 0, 0));
    
    float4 sample00 = lerp(sample000, sample100, interpolants.x);
    float4 sample10 = lerp(sample010, sample110, interpolants.x);
    float4 sample01 = lerp(sample001, sample101, interpolants.x);
    float4 sample11 = lerp(sample011, sample111, interpolants.x);

    float4 sample0 = lerp(sample00, sample10, interpolants.y);
    float4 sample1 = lerp(sample01, sample11, interpolants.y);

    return lerp(sample0, sample1, interpolants.z);
}

void CalculateDepartureBounds(float3 p, out float minDensity, out float maxDensity)
{
    float3 volumePoint = frac(p) * volumeSize - 0.5;
    float3 gridStart = floor(volumePoint);
    float3 gridEnd = gridStart + 1;
    
    gridStart = (gridStart + 0.5) / volumeSize;
    gridEnd = (gridEnd + 0.5) / volumeSize;
    
    float a = Sample3DDirect(densityVelocityFieldTexture, gridStart).w;
    float b = Sample3DDirect(densityVelocityFieldTexture, float3(gridEnd.x, gridStart.y, gridStart.z)).w;
    float c = Sample3DDirect(densityVelocityFieldTexture, float3(gridStart.x, gridEnd.y, gridStart.z)).w;
    float d = Sample3DDirect(densityVelocityFieldTexture, float3(gridEnd.x, gridEnd.y, gridStart.z)).w;
    float e = Sample3DDirect(densityVelocityFieldTexture, float3(gridStart.x, gridStart.y, gridEnd.z)).w;
    float f = Sample3DDirect(densityVelocityFieldTexture, float3(gridEnd.x, gridStart.y, gridEnd.z)).w;
    float g = Sample3DDirect(densityVelocityFieldTexture, float3(gridStart.x, gridEnd.y, gridEnd.z)).w;
    float h = Sample3DDirect(densityVelocityFieldTexture, gridEnd).w;
    
    minDensity = min(min(min(a, b), min(c, d)), min(min(e, f), min(g, h)));
    maxDensity = max(max(max(a, b), max(c, d)), max(max(e, f), max(g, h)));
}

float4 PixelShaderFunction(float4 sampleColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float3 p = AtlasUvTo3D(uv, globalAtlasGridSize, volumeSize);
    float4 originalData = tex2Dlod(densityVelocityFieldTexture, float4(uv, 0, 0));
    float3 velocity = originalData.xyz;
    velocity = CalculateVorticityConfinedVelocity(vorticityTarget, velocity, p, globalAtlasGridSize, volumeSize, vorticityConfinementStrength);
    velocity /= volumeSize;
    
    float3 departurePoint = p - velocity;
    float3 reversePoint = p + velocity;
    
    float originalDensity = originalData.w;
    float nextDensity = tex2Dlod(nextDensityVelocityFieldTexture, float4(uv, 0, 0)).w;
    float backwardsEstimate = Sample3DDirect(nextDensityVelocityFieldTexture, reversePoint).w;
    
    float correctedDensity = nextDensity + (originalDensity - backwardsEstimate) * 0.5;
    
    float minDensity = 0;
    float maxDensity = 0;
    CalculateDepartureBounds(departurePoint, minDensity, maxDensity);
    
    float newDensity = clamp(correctedDensity, minDensity, maxDensity);
    
    // Preserve velocity, only the density
    // needs to move.
    return float4(originalData.xyz, correctedDensity);
}

BEGIN_TECHNIQUE(Technique1) 
    BEGIN_PASS(AutoloadPass) 
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction()) 
    END_PASS
END_TECHNIQUE