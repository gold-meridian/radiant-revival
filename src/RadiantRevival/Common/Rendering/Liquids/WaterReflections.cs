using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using RadiantRevival.Core;
using RenderReprise.Common;
using Terraria;
using Terraria.GameContent.Shaders;
using Terraria.Graphics.Capture;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;

namespace RadiantRevival.Common.Rendering.Liquids;

public static partial class WaterReflections
{
    private sealed class Data : IStatic<Data>
    {
        public static bool LoadOnMainThread => true;

        public required WrapperShaderData<Assets.WaterReflections.WaterReflectionShader.Parameters> ReflectionsShader { get; init; }

        public required WrapperShaderData<Assets.WaterReflections.SDFInitializationShader.Parameters> SdfInitializationShader { get; init; }

        public required WrapperShaderData<Assets.WaterReflections.SDFJumpFloodShader.Parameters> JumpFloodShader { get; init; }

        public static Data LoadData(Mod mod)
        {
            return new Data
            {
                ReflectionsShader = Assets.WaterReflections.WaterReflectionShader.CreateAutoloadPass(),
                SdfInitializationShader = Assets.WaterReflections.SDFInitializationShader.CreateAutoloadPass(),
                JumpFloodShader = Assets.WaterReflections.SDFJumpFloodShader.CreateAutoloadPass(),
            };
        }

        public static void UnloadData(Data data) { }
    }

    /// <summary>
    ///     An ever-incrementing timer that updates
    ///     in step with the wind speed.
    /// </summary>
    public static float SurfaceTurbulenceTimer { get; set; }

    /// <summary>
    ///     The settings that dictate the behavior and look of
    ///     the reflections.
    /// </summary>
    public static WaterReflectionsSettings Settings { get; set; } = CreateDefaultSettings();

    /// <summary>
    ///     How much the effects of wind should taper due
    ///     to the camera being underground.
    /// </summary>
    public static float UndergroundTaper => Utils.GetLerpValue(60f, 0f, Main.screenPosition.Y / 16f - (float)Main.worldSurface, true);

    private static bool applied;

    [OnLoad]
    internal static void Load()
    {
        // TODO: Water reflections and rain both use the water composite, how to
        //       make this more clear?
        ChunkedWorldRenderer.OnChunkLayersRendered += static () => ChunkedWorldRenderer.CompositeLayer(Main.waterTarget);

        On_FilterManager.EndCapture_RenderTarget2D_RenderTarget2D_RenderTarget2D_Vector2_Vector2_Vector2 += (orig, self, final, first, second, screenSize, sceneSize, offset) =>
        {
            applied = false;
            orig(self, final, first, second, screenSize, sceneSize, offset);
        };

        MonoModHooks.Modify(typeof(WaterStylesLoader).GetMethod(nameof(WaterStylesLoader.LightColorMultiplier)), ModifyLiquidLightDecayWrapper);
        On_Main.DrawSurfaceBG_GetLayerYOffset += (orig, self, bgTextureIndex) =>
        {
            var verticalOffset = orig(self, bgTextureIndex);

            // Shove the ocean backgrounds down a bit to
            // make the horizon look nicer with the reflections.
            if (bgTextureIndex == Main.oceanBG)
                verticalOffset += 150;

            return verticalOffset;
        };
    }

    [ModSystemHooks.PostUpdateNPCs]
    internal static void Update()
    {
        var windSpeedTaper = float.Lerp(0.16f, 1f, UndergroundTaper);
        SurfaceTurbulenceTimer -= Main.windSpeedCurrent * Settings.SurfaceWindTurbulenceSpeed * windSpeedTaper;
    }

    private static WaterReflectionsSettings CreateDefaultSettings()
    {
        return new WaterReflectionsSettings()
        {
            PerspectiveWarpIntensity = 0.25f,
            MaxReflectionIntensity = 0.26f,
            SurfaceWindTurbulenceIntensity = 24f,
            SurfaceWindTurbulenceSpeed = 0.0784f,
            WaterLightDecayUndoing = 0.67f,
            ReflectionVerticalScrunchingFactor = 1.24f,
            ReflectionLightSharpnessFactor = 0.1f
        };
    }

