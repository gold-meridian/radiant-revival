using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Shaders;
using Terraria.GameInput;
using Terraria.Graphics;
using Terraria.Graphics.Capture;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Light;
using Terraria.Graphics.Shaders;

namespace RenderReprise.Common;

partial class ChunkedWorldRenderer
{
    /// <summary>
    ///     The camera mode capture state for the render.
    /// </summary>
    private sealed partial class CameraCapture(Rectangle area, CaptureSettings settings, RenderTarget2D output) : IDisposable
    {
        public CaptureSettings Settings => settings;

        public Vector2 Origin => area.TopLeft() * 16f;

        public Rectangle Area => area;

        public Rectangle? ScaledArea { get; init; }

        public Vector2 Anchor => settings.CameraSpaceEffects ? screenPosition : settings.Area.TopLeft() * 16f + settings.Area.Size() * 8f - screenSize.ToVector2() * 0.5f;

        public Point Size => new(area.Width * 16, area.Height * 16);

        private readonly Vector2 screenPosition = Main.screenPosition;
        private readonly Point screenSize = Main.ScreenSize;
        private readonly SpriteViewMatrix gameViewMatrix = Main.GameViewMatrix;
        private readonly SpriteViewMatrix backgroundViewMatrix = Main.BackgroundViewMatrix;
        private readonly RasterizerState rasterizer = Main.Rasterizer;
        private readonly Vector2 lastCelestialBodyPosition = Main.LastCelestialBodyPosition;
        private readonly bool mapFullscreen = Main.mapFullscreen;
        private readonly bool onlyDrawFancyUi = Main.onlyDrawFancyUI;
        private readonly bool foregroundSunlightEffects = Main.ForegroundSunlightEffects;
        private readonly int holyTileCount = Main.SceneMetrics.HolyTileCount;
        private readonly int bgStyle = Main.bgStyle;
        private readonly int waterStyle = Main.waterStyle;
        private readonly float[] bgAlphaFrontLayer = Main.bgAlphaFrontLayer;
        private readonly float[] bgAlphaFarBackLayer = Main.bgAlphaFarBackLayer;
        private readonly float[] liquidAlpha = Main.liquidAlpha;
        private readonly bool multiChunkCapture = ScreenShaderData.MultiChunkCapture;
        private readonly WaterShaderData? waterShaderData = Filters.Scene["WaterDistortion"]?.GetShader() as WaterShaderData;
        private readonly RenderTarget2D? finalScreenTarget = Main.finalScreenTarget;
        private readonly RenderTargetUsage renderTargetUsage = output.RenderTargetUsage;
        private readonly int renderCount = Main.renderCount;
        private readonly bool renderNow = Main.renderNow;
        private readonly ILightingEngine activeEngine = Lighting._activeEngine;
        private readonly int bgDelay = Main.bgDelay;
        private readonly int instantBgTransitionCounter = Main.instantBGTransitionCounter;
        private readonly Color colorOfTheSkies = Main.ColorOfTheSkies;
        private readonly Color tileColor = Main.tileColor;
        private readonly float atmosphere = Main.atmo;
        private readonly WaterfallManager waterfallManager = Main.instance.waterfallManager;
        private readonly bool hadInteractableObject = Main.HasInteractableObjectThatIsNotATile;
        private readonly float globalBrightness = Lighting.GlobalBrightness;

        private bool? drawRipples;

