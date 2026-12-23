using System;
using Microsoft.Xna.Framework;
using Terraria.Graphics.Light;

namespace RenderReprise.Common;

internal static class FullbrightLightMap
{
    private static readonly LightMap fullbright_light_map = new();

    static FullbrightLightMap()
    {
        EnsureLightMapSize(LightMap.DEFAULT_WIDTH, LightMap.DEFAULT_HEIGHT, firstInit: true);
    }

    [OnLoad]
    private static void ApplyHooks()
    {
        On_LightMap.Clear += (orig, self) =>
        {
            if (self == fullbright_light_map)
            {
                return;
            }

            orig(self);
        };
    }

    public static LightMap GetLightMap(int width, int height)
    {
        EnsureLightMapSize(width, height);
        return fullbright_light_map;
    }

    private static void EnsureLightMapSize(int width, int height, bool firstInit = false)
    {
        if (!firstInit && fullbright_light_map.Width >= width && fullbright_light_map.Height >= height)
        {
            return;
        }

        fullbright_light_map.SetSize(int.Max(width, fullbright_light_map.Width), int.Max(height, fullbright_light_map.Height));
        {
            fullbright_light_map._colors.AsSpan().Fill(Vector3.One);

            // Probably not necessary?  Only if somehow mutated :(
            // masks = new LightMaskMode[size];
        }
    }
}
