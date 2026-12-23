#ifndef _CLOUD_SAMPLING_H
#define _CLOUD_SAMPLING_H

float3 AtlasUvTo3D(float2 uv, float2 globalAtlasGridSize, float3 volumeSize)
{
    float2 gridPosition = uv * globalAtlasGridSize;
    float2 tileIndex = floor(gridPosition);
    float2 localUv = gridPosition - tileIndex;

    float index = tileIndex.y * globalAtlasGridSize.x + tileIndex.x;
    return float3(localUv, (index + 0.5) / volumeSize.z);
}

float2 SliceToAtlasUv(float2 uv, float sliceIndex, float2 globalAtlasGridSize, float3 volumeSize)
{
    float column = fmod(sliceIndex, globalAtlasGridSize.x);
    float row = floor(sliceIndex / globalAtlasGridSize.x);

    return (float2(column, row) + uv) / globalAtlasGridSize;
}

float4 Sample3D(sampler2D s, float3 p, float2 globalAtlasGridSize, float3 volumeSize, bool linearSampling)
{
    p = frac(p);

    float z = p.z * volumeSize.z - 0.5;
    float zStart = floor(z);
    float zEnd = zStart + 1;

    zStart = fmod(zStart + volumeSize.z, volumeSize.z);
    zEnd = fmod(zEnd + volumeSize.z, volumeSize.z);

    float2 uvStart = SliceToAtlasUv(p.xy, zStart, globalAtlasGridSize, volumeSize);
    float2 uvEnd = SliceToAtlasUv(p.xy, zEnd, globalAtlasGridSize, volumeSize);

    float4 sampleStart = tex2Dlod(s, float4(uvStart, 0, 0));
    float4 sampleEnd = tex2Dlod(s, float4(uvEnd, 0, 0));

    float zInterpolant = lerp(frac(z) >= 0.5, frac(z), linearSampling);
    return lerp(sampleStart, sampleEnd, frac(zInterpolant));
}

float3 CalculateVorticityConfinedVelocity(sampler2D vorticitySampler, float3 velocity, float3 p, float2 globalAtlasGridSize, float3 volumeSize, float strength)
{
    float3 h = 1 / volumeSize;
    float3 centerVorticity = Sample3D(vorticitySampler, p, globalAtlasGridSize, volumeSize, true).xyz;
    float rightVorticity = length(Sample3D(vorticitySampler, p + float3(h.x, 0, 0), globalAtlasGridSize, volumeSize, true).xyz);
    float leftVorticity = length(Sample3D(vorticitySampler, p + float3(-h.x, 0, 0), globalAtlasGridSize, volumeSize, true).xyz);
    float upVorticity = length(Sample3D(vorticitySampler, p + float3(0, h.y, 0), globalAtlasGridSize, volumeSize, true).xyz);
    float downVorticity = length(Sample3D(vorticitySampler, p + float3(0, -h.y, 0), globalAtlasGridSize, volumeSize, true).xyz);
    float forwardVorticity = length(Sample3D(vorticitySampler, p + float3(0, 0, h.z), globalAtlasGridSize, volumeSize, true).xyz);
    float backwardVorticity = length(Sample3D(vorticitySampler, p + float3(0, 0, -h.z), globalAtlasGridSize, volumeSize, true).xyz);

    float3 gradient = float3(rightVorticity - leftVorticity, upVorticity - downVorticity, forwardVorticity - backwardVorticity) / (h * 2);
    float gradientLength = length(gradient);
    if (gradientLength < 0.001)
        return velocity;

    float3 normalizedGradient = gradient / gradientLength;

    return velocity + h * cross(normalizedGradient, centerVorticity) * strength;
}

#endif // _CLOUD_SAMPLING_H