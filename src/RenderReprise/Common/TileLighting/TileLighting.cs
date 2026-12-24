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
);

public static partial class TileLighting
{
    public delegate void RenderScene(in TileLightingScene scene, ref Effect? effect);

    public static event RenderScene? OnSceneReady;

    private static TileLayerCapture? activeCapture;

    public static bool IsCapturing => activeCapture is { IsWritingMaterialCodes: false } && Main.tileBatch._layeredSortingEnabled;

    [OnLoad]
    private static void ApplyHooks()
    {
        On_Main.DrawTiles += DrawTiles_CaptureSceneLayer;
        On_TileDrawingBase.RestartLayeredBatch += RestartLayeredBatch_RenderTileLayer;
    }

    [OnUnload]
    private static void Unload()
    {
        OnSceneReady = null;
        glowTexturesByTileType = [];
        activeCapture = null;
    }

    private static void DrawTiles_CaptureSceneLayer(On_Main.orig_DrawTiles orig, Main self, bool solidLayer, bool intoRenderTargets, int waterStyleOverride)
    {
        var previousCapture = activeCapture;
        try
        {
            activeCapture = null;

            if (previousCapture is null && intoRenderTargets && OnSceneReady is not null)
            {
                var layer = solidLayer ? Main.tileTarget : Main.tile2Target;
                if (IsTargetBound(layer))
                {
                    activeCapture = Buffers.Instance.BeginCapture(layer, solidLayer);
                }
            }

            orig(self, solidLayer, intoRenderTargets, waterStyleOverride);
        }
        finally
        {
            if (previousCapture is null)
            {
                Buffers.Instance.EndCapture();
            }

            activeCapture = previousCapture;
        }
    }

    // TODO: Can be inlined!
    private static void RestartLayeredBatch_RenderTileLayer(On_TileDrawingBase.orig_RestartLayeredBatch orig, TileDrawingBase self)
    {
        if (activeCapture is not { } capture || self != Main.instance.TilesRenderer || !IsTargetBound(capture.Layer) || !Main.tileBatch._layeredSortingEnabled)
        {
            orig(self);
            return;
        }

        try
        {
            var includeDeferredSprites =
                (capture.Solid || Main.instance.TilesRenderer._specialTilesCount == 0)
             && capture.DeferredSprites.CanFlushWithTileLayer(Main.spriteBatch);

            if (Main.tileBatch._queuedSpriteCount == 0 && !includeDeferredSprites)
            {
                orig(self);
                return;
            }

            Buffers.Instance.RenderTileLayer(capture, orig, self, includeDeferredSprites);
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
