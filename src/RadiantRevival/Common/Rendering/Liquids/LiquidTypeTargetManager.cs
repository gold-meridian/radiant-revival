using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RenderReprise.Common;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Liquid;
using Terraria.ID;
using Terraria.ModLoader;

namespace RadiantRevival.Common.Rendering.Liquids;

/// <summary>
///     The type responsible for the construction of
///     a dedicated render target that encodes
///     liquid type information on-screen.
/// </summary>
public static class LiquidTypeTargetManager
{
    private sealed class Data : IStatic<Data>
    {
        public static bool LoadOnMainThread => true;

        public required RenderTargetLease Target { get; init; }

        public static Data LoadData(Mod mod)
        {
            return new Data
            {
                Target = ScreenspaceTargetProvider.Shared.Create(Graphics.Device, RenderTargetDescriptor.DefaultPreserveContents),
            };
        }

        public static void UnloadData(Data data)
        {
            data.Target.Dispose();
        }
    }

    private readonly record struct Entry(Rectangle Bounds, Color Color);

    private sealed class LiquidCache : IChunkCache
    {
        private List<Entry> entries = [];

        public void Swap()
        {
            (entries, cache) = (cache, entries);
        }
    }

    /// <summary>
    ///     The render target associated with this manager.
    /// </summary>
    public static RenderTargetLease TargetLease => Data.Instance.Target;

    private static List<Entry> cache = [];

    [OnLoad]
    internal static void Load()
    {
        On_Main.RenderWater += CacheLiquidTypes;
        ChunkedWorldRenderer.RegisterChunkCache(static _ => new LiquidCache());
        ChunkedWorldRenderer.OnChunkLayersRendered += DrawChunk;
    }

    private static void CacheLiquidTypes(On_Main.orig_RenderWater orig, Main self)
    {
        orig(self);

        cache.Clear();

        var renderer = LiquidRenderer.Instance;
        var area = renderer.GetCachedDrawArea();

        var i = 0;
        for (var x = area.Left; x < area.Right; x++)
        for (var y = area.Top; y < area.Bottom; y++)
        {
            ref var liquid = ref renderer._drawCache[i++];
            if (!liquid.IsVisible || liquid.Type == LiquidID.Water)
            {
                continue;
            }

            var color = (int)liquid.Type switch
            {
                LiquidID.Lava => Color.Red,
                LiquidID.Honey => Color.Lime,
                LiquidID.Shimmer => Color.Blue,
                _ => Color.Transparent,
            };

            if (color == Color.Transparent)
            {
                continue;
            }

            var bounds = liquid.SourceRectangle;
            {
                bounds.Location = new Point(x * 16, y * 16) + liquid.LiquidOffset.ToPoint();
            }
            cache.Add(new Entry(bounds, color));
        }
    }

    private static void DrawChunk()
    {
        if (ChunkedWorldRenderer.CurrentChunk is not { } chunk)
        {
            return;
        }

        DrawMask(chunk);
    }

    public static void DrawMask(WorldChunk? chunk = null)
    {
        var clearTarget = chunk is null or { Index: 0 };
        if (!clearTarget && cache.Count == 0)
        {
            return;
        }

        using var scope = TargetLease.Scope(clearColor: clearTarget ? Color.Transparent : null);
        if (cache.Count == 0)
        {
            return;
        }

        var matrix = Main.GameViewMatrix.ZoomMatrix;
        var origin = Main.screenPosition.ToPoint();
        var clip = Rectangle.Empty;
        if (chunk is { } part)
        {
            matrix = Matrix.CreateScale(part.Zoom.X, part.Zoom.Y, 1f);
            origin = part.Origin.ToPoint();
            clip = part.Source;
            {
                clip.Offset(part.Offset);
            }
        }

        var sb = Main.spriteBatch;
        sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, null, matrix);
        {
            foreach (var entry in cache)
            {
                var bounds = entry.Bounds;
                {
                    bounds.Offset(-origin.X, -origin.Y);
                }

                if (chunk is not null)
                {
                    bounds = Rectangle.Intersect(bounds, clip);

                    if (bounds.IsEmpty)
                    {
                        continue;
                    }
                }

                sb.Draw(TextureAssets.MagicPixel.Value, bounds, entry.Color);
            }
        }
        sb.End();
    }
}
