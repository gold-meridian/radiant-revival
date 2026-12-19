using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics;

namespace RenderReprise.Common;

// Handles compositing world scene layers for post-processing effects.

partial class ChunkedWorldRenderer
{
    partial class WorldPass
    {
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

        public void DrawCompositeLayer(WorldSceneLayerTarget layer, RenderTarget2D target, bool clearTarget)
        {
            var padding = new Vector2(Main.offScreenRange);
            var source = chunk.Source;
            {
                source.Offset((Main.screenPosition - layer.Position).ToPoint());
            }

            using (new ChunkTargetScope(target))
            {
                if (clearTarget)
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

    public static event Action? OnChunkRendered;

    private static readonly Dictionary<object, RenderTargetLease> composites = new(ReferenceEqualityComparer.Instance);

    public static RenderTarget2D? CompositeLayer(WorldSceneLayerTarget layer)
    {
        return pass is not null && capture is null ? CompositeLayer(layer, pass.OriginalLayer(layer)) : null;
    }

    public static RenderTarget2D? CompositeLayer(WorldSceneLayerTarget layer, object key)
    {
        if (pass is null || capture is not null)
        {
            return null;
        }

        var target = GetOrCreateComposite(key, pass.Viewport, Main.offScreenRange, out var clear);
        {
            pass.DrawCompositeLayer(layer, target, clear);
        }
        return target;
    }

    public static void CompositeChunk(RenderTarget2D texture)
    {
        if (pass is null || capture is not null)
        {
            return;
        }

        var target = GetOrCreateComposite(texture, pass.Viewport, 0, out var clearTarget);
        using (new ChunkTargetScope(target))
        {
            if (clearTarget)
            {
                Graphics.Device.Clear(Color.Transparent);
            }

            pass.DrawChunk(texture, BlendState.Opaque);
        }
    }

    private static RenderTarget2D GetOrCreateComposite(object key, Point size, int padding, out bool clearTarget)
    {
        clearTarget = !composites.TryGetValue(key, out var lease);

        if (lease is not null)
        {
            return lease.Target;
        }

        var margin = padding * 2;
        {
            lease = RenderTargetPool.Shared.Rent(Graphics.Device, size.X + margin, size.Y + margin);
            {
                lease.Target.RenderTargetUsage = RenderTargetUsage.PreserveContents;
            }
        }

        composites.Add(key, lease);
        return lease.Target;
    }

    public static RenderTarget2D? GetCompositeLayer(WorldSceneLayerTarget layer)
    {
        return GetCompositeLayer((object)layer);
    }

    public static RenderTarget2D? GetCompositeLayer(object key)
    {
        return composites.GetValueOrDefault(key)?.Target;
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
