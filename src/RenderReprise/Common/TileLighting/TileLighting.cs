using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;

namespace RenderReprise.Common;

public readonly record struct TileLightingScene(
    WorldSceneLayerTarget Layer,
    bool Solid,
    Texture2D Original,
    Texture2D Albedo,
    Texture2D Independent,
    Texture2D Emission
)
{
    public bool IsWall { get; init; }
}

public static partial class TileLighting
{
    private readonly struct CaptureScope : IDisposable
    {
        private readonly TileLayerCapture? previousCapture;
        private readonly TileLayerCapture? capture;

        public CaptureScope(bool intoRenderTargets, WorldSceneLayerTarget layer, TileDrawingBase drawing, RenderScene? renderScene)
        {
            previousCapture = activeCapture;
            activeCapture = null;

            if (previousCapture is null && intoRenderTargets && renderScene is not null && IsTargetBound(layer)
             && Buffers.Instance.Capture is { InUse: false } available)
            {
                capture = available;
                capture.Begin(layer, drawing, renderScene);
                activeCapture = capture;
            }
        }

        public void Dispose()
        {
            capture?.End();
            activeCapture = previousCapture;
        }
    }

    private readonly record struct SpriteShader(
        Func<WorldSceneLayerTarget, Effect?> Prepare,
        Func<Rectangle>? GetUnslicedArea
    );

    public delegate void RenderScene(in TileLightingScene scene, ref Effect? effect);

    public static bool IsCapturing => activeCapture is { IsWritingMaterialCodes: false } && Main.tileBatch._layeredSortingEnabled;

    public static event RenderScene? OnTileSceneReady;

    public static event RenderScene? OnWallSceneReady;

    private static readonly Dictionary<RenderScene, SpriteShader> sprite_shaders = [];

    private static TileLayerCapture? activeCapture;

    public static void RegisterSpriteShader(
        RenderScene renderer,
        Func<WorldSceneLayerTarget, Effect?> prepareShader,
        Func<Rectangle>? getUnslicedArea = null
    )
    {
        sprite_shaders.Add(renderer, new SpriteShader(prepareShader, getUnslicedArea));
    }

    public static void UnregisterSpriteShader(RenderScene renderer)
    {
        sprite_shaders.Remove(renderer);
    }

    [OnLoad]
    private static void ApplyHooks()
    {
        On_Main.DrawTiles += DrawTiles_CaptureSceneLayer;
        On_Main.DrawWalls += DrawWalls_CaptureSceneLayer;

        // Can be inlined but the two methods we need these changes to propagate
        // in are already edited.
        On_TileDrawingBase.RestartLayeredBatch += RestartLayeredBatch_RenderLayer;
    }

    [OnUnload]
    private static void Unload()
    {
        OnTileSceneReady = null;
        OnWallSceneReady = null;
        sprite_shaders.Clear();
        glowTexturesByTileType = [];
        glowTexturesByWallType = [];
        activeCapture = null;
    }

    private static void DrawTiles_CaptureSceneLayer(On_Main.orig_DrawTiles orig, Main self, bool solidLayer, bool intoRenderTargets, int waterStyleOverride)
    {
        var layer = solidLayer ? Main.tileTarget : Main.tile2Target;

        using var scope = new CaptureScope(intoRenderTargets, layer, self.TilesRenderer, OnTileSceneReady);
        orig(self, solidLayer, intoRenderTargets, waterStyleOverride);
    }

    private static void DrawWalls_CaptureSceneLayer(On_Main.orig_DrawWalls orig, Main self, bool intoRenderTargets)
    {
        using var scope = new CaptureScope(intoRenderTargets, Main.wallTarget, self.WallsRenderer, OnWallSceneReady);
        orig(self, intoRenderTargets);
    }

    private static void RestartLayeredBatch_RenderLayer(On_TileDrawingBase.orig_RestartLayeredBatch orig, TileDrawingBase self)
    {
        if (activeCapture is not { } capture || self != capture.BlockRenderer || !IsTargetBound(capture.Layer) || !Main.tileBatch._layeredSortingEnabled)
        {
            orig(self);
            return;
        }

        try
        {
            // Non-solid layer special tiles may still draw before this so we
            // need to be mindful of preserving draw order.
            var hasPendingSpecialTiles = self is TileDrawing tiles && !capture.Solid && tiles._specialTilesCount != 0;
            var includeDeferredSprites = !hasPendingSpecialTiles && capture.DeferredSprites.CanFlushWithLayer(Main.spriteBatch);
            if (Main.tileBatch._queuedSpriteCount == 0 && !includeDeferredSprites)
            {
                orig(self);
                return;
            }

            Buffers.Instance.RenderLayer(orig, includeDeferredSprites);
        }
        finally
        {
            activeCapture = null;
        }
    }

    private static bool IsTargetBound(WorldSceneLayerTarget layer)
    {
        var device = Graphics.Device;
        return device.renderTargetCount == 1 && device.renderTargetBindings[0].RenderTarget == layer.Texture;
    }
}
