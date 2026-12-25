#include "../common.h"
#include "../../../RenderReprise/Assets/TileMaterial.h"
#include "TileLight.h"

sampler2D Image : register(s0);
float4x4 MatrixTransform;

struct VertexShaderInput
{
    float4 position : POSITION;
    float4 color : COLOR0;
    float2 uv : TEXCOORD0;
    float4 albedoTint : TEXCOORD1;
    float2 layerUv : TEXCOORD2;
};

VertexShaderInput VertexShaderFunction(float3 position : POSITION, float4 color : COLOR0, float2 uv : TEXCOORD0)
{
    VertexShaderInput o;
    {
        o.position = mul(float4(position.xy, 0, 1), MatrixTransform);
        o.layerUv = o.position.xy * float2(0.5, -0.5) + 0.5;
        o.uv = uv;
        o.color = color;
        o.albedoTint = DecodeAlbedoTint(position.z);
    }
    return o;
}

float4 PixelShaderFunction(float4 color : COLOR0, float2 uv : TEXCOORD0, float4 albedoTint : TEXCOORD1, float2 layerUv : TEXCOORD2) : COLOR0
{
    float4 texel = tex2D(Image, uv);
    float4 original = texel * color;
    float3 lit = ApplyTileLight(layerUv, original.rgb, texel.rgb * albedoTint.rgb, 0);
    return float4(albedoTint.a ? lit : original.rgb, original.a);
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(LightSprites)
        VERTEX_SHADER(compile vs_3_0 VertexShaderFunction())
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction())
    END_PASS
END_TECHNIQUE
