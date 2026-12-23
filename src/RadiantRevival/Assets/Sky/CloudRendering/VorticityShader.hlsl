#include "../../common.h"
#include "cloudSampling.h"

sampler2D densityVelocityFieldTexture : register(s0);

float2 globalAtlasGridSize;
float3 volumeSize;

float3 SampleVelocityEasy(float3 p)
{
    return Sample3D(densityVelocityFieldTexture, p, globalAtlasGridSize, volumeSize, true).xyz;
}

float4 PixelShaderFunction(float4 sampleColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float3 p = AtlasUvTo3D(uv, globalAtlasGridSize, volumeSize);
    
    float3 h = 1 / volumeSize;
    float3 halfH = h * 0.5;
    float3 velocityRight = SampleVelocityEasy(p + float3(h.x, 0, 0));
    float3 velocityLeft = SampleVelocityEasy(p + float3(-h.x, 0, 0));
    float3 velocityUp = SampleVelocityEasy(p + float3(0, h.y, 0));
    float3 velocityDown = SampleVelocityEasy(p + float3(0, -h.y, 0));
    float3 velocityForward = SampleVelocityEasy(p + float3(0, 0, h.z));
    float3 velocityBackward = SampleVelocityEasy(p + float3(0, 0, -h.z));
    
    float dwdy = velocityUp.z - velocityDown.z;
    float dvdz = velocityForward.y - velocityBackward.y;
    float dudz = velocityForward.x - velocityBackward.x;
    float dwdx = velocityRight.z - velocityLeft.z;
    float dvdx = velocityRight.y - velocityLeft.y;
    float dudy = velocityUp.x - velocityDown.x;
    
    return float4(dwdy - dvdz, dudz - dwdx, dvdx - dudy, 0) / float4(h * 2, 1);
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass)
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction())
    END_PASS
END_TECHNIQUE