#include "../../common.h"
#include "cloudSampling.h"

sampler2D densityVelocityFieldTexture : register(s0);
sampler3D noiseTexture : register(s1);
sampler2D humidityTarget : register(s2);
sampler2D temperatureTarget : register(s3);

float time;
float buoyancyReferenceTemperature;
float condensationCoefficient;
float maxWindShearAngle;
float turbulentRollNoiseInfluenceInterpolant;
float secondaryMotionSpeedFactor;
float2 windShearSpeedRanges;
float2 globalAtlasGridSize;
float3 volumeSize;
float4 velocityFlowData;
float4 velocitySpeedDataA;
float4 velocitySpeedDataB;

float CalculateCondensationPotential(float humidity, float temperature, float condensationCoefficient)
{
    // Determine how much the clouds should condensate
    // based on proximity from a saturation humidity value.
    float saturationHumidity = exp(-condensationCoefficient * temperature);
    return pow(saturate(humidity - saturationHumidity), 1.5);
}

float3 CalculateCurlNoiseInfluence(float3 p, float3 h, float density, float3 densityGradient)
{
    float3 noisePosition = (p + float3(velocityFlowData.yzw) * time) * velocityFlowData.x * float3(2, 1, 1) * 0.3;
    float3 noiseOffsetStep = h * velocityFlowData.x;
    
    // Basic noise calculations and an assocated gradient.
    // Pretty standard!
    float noiseCenter = tex3D(noiseTexture, noisePosition);
    float noiseLeft = tex3D(noiseTexture, noisePosition + float3(-noiseOffsetStep.x, 0, 0)).x;
    float noiseRight = tex3D(noiseTexture, noisePosition + float3(noiseOffsetStep.x, 0, 0)).x;
    float noiseUp = tex3D(noiseTexture, noisePosition + float3(0, -noiseOffsetStep.y, 0)).x;
    float noiseDown = tex3D(noiseTexture, noisePosition + float3(0, noiseOffsetStep.y, 0)).x;
    float noiseBackward = tex3D(noiseTexture, noisePosition + float3(0, 0, noiseOffsetStep.z)).x;
    float noiseForward = tex3D(noiseTexture, noisePosition + float3(0, 0, -noiseOffsetStep.z)).x;
    float3 noiseGradient = float3(noiseRight - noiseLeft, noiseDown - noiseUp, noiseForward - noiseBackward) / (h * 2);
    
    // Calculate modulated scalar potential values in relation to
    // the density, using a trivial parabola to implicitly
    // bias results in relation to a midpoint density of 0.5.
    // Due to the construction of this value and the
    // derivative, causing noise to be strongest at density
    // boundaries, and roll to be strongest elsewhere, with
    // an innate directional variances due to how the derivative is
    // constructed (specifically being negative when density is one and positive
    // when it is zero).
    float densityPotential = density * (1 - density);
    float densityPotentialDerivative = 1 - density * 2;
    
    // Calculate the random noise gradient part in relation
    // to the density potential, and then do the same
    // for the density gradient.
    // The innate influences of such are tunable by
    // the influence interpolant inform.
    float rollInterpolant = 1 - turbulentRollNoiseInfluenceInterpolant;
    float3 noisePart = noiseGradient * (turbulentRollNoiseInfluenceInterpolant + rollInterpolant * densityPotential);
    float3 rollPart = densityGradient * rollInterpolant * densityPotentialDerivative * noiseCenter;
    
    // Calculate the localized spin axis for the force
    // in accordance with the noise, and the altitude, so
    // as to create some neat swirling height variance.
    float axisAngle = noiseCenter * 6.283 - p.y * 3.141 + time * 3;
    float3 rotationAxis = normalize(float3(cos(axisAngle), 0, sin(axisAngle)));
    
    // Combine the original calculations via cross
    // product in relation to the axis angle to add
    // some SPIN!!
    return cross(noisePart + rollPart, rotationAxis);
}

float4 PixelShaderFunction(float4 sampleColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float3 p = AtlasUvTo3D(uv, globalAtlasGridSize, volumeSize);
    float humidity = tex2D(humidityTarget, uv).x;
    float temperature = tex2D(temperatureTarget, uv).x;
    
    // Separately store all relevant speed factors, unboxed
    // from the otherwise opaque float4s that house them
    // together.
    // Also spaceInterpolant is here too I guess. The oddball...
    float spaceInterpolant = 1 - p.y;
    float windSpeed = velocitySpeedDataA.x;
    float curlInfluenceSpeed = velocitySpeedDataA.y;
    float buoyancyIntensity = velocitySpeedDataA.z;
    float condensationSpeed = velocitySpeedDataA.w;
    
    float density = tex2Dlod(densityVelocityFieldTexture, float4(uv, 0, 0)).w;
    float3 velocity = 0;
    
    // Apply wind, with a little bit of shearing
    // the higher up the point is in space.
    float windShear = lerp(windShearSpeedRanges.x, windShearSpeedRanges.y, spaceInterpolant);
    float shearAngle = spaceInterpolant * maxWindShearAngle;
    float3 windDirection = float3(cos(shearAngle), 0, sin(shearAngle));
    velocity += windDirection * windSpeed * windShear / secondaryMotionSpeedFactor * 0.19;
    
    // Make clouds vertically adhere to buoyancy in
    // accordance with the temperature.
    float buoyancy = (temperature - buoyancyReferenceTemperature) * 0.009;
    velocity.y -= buoyancy * buoyancyIntensity;
    
    // Also adhere to the condensation potential to try
    // and incentivize the creation of larger-scale
    // cumulonimbus clouds as needed.
    float condensationPotential = CalculateCondensationPotential(humidity, temperature, condensationCoefficient);
    velocity.y += condensationPotential * condensationSpeed;
    
    // Avoid settling too low to the horizon.
    float horizonInterpolant = pow(smoothstep(0.1, 0, spaceInterpolant), 1.5);
    velocity.y -= horizonInterpolant * 0.5;
    
    // Apply curling motion to the clouds to
    // introduce turbulence.
    float3 h = 4 / volumeSize;
    float leftDensity = Sample3D(densityVelocityFieldTexture, p + float3(-h.x, 0, 0), globalAtlasGridSize, volumeSize, true).w;
    float rightDensity = Sample3D(densityVelocityFieldTexture, p + float3(h.x, 0, 0), globalAtlasGridSize, volumeSize, true).w;
    float upDensity = Sample3D(densityVelocityFieldTexture, p + float3(0, -h.y, 0), globalAtlasGridSize, volumeSize, true).w;
    float downDensity = Sample3D(densityVelocityFieldTexture, p + float3(0, h.y, 0), globalAtlasGridSize, volumeSize, true).w;
    float backwardDensity = Sample3D(densityVelocityFieldTexture, p + float3(0, 0, -h.z), globalAtlasGridSize, volumeSize, true).w;
    float forwardDensity = Sample3D(densityVelocityFieldTexture, p + float3(0, 0, h.z), globalAtlasGridSize, volumeSize, true).w;
    float3 densityGradient = float3(rightDensity - leftDensity, downDensity - upDensity, forwardDensity - backwardDensity);   
    velocity += CalculateCurlNoiseInfluence(p, h, density, densityGradient) * curlInfluenceSpeed * pow(1.01 - saturate(abs(windSpeed)), 4);
    
    return float4(velocity * secondaryMotionSpeedFactor, density);
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass)
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction())
    END_PASS
END_TECHNIQUE