using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics;

namespace RenderReprise.Common;

// Handles compositing world scene layers for post-processing effects.

// TODO(perf): Decouple RtUsage from RtPool keying since those can be changed.

partial class ChunkedWorldRenderer
{
    partial class WorldPass
    {
        // TODO: Could be nice for mods to add their own layer associations?
        public WorldSceneLayerTarget OriginalLayer(WorldSceneLayerTarget layer)
        {
            if (layer == Main.tileTarget)
            {
                return originalLayers.SolidTiles;
            }

            if (layer == Main.tile2Target)
            {
                return originalLayers.NonSolidTiles;
            }

            if (layer == Main.wallTarget)
            {
                return originalLayers.Walls;
            }

            if (layer == Main.waterTarget)
            {
                return originalLayers.Water;
            }

            if (layer == Main.backWaterTarget)
            {
                return originalLayers.BackWater;
            }

            return layer == Main.backgroundTarget ? originalLayers.Background : layer;
        }

        public void DrawCompositeLayer(WorldSceneLayerTarget layer, RenderTarget2D target)
        {
            var padding = new Vector2(Main.offScreenRange);
            var source = chunk.Source;
            {
                source.Offset((Main.screenPosition - layer.Position).ToPoint());
            }

            using (new ChunkTargetScope(target))
            {
                if (chunkIndex == 0)
                {
                    Graphics.Device.Clear(Color.Transparent);
                }

                var sb = Main.spriteBatch;
                sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, PresentationSampler, DepthStencilState.None, RasterizerState.CullNone);
                {
                    sb.Draw(layer.Texture, padding + chunk.Destination * renderZoom, source, Color.White, 0f, Vector2.Zero, renderZoom, SpriteEffects.None, 0f);
                }
                sb.End();
            }
        }
    }

    private static readonly Dictionary<WorldSceneLayerTarget, RenderTargetLease> composites = [];

    public static RenderTarget2D? CompositeLayer(WorldSceneLayerTarget layer)
    {
        if (pass is null || capture is not null)
        {
            return null;
        }

        var key = pass.OriginalLayer(layer);
        if (!composites.TryGetValue(key, out var lease))
        {
            var margin = Main.offScreenRange * 2;
            var size = pass.Viewport;
            {
                lease = RenderTargetPool.Shared.Rent(Graphics.Device, size.X + margin, size.Y + margin);
                {
                    lease.Target.RenderTargetUsage = RenderTargetUsage.PreserveContents;
                }
            }
            composites.Add(key, lease);
        }

        pass.DrawCompositeLayer(layer, lease.Target);
        return lease.Target;
    }

    public static RenderTarget2D? GetCompositeLayer(WorldSceneLayerTarget layer)
    {
        return composites.GetValueOrDefault(layer)?.Target;
    }

    private static void ReleaseComposites()
    {
        foreach (var lease in composites.Values)
        {
            lease.Target.RenderTargetUsage = RenderTargetDescriptor.Default.Usage;
            lease.Dispose();
        }

        composites.Clear();
    }
}
