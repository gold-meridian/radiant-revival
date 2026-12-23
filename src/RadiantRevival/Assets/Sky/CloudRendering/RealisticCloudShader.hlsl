#include "../../common.h"
#include "cloudSampling.h"

sampler2D densityFieldTexture : register(s0);
sampler2D noiseTexture : register(s1);

float horizontalScroll;
float phaseAnisotropy;
float densityPosterizationLevel;
float pixelationLevel;
float2 screenPosition;
float2 screenSize;
float3 cloudSize;
float3 sunPosition;
float3 sunlightFactor;
float3 scatterCoefficients;
float3 extinctionCoefficients;

float2 globalAtlasGridSize;
float3 volumeSize;

float2 CalculateRayBoxIntersectionOffsets(float3 rayOrigin, float3 rayDirection, float3 boxMin, float3 boxMax)
{
    float3 inverseDirection = 1 / rayDirection;
    float3 tBottom = inverseDirection * (boxMin - rayOrigin);
    float3 tTop = inverseDirection * (boxMax - rayOrigin);
    float3 tMin = min(tBottom, tTop);
    float3 tMax = max(tBottom, tTop);
    
    float tNear = max(max(tMin.x, tMin.y), tMin.z);
    float tFar = min(min(tMax.x, tMax.y), tMax.z);
    
    return float2(tNear, tFar);
}

float ContinuousPosterization(float value, float level)
{
    // Basically the regular round(nx) / n thing
    // but the steps are continuous and approximated
    // via escalating sines.
    float posterizationCoefficient = level * 6.283;
    float a = posterizationCoefficient * value;
    float b = sin(a);
    float c = sin(a - b);
    
    return (a - b - c) / posterizationCoefficient;
}

float CalculateDensity(float3 p)
{
    p.x += screenPosition.x * 0.038;
    float density = Sample3D(densityFieldTexture, p / cloudSize, globalAtlasGridSize, volumeSize, true).w;
    return ContinuousPosterization(density, densityPosterizationLevel);
}

float3 CalculateOpticalDepth(float3 start, float3 rayDirection, float travelDistance)
{
    float ds = travelDistance / 7;
    float3 opticalDepth = 0;

    for (int i = 0; i < 7; i++)
    {
        float t = (i + 0.5) * ds;
        float3 p = start + rayDirection * t;

        float density = CalculateDensity(p);
        opticalDepth += extinctionCoefficients * density * ds;
    }

    return opticalDepth;
}

float PhaseHG(float cosTheta, float g)
{
    float fourPi = 12.566371;
    float gSquared = g * g;
    float denominator = pow(1 + gSquared - g * cosTheta * 2, 1.5) * fourPi;
    return (1 - gSquared) / denominator;
}

float4 PixelShaderFunction(float4 sampleColor : COLOR0, float2 uv : TEXCOORD0, float2 position : SV_Position) : COLOR0
{
    float2 worldRelativeUv = position / screenSize;
    float2 worldStableUv = (worldRelativeUv - 0.5) + 0.5 + screenPosition / screenSize;
    float2 worldPosition = worldStableUv * screenSize;
    float3 sunDirection = normalize(sunPosition - float3(worldPosition, 0));
    
    float2 pixelationFactor = pixelationLevel / cloudSize.xy;
    uv = round(uv / pixelationFactor) * pixelationFactor;
    
    float3 rayOrigin = float3(cloudSize.xy * uv, 0);
    float3 rayDirection = float3(0, 0, 1);
    
    float2 intersectionData = CalculateRayBoxIntersectionOffsets(rayOrigin, rayDirection + 0.0001, 0, cloudSize);
    float rayStart = max(intersectionData.x, 0);
    float rayEnd = intersectionData.y;
    if (rayEnd <= rayStart)
        return 0;
    
    float ds = (rayEnd - rayStart) / 16;

    float densitySum = 0;
    float3 color = 0;
    float3 viewTransmittance = 1;

    for (int i = 0; i < 12; i++)
    {
        float marchProgress = rayStart + (i + 0.5) * ds;
        float3 p = rayOrigin + rayDirection * marchProgress;

        float density = CalculateDensity(p);
        float travelDistance = CalculateRayBoxIntersectionOffsets(p, sunDirection, 0, cloudSize).y;
        
        float cosTheta = dot(sunDirection, rayDirection);
        float opticalDepth = CalculateOpticalDepth(p, sunDirection, travelDistance);
        
        // Take two scattering samples to vaguely
        // mimic multiple scattering in the cloud.
        float3 primarySunTransmittance = exp(-opticalDepth);
        float primaryPhase = PhaseHG(cosTheta, phaseAnisotropy);
        float3 primaryScattering = primarySunTransmittance * primaryPhase;
        
        float secondarySunTransmittance = exp(-opticalDepth * 0.46);
        float secondaryPhase = PhaseHG(cosTheta, phaseAnisotropy * 0.6);
        float3 secondaryScattering = secondarySunTransmittance * secondaryPhase * 0.3;
        
        // Determine the contribution of scattering at the current
        // point based on the sun's transmittance, density, and
        // the Henyey–Greenstein phase function.
        float3 scatterContribution = sunlightFactor * scatterCoefficients * density * (primaryScattering + secondaryScattering);
        
        // Also boost the overall scattering a bit too, to
        // help with the fake suggestion of multiple scattering.
        scatterContribution *= 1.25;
        
        color += viewTransmittance * scatterContribution * ds;
        viewTransmittance *= exp(-extinctionCoefficients * density * ds);
        densitySum += density;
    }
    
    // Compose everything together and make less dense
    // regions fade away into invisibility.
    // Tonemapping is skipped, I think it muted the overall colors
    // a bit too much.
    float densityAverage = densitySum / 16;
    
    float opacity = pow(smoothstep(0.178, 0.5, densityAverage), 2);
    float3 result = color * 20.5;
    
    return float4(result, 1) * sampleColor * opacity;
}

BEGIN_TECHNIQUE(Technique1) 
    BEGIN_PASS(AutoloadPass) 
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction()) 
    END_PASS
END_TECHNIQUE