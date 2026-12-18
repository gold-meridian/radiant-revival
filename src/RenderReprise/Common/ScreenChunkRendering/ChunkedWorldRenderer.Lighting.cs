using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Graphics.Light;

namespace RenderReprise.Common;

partial class ChunkedWorldRenderer
{
    partial class WorldPass
    {
        private void PrepareLighting()
        {
            // Lighting can be processed over the entire visible area rather
            // than per-chunk, thankfully.
            var area = camera?.Area ?? Main.GetAreaToLight();

            // TODO: New engine hooks for this stuff, too.
            if (Lighting._activeEngine is LightingEngine engine)
            {
                if (camera is null)
                {
                    Lighting.LightTiles(area);

                    if (engine._activeProcessedArea.Contains(area))
                    {
                        return;
                    }
                }

                engine._state = LightingEngine.EngineState.Scan;
                Lighting.LightTiles(area);
                Lighting.LightTiles(area);
                return;
            }

            PrepareLegacyLighting();
        }

        private void PrepareLegacyLighting()
        {
            try
            {
                Main.screenPosition = origin;
                Main.GameViewMatrix = chunkView;
                Main.screenWidth = grid.Size.X;
                Main.screenHeight = grid.Size.Y;

                var area = Main.GetAreaToLight();
                if (Lighting._activeEngine is LegacyLighting legacy && (legacy._states.Length < Main.screenWidth / 16 + 100 || legacy._states[0].Length < Main.screenHeight / 16 + 100))
                {
                    var lights = legacy._tempLights;
                    {
                        legacy.Rebuild();
                        legacy._tempLights = lights;
                    }
                    Main.renderCount = 99;
                }

                var steps = camera is not null || Main.renderCount == 99 ? 3 : 1;
                for (var i = 0; i < steps; i++)
                {
                    Lighting.LightTiles(area);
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
