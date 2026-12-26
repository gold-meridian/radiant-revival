#include "../common.h"
#include "../tmlbuild.h"

sampler2D screenTexture : register(s0);
sampler2D waterMask : register(s1);
sampler2D waterMaskSdf : register(s2);
sampler2D intimidatingDepthBuffer : register(s3);
sampler2D noiseTexture : register(s4);
sampler2D waterDistortionTexture : register(s5);
sampler2D liquidTypeMask : register(s6);
sampler2D lightTexture : register(s7);

float perspectiveWarpIntensity;
float horizonLineY;
float maxReflectionIntensity;
float surfaceTurbulenceTime;
float surfaceTurbulence;
float reflectionVerticalScrunchingFactor;
float reflectionLightSharpnessFactor;
float2 zoom;
float2 screenPosition;
float2 screenSize;
float4 lightMapTransform;
float4 baseTileLight;

float2 CalculateReflectedUv(float2 uv, float2 reflectionOrigin)
{
    float distanceBelowReflection = reflectionOrigin.y - uv.y;
    float perspectiveProjection = 1 - perspectiveWarpIntensity * distanceBelowReflection;
    float x = reflectionOrigin.x + (uv.x - reflectionOrigin.x) / perspectiveProjection;
    float y = reflectionOrigin.y + distanceBelowReflection / perspectiveProjection * reflectionVerticalScrunchingFactor;
    
    return float2(x, y);
}

float CalculateLineY(float2 uv)
{
    // Take an average sample along the SDF
    // because it's a bit sharp otherwise.
    float2 seed = 0;
    float opacitySum = 0;
    float2 h = 0.0008;
    
    [unroll]
    for (int x = -1; x <= 1; x++)
    {
        [unroll]
        for (int y = -2; y <= 2; y++)
        {
            float2 localUv = uv + float2(x, y) * h;
            float localOpacity = tex2D(waterMask, localUv).a;
            seed += tex2D(waterMaskSdf, localUv).xy * localOpacity;
            opacitySum += localOpacity;
        }
    }
    
    return seed.y / opacitySum;
}

float CalculateParallax(float depth)
{
    return smoothstep(0.4, 0.1, depth) * 0.8;
}

float2 CalculateParallaxedReflectionUv(float2 uv)
{
    // Apply an iterative fixed point process to
    // approach a stable point that respects
    // reflection restrictions bidirectionally, firstly
    // from the perspective of where the UVs where, and
    // secondly where they'll end up being.
    float2 baseOrigin = float2(0.5, CalculateLineY(uv));
    float2 result = CalculateReflectedUv(uv, baseOrigin);
    float baseDepth = tex2D(intimidatingDepthBuffer, result).x;
    float baseParallax = CalculateParallax(baseDepth);
    if (baseParallax <= 0.1)
        return result;
    
    [unroll(8)]
    for (int i = 0; i < 8; i++)
    {
        float depth = tex2D(intimidatingDepthBuffer, result).x;
        float parallax = CalculateParallax(depth);
        
        // Fake hack to try and get around the parallax
        // messing with the line in far zoom-out
        // contexts.
        parallax *= smoothstep(1.6, 0.5, 1 / zoom.y);
        
        float2 adjustedOrigin = baseOrigin;
        adjustedOrigin.y = lerp(baseOrigin.y, horizonLineY, parallax);
        
        result = CalculateReflectedUv(uv, adjustedOrigin);
    }
    
    return result;
}

float2 CalculateWaterTurbulenceDistortion(float2 uv)
{
    float waterDepth = distance(uv.y, CalculateParallaxedReflectionUv(uv).y);
    
    float2 offset = 0;
    float2 worldStableUv = (uv - 0.5) / zoom + 0.5 + screenPosition / screenSize;
    
    // Apply gentle horizontal swaying waves.
    float softWave = cos(-surfaceTurbulenceTime + uv.y * 72) + cos(-surfaceTurbulenceTime * 1.75 + uv.y * 132);
    offset.x += softWave * 0.0024;
    
    // Apply a bit of noise-based turbulence.
    float noise = tex2D(noiseTexture, worldStableUv * 8 + surfaceTurbulenceTime * float2(0.04, 0.03)).x;
    noise = tex2D(noiseTexture, worldStableUv * 6 + surfaceTurbulenceTime * float2(0.05, -0.024) + noise * 0.2).x;
    float2 surfaceTurbulenceOffset = noise.xx * surfaceTurbulence * float2(2, 1) / screenSize;
    offset += surfaceTurbulenceOffset * smoothstep(0, 0.03, waterDepth);
    
    // Calculate the influence of the standard
    // water distortion texture.
    float4 distortionData = tex2D(waterDistortionTexture, uv);
    float2 distortionOffset = float2(distortionData.r - 0.5, distortionData.g - 0.5);
    float2 distortionDirection = normalize(distortionOffset);
    float distortionIntensity = length(distortionOffset) * 0.04;
    offset += distortionDirection * smoothstep(0.5, 0.1, length(distortionOffset)) * distortionIntensity;
    
    if (tex2D(waterMask, uv + offset).a <= 0)
        return 0;
    
    return offset * zoom * 0.56;
}

