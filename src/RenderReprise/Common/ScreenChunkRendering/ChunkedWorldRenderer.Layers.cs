using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Graphics;

namespace RenderReprise.Common;

partial class ChunkedWorldRenderer
{
    partial class WorldPass
    {
        private ChunkLayers? activeLayers;
        private LayerTargets originalLayers;
        private WorldSceneLayerTarget? originalBackgroundSwap;

        private void SelectChunkLayers()
        {
            // Special case for first chunk,
            if (chunkIndex == 0)
            {
                originalLayers = LayerTargets.Current;
                originalBackgroundSwap = Main.backgroundTargetSwap;
            }

            var layers = GetChunkLayers(Viewport, chunkIndex);
            {
                activeLayers?.SwapTileLists();
                activeLayers = layers;
            }
            layers.Bind(Main.screenPosition - Anchor);
        }

        private void RestoreLayers()
        {
            if (originalBackgroundSwap is null)
            {
                return;
            }

            Main.instance.ApplyPendingBackgroundTargetSwap();
            activeLayers?.SwapTileLists();
            originalLayers.Bind();
            Main.backgroundTargetSwap = originalBackgroundSwap;
        }

        private void RenderChunkLayers()
        {
            var oldRenderCount = Main.renderCount;
            try
            {
                ScheduleLayers(oldRenderCount);
                Main.instance.RenderToTargets();
            }
            finally
            {
                Main.instance.ApplyPendingBackgroundTargetSwap();
                Main.renderCount = oldRenderCount;
            }
        }

        private void ScheduleLayers(int renderCount)
        {
            // Mirrors vanilla/tMod layer refreshing logic which is synced
            // through lighting frames (renderCount).  This is good since it
            // spreads work across actual layers as they're rendered.
            if (camera is not null || forceLayerRefresh || Main.tileTarget.Position == Vector2.Zero)
            {
                InvalidateLayers();
            }
            else
            {
                switch (renderCount)
                {
                    case 0:
                        Main.tile2Target._position = Vector2.Zero;
                        break;

                    case 2:
                        Main.backgroundTarget._position = Vector2.Zero;
                        break;

                    case 3:
                        Main.tileTarget._position = Main.wallTarget._position = Vector2.Zero;
                        break;
                }
            }

            // RenderWater is responsible for the liquid cache which is used by
            // multiple layers so needs some special logic.
            var refreshWater = renderCount == 1 || Main.waterTarget.IsPartiallyOffscreen || Main.backWaterTarget.IsPartiallyOffscreen;
            {
                Main.renderCount = refreshWater ? 1 : 0;
            }

            if (refreshWater)
            {
                Main.backWaterTarget._position = Vector2.Zero;
            }
        }
    }

    private static void InvalidateLayers()
    {
        Main.instance.ApplyPendingBackgroundTargetSwap();
        Main.tileTarget._position = Vector2.Zero;
        Main.tile2Target._position = Vector2.Zero;
        Main.waterTarget._position = Vector2.Zero;
        Main.backWaterTarget._position = Vector2.Zero;
        Main.backgroundTarget._position = Vector2.Zero;
        Main.wallTarget._position = Vector2.Zero;
    }
}
