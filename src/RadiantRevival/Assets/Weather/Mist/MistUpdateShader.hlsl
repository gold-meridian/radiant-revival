#include "../../common.h"

sampler2D previousDataTexture : register(s0);
sampler2D tileMaskTexture : register(s1);
sampler2D liquidMaskTexture : register(s2);
sampler2D noiseTexture : register(s3);

float time;
float globalDissipationFactor;
float baseMistCreationSpeed;
float densityDiffusionSmoothing;
float vectorPotentialDiffusionSmoothing;
float turbulence;
float vectorPotentialDecayFactor;
float2 zoom;
float2 cameraMovementStep;

TEXTURE_SIZE(TargetSize, 1)
SCREEN_SIZE(ScreenSize)
SCREEN_POSITION(ScreenPosition)

float CalculateDissipationHeight(float2 uv)
{
    float noise = tex2D(noiseTexture, uv * float2(2, 0)).x;
    float dissipationHeight = noise * 0.2 + 0.2;
    
    return dissipationHeight;
}

float CalculateNextDensity(float originalDensity, float laplacian, float2 worldStableUv, bool tooFarAboveGround, bool liquidBelow, float tileProximityTaper, float originalVectorPotential)
{
    float noise = tex2D(noiseTexture, worldStableUv * 10 + time * float2(0.1, 0)).x;
    noise = tex2D(noiseTexture, worldStableUv * 4 + time * float2(0, -0.1) + noise * 0.12).x;
    noise = tex2D(noiseTexture, worldStableUv * (float2(2, 9) + time * float2(0, 0.2) + sin(noise * 12.56) * 0.07) * 1.6).x;
    noise = lerp(noise, 1, liquidBelow * 0.65);
    
    float nextDensity = originalDensity;
    
    // Add modulating density injections in accordance
    // with the noise from before.
    float mistCreationSpeed = (1 + liquidBelow * 1.5) * baseMistCreationSpeed;
    nextDensity += noise * (1 - tileProximityTaper) * (1 - tooFarAboveGround) * mistCreationSpeed;
    
    // Gradually dissipate density away over time.
    // This effect is magnified if really far
    // above ground or if the density got transported into
    // tiles.
    nextDensity *= lerp(1, 0.99, tooFarAboveGround);
    nextDensity -= originalDensity * (1 - globalDissipationFactor);
    
    nextDensity *= 1 - tileProximityTaper * 0.2;
    
    // Sand the density over slightly over
    // time with a mild Laplacian diffusion term.
    nextDensity += laplacian * densityDiffusionSmoothing;
    
    return nextDensity;
}

float CalculateNextVectorPotential(float originalVectorPotential, float laplacian, float2 worldStableUv, float originalDensity)
{
    float noise = tex2D(noiseTexture, worldStableUv * 43 + time * float2(0.08, 0)).x;
    noise = tex2D(noiseTexture, worldStableUv * 4 + time * float2(0, 0.08) + noise * 0.1).x;
    noise = tex2D(noiseTexture, worldStableUv * (float2(7, 6) + time * float2(0, -0.09) + sin(noise * 6.283) * 0.25) * 1.2).x;
    noise += cos(originalDensity * 12.56) * 0.06;
    
    // Inject a little bit of noise into the
    // potential.
    float nextVectorPotential = originalVectorPotential;
    nextVectorPotential += (noise * 2 - 1 + saturate(originalVectorPotential) * 0.25) * turbulence;
    
    // Sand the vector potential over slightly over
    // time with a mild Laplacian diffusion term.
    nextVectorPotential += laplacian * vectorPotentialDiffusionSmoothing;
    
    // Make the potential slowly decay to zero
    // over time.
    nextVectorPotential *= vectorPotentialDecayFactor;
    
    return nextVectorPotential;
}

float4 PixelShaderFunction(float2 uv : TEXCOORD0, float4 sampleColor : COLOR0) : COLOR0
{
    float2 baseSamplePoint = uv + cameraMovementStep / TargetSize;
    float4 previousData = tex2D(previousDataTexture, baseSamplePoint);
    
    float2 worldStableUv = (uv - 0.5) / zoom + 0.5 + ScreenPosition / TargetSize / zoom;
    float tileOpacity = tex2D(tileMaskTexture, uv).a;
    float tileProximityTaper = tileOpacity;
    
    float dissipationHeight = CalculateDissipationHeight(worldStableUv);
    bool tooFarAboveGround = tex2D(tileMaskTexture, uv + float2(0, dissipationHeight) / zoom.y).a <= 0;
    bool liquidBelow = tex2D(liquidMaskTexture, uv + float2(0, 0.085) / zoom.y).a > 0;
    
    float originalDensity = previousData.x;
    float originalVectorPotential = previousData.y;
    
    // Calculate the component-wise Laplacian
    // of the density and vector potential, for
    // diffuse effects later.
    float2 h = 1 / TargetSize;
    float4 left = tex2D(previousDataTexture, baseSamplePoint + float2(-h.x, 0));
    float4 right = tex2D(previousDataTexture, baseSamplePoint + float2(h.x, 0));
    float4 up = tex2D(previousDataTexture, baseSamplePoint + float2(0, -h.y));
    float4 down = tex2D(previousDataTexture, baseSamplePoint + float2(0, h.y));
    float4 laplacian = left + right + up + down - previousData * 4;
    
    // Determine the next density and vector
    // potential set for this pixel.
    float nextDensity = CalculateNextDensity(originalDensity, laplacian.x, worldStableUv, tooFarAboveGround, liquidBelow, tileProximityTaper, originalVectorPotential);
    float nextVectorPotential = CalculateNextVectorPotential(originalVectorPotential, laplacian.y, worldStableUv, originalDensity);
    return float4(nextDensity, nextVectorPotential, 0, 0);
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass) 
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction()) 
    END_PASS
END_TECHNIQUE
