using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RadiantRevival.Core;
using RenderReprise.Common;
using Terraria;
using Terraria.ModLoader;

namespace RadiantRevival.Common.Rendering.Mist;

/// <summary>
///     The system responsible for the centralized
///     management of mist visuals.
/// </summary>
public sealed class MistSystem : ModSystem
{
    private Vector2 previousScreenPosition;

    /// <summary>
    ///     A swap state for <see cref="MistTarget"/>.
    /// </summary>
    private static RenderTargetLease? MistTargetSwap
    {
        get;
        set;
    }

    /// <summary>
    ///     An intermeidate advection field for mist
    ///     for use with MacCormack advection.
    /// </summary>
    private static RenderTargetLease? IntermediateAdvectedField
    {
        get;
        set;
    }

    /// <summary>
    ///     The liquid target mask used by this system.
    /// </summary>
    public static RenderTargetLease? LiquidMaskTarget
    {
        get;
        private set;
    }

    /// <summary>
    ///     The composited tile and liquid target mask used by this system.
    /// </summary>
    public static RenderTargetLease? TileMaskTarget
    {
        get;
        private set;
    }

    /// <summary>
    ///     The light target used by this system.
    /// </summary>
    public static RenderTargetLease? LightTarget
    {
        get;
        private set;
    }

    /// <summary>
    ///     The mist render target for the game scene.
    ///     <br></br>
    ///     The red channel encodes advecting density, the green channel
    ///     encodes a
    /// </summary>
    public static RenderTargetLease? MistTarget
    {
        get;
        private set;
    }

    /// <summary>
    ///     The mist velocity render target.
    /// </summary>
    public static RenderTargetLease? VelocityTarget
    {
        get;
        private set;
    }

    public override void PostDrawTiles()
    {
        var sky = ModContent.GetInstance<MistSky>();
        if (sky.FadeOpacity <= 0f)
            return;

        var padding = 240;
        MistTarget ??= ScreenspaceTargetProvider.Shared.Create(Graphics.Device, (w, h) => (w + padding * 2, h + padding * 2), RenderTargetDescriptor.Default with
        {
            Format = SurfaceFormat.Vector2
        });
        MistTargetSwap ??= ScreenspaceTargetProvider.Shared.Create(Graphics.Device, (w, h) => (w + padding * 2, h + padding * 2), RenderTargetDescriptor.Default with
        {
            Format = SurfaceFormat.Vector2
        });
        IntermediateAdvectedField ??= ScreenspaceTargetProvider.Shared.Create(Graphics.Device, (w, h) => (w + padding * 2, h + padding * 2), RenderTargetDescriptor.Default with
        {
            Format = SurfaceFormat.Vector2
        });
        VelocityTarget ??= ScreenspaceTargetProvider.Shared.Create(Graphics.Device, (w, h) => (w + padding * 2, h + padding * 2), RenderTargetDescriptor.Default with
        {
            Format = SurfaceFormat.Vector2
        });
        LightTarget ??= ScreenspaceTargetProvider.Shared.Create(Graphics.Device, (w, h) => (w + padding * 2, h + padding * 2));
        TileMaskTarget ??= ScreenspaceTargetProvider.Shared.Create(Graphics.Device, (w, h) => (w + padding * 2, h + padding * 2));
        LiquidMaskTarget ??= ScreenspaceTargetProvider.Shared.Create(Graphics.Device, (w, h) => (w + padding * 2, h + padding * 2));

        if (!Main.gamePaused)
            Update(padding);

        Render(sky.FadeOpacity);

        previousScreenPosition = Main.screenPosition;
    }

    /// <summary>
    ///     Initializes all targets that exist defined relative to
    ///     the padding context of this system.
    /// </summary>
    private static void InitializeRelativeTargets(int padding)
    {
        if (TileMaskTarget is null || LiquidMaskTarget is null || LightTarget is null)
        {
            return;
        }

        var cameraWiseOffset = -Main.screenPosition + Vector2.One * padding;
        using (TileMaskTarget.Scope(clearColor: Color.Transparent))
        {
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            Main.spriteBatch.Draw(Main.tileTarget.Texture, Main.tileTarget.Position + cameraWiseOffset, Color.White);
            Main.spriteBatch.Draw(Main.waterTarget.Texture, Main.waterTarget.Position + cameraWiseOffset, Color.White);
            Main.spriteBatch.End();
        }
        using (LiquidMaskTarget.Scope(clearColor: Color.Transparent))
        {
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            Main.spriteBatch.Draw(Main.waterTarget.Texture, Main.waterTarget.Position + cameraWiseOffset, Color.White);
            Main.spriteBatch.End();
        }
        using (LightTarget.Scope(clearColor: Color.Transparent))
        {
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            Main.spriteBatch.Draw(LightingEngine.TileSpaceBuffer.Target, Vector2.One * padding, Color.White);
            Main.spriteBatch.End();
        }
    }

