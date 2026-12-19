using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Graphics;

namespace RenderReprise.Common;

public interface IChunkCache
{
    void Swap();
}

public readonly record struct ChunkCacheInfo(
    int Index,
    Point TargetSize,
    bool BorrowsVanillaLayers
);

partial class ChunkedWorldRenderer
{
    private record struct LayerTargets
    {
        public static LayerTargets Current => new()
        {
            SolidTiles = Main.tileTarget,
            NonSolidTiles = Main.tile2Target,
            Walls = Main.wallTarget,
            Water = Main.waterTarget,
            BackWater = Main.backWaterTarget,
            Background = Main.backgroundTarget,
        };

        public WorldSceneLayerTarget SolidTiles;
        public WorldSceneLayerTarget NonSolidTiles;
        public WorldSceneLayerTarget Walls;
        public WorldSceneLayerTarget Water;
        public WorldSceneLayerTarget BackWater;
        public WorldSceneLayerTarget Background;

        public readonly void Bind()
        {
            Main.tileTarget = SolidTiles;
            Main.tile2Target = NonSolidTiles;
            Main.wallTarget = Walls;
            Main.waterTarget = Water;
            Main.backWaterTarget = BackWater;
            Main.backgroundTarget = Background;
        }

        public readonly bool Matches(Point size)
        {
            return MatchesSize(SolidTiles)
                && MatchesSize(NonSolidTiles)
                && MatchesSize(Walls)
                && MatchesSize(Water)
                && MatchesSize(BackWater)
                && MatchesSize(Background);

            bool MatchesSize(WorldSceneLayerTarget layer)
            {
                return !layer.Texture.IsDisposed && !layer.IsContentLost && layer.Texture.Width == size.X && layer.Texture.Height == size.Y;
            }
        }
    }

    // "Special" lists for tile rendering, just animated stuff.
    private sealed class SpecialTileLists : IChunkCache
    {
        private int[] specialsCount;
        private Point[][] specialPositions;
        private Dictionary<Point, int> displayDollTileEntityPositions = [];
        private Dictionary<Point, int> hatRackTileEntityPositions = [];

        public SpecialTileLists()
        {
            var oldSpecialPositions = Main.instance.TilesRenderer._specialPositions;
            specialsCount = new int[oldSpecialPositions.Length];
            specialPositions = new Point[oldSpecialPositions.Length][];
            for (var i = 0; i < oldSpecialPositions.Length; i++)
            {
                specialPositions[i] = new Point[oldSpecialPositions[i].Length];
            }
        }

        public void Swap()
        {
            var renderer = Main.instance.TilesRenderer;
            Utils.Swap(ref specialsCount, ref renderer._specialsCount);
            Utils.Swap(ref specialPositions, ref renderer._specialPositions);
            Utils.Swap(ref displayDollTileEntityPositions, ref renderer._displayDollTileEntityPositions);
            Utils.Swap(ref hatRackTileEntityPositions, ref renderer._hatRackTileEntityPositions);
        }
    }

    private sealed class ChunkLayers : IDisposable
    {
        private readonly bool borrowedLayers;
        private readonly LayerTargets targets;
        private readonly List<IChunkCache> caches = [];

        private int boundCaches;
        private Vector2? backgroundOffset;

        public ChunkLayers(ChunkCacheInfo info)
        {
            borrowedLayers = info.BorrowsVanillaLayers;
            try
            {
                foreach (var create in cache_factories)
                {
                    if (create(info) is { } cache)
                    {
                        caches.Add(cache);
                    }
                }

                if (borrowedLayers)
                {
                    targets = LayerTargets.Current;
                    InvalidateLayers();
                    return;
                }

                targets.SolidTiles = CreateTarget();
                targets.NonSolidTiles = CreateTarget();
                targets.Walls = CreateTarget();
                targets.Water = CreateTarget();
                targets.BackWater = CreateTarget();
                targets.Background = CreateTarget();
            }
            catch
            {
                Dispose();
                throw;
            }

            return;

            WorldSceneLayerTarget CreateTarget()
            {
                return new WorldSceneLayerTarget(Graphics.Device, info.TargetSize.X, info.TargetSize.Y);
            }
        }

        public bool Matches(Point size)
        {
            return (!borrowedLayers || targets == LayerTargets.Current) && targets.Matches(size);
        }

        public void Bind(Vector2 offset)
        {
            targets.Bind();
            for (; boundCaches < caches.Count; boundCaches++)
            {
                caches[boundCaches].Swap();
            }

            Main.backgroundTargetSwap = targets.Background;
            if (backgroundOffset == offset)
            {
                return;
            }

            targets.Background._position = Vector2.Zero;
            backgroundOffset = offset;
        }

        public void Unbind()
        {
            var ex = default(Exception?);
            while (boundCaches > 0)
            {
                try
                {
                    caches[--boundCaches].Swap();
                }
                catch (Exception e)
                {
                    ex ??= e;
                }
            }

            if (ex is not null)
            {
                ExceptionDispatchInfo.Throw(ex);
            }
        }

        public void Dispose()
        {
            try
            {
                foreach (var cache in caches)
                {
                    (cache as IDisposable)?.Dispose();
                }
            }
            finally
            {
                if (!borrowedLayers)
                {
                    targets.SolidTiles?.Dispose();
                    targets.NonSolidTiles?.Dispose();
                    targets.Walls?.Dispose();
                    targets.Water?.Dispose();
                    targets.BackWater?.Dispose();
                    targets.Background?.Dispose();
                }
            }
        }
    }

    private static readonly List<ChunkLayers> gameplay_layers = [];
    private static readonly List<Func<ChunkCacheInfo, IChunkCache?>> cache_factories = [];

    public static void RegisterChunkCache(Func<ChunkCacheInfo, IChunkCache?> create)
    {
        cache_factories.Add(create);
    }

    private static ChunkLayers GetChunkLayers(Point viewport, int index)
    {
        var padding = Main.offScreenRange * 2;
        var size = new Point(viewport.X + padding, viewport.Y + padding);
        if (index < gameplay_layers.Count && !gameplay_layers[index].Matches(size))
        {
            TrimGameplayLayers(index);
        }

        if (index == gameplay_layers.Count)
        {
            var borrowForFirstChunk = index == 0 && LayerTargets.Current.Matches(size);
            {
                gameplay_layers.Add(new ChunkLayers(new ChunkCacheInfo(index, size, borrowForFirstChunk)));
            }
        }

        return gameplay_layers[index];
    }

    [OnUnload]
    private static void ReleaseLayers()
    {
        Main.OnRenderTargetsReleased -= ClearLayers;
        Main.RunOnMainThread(ClearLayers);
    }

    private static void ClearLayers()
    {
        cachedChunkView = null;
        TrimGameplayLayers(0);
    }

    private static void TrimGameplayLayers(int count)
    {
        while (gameplay_layers.Count > count)
        {
            var layers = gameplay_layers[^1];
            gameplay_layers.RemoveAt(gameplay_layers.Count - 1);
            layers.Dispose();
        }
    }
}