        public void Setup()
        {
            if (waterShaderData is not null)
            {
                drawRipples = waterShaderData.DrawRipples;
                waterShaderData.DrawRipples = settings.CameraSpaceEffects;
            }

            if (LightingEngine.TryGetCurrentEngine(out var engine))
            {
                Lighting._activeEngine = engine.CreateCaptureEngine() ?? activeEngine;
            }

            ScreenShaderData.MultiChunkCapture = area != settings.Area || Size.X > screenSize.X || Size.Y > screenSize.Y;
            Main.ForegroundSunlightEffects = settings.CameraSpaceEffects;
            Main.mapFullscreen = false;
            Main.onlyDrawFancyUI = false;
            Main.GameViewMatrix = new SpriteViewMatrix(Graphics.Device);
            Main.BackgroundViewMatrix = new SpriteViewMatrix(Graphics.Device);
            Main.Rasterizer = RasterizerState.CullCounterClockwise;

            Main.bgAlphaFrontLayer = new float[bgAlphaFrontLayer.Length];
            Main.bgAlphaFarBackLayer = new float[bgAlphaFarBackLayer.Length];
            Main.bgStyle = settings.Biome.BackgroundIndex;
            Main.instance.UpdateBGVisibility_BackLayer(Main.bgStyle, 1f);
            Main.instance.UpdateBGVisibility_FrontLayer(Main.bgStyle, 1f);
            Main.SceneMetrics.HolyTileCount = Main.bgStyle == CaptureBiome.Styles.Hallow.BackgroundIndex ? SceneMetrics.HallowTileMax : 0;
            Main.waterStyle = settings.Biome.WaterStyle;
            Main.liquidAlpha = new float[liquidAlpha.Length];
            Main.liquidAlpha[Main.waterStyle] = 1f;
            Main.renderNow = false;

            output.RenderTargetUsage = RenderTargetUsage.PreserveContents;
            Graphics.Device.Clear(Color.Transparent);
            Graphics.Device.SetRenderTarget(null);

            backgroundScale = settings.CameraSpaceEffects ? Vector2.One / gameViewMatrix.RenderZoom : settings.Area.Size() * 16f / screenSize.ToVector2();
            backgroundOrigin = settings.CameraSpaceEffects ? screenPosition + gameViewMatrix.Translation : settings.Area.TopLeft() * 16f;
            if (!settings.CameraSpaceEffects)
            {
                Main.screenPosition = settings.Area.TopLeft() * 16f;
            }

            WorldGen.SectionTileFrameWithCheck(area.Left, area.Top, area.Right, area.Bottom);
            if (settings.CaptureEntities)
            {
                Main.instance.waterfallManager = new WaterfallManager
                {
                    maxWaterfallCount = waterfallManager.maxWaterfallCount,
                    waterfalls = new WaterfallManager.WaterfallData[waterfallManager.maxWaterfallCount],
                    waterfallTexture = waterfallManager.waterfallTexture,
                };
                Main.instance.waterfallManager.FindWaterfalls(forced: true);
            }
        }

        public void EndChunk(RenderTarget2D target, ChunkGrid.Chunk chunk)
        {
            var sceneOffset = Origin + chunk.Offset.ToVector2() - settings.Area.TopLeft() * 16f;
            Filters.Scene.EndCapture(target, Main.screenTarget, Main.screenTargetSwap, Main.ScreenSize.ToVector2(), settings.Area.Size() * 16f, sceneOffset);

            Graphics.Device.SetRenderTarget(output);

            var sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            {
                sb.Draw(target, chunk.Destination, chunk.Source, Color.White);

                if (Main.mapEnabled)
                {
                    var bounds = chunk.Source;
                    {
                        bounds.Offset(chunk.Offset.X, chunk.Offset.Y);
                    }

                    for (var x = bounds.Left / 16; x * 16 < bounds.Right; x++)
                    for (var y = bounds.Top / 16; y * 16 < bounds.Bottom; y++)
                    {
                        if (!Main.Map.IsRevealed(area.X + x, area.Y + y))
                        {
                            sb.Draw(TextureAssets.BlackTile.Value, new Vector2(x, y) * 16f, Color.Black);
                        }
                    }
                }
            }

            sb.End();
        }

