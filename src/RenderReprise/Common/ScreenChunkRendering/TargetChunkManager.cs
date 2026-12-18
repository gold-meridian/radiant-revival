using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameInput;
using Terraria.Graphics;
using Terraria.Graphics.Light;
using Terraria.Testing;

namespace RenderReprise.Common;

public static partial class TargetChunkManager
{
    private sealed class WorldPass(CameraCapture? camera, Point size, ChunkGrid grid) : IDisposable
    {
        public bool HasLighting { get; private set; }

        public Vector2 MouseScale => Vector2.One / zoom;

        public Vector2 MouseOffset
        {
            get
            {
                var delta = position - Main.screenPosition;
                if (view.Effects.HasFlag(SpriteEffects.FlipVertically))
                {
                    delta.Y = size.Y - viewport.Y - delta.Y;
                }

                return delta + viewport.ToVector2() * 0.5f * (Vector2.One - Vector2.One / zoom);
            }
        }

        public Vector2 Anchor => camera?.Anchor ?? position;

        public Point Viewport => viewport;

        public bool ShowMap => mapStyle == 2;

        public bool IsLast => index == grid.Count - 1;

        private readonly Vector2 position = Main.screenPosition;
        private readonly SpriteViewMatrix view = Main.GameViewMatrix;
        private readonly float zoomTarget = Main.GameZoomTarget;
        private readonly Point viewport = Main.ScreenSize;
        private readonly Vector2 zoom = Main.GameViewMatrix.RenderZoom;
        private readonly Vector2 translation = Main.GameViewMatrix.Translation;
        private readonly Vector2 origin = camera?.Origin ?? Main.Camera.ScaledPosition;

        private readonly SpriteViewMatrix chunkView = new(Graphics.Device)
        {
            Effects = Main.GameViewMatrix.Effects,
        };

        private readonly RenderTargetLease scratch = RenderTargetPool.Shared.Rent(Graphics.Device, size.X, size.Y);
        private readonly int mapStyle = Main.mapStyle;
        private readonly DrawState state = new();
        private readonly bool drawn = WorldUpdateStepper.DrawnThisUpdate;

        private int index;
        private RenderTargetScope? scope;

        public void Begin()
        {
            if (index == 0)
            {
                camera?.SaveBackground();
                PrepareLighting();
                HasLighting = true;
            }
            else
            {
                state.Restore();
            }

            WorldUpdateStepper.DrawnThisUpdate = drawn || index > 0 || camera is not null;
            Main.screenPosition = origin + grid[index].Offset.ToVector2();
            Main.GameViewMatrix = chunkView;
            Main.GameZoomTarget = 1f;
            Main.mapStyle = 0;
            PlayerInput.SetZoom_World();

            InvalidateLayers();

            var renderCount = Main.renderCount;
            Main.renderCount = 1;
            try
            {
                if (camera is null)
                {
                    scope = scratch.Scope(clearColor: Color.Transparent);
                }

                Main.instance.RenderToTargets();
            }
            finally
            {
                Main.renderCount = renderCount;
            }

            if (camera is not null)
            {
                camera.BeginChunk(grid[index].Offset);
            }
            else
            {
                Graphics.Device.Clear(Color.Transparent);
            }
        }

        private void PrepareLighting()
        {
            // TODO: It's a little evil to hardcode the handling of lighting
            //       engines like this here... could be good to make it part of
            //       the extended engine API?

            var area = camera?.Area ?? Main.GetAreaToLight();

            if (Lighting._activeEngine is LightingEngine engine)
            {
                if (camera is null)
                {
                    Lighting.LightTiles(area);

                    if (engine._activeProcessedArea.Contains(area))
                    {
                        return;
                    }
                }

                engine._state = LightingEngine.EngineState.Scan;
                Lighting.LightTiles(area);
                Lighting.LightTiles(area);
                return;
            }

            try
            {
                Main.screenPosition = origin;
                Main.GameViewMatrix = chunkView;
                Main.screenWidth = grid.Extent.X;
                Main.screenHeight = grid.Extent.Y;

                area = Main.GetAreaToLight();
                if (Lighting._activeEngine is LegacyLighting legacy && (legacy._states.Length < Main.screenWidth / 16 + 100 || legacy._states[0].Length < Main.screenHeight / 16 + 100))
                {
                    var lights = legacy._tempLights;
                    {
                        legacy.Rebuild();
                        legacy._tempLights = lights;
                    }
                    Main.renderCount = 99;
                }

                var steps = camera is not null || Main.renderCount == 99 ? 3 : 1;
                for (var i = 0; i < steps; i++)
                {
                    Lighting.LightTiles(area);
                }
            }
            finally
            {
                Main.screenWidth = viewport.X;
                Main.screenHeight = viewport.Y;
                Main.screenPosition = position;
                Main.GameViewMatrix = view;
            }
        }

        public void CompositeLayer(WorldSceneLayerTarget layer, RenderTarget2D target)
        {
            var chunk = grid[index];
            var padding = new Vector2(Main.offScreenRange);
            var source = chunk.Source;
            {
                source.Offset((Main.screenPosition - layer.Position).ToPoint());
            }

            using (target.Scope(clearColor: index == 0 ? Color.Transparent : null))
            {
                var sb = Main.spriteBatch;
                sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, PresentationSampler, DepthStencilState.None, RasterizerState.CullNone);
                {
                    sb.Draw(layer.Texture, padding + chunk.Destination * zoom, source, Color.White, 0f, Vector2.Zero, zoom, SpriteEffects.None, 0f);
                }
                sb.End();
            }
        }

