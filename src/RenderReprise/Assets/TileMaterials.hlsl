#include "common.h"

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

// TODO: If we ever switch to fnx, upgrade the shader model and get rid of this
//       workaround!!!!!
//
// fxc performs a rather common optimization of converting a division operation
// whose denominator is known at compile time to a simple multiplication of its
// reciprocal (x / n -> x * (1 / n)).  This is fine, normally, and fxc agrees
// and converts the following code just fine:
//   float greenAndBlue = floor(packedTint / 256);
//   float blue = floor(packedTint / 65536);
// 
// Mojoshader doesn't agree, however.  Its MOJOSHADER_printFloat function is
// less precise than expected, which means that -- despite our reciprocals being
// well within the capacity for representation by IEEE 754 -- they get
// unceremoniously and silently truncated:
//   1 / 16    -> 0.0625             (expected, fxc) -> 0.0625      (mojoshader)
//   1 / 256   -> 0.00390625         (expected, fxc) -> 0.003906249 (mojoshader)
//   1 / 65536 -> 0.0000152587890625 (expected, fxc) -> 0.000015258 (mojoshader)
// 
// These slight inaccuracies are exacerbated at byte boundaries due to using
// floor:
//   floor(32768 * 0.00390625)  = 128
//   floor(32768 * 0.003906249) = 127
// 
// We need to fix this so dividing by 16 twice (separately) to emulate shifting
// right 8 bits.  The consecutive floors prevent fxc from optimizing it into a
// division by 256.
// 
// Original function:
// https://github.com/icculus/mojoshader/blob/d4b40d87737d770fd62f256f9e718a65d223504f/mojoshader_common.c#L974
float RemoveLowByte(float packedColor)
{
    return floor(floor(packedColor / 16) / 16);
}

VertexShaderOutput VertexShaderFunction(float3 position : POSITION, float4 color : COLOR0, float2 uv : TEXCOORD0)
{
    VertexShaderOutput o;
    {
        // Use z position to carry material information but zero it out before
        // giving it to the pixel shader.
        o.position = mul(float4(position.xy, 0, 1), MatrixTransform);
        o.uv = uv;
        o.color = color;


        // TODO: Would be nice to have more sane operations in a higher shader
        //       model.
        float packedTint = max(position.z - 1, 0);
        float greenAndBlue = RemoveLowByte(packedTint);
        float blue = RemoveLowByte(greenAndBlue);
        float3 tintBytes = float3(packedTint - greenAndBlue * 256, greenAndBlue - blue * 256, blue);
        {
            o.albedoTint = float4(tintBytes / 255, position.z > 0);
            o.emissionMask = position.z < 0;
        }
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