    private static void ModifyLiquidLightDecayWrapper(ILContext il)
    {
        var c = new ILCursor(il);

        c.Emit(OpCodes.Ldarg_1);
        c.Emit(OpCodes.Ldarga, 2);

        // These are passed into LightColorMultiplier as
        // ref parameters already, and so using ldarga opcodes
        // here would be incorrect, as that'd be analogous
        // to providing a pointer to the pointer
        // arguments.
        c.Emit(OpCodes.Ldarg, 3);
        c.Emit(OpCodes.Ldarg, 4);
        c.Emit(OpCodes.Ldarg, 5);

        c.EmitDelegate(ModifyLiquidLightDecay);
    }

    private static void ModifyLiquidLightDecay(int style, ref float decayFactor, ref float r, ref float g, ref float b)
    {
        var undoingInterpolant = float.Clamp(Settings.WaterLightDecayUndoing, 0f, 1f);
        r = float.Lerp(r, 1f, undoingInterpolant);
        g = float.Lerp(g, 1f, undoingInterpolant);
        b = float.Lerp(b, 1f, undoingInterpolant);
    }

    private static RenderTargetLease ProcessSdf(Texture2D texture, bool invert, Vector2[] offsets)
    {
        var device = Main.instance.GraphicsDevice;
        var descriptor = RenderTargetDescriptor.Default with
        {
            Format = SurfaceFormat.Vector2,
        };

        var output = RenderTargetPool.Shared.Rent(device, texture.Width, texture.Height, descriptor);
        using var scratch = RenderTargetPool.Shared.Rent(device, texture.Width, texture.Height, descriptor);

        var maxDistance = int.Max(texture.Width, texture.Height) - 1;
        var maxExponent = int.Log2(maxDistance);
        var firstJump = 1 << maxExponent;
        var passCount = maxExponent + 1;

        var (readTarget, writeTarget) = passCount % 2 == 0
            ? (output, scratch)
            : (scratch, output);

        using (Main.spriteBatch.Scope())
        using (readTarget.Scope(clearColor: Color.Transparent))
        {
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            {
                var initializationShader = Data.Instance.SdfInitializationShader;
                {
                    initializationShader.Parameters.invert = invert;
                }
                initializationShader.Apply();

                Main.spriteBatch.Draw(texture, Vector2.Zero, Color.White);
            }
            Main.spriteBatch.End();
        }

        for (var stepSize = firstJump; stepSize >= 1; stepSize /= 2)
        {
            using (Main.spriteBatch.Scope())
            using (writeTarget.Scope(clearColor: Color.Transparent))
            {
                Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
                {
                    var jumpFloodShader = Data.Instance.JumpFloodShader;
                    {
                        jumpFloodShader.Parameters.stepSize = stepSize;
                        jumpFloodShader.Parameters.originalTextureSize = texture.Size();
                        jumpFloodShader.Parameters.offsets = offsets;
                        jumpFloodShader.Parameters.offsetCount = jumpFloodShader.Parameters.offsets.Length;
                    }
                    jumpFloodShader.Apply();

                    Main.spriteBatch.Draw(readTarget.Target, Vector2.Zero, Color.White);
                }
                Main.spriteBatch.End();
            }

            (readTarget, writeTarget) = (writeTarget, readTarget);
        }

        return output;
    }

    [ScreenFilter(EffectPriority.VeryLow)]
    internal static bool ApplyShader(SpriteBatch sb, GraphicsDevice device, RenderTarget2D screen, RenderTarget2D screenSwap, Color color)
    {
        if (Main.gameMenu || applied)
        {
            return false;
        }

        applied = true;

        var composite = ChunkedWorldRenderer.GetCompositeLayer(Main.waterTarget);
        if (composite is null)
        {
            LiquidTypeTargetManager.DrawMask();
        }

        using var waterMask = RenderTargetPool.Shared.Rent(device, screen.Width, screen.Height);
        using (waterMask.Scope(clearColor: Color.Transparent))
        {
            var waterMaskOffset = composite is null ? Main.waterTarget.Position - Main.screenPosition : new Vector2(-Main.offScreenRange);
            var transform = composite is null ? Main.GameViewMatrix.ZoomMatrix : Matrix.Identity;

            sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, null, transform);

            // This horizontal range loop is necessary to account
            // for "edge" cases (heh...) where edges of the water
            // render target next to tiles encounter individual pixels
            // on the tile above parts of the render target, and thus
            // define a "surface line" where the tile pixel grap
            // is, instead of the top of the water.
            for (var i = -2; i <= 0; i++)
                sb.Draw(composite ?? Main.waterTarget.Texture, waterMaskOffset + Vector2.UnitX * i * 2f, Color.White);
            sb.End();
        }

