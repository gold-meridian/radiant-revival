using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Events;
using Terraria.GameContent.Shaders;
using Terraria.GameInput;
using Terraria.Graphics;
using Terraria.Graphics.Capture;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Light;
using Terraria.Graphics.Shaders;

namespace RenderReprise.Common;

partial class TargetChunkManager
{
    private sealed class CameraCapture(Rectangle area, CaptureSettings settings, RenderTarget2D output) : IDisposable
    {
        public CaptureSettings Settings => settings;

        public Vector2 Origin => area.TopLeft() * 16f;

        public Rectangle Area => area;

        public Vector2 Anchor => settings.CameraSpaceEffects ? screenPosition : settings.Area.Center.ToVector2() * 16f - screenSize.ToVector2() * 0.5f;

        public Point Size => new(area.Width * 16, area.Height * 16);

        // I could cry, but I don't think there's a better way of doing this,
        // though maybe having a system to register stuff-to-cache is better
        // long term for mod compatibility?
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
        private readonly WaterShaderData waterShaderData = (WaterShaderData)Filters.Scene["WaterDistortion"].GetShader();
        private readonly RenderTarget2D? finalScreenTarget = Main.finalScreenTarget;
        private readonly RenderTargetUsage renderTargetUsage = output.RenderTargetUsage;
        private readonly int renderCount = Main.renderCount;
        private readonly bool renderNow = Main.renderNow;
        private readonly ILightingEngine activeEngine = Lighting._activeEngine;
        private readonly int bgDelay = Main.bgDelay;
        private readonly int instantBgTransitionCounter = Main.instantBGTransitionCounter;
        private readonly Color colorOfTheSkies = Main.ColorOfTheSkies;
        private readonly Color tileColor = Main.tileColor;
        private readonly float atmo = Main.atmo;
        private readonly WaterfallManager waterfallManager = Main.instance.waterfallManager;
        private readonly bool hasInteractableObjectThatIsNotATile = Main.HasInteractableObjectThatIsNotATile;
        private readonly float globalBrightness = Lighting.GlobalBrightness;

        private bool drawRipples;
        private Vector2 backgroundScale;
        private Vector2 backgroundOrigin;
        private RenderTargetLease? skyTarget;
        private RenderTargetLease? screenTarget;
        private Vector2 celestialBodyPos;