    /// <summary>
    ///     Updates the density/vector potential field in conjunction, adding
    ///     noise parcels and turbulent chaos to both.
    /// </summary>
    private void WriteDensityAndPotentialChanges()
    {
        if (TileMaskTarget is null || LiquidMaskTarget is null || MistTargetSwap is null)
            return;

        Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone);

        var shader = Assets.Weather.Mist.MistUpdateShader.CreateAutoloadPass();
        shader.Parameters.time = Main.GlobalTimeWrappedHourly * 0.02f;
        shader.Parameters.cameraMovementStep = Main.screenPosition - previousScreenPosition;
        shader.Parameters.zoom = Main.GameViewMatrix.Zoom;
        shader.Parameters.globalDissipationFactor = 0.986f;
        shader.Parameters.baseMistCreationSpeed = 0.018f;
        shader.Parameters.turbulence = 0.023f;
        shader.Parameters.vectorPotentialDecayFactor = 0.9999f;
        shader.Parameters.densityDiffusionSmoothing = 0.024f;
        shader.Parameters.vectorPotentialDiffusionSmoothing = 0.009f;
        shader.Parameters.tileMaskTexture = new HlslSampler2D
        {
            Texture = TileMaskTarget.Target,
            Sampler = SamplerState.PointWrap
        };
        shader.Parameters.liquidMaskTexture = new HlslSampler2D
        {
            Texture = LiquidMaskTarget.Target,
            Sampler = SamplerState.PointWrap
        };
        shader.Parameters.noiseTexture = new HlslSampler2D
        {
            Texture = Assets.Noise.CloudyNoise.Asset.Value,
            Sampler = SamplerState.LinearWrap
        };
        shader.Apply();