        public bool Advance()
        {
            var chunk = grid[index];
            if (camera is not null)
            {
                camera.EndChunk(scratch.Target, chunk);
            }
            else
            {
                scope?.Dispose();
                scope = null;

                var source = chunk.Source;
                var location = chunk.Destination;
                if (view.Effects.HasFlag(SpriteEffects.FlipVertically))
                {
                    source.Y = size.Y - source.Bottom;
                    location.Y = viewport.Y - 2 * translation.Y - location.Y - source.Height;
                }

                var sb = Main.spriteBatch;
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, PresentationSampler, DepthStencilState.None, RasterizerState.CullNone);
                {
                    sb.Draw(scratch.Target, location * zoom, source, Color.White, 0f, Vector2.Zero, zoom, SpriteEffects.None, 0f);
                }
                sb.End();
            }

            return ++index < grid.Count;
        }

        public void Dispose()
        {
            scope?.Dispose();
            refreshLayers = true;
            scratch.Dispose();
            Main.mapStyle = mapStyle;
            Main.screenPosition = position;
            Main.GameViewMatrix = view;
            Main.GameZoomTarget = zoomTarget;
            PlayerInput.SetZoom_Unscaled();
            PlayerInput.SetZoom_MouseInWorld();
            WorldUpdateStepper.DrawnThisUpdate = drawn;

            if (camera is not null)
            {
                state.Restore();
            }
        }
    }

    private static int MovementPadding => 16 * 2;
    public static int ExtraViewPadding => 192 - MovementPadding;

    public static bool CanAdvanceAnimations => capture is null && (pass is null || pass.IsLast);

    public static bool DrawEntities => capture?.Settings.CaptureEntities ?? true;

    // TODO: Point obviously looks better but Linear could help with legibility
    //       in extremes?  Maybe turn into a config option later...
    private static SamplerState PresentationSampler => SamplerState.PointClamp;

    private static WorldPass? pass;
    private static CameraCapture? capture;
    private static GameTime? frameTime;
    private static bool refreshLayers;

    [OnLoad]
    private static void ApplyHooks()
    {
        On_Main.DoDraw += DoDraw_RestoreState;
        On_Main.DrawCapture += DrawCapture_UseWorldPass;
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

        ApplyCaptureHooks();
    }

    private static bool NeedsChunks()
    {
        // SpriteViewMatrix rounds zoom so for strictness let's check below a
        // threshold below 1 (SpriteViewMatrix rounds to 1/128, so 1/256 should
        // be fine?).
        // TODO: Ease up later when performance is improved...
        return !Main.gameMenu && !Main.mapFullscreen && !Main.onlyDrawFancyUI && Main.GameZoomTarget < 1f - 1f / 256f;
    }

    private static bool DeferTargets()
    {
        if (NeedsChunks())
        {
            return true;
        }

        RefreshLayers();
        return false;
    }

    private static void RefreshLayers()
    {
        if (!refreshLayers)
        {
            return;
        }

        InvalidateLayers();
        refreshLayers = false;
    }

    private static bool FitsInLayers(Vector2 zoom)
    {
        if (zoom is { X: >= 1f, Y: >= 1f })
        {
            return true;
        }

        var margin = int.Min(ExtraViewPadding, Main.offScreenRange - MovementPadding) * 2;
        return Main.screenWidth / zoom.X <= Main.screenWidth + margin
            && Main.screenHeight / zoom.Y <= Main.screenHeight + margin;
    }

    private static void RenderDeferredTargets()
    {
        // ModifyTransformMatrix can change the requested zoom.  Update the
        // layers before binding the sky targets to avoid discarding the sky.
        if (!NeedsChunks() || !FitsInLayers(Main.GameViewMatrix.RenderZoom))
        {
            return;
        }

        RefreshLayers();
        Main.instance.RenderToTargets();
    }

    private static void DoDraw_RestoreState(On_Main.orig_DoDraw orig, Main self, GameTime time)
    {
        var previous = frameTime;
        frameTime = time;
        try
        {
            orig(self, time);
        }
        finally
        {
            pass?.Dispose();
            pass = null;
            ReleaseComposites();
            frameTime = previous;
        }
    }

    private static void BeginWorld()
    {
        if (capture is null && (Main.gameMenu || Main.mapFullscreen || Main.onlyDrawFancyUI))
        {
            return;
        }

        var zoom = Main.GameViewMatrix.RenderZoom;
        if (capture is null && FitsInLayers(zoom))
        {
            return;
        }

        var extent = capture?.Size ?? new Point(
            (int)float.Ceiling(Main.screenWidth / zoom.X),
            (int)float.Ceiling(Main.screenHeight / zoom.Y)
        );
        var size = Main.ScreenSize;
        pass = new WorldPass(capture, size, new ChunkGrid(extent, size));
        pass.Begin();
    }

    private static bool NextChunk()
    {
        if (pass is null)
        {
            return false;
        }

        if (pass.Advance())
        {
            pass.Begin();
            return true;
        }

        var drawMap = capture is null && pass.ShowMap;
        {
            pass.Dispose();
            pass = null;
        }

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

    private static void LightTiles_OncePerView(On_Lighting.orig_LightTiles orig, Rectangle area)
    {
        if (pass is not { HasLighting: true })
        {
            orig(area);
        }
    }

    private static void InvalidateLayers()
    {
        Main.instance.ApplyPendingBackgroundTargetSwap();
        Main.tileTarget._position = Main.tile2Target._position = Vector2.Zero;
        Main.backWaterTarget._position = Main.waterTarget._position = Vector2.Zero;
        Main.backgroundTarget._position = Main.wallTarget._position = Vector2.Zero;
    }
}
