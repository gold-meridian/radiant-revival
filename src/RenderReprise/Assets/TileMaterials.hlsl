#include "common.h"
#include "TileMaterial.h"

float4x4 MatrixTransform;
sampler2D Image : register(s0);

struct VertexShaderOutput
{
    float4 position : POSITION;
    float4 color : COLOR0;
    float2 uv : TEXCOORD0;
    float4 albedoTint : TEXCOORD1;
    float emissionMask : TEXCOORD2;
};

struct PixelShaderOutput
{
    float4 original : COLOR0;
    float4 albedo : COLOR1;
    float4 independent : COLOR2;
    float4 emission : COLOR3;
};

VertexShaderOutput VertexShaderFunction(float3 position : POSITION, float4 color : COLOR0, float2 uv : TEXCOORD0)
{
    VertexShaderOutput o;
    {
        // Use z position to carry material information but zero it out before
        // giving it to the pixel shader.
        o.position = mul(float4(position.xy, 0, 1), MatrixTransform);
        o.uv = uv;
        o.color = color;
        o.albedoTint = DecodeAlbedoTint(position.z);
        o.emissionMask = position.z < 0;
    }
    return o;
}

PixelShaderOutput PixelShaderFunction(float4 color : COLOR0, float2 uv : TEXCOORD0, float4 albedoTint : TEXCOORD1, float emissionMask : TEXCOORD2)
{
    float4 texel = tex2D(Image, uv);

    PixelShaderOutput o;
    {
        o.original = texel * color;
        o.albedo = float4(texel.rgb * albedoTint.rgb * albedoTint.a, o.original.a);
        o.independent = float4(o.original.rgb * (1 - albedoTint.a), o.original.a);
        o.emission = float4(o.original.rgb * emissionMask, o.original.a);
    }
    return o;
}

BEGIN_TECHNIQUE(Materials)
    BEGIN_PASS(Draw)
        VERTEX_SHADER(compile vs_3_0 VertexShaderFunction())
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction())
    END_PASS
END_TECHNIQUE