        var depthMask = FakeDepthBufferSystem.DepthBuffer.Target;
        var typeMask = LiquidTypeTargetManager.TargetLease.Target;
        if (ScreenShaderData.MultiChunkCapture
         && ChunkedWorldRenderer.CurrentCapture is { UseScaling: true } settings
         && CaptureManager.Instance._camera is { } camera && camera._activeSettings == settings)
        {
            capture ??= new ReflectionCapture(camera);
            capture.CollectMasks(waterMask.Target, depthMask, typeMask);
            return false;
        }

        DrawReflections(
            screen,
            screenSwap,
            waterMask.Target,
            ChunkedWorldRenderer.GetCompositeLayer(depthMask) ?? depthMask,
            typeMask,
            Main.screenPosition,
            Main.GameViewMatrix.RenderZoom
        );
        return true;
    }

    private static void DrawReflections(
        Texture2D screen,
        RenderTarget2D screenSwap,
        Texture2D waterMask,
        Texture2D depth,
        Texture2D types,
        Vector2 position,
        Vector2 zoom,
        bool snapshot = false
    )
    {
        var sb = Main.spriteBatch;
        using var waterSdf = ProcessSdf(
            waterMask,
            true,
            [
                -Vector2.UnitY,
            ]
        );

        using (screenSwap.Scope(clearColor: Color.Transparent))
        {
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);

            var shader = Data.Instance.ReflectionsShader;
            shader.Parameters.zoom = zoom;
            shader.Parameters.screenSize = screen.Size();
            shader.Parameters.screenPosition = position;
            shader.Parameters.horizonLineY = 0.5f + 0.0281f / zoom.Y;
            shader.Parameters.perspectiveWarpIntensity = float.Clamp(Settings.PerspectiveWarpIntensity, 0f, 1f);
            shader.Parameters.maxReflectionIntensity = float.Clamp(Settings.MaxReflectionIntensity, 0f, 1f);
            shader.Parameters.surfaceTurbulence = float.Abs(Main.windSpeedCurrent) * Settings.SurfaceWindTurbulenceIntensity * UndergroundTaper;

            shader.Parameters.surfaceTurbulenceTime = SurfaceTurbulenceTimer;
            shader.Parameters.reflectionVerticalScrunchingFactor = Settings.ReflectionVerticalScrunchingFactor;
            shader.Parameters.reflectionLightSharpnessFactor = Settings.ReflectionLightSharpnessFactor;
            shader.Parameters.waterMask = new HlslSampler2D
            {
                Texture = waterMask,
                Sampler = SamplerState.PointClamp,
            };
            shader.Parameters.waterMaskSdf = new HlslSampler2D
            {
                Texture = waterSdf.Target,
                Sampler = SamplerState.LinearClamp,
            };
            shader.Parameters.intimidatingDepthBuffer = new HlslSampler2D
            {
                Texture = depth,
                Sampler = SamplerState.PointClamp,
            };
            shader.Parameters.noiseTexture = new HlslSampler2D
            {
                Texture = Assets.Noise.PerlinNoise.Asset.Value,
                Sampler = SamplerState.LinearWrap,
            };
            shader.Parameters.waterDistortionTexture = new HlslSampler2D
            {
                Texture = !snapshot && WaterShaderData.Instance.DrawRipples ? WaterShaderData.Instance._distortionTarget : WaterShaderData.Instance._noDistortionTexture,
                Sampler = SamplerState.LinearClamp,
            };
            shader.Parameters.liquidTypeMask = new HlslSampler2D
            {
                Texture = types,
                Sampler = SamplerState.PointClamp,
            };
            shader.Apply();

            sb.Draw(screen, Vector2.Zero, Color.White);
            sb.End();
        }
    }
}
