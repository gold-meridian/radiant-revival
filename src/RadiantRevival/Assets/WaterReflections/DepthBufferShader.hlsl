#include "../common.h"

sampler baseTexture : register(s0);

float value;
float4x4 viewProjectionMatrix;

struct VertexShaderInput
{
    float3 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TextureCoordinates : TEXCOORD0;
};

struct VertexShaderOutput
{
    float4 Position : SV_POSITION;
    float4 Color : COLOR0;
    float2 TextureCoordinates : TEXCOORD1;
};

struct PixelShaderOutput
{
    float4 BaseOutput : SV_Target0;
    float4 Depth : SV_Target1;
};

VertexShaderOutput VertexShaderFunction(in VertexShaderInput input)
{
    VertexShaderOutput output = (VertexShaderOutput) 0;
    output.Position = mul(float4(input.Position, 1), viewProjectionMatrix);
    output.Color = input.Color;
    output.TextureCoordinates = input.TextureCoordinates;

    return output;
}

PixelShaderOutput PixelShaderFunction(VertexShaderOutput input)
{
    PixelShaderOutput output;
    output.BaseOutput = tex2D(baseTexture, input.TextureCoordinates) * input.Color;
    output.Depth = float4(value, 0, 0, 1);
    
    if (all(output.BaseOutput <= 0))
        discard;
    
    return output;
}

BEGIN_TECHNIQUE(Technique1)
    BEGIN_PASS(AutoloadPass)
        VERTEX_SHADER(compile vs_3_0 VertexShaderFunction())
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction())
    END_PASS
END_TECHNIQUE