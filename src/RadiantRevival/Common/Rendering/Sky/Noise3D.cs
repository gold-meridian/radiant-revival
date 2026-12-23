using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent.RGB;
using Terraria.ModLoader;

namespace RadiantRevival.Common.Rendering.Sky;

/// <summary>
///     A simple provider for a FBM-generated 3D noise cube
///     texture.
/// </summary>
public static class Noise3D
{
    private static readonly Vector3[] gradient_possibilities =
    [
        new Vector3(1f, 1f, 0f),
        new Vector3(-1f, 1f, 0f),
        new Vector3(1f, -1f, 0f),
        new Vector3(-1f, -1f, 0f),

        new Vector3(1f, 0f, 1f),
        new Vector3(-1f, 0f, 1f),
        new Vector3(1f, 0f, -1f),
        new Vector3(-1f, 0f, -1f),

        new Vector3(0f, 1f, 1f),
        new Vector3(0f, -1f, 1f),
        new Vector3(0f, 1f, -1f),
        new Vector3(0f, -1f, -1f),

        new Vector3(1f, 1f, 0f),
        new Vector3(-1f, 1f, 0f),
        new Vector3(0f, -1f, 1f),
        new Vector3(0f, -1f, -1f),
    ];

    /// <summary>
    ///     The noise texture.
    /// </summary>
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.
    public static Texture3D Value
    {
        get;
        private set;
    }
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.

    [OnLoad(Side = ModSide.Client)]
    internal static void Load()
    {
        var size = 128;
        var inverseSize = 1f / size;
        var period = 3;
        var data = new float[size * size * size];
        for (var z = 0; z < size; z++)
        {
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var p = new Vector3(x, y, z) * inverseSize * period;
                    data[x + size * (y + size * z)] = CalculateFbmNoise(p, size, period);
                }
            }
        }

        Main.RunOnMainThread(() =>
        {
            Value = new Texture3D(Graphics.Device, size, size, size, false, SurfaceFormat.Single);
            Value.SetData(data);
        });
    }

    [OnUnload]
    internal static void Unload()
    {
        Main.RunOnMainThread(Value.Dispose);
    }

    private static float CalculateNoise(Vector3 p, int size, int period)
    {
        var x = (int)float.Floor(p.X);
        var y = (int)float.Floor(p.Y);
        var z = (int)float.Floor(p.Z);

        var uvw = new Vector3(p.X - x, p.Y - y, p.Z - z);
        var smoothUvw = new Vector3(SmootherStep(uvw.X), SmootherStep(uvw.Y), SmootherStep(uvw.Z));

        var wrappedX = x % period;
        var wrappedY = y % period;
        var wrappedZ = z % period;
        var nextWrappedX = (x + 1) % period;
        var nextWrappedY = (y + 1) % period;
        var nextWrappedZ = (z + 1) % period;

        var noise000 = CalculateRandomGradientDot(wrappedX, wrappedY, wrappedZ, uvw, size);
        var noise100 = CalculateRandomGradientDot(nextWrappedX, wrappedY, wrappedZ, uvw - Vector3.UnitX, size);
        var noise010 = CalculateRandomGradientDot(wrappedX, nextWrappedY, wrappedZ, uvw - Vector3.UnitY, size);
        var noise110 = CalculateRandomGradientDot(nextWrappedX, nextWrappedY, wrappedZ, uvw - new Vector3(1f, 1f, 0f), size);

        var noise001 = CalculateRandomGradientDot(wrappedX, wrappedY, nextWrappedZ, uvw - Vector3.UnitZ, size);
        var noise101 = CalculateRandomGradientDot(nextWrappedX, wrappedY, nextWrappedZ, uvw - new Vector3(1f, 0f, 1f), size);
        var noise011 = CalculateRandomGradientDot(wrappedX, nextWrappedY, nextWrappedZ, uvw - new Vector3(0f, 1f, 1f), size);
        var noise111 = CalculateRandomGradientDot(nextWrappedX, nextWrappedY, nextWrappedZ, uvw - Vector3.One, size);

        var xInterpolatedNoise00 = float.Lerp(noise000, noise100, smoothUvw.X);
        var xInterpolatedNoise10 = float.Lerp(noise010, noise110, smoothUvw.X);
        var xInterpolatedNoise01 = float.Lerp(noise001, noise101, smoothUvw.X);
        var xInterpolatedNoise11 = float.Lerp(noise011, noise111, smoothUvw.X);

        var yInterpolatedNoise0 = float.Lerp(xInterpolatedNoise00, xInterpolatedNoise10, smoothUvw.Y);
        var yInterpolatedNoise1 = float.Lerp(xInterpolatedNoise01, xInterpolatedNoise11, smoothUvw.Y);

        return float.Lerp(yInterpolatedNoise0, yInterpolatedNoise1, smoothUvw.Z) * 0.5f + 0.5f;
    }

    private static float CalculateFbmNoise(Vector3 p, int size, int period)
    {
        var sum = 0f;
        var frequency = 1;
        var amplitude = 0.5f;
        for (var i = 0; i < 2; i++)
        {
            sum += CalculateNoise(p * frequency, size, period * frequency) * amplitude;
            frequency *= 2;
            amplitude *= 0.5f;
        }

        return sum;
    }

    private static float CalculateRandomGradientDot(int x, int y, int z, Vector3 v, int size)
    {
        var noise = NoiseHelper.GetStaticNoise(x + size * (y + size * z));
        var gradientSelection = (int)(noise * gradient_possibilities.Length) % gradient_possibilities.Length;

        return Vector3.Dot(gradient_possibilities[gradientSelection], v);
    }

    private static float SmootherStep(float x) => x * x * x * (x * (x * 6f - 15f) + 10f);
}