        Main.spriteBatch.Draw(MistTargetSwap.Target, Vector2.Zero, Color.White);
        Main.spriteBatch.End();
    }

    /// <summary>
    ///     Writes entity motion sources to the vector potential
    ///     so as to locally influence the guidance of motion in
    ///     the mist density field.
    /// </summary>
    private static void WriteEntityMotionSources(int padding, int side)
    {
        var bloomCircle = Assets.Weather.Mist.BloomCirclePinpoint.Asset.Value;
        var globalDrawOffset = -Main.screenPosition + Vector2.One * padding;
        var baseSwirlOffsetDistance = 32f;

        foreach (var p in Main.ActivePlayers)
        {
            var motionInfluence = CalculateMotionInfluence(p.velocity);
            var scale = motionInfluence * 0.19f;
            var localDrawOffset = p.velocity.RotatedBy(float.Pi * 0.5f).SafeNormalize(Vector2.Zero) * side * baseSwirlOffsetDistance * scale;
            Main.spriteBatch.Draw(bloomCircle, p.Center + globalDrawOffset + localDrawOffset, null, Color.Lime * motionInfluence * 0.8f, 0f, bloomCircle.Size() * 0.5f, scale, 0, 0f);
        }
        foreach (var n in Main.ActiveNPCs)
        {
            var motionInfluence = CalculateMotionInfluence(n.velocity);
            var scale = n.Size / bloomCircle.Size() * motionInfluence * 0.6f;
            var localDrawOffset = n.velocity.RotatedBy(float.Pi * 0.5f).SafeNormalize(Vector2.Zero) * side * baseSwirlOffsetDistance * scale;
            Main.spriteBatch.Draw(bloomCircle, n.Center + globalDrawOffset + localDrawOffset, null, Color.Lime * motionInfluence * 0.8f, 0f, bloomCircle.Size() * 0.5f, scale, 0, 0f);
        }
    }

    /// <summary>
    ///     Calculates the influence interpolant of a given velocity
    ///     vector for use in <see cref="WriteEntityMotionSources(int, int)"/>.
    /// </summary>
    private static float CalculateMotionInfluence(Vector2 velocity)
    {
        var speed = velocity.Length();
        return Utils.GetLerpValue(0f, 2.3f, speed);
    }

    /// <summary>
    ///     Applies advection in accordance with the <see cref="VelocityTarget"/>, using
    ///     MacCormack integration for better handling of numerical diffusion errorss.
    /// </summary>
    private static void ApplyIntegration()
    {
        if (IntermediateAdvectedField is null || VelocityTarget is null || MistTarget is null || MistTargetSwap is null)
            return;

        using (IntermediateAdvectedField.Scope(clearColor: Color.Transparent))
        {
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone);

            var shader = Assets.Weather.Mist.MistIntegrationBackstepShader.CreateAutoloadPass();
            shader.Parameters.velocityTexture = new HlslSampler2D
            {
                Texture = VelocityTarget.Target,
                Sampler = SamplerState.LinearWrap
            };
            shader.Apply();

            Main.spriteBatch.Draw(MistTarget.Target, Vector2.Zero, Color.White);
            Main.spriteBatch.End();
        }
        using (MistTargetSwap.Scope(clearColor: Color.Transparent))
        {
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone);

            var shader = Assets.Weather.Mist.MistMacCormackAdvectionShader.CreateAutoloadPass();
            shader.Parameters.fakeSmoothingInterpolant = 0.8f;
            shader.Parameters.nextTexture = new HlslSampler2D
            {
                Texture = IntermediateAdvectedField.Target,
                Sampler = SamplerState.LinearWrap
            };
            shader.Parameters.velocityTexture = new HlslSampler2D
            {
                Texture = VelocityTarget.Target,
                Sampler = SamplerState.LinearWrap
            };
            shader.Apply();

            Main.spriteBatch.Draw(MistTarget.Target, Vector2.Zero, Color.White);
            Main.spriteBatch.End();
        }
    }

    /// <summary>
    ///     Updates the entire system by one frame.
    /// </summary>
    private void Update(int padding)
    {
        if (MistTarget is null || MistTargetSwap is null || VelocityTarget is null || IntermediateAdvectedField is null)
            return;

        InitializeRelativeTargets(padding);

        using (MistTarget.Scope(clearColor: Color.Transparent))
        {
            WriteDensityAndPotentialChanges();

            // Changes in the vector potential as a result of
            // entity motion are written twice on opposite sides
            // in relation to entity's motion direction, with
            // one side adding data, the other subtracting it.

            // This is done so as to create interesting vortex-like
            // effects due to strong, nearby swirl differentials.
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Additive, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone);
            WriteEntityMotionSources(padding, -1);
            Main.spriteBatch.End();

            var subtractive = new BlendState()
            {
                ColorBlendFunction = BlendFunction.ReverseSubtract,
                AlphaBlendFunction = BlendFunction.Add,
                ColorSourceBlend = Blend.SourceAlpha,
                AlphaSourceBlend = Blend.SourceAlpha,
                ColorDestinationBlend = Blend.One,
                AlphaDestinationBlend = Blend.One,
            };
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, subtractive, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone);
            WriteEntityMotionSources(padding, 1);
            Main.spriteBatch.End();
        }
        using (VelocityTarget.Scope(clearColor: Color.Transparent))
        {
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone);

            var shader = Assets.Weather.Mist.MistVelocityShader.CreateAutoloadPass();
            shader.Parameters.samplingDistance = 3f;
            shader.Parameters.speed = 0.33f;
            shader.Apply();

            Main.spriteBatch.Draw(MistTarget.Target, Vector2.Zero, Color.White);
            Main.spriteBatch.End();
        }

        ApplyIntegration();
    }

    /// <summary>
    ///     Renders the density field with necessary post-processing
    ///     so as to generate visual mist.
    /// </summary>
    private static void Render(float opacityFactor)
    {
        if (MistTargetSwap is null)
            return;

        Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.ZoomMatrix);

        var shader = Assets.Weather.Mist.MistPostProcessingShader.CreateAutoloadPass();
        shader.Parameters.zoom = Main.GameViewMatrix.Zoom;
        shader.Parameters.time = Main.GlobalTimeWrappedHourly;
        shader.Parameters.lightTransform = LightingEngine.GetTileSpaceTransform();
        shader.Parameters.ambientLight = Main.tileColor.ToVector4();
        shader.Parameters.sunDirection = (Main.LastCelestialBodyPosition - Vector2.One * 0.5f).SafeNormalize(Vector2.UnitY);
        shader.Parameters.noiseTexture = new HlslSampler2D
        {
            Texture = Assets.Noise.CloudyNoise.Asset.Value,
            Sampler = SamplerState.LinearWrap
        };
        shader.Parameters.lightTexture = new HlslSampler2D
        {
            Texture = LightingEngine.TileSpaceBuffer.Target,
            Sampler = SamplerState.LinearClamp
        };
        shader.Apply();

        var color = Color.Lerp(Main.tileColor, Color.White, 0.2f) * opacityFactor * 0.4f;
        Main.spriteBatch.Draw(MistTargetSwap.Target, Main.ScreenSize.ToVector2() * 0.5f, null, color, 0f, MistTargetSwap.Target.Size() * 0.5f, 1f, 0, 0f);
        Main.spriteBatch.End();
    }
}
