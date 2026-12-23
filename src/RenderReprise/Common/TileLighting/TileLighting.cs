using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;

namespace RenderReprise.Common;

public static partial class TileLighting
{
    public delegate void RenderScene(WorldSceneLayerTarget layer, bool solid, ref Effect? effect);

    public static event RenderScene? OnSceneReady;

    private static WorldSceneLayerTarget? current;
    private static Buffers? buffers;

    [ModSystemHooks.PostSetupContent]
    private static void ApplyHooks()
    {
        // TODO: Better way of enabling/disabling?
        if (OnSceneReady is null)
        {
            return;
        }

        buffers = new Buffers();
        Main.OnRenderTargetsReleased += buffers.Dispose;
        On_Main.DrawTiles += DrawTiles_CaptureSceneLayer;
        On_TileDrawingBase.RestartLayeredBatch += RestartLayeredBatch_Render;
    }

    [OnUnload]
    private static void Unload()
    {
        OnSceneReady = null;
        current = null;

        if (buffers is not null)
        {
            Main.OnRenderTargetsReleased -= buffers.Dispose;
            Main.RunOnMainThread(buffers.Dispose);
            buffers = null;
        }
    }

    private static void DrawTiles_CaptureSceneLayer(On_Main.orig_DrawTiles orig, Main self, bool solidLayer, bool intoRenderTargets, int waterStyleOverride)
    {
        var oldTarget = current;
        try
        {
            current = null;

            if (oldTarget is null && intoRenderTargets && OnSceneReady is not null)
            {
                var layer = solidLayer ? Main.tileTarget : Main.tile2Target;
                if (IsTargetBound(layer))
                {
                    current = layer;
                }
            }

            orig(self, solidLayer, intoRenderTargets, waterStyleOverride);
        }
        finally
        {
            current = oldTarget;
        }
    }

    // TODO: Can be inlined!
    private static void RestartLayeredBatch_Render(On_TileDrawingBase.orig_RestartLayeredBatch orig, TileDrawingBase self)
    {
        if (current is not { } layer || self != Main.instance.TilesRenderer || !IsTargetBound(layer) || !Main.tileBatch._layeredSortingEnabled || Main.tileBatch._queuedSpriteCount == 0)
        {
            orig(self);
            return;
        }

        current = null;
        orig(self);
        buffers?.Render(layer);
    }

    private static bool IsTargetBound(WorldSceneLayerTarget layer)
    {
        var device = Graphics.Device;
        return device.renderTargetCount == 1 && device.renderTargetBindings[0].RenderTarget == layer.Texture;
    }
}
