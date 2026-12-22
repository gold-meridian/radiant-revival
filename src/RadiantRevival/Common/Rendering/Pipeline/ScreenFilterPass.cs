using System;
using Terraria.Graphics.Effects;

namespace RadiantRevival.Common;

/// <summary>
///     Tracks what screen effects have been applied for a capture/filter pass.
/// </summary>
public static class ScreenFilterPass
{
    [Flags]
    public enum Effect : byte
    {
        WaterReflections = 1 << 0,
        Rain = 1 << 1,
        RainReflections = 1 << 2,
        LensFlare = 1 << 3,
    }

    private static Effect applied;

    [OnLoad]
    private static void Load()
    {
        On_FilterManager.EndCapture_RenderTarget2D_RenderTarget2D_RenderTarget2D_Vector2_Vector2_Vector2 += (orig, self, final, first, second, screenSize, sceneSize, offset) =>
        {
            var previous = applied;
            try
            {
                applied = default(Effect);
                orig(self, final, first, second, screenSize, sceneSize, offset);
            }
            finally
            {
                applied = previous;
            }
        };
    }

    public static bool TryBegin(Effect effect)
    {
        if ((applied & effect) != 0)
        {
            return false;
        }

        applied |= effect;
        return true;
    }
}
