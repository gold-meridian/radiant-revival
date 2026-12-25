#ifndef TILEMATERIAL_H
#define TILEMATERIAL_H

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

// >= 1: RGB - 1 tint
//    0: no tint
//   -1: emitter, no tint
float4 DecodeAlbedoTint(float material)
{
    float packedTint = max(material - 1, 0);
    float greenAndBlue = RemoveLowByte(packedTint);
    float blue = RemoveLowByte(greenAndBlue);
    float3 tintBytes = float3(packedTint - greenAndBlue * 256, greenAndBlue - blue * 256, blue);
    return float4(tintBytes / 255, material > 0);
}

#endif // TILEMATERIAL_H