float OverlayBlend(float a, float b)
{
    return lerp(a * b * 2, 1 - (1 - a) * (1 - b) * 2, a >= 0.5);
}

float3 OverlayBlend(float3 a, float3 b)
{
    return float3(OverlayBlend(a.r, b.r), OverlayBlend(a.g, b.g), OverlayBlend(a.b, b.b));
}

float4 ApplyPostProcessing(float4 baseResult, bool shimmer)
{
    float4 postProcessedResult = baseResult;
    
    return postProcessedResult;
}

float4 PixelShaderFunction(float2 uv : TEXCOORD0, float4 sampleColor : COLOR0, float2 position : SV_Position) : COLOR0
{
    float2 offsetUv = uv + CalculateWaterTurbulenceDistortion(uv);
    float4 baseColor = tex2D(screenTexture, uv);
    
    float maskOpacity = tex2D(waterMask, uv).a;
    float4 liquidTypeData = tex2D(liquidTypeMask, uv);
    float4 lightData = tex2D(lightTexture, position * lightMapTransform.xy + lightMapTransform.zw);
    
    bool lava = liquidTypeData.r >= 0.01;
    bool honey = liquidTypeData.g >= 0.01;
    bool shimmer = liquidTypeData.b >= 0.01;
    
    if (lava || honey || shimmer)
        return baseColor;
    
    // Determine the local location of
    // reflections and the corresponding warped UVs to
    // match.
    float2 reflectionOrigin = float2(0.5, CalculateLineY(uv));
    float2 reflectedUv = CalculateParallaxedReflectionUv(offsetUv);
    
    if (tex2D(waterMask, reflectedUv).a > 0)
    {
        float originDistance = distance(reflectedUv.y, reflectionOrigin.y);
        reflectedUv.y = reflectionOrigin.y - originDistance;
    }
    
    bool applyReflections = uv.y > reflectionOrigin.y;
    
    float reflectionInterpolant = smoothstep(0, 0.01, maskOpacity) * maxReflectionIntensity;
    
    // Determine how dark the pixel should be based on how deep
    // it is in the water.
    float waterDepth = distance(uv.y, reflectionOrigin.y) / zoom.y;
    float depthTaperProgress = smoothstep(0.16, 0.3, waterDepth);
    float darkeningFactor = lerp(1, 0.1, depthTaperProgress);

    // Don't darken pixels that aren't in the reflection
    // mask cutout area, obviously.
    darkeningFactor = lerp(darkeningFactor, 1, maskOpacity <= 0);
    
    // Combine things together.
    float4 reflectedColor = tex2D(screenTexture, reflectedUv);
    
    float baseBrightness = dot(baseColor.rgb, float3(0.3, 0.6, 0.1));
    darkeningFactor *= smoothstep(0, 0.01, baseBrightness);
    
    float reflectionBrightness = dot(reflectedColor.rgb, float3(0.3, 0.6, 0.1));
    float brightnessDifference = reflectionBrightness - baseBrightness;
    float relativeLightIntensity = smoothstep(0.1, 0.4, dot((lightData / baseTileLight).rgb, 0.333));
    
    // Make relatively bright pixels brighter in the reflection
    // since it looks pretty.
    // The division by 0.25 + baseBrightness exists as a normalization
    // factor so that alright bright daytime scenes
    // are influenced less, but nighttime scenes get
    // more pronounced lighting, making things like stars
    // more obvious in the reflection.
    reflectedColor *= 1 + pow(max(0, brightnessDifference / (0.25 + baseBrightness * 3)), 2.7) * reflectionLightSharpnessFactor;
    
    float edgeTaper = smoothstep(0, 0.1, reflectedUv.x) * smoothstep(1, 0.9, reflectedUv.x) *
                      smoothstep(0, 0.1, reflectedUv.y) * smoothstep(1, 0.9, reflectedUv.y);
    
    float4 result = lerp(baseColor, reflectedColor, applyReflections * reflectionInterpolant * darkeningFactor * edgeTaper * relativeLightIntensity);
    result = lerp(result, ApplyPostProcessing(result, shimmer), maskOpacity > 0);
    
    return result;
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass) 
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction()) 
    END_PASS
END_TECHNIQUE
