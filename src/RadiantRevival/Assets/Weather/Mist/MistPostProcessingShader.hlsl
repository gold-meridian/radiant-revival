#include "../../common.h"

sampler2D baseTexture : register(s0);
sampler2D noiseTexture : register(s1);
sampler2D lightTexture : register(s2);

float time;
float2 zoom;
float2 sunDirection;
float4 ambientLight;
float4 lightTransform;

TEXTURE_SIZE(TargetSize, 0)
SCREEN_SIZE(ScreenSize)
SCREEN_POSITION(ScreenPosition)

float SampleNoise(float2 p)
{
    float2 pixelationFactor = 1 / TargetSize;
    p = round(p / pixelationFactor) * pixelationFactor;
    
    p.x += tex2D(noiseTexture, p * 3).x * 0.07;
    p.y += tex2D(noiseTexture, p * 4).x * 0.08;
    
    float result = 0;
    float amplitude = 0.5;
    float frequency = 20;
    for (int i = 0; i < 5; i++)
    {
        result += tex2D(noiseTexture, (p + result * 0.1) * frequency).x * amplitude;
        amplitude *= 0.5;
        frequency *= 2;
    }
    
    return result;
}

float3 SampleIridescence(float2 p, float shimmerPrevalence)
{
    float shimmerCloseness = 7200;
    float hashR = SampleNoise(p);
    float hashG = SampleNoise(p + float2(-1, hashR) / shimmerCloseness);
    float hashB = SampleNoise(p + float2(hashG, 1) / shimmerCloseness);
    
    float3 hashes = float3(hashR, hashG, hashB);
    hashes = sin(hashes * 24 + time * 0.04 + length(ScreenPosition) / 4600) * 0.5 + 0.5;
    
    return smoothstep(0.9, 1, pow(hashes, 1000 - pow(shimmerPrevalence, 2) * 750));
}

float4 PixelShaderFunction(float2 uv : TEXCOORD0, float4 sampleColor : COLOR0, float2 position : SV_Position) : COLOR0
{
    float2 direction = normalize(uv - float2(0.5, 0.25));
    float sunOrthogonality = dot(direction, sunDirection);
    float shimmerPrevalence = pow(abs(sunOrthogonality), 3.4);
    
    float4 tileLight = tex2D(lightTexture, position * lightTransform.xy + lightTransform.zw);
    float lightCoefficient = length(saturate(tileLight / ambientLight)) * 0.5;
    lightCoefficient = smoothstep(0.1, 1, pow(lightCoefficient, 2.5));
    
    float2 worldStableUv = (uv + ScreenPosition / TargetSize) / zoom;
    
    float density = tex2D(baseTexture, uv).x;
    
    // Bias the visual density towards a
    // midpoint so as to reduce variance in
    // the fog visuals and more it feel more
    // diffused.
    float visualDensity = lerp(density, 0.4, smoothstep(0, 0.3, density) * 0.5);
    
    float4 mistColor = visualDensity * sampleColor;
    
    float2 h = 1 / TargetSize;
    float left = tex2D(baseTexture, uv + float2(-h.x, 0)).x;
    float right = tex2D(baseTexture, uv + float2(h.x, 0)).x;
    float up = tex2D(baseTexture, uv + float2(0, -h.y)).x;
    float down = tex2D(baseTexture, uv + float2(0, h.y)).x;
    float2 densityGradient = float2(right - left, down - up) / (h * 2);
    float turbulentChurn = length(densityGradient) * 0.005;
    
    // uv is used over worldStableUv here deliberately, so
    // as to allow the iridescent shimmers to have the
    // appearance of rapidly shifting according to viewing position.
    float iridescenceFieldNoise = tex2D(noiseTexture, uv * 2 - time * 0.023).x;
    iridescenceFieldNoise = tex2D(noiseTexture, uv * 4 + iridescenceFieldNoise * 0.05 + time * 0.015).x;
    float iridescenceField = smoothstep(0.4, 0.9, iridescenceFieldNoise);
    
    // Apply iridescent shimmers in the fog.
    // Their intensity varies randomly according to
    // a field, alongside the density and its gradient.
    // This incentivizes creating shimmers where
    // fog is rapidly changing and dense, and is most
    // prevalent over bodies of water, assuming the
    // light shine direction lines up right.
    float3 iridescentShimmer = SampleIridescence(worldStableUv, shimmerPrevalence);
    mistColor.rgb += iridescentShimmer * visualDensity * turbulentChurn * iridescenceField * 0.425;
    
    return mistColor * lightCoefficient;
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass) 
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction()) 
    END_PASS
END_TECHNIQUE