        public void Setup()
        {
            drawRipples = waterShaderData.DrawRipples;

            // TODO: New engine hooks?
            if (activeEngine is LightingEngine engine)
            {
                Lighting._activeEngine = new LightingEngine
                {
                    _perFrameLights = [.. engine._perFrameLights],
                    _oldPerFrameLights = [.. engine._oldPerFrameLights],
                    _perFrameLightSwapUpdateCount = engine._perFrameLightSwapUpdateCount,
                };
            }
            else if (activeEngine is LegacyLighting legacy)
            {
                var copy = new LegacyLighting(Main.Camera)
                {
                    Mode = legacy.Mode,
                    _tempLights = new Dictionary<Point16, LegacyLighting.ColorTriplet>(legacy._tempLights),
                };
                {
                    copy.Rebuild();
                }
                Lighting._activeEngine = copy;
                Main.renderCount = 99;
            }

            waterShaderData.DrawRipples = settings.CameraSpaceEffects;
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
            Main.SceneMetrics.HolyTileCount = Main.bgStyle == 6 ? SceneMetrics.HallowTileMax : 0;
            Main.waterStyle = settings.Biome.WaterStyle;
            Main.liquidAlpha = new float[liquidAlpha.Length];
            Main.liquidAlpha[Main.waterStyle] = 1f;
            Main.renderNow = false;

            // TODO: probably can use RtScope here but we know we want to draw
            //       to the backbuffer so w/e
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

        public void PrepareSky(out Color sunColor, out Color moonColor, out float mushroomBiomeInfluence)
        {
            var biome = settings.Biome;
            {
                mushroomBiomeInfluence = biome.TileColor == CaptureBiome.TileColorStyle.Mushroom ? 1f : 0f;
            }

            Main.SetBackColor(
                new Main.InfoToSetBackColor
                {
                    CorruptionBiomeInfluence = biome.TileColor == CaptureBiome.TileColorStyle.Corrupt ? 1f : 0f,
                    CrimsonBiomeInfluence = biome.TileColor == CaptureBiome.TileColorStyle.Crimson ? 1f : 0f,
                    JungleBiomeInfluence = biome.TileColor == CaptureBiome.TileColorStyle.Jungle ? 1f : 0f,
                    MushroomBiomeInfluence = mushroomBiomeInfluence,
                    GraveyardInfluence = Main.GraveyardVisualIntensity,
                    BloodMoonActive = biome.WaterStyle == CaptureBiome.Sets.WaterStyles.BloodMoon,
                    LanternNightActive = LanternNight.LanternsUp,
                },
                out sunColor,
                out moonColor
            );

            Main.ApplyColorOfTheSkiesToTiles();
            Main.UpdateAtmosphereTransparencyToSkyColor(settings.CameraSpaceEffects ? screenPosition.Y + screenSize.Y / 2f : settings.Area.Center.Y * 16f);
        }

        public void SaveBackground()
        {
            if (!settings.CaptureBackground)
            {
                return;
            }

            skyTarget = RenderTargetPool.Shared.Rent(Graphics.Device, screenSize.X, screenSize.Y);
            screenTarget = RenderTargetPool.Shared.Rent(Graphics.Device, screenSize.X, screenSize.Y);
            {
                DrawLayer(Main.skyTarget, skyTarget.Target, Vector2.Zero, Vector2.One);
                DrawLayer(Main.screenTarget, screenTarget.Target, Vector2.Zero, Vector2.One);
            }

            celestialBodyPos = Main.LastCelestialBodyPosition;
            Graphics.Device.SetRenderTarget(null);
        }

        private static void DrawLayer(Texture2D texture, RenderTarget2D target, Vector2 position, Vector2 scale)
        {
            Graphics.Device.SetRenderTarget(target);
            Graphics.Device.Clear(Color.Transparent);

            var sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
            {
                sb.Draw(texture, position, null, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }
            sb.End();
        }

        public void BeginChunk(Point offset)
        {
            var chunkSize = screenSize.ToVector2();
            var chunkOffset = backgroundOrigin - Origin - offset.ToVector2();
            {
                Main.LastCelestialBodyPosition = (celestialBodyPos * chunkSize * backgroundScale + chunkOffset) / Main.ScreenSize.ToVector2();
            }

            if (skyTarget is not null && screenTarget is not null)
            {
                DrawLayer(skyTarget.Target, Main.skyTarget, chunkOffset, backgroundScale);
                Filters.Scene.BeginCapture(Main.screenTarget);
                DrawLayer(screenTarget.Target, Main.screenTarget, chunkOffset, backgroundScale);
            }
            else
            {
                Graphics.Device.SetRenderTarget(Main.skyTarget);
                Graphics.Device.Clear(Color.Transparent);

                Filters.Scene.BeginCapture(Main.screenTarget);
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
            Main.HasInteractableObjectThatIsNotATile = hasInteractableObjectThatIsNotATile;
            Main.bgDelay = bgDelay;
            Main.instantBGTransitionCounter = instantBgTransitionCounter;
            Main.ColorOfTheSkies = colorOfTheSkies;
            Main.tileColor = tileColor;
            Main.atmo = atmo;
            Lighting._activeEngine = activeEngine;
            Lighting.GlobalBrightness = globalBrightness;

            // Immediately invalidate because literally nothing is reusable and
            // regular rendering resumes immediately after DrawTick.
            InvalidateLayers();

            ScreenShaderData.MultiChunkCapture = multiChunkCapture;
            waterShaderData.DrawRipples = drawRipples;
            PlayerInput.SetZoom_Unscaled();
        }
    }

    private static void DrawCapture_UseWorldPass(On_Main.orig_DrawCapture orig, Main self, Rectangle area, CaptureSettings settings, object camera)
    {
        using var state = new CameraCapture(area, settings, ((CaptureCamera)camera)._frameBuffer);
        capture = state;
        try
        {
            state.Setup();
            self.DoDraw(frameTime ?? new GameTime());
        }
        finally
        {
            capture = null;
        }
    }
}
