using Microsoft.Xna.Framework;
using Terraria;

namespace RenderReprise.Common;

partial class ChunkedWorldRenderer
{
    partial class WorldPass
    {
        private void PrepareLighting()
        {
            LightingEngine.TryGetCurrentEngine(out var engine);
            if (engine is { UsesUnscaledView: false })
            {
                engine.PrepareLighting(camera?.Area ?? Main.GetAreaToLight(), camera is not null);
                return;
            }

            try
            {
                Main.screenPosition = origin;
                Main.GameViewMatrix = chunkView;
                Main.screenWidth = grid.Size.X;
                Main.screenHeight = grid.Size.Y;

                var area = Main.GetAreaToLight();
                if (engine is null)
                {
                    LightingEngine.PrepareDefaultLighting(area, isCapture: camera is not null);
                }
                else
                {
                    engine.PrepareLighting(area, isCapture: camera is not null);
                }
            }
            finally
            {
                Main.screenWidth = Viewport.X;
                Main.screenHeight = Viewport.Y;
                Main.screenPosition = screenPosition;
                Main.GameViewMatrix = gameViewMatrix;
            }
        }
    }

    private static void LightTiles_OncePerView(On_Lighting.orig_LightTiles orig, Rectangle area)
    {
        if (pass is not { HasLighting: true })
        {
            orig(area);
        }
    }
}