        public void Dispose()
        {
            Graphics.Device.SetRenderTarget(output);
            output.RenderTargetUsage = renderTargetUsage;
            skyTarget?.Dispose();
            screenTarget?.Dispose();
            Main.finalScreenTarget = finalScreenTarget;
            Main.GameViewMatrix = gameViewMatrix;
            Main.BackgroundViewMatrix = backgroundViewMatrix;
            Main.Rasterizer = rasterizer;
            Main.LastCelestialBodyPosition = lastCelestialBodyPosition;
            Main.screenPosition = screenPosition;
            Main.screenWidth = screenSize.X;
            Main.screenHeight = screenSize.Y;
            Main.mapFullscreen = mapFullscreen;
            Main.onlyDrawFancyUI = onlyDrawFancyUi;
            Main.ForegroundSunlightEffects = foregroundSunlightEffects;
            Main.bgAlphaFrontLayer = bgAlphaFrontLayer;
            Main.bgAlphaFarBackLayer = bgAlphaFarBackLayer;
            Main.bgStyle = bgStyle;
            Main.waterStyle = waterStyle;
            Main.liquidAlpha = liquidAlpha;
            Main.SceneMetrics.HolyTileCount = holyTileCount;
            Main.renderCount = renderCount;
            Main.renderNow = renderNow;
            Main.instance.waterfallManager = waterfallManager;
            Main.HasInteractableObjectThatIsNotATile = hadInteractableObject;
            Main.bgDelay = bgDelay;
            Main.instantBGTransitionCounter = instantBgTransitionCounter;
            Main.ColorOfTheSkies = colorOfTheSkies;
            Main.tileColor = tileColor;
            Main.atmo = atmosphere;
            Lighting._activeEngine = activeEngine;
            Lighting.GlobalBrightness = globalBrightness;

            // DrawTick immediately returns to real gameplay rendering with the
            // camera's layer contents so we need to invaliate them.
            InvalidateLayers();

            ScreenShaderData.MultiChunkCapture = multiChunkCapture;
            if (waterShaderData is not null && drawRipples.HasValue)
            {
                waterShaderData.DrawRipples = drawRipples.Value;
            }

            PlayerInput.SetZoom_Unscaled();
        }
    }

    private static void ApplyCaptureHooks()
    {
        RegisterCaptureState(static () => Lighting.OffScreenTiles, static value => Lighting.OffScreenTiles = value);

        IL_Main.DrawCapture += DrawCapture_UseWorldPass;
        IL_Main.DoDraw_WallsTilesNPCs += DoDraw_WallsTilesNPCs_RespectCaptureSettings;

        On_Main.DrawBackgroundBlackFill += (orig, self) =>
        {
            if (CurrentCapture is not { CaptureBackground: false })
            {
                orig(self);
            }
        };

        On_Main.CalculateWaterStyle += (orig, ignoreFountains) => CurrentCapture?.Biome.WaterStyle ?? orig(ignoreFountains);
        On_Main.GetPreferredBGStyleForPlayer += orig => CurrentCapture?.Biome.BackgroundIndex ?? orig();
    }

    // Hijack through an IL edit so detours still run since those should be fine
    // I think(?)
    private static void DrawCapture_UseWorldPass(ILContext il)
    {
        var c = new ILCursor(il);

        var vanilla = c.DefineLabel();
        c.EmitStaticDelegateUnsafe(static () => capture is null && pass is null);
        c.EmitBrfalse(vanilla);
        c.EmitLdarg0();
        c.EmitLdarg1();
        c.EmitLdarg2();
        c.EmitLdarg3();
        c.EmitDelegate(DrawCameraView);
        c.EmitRet();
        c.MarkLabel(vanilla);
    }

    private static void DrawCameraView(Main self, Rectangle area, CaptureSettings settings, CaptureCamera camera)
    {
        try
        {
            var scaledArea = settings.UseScaling && camera._activeSettings == settings && camera._scaledFrameBuffer is not null
                ? CameraScaling.GetScaledArea(camera, area)
                : default(Rectangle?);
            using var state = new CameraCapture(area, settings, camera._frameBuffer)
            {
                ScaledArea = scaledArea,
            };
            capture = state;
            capture_state.Save();
            state.Setup();
            self.DoDraw(frameTime ?? new GameTime());
        }
        finally
        {
            capture = null;
            capture_state.Finish(restore: true);
        }
    }
}
