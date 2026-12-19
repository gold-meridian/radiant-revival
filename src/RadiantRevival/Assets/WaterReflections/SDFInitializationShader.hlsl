#include "../common.h"

sampler2D baseTexture : register(s0);

bool invert;

float4 PixelShaderFunction(float4 sampleColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 color = tex2D(baseTexture, uv);
    bool valid = invert ? (color.a < 0.4) : (color.a > 0.4);
    
    return valid ? float4(uv, 0, 0) : float4(-1, -1, 0, 0);
}

BEGIN_TECHNIQUE(Technique1) 
    BEGIN_PASS(AutoloadPass) 
        PIXEL_SHADER(compile ps_3_0 PixelShaderFunction()) 
    END_PASS
END_TECHNIQUE