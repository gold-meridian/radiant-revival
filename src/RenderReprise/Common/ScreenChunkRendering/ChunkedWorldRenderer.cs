using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameInput;

namespace RenderReprise.Common;

// TODO(perf): Chunks are sized at regular world scene layer target/viewport
//             sizes to ensure mod compatibility but if we used a larger maximum
//             maximum size it could help with performance.

/// <summary>
///     Enables rendering the game world at a larger resolution than the
///     viewport typically allows.
/// </summary>
public static partial class ChunkedWorldRenderer
{
    // TODO: Sort of arbitrary 2-tile padding for movement but I haven't noticed
    //       any visible issues with it.
    private const int movement_padding = 2 * 16;

    public static int MaxViewPadding => 192 - movement_padding;

    /// <summary>
    ///     Whether a chunked gameplay scene is currently being rendered.
    /// </summary>
    public static bool IsChunkedGameplay => pass is not null && capture is null;

    /// <summary>
    ///     Whether per-tick draw state can be mutated (animations, counters,
    ///     etc.).
    /// </summary>
    public static bool CanAdvanceAnimations => capture is null && (pass is null || pass.IsLastChunk);

    // TODO: Split up into more options + more biome options?
    /// <summary>
    ///     Whether entities should render (camera mode).
    /// </summary>
    public static bool ShouldDrawEntities => capture?.Settings.CaptureEntities ?? true;

    // TODO: Turn into a config option.  Linear sampling looks sort of terrible
    //       but may help with fidelity on smaller screens.
    private static SamplerState PresentationSampler => SamplerState.PointClamp;

    private static bool IsWorldVisible => !Main.gameMenu && !Main.mapFullscreen && !Main.onlyDrawFancyUI;

    // Final zoom is unknown until ModifyTransformationMatrix runs, but we can
    // make rough assumptions about whether chunks will be needed by checking
    // the SpriteViewMatrix-rounded zoom at the smallest half-step.
    private static bool MayNeedChunks => IsWorldVisible && Main.GameZoomTarget < 1f - 1f / 256f;

    private static WorldPass? pass;
    private static CameraCapture? capture;
    private static GameTime? frameTime;
    private static bool vanillaLayersDirty;
    private static bool forceLayerRefresh;

    [OnLoad]
    private static void ApplyHooks()
    {
        On_Main.DoDraw += DoDraw_RestoreState;
        IL_Main.DoDraw += DoDraw_ChunkWorld;
        On_Lighting.LightTiles += LightTiles_OncePerView;

        On_WaterfallManager.FindWaterfalls += FindWaterfalls_UseWholeView;
        On_PlayerInput.SetZoom_World += SetZoom_World_KeepMousePosition;
        On_Main.RenderBackground += RenderBackground_AnchorParallax;
        On_Main.DrawBackground_PickUndergroundBackgroundStyle += PickBackground_UseCameraCenter;
        On_Rain.Update += (orig, self) =>
        {
            if (CanAdvanceAnimations)
            {
                orig(self);
            }
        };

        Main.OnRenderTargetsReleased += ClearLayers;
        ApplyCaptureHooks();
    }

    private static bool DeferTargets()
    {
        forceLayerRefresh = Main.renderNow;
        if (MayNeedChunks)
        {
            return true;
        }

        RestoreVanillaLayers();
        return false;
    }

    private static void RestoreVanillaLayers()
    {
        if (!vanillaLayersDirty)
        {
            return;
        }

        InvalidateLayers();
        vanillaLayersDirty = false;
        ClearLayers();
    }

    // More accurate check for whether we can still fit within the allocated
    // world scene layers, since slight zoom-outs wouldn't necessarily
    // invalidate that.
    private static bool FitsInVanillaLayers(Vector2 zoom)
    {
        if (zoom is { X: >= 1f, Y: >= 1f })
        {
            return true;
        }

        var margin = int.Min(MaxViewPadding, Main.offScreenRange - movement_padding) * 2;
        return Main.screenWidth / zoom.X <= Main.screenWidth + margin
            && Main.screenHeight / zoom.Y <= Main.screenHeight + margin;
    }

    private static void RenderDeferredTargets()
    {
        // Layers need to be updated before binding the sky target to avoid
        // discarding the entire sky.

        // ModifyTransformMatrix can change the request zoom so we should check
        // here again.
        if (!MayNeedChunks || !FitsInVanillaLayers(Main.GameViewMatrix.RenderZoom))
        {
            return;
        }

        RestoreVanillaLayers();
        Main.instance.RenderToTargets();
    }

    private static void DoDraw_RestoreState(On_Main.orig_DoDraw orig, Main self, GameTime time)
    {
        var oldFrameTime = frameTime;
        frameTime = time;
        try
        {
            orig(self, time);
        }
        finally
        {
            try
            {
                EndWorldPass();
            }
            finally
            {
                frameTime = oldFrameTime;
                ReleaseComposites();
            }
        }
    }

    private static void BeginWorld()
    {
        if (capture is null && !IsWorldVisible)
        {
            ClearLayers();
            return;
        }

        var zoom = Main.GameViewMatrix.RenderZoom;
        if (capture is null && FitsInVanillaLayers(zoom))
        {
            return;
        }

        var size = capture?.Size ?? new Point(
            (int)float.Ceiling(Main.screenWidth / zoom.X),
            (int)float.Ceiling(Main.screenHeight / zoom.Y)
        );
        pass = new WorldPass(capture, new ChunkGrid(size, Main.ScreenSize));
        pass.BeginChunk();
    }

    private static bool AdvanceWorldPass()
    {
        if (pass is null)
        {
            return false;
        }

        if (pass.EndChunk())
        {
            pass.BeginChunk();
            return true;
        }

        var drawMap = capture is null && pass.ShowOverlayMap;
        EndWorldPass();

        if (drawMap)
        {
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            {
                Main.instance.DrawMap(frameTime!);
            }
            Main.spriteBatch.End();
        }

        return false;
    }

    private static void EndWorldPass()
    {
        var active = pass;
        {
            pass = null;
        }
        active?.Dispose();
    }
}
