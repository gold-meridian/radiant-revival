using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Graphics;

namespace RenderReprise.Common;

partial class ChunkedWorldRenderer
{
    // TODO: APIs for inserting extra stuff into LayerTargets, SpecialTileLists.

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
    private sealed class SpecialTileLists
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
        private readonly LayerTargets targets;
        private readonly SpecialTileLists? tileLists;
        private Vector2? backgroundOffset;

        public ChunkLayers(Point size, bool borrowForFirstChunk)
        {
            // First chunk gets to reuse already-calculated state if sizes
            // match.
            if (borrowForFirstChunk)
            {
                targets = LayerTargets.Current;
                InvalidateLayers();
                return;
            }

            tileLists = new SpecialTileLists();
            try
            {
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
                return new WorldSceneLayerTarget(Graphics.Device, size.X, size.Y);
            }
        }

        public bool Matches(Point size)
        {
            return (tileLists is not null || targets == LayerTargets.Current) && targets.Matches(size);
        }

        public void Bind(Vector2 offset)
        {
            targets.Bind();
            SwapTileLists();

            Main.backgroundTargetSwap = targets.Background;
            if (backgroundOffset != offset)
            {
                targets.Background._position = Vector2.Zero;
                backgroundOffset = offset;
            }
        }

        public void SwapTileLists()
        {
            tileLists?.Swap();
        }

        public void Dispose()
        {
            if (tileLists is null)
            {
                return;
            }

            targets.SolidTiles?.Dispose();
            targets.NonSolidTiles?.Dispose();
            targets.Walls?.Dispose();
            targets.Water?.Dispose();
            targets.BackWater?.Dispose();
            targets.Background?.Dispose();
        }
    }

    private static readonly List<ChunkLayers> gameplay_layers = [];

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
                gameplay_layers.Add(new ChunkLayers(size, borrowForFirstChunk));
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
            gameplay_layers[^1].Dispose();
            gameplay_layers.RemoveAt(gameplay_layers.Count - 1);
        }
    }
}
