using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RadiantRevival.Core;
using Terraria;
using Terraria.ModLoader;

namespace RadiantRevival.Common.Rendering.Sky;

/// <summary>
///     The system responsible for the updating of
///     the density field of clouds.
/// </summary>
[Autoload(Side = ModSide.Client)]
public sealed class DensityFieldSystem : ModSystem
{
    private static RenderTargetLease? previousDensityVelocityField;

    private static RenderTargetLease? intermediateAdvectedField;

    private static float Time => CloudWeatherVarianceSystem.WeatherTimer * 0.1f;

    // Velocity is stored in the XYZ components, density is
    // stored in the W component. Better usage of space that way.
    // Not like the fourth axial component would be used in the
    // velocity field otherwise.
    /// <summary>
    ///     The scalar field which contains screen-spaced
    ///     cloud density and velocity data.
    /// </summary>
    public static RenderTargetLease? DensityVelocityField
    {
        get;
        private set;
    }

    /// <summary>
    ///     The scalar field which contains screen-spaced
    ///     cloud humidity data.
    /// </summary>
    public static RenderTargetLease? HumidityField
    {
        get;
        private set;
    }

    /// <summary>
    ///     The scalar field which contains screen-spaced
    ///     cloud temperature data.
    /// </summary>
    public static RenderTargetLease? TemperatureField
    {
        get;
        private set;
    }

    /// <summary>
    ///     The vector field which contains screen-spaced
    ///     cloud velocity vorticity data.
    /// </summary>
    public static RenderTargetLease? VorticityField
    {
        get;
        private set;
    }

    // This should ideally satisfy the equation of
    // x^(2/3) being a whole number, and must align
    // with the target volume size below.
    /// <summary>
    ///     The baseline size of the field target.
    /// </summary>
    public static Vector2 BaselineTargetSize => new(3375f, 3375f);

    /// <summary>
    ///     The volumetric grid size of the field target.
    /// </summary>
    public static Vector3 TargetVolumeSize => new(225f, 225f, 225f);

    /// <summary>
    ///     The grid size of the field target.
    /// </summary>
    public static Vector2 GridSize => new((int)(BaselineTargetSize.X / TargetVolumeSize.X), (int)(BaselineTargetSize.Y / TargetVolumeSize.Y));

    /// <summary>
    ///     Whether this system should be disabled and not
    ///     update, in the interest of reducing general
    ///     performance costs.
    /// </summary>
    public static bool ShouldBeDisabled
    {
        get
        {
            // Hmm yes seeing a bunch of clouds underground I hadn't
            // though of that! Yeah, no.
            var underground = Main.LocalPlayer.Center.Y >= Main.worldSurface * 16f;
            if (underground)
                return true;

            return false;
        }
    }

    /// <summary>
    ///     Converts a temperature in Fahrenheit to Kelvin.
    /// </summary>
    private static float FahrenheitToKelvin(float f) => (f - 32f) * 5f / 9f + 273.15f;

    /// <summary>
    ///     The standard surface temperature of the environment, in
    ///     Fahrenheit.
    /// </summary>
    public static CloudDensityEvolutionSettings Settings => new()
    {
        StandardSurfaceTemperatureFahrenheit = 68f,
        SpaceTemperatureFahrenheit = -75f,
        BuoyancyReferenceTemperatureFahrenheit = -33.3f,
        SpaceTemperatureRapidFalloffFahrenheit = 42f,
        RainTemperatureCoolingFahrenheit = 17f,
        EclipseTemperatureCoolingFahrenheit = 18.1f,
        MaxDayCycleWarmingFahrenheit = 9.3f,
        MaxNightCycleCoolingFahrenheit = 11.1f,

        RandomHumidityVarianceFactor = 1f,
        HumidityAltitudeFalloffFactor = 0.25f,
        HumidityNoiseFrequencies = new Vector2(7.743f, 2.76f),
        HumidityNoiseAmplitudeVariances = new Vector2(0.02f, 0.2f),

        TemperatureNoiseFrequencies = new Vector4(1.3f, 3.87f, 6.98f, 0f),
        TemperatureNoiseAmplitudeVariances = new Vector4(22.7f, 7.2f, 3.32f, 0f),

        CondensationFactor = 0.56f,
        RandomCondensationVarianceFactor = 1.81f,

        VelocityFlowSpeedFactor = 0.81f,
        VelocityFlowNoiseFrequency = 2.61f,
        VelocityFlowNoiseScrollSpeeds = new Vector3(0.1f, 0.2f, 0.175f),

        CondensationSpeedFactor = 0.05f,
        BuoyancySpeedFactor = 0.05f,

        VorticityConfinementStrength = 2.324f,

        DensityGrowthFactor = 1.14f,
        DensityDecayFactor = 0.24f,

        MaxAltitudeWindShearAngle = 0.24f,
        BottomWindShearSpeedFactor = 0.6f,
        TopWindShearSpeedFactor = 1.5f,

        TurbulentRollNoiseInfluenceInterpolant = 0.3f,

        DensityEdgeErosionIntensityFactor = 0.45f,
        DensityNoiseInjectionFactor = 1f,

        SecondaryMotionSpeedFactor = 0.09f
    };

    /// <summary>
    ///     Calculates the humidity factor based on the current
    ///     gameplay situation, such as the biome the
    ///     player is currently inhabiting.
    /// </summary>
    private static float CalculateHumidityFactor()
    {
        var humidityFactor = 1f;

        var desertInterpolant = Utils.GetLerpValue(0f, 900f, Main.SceneMetrics.SandTileCount, true);
        var desertDryingFactor = float.Lerp(1f, 0.4f, desertInterpolant);
        humidityFactor *= desertDryingFactor;

        var jungleInterpolant = Utils.GetLerpValue(0f, 900f, Main.SceneMetrics.JungleTileCount, true);
        humidityFactor *= float.Lerp(1f, 2.5f, jungleInterpolant);

        var evilBiomeInterpolant = Utils.GetLerpValue(0f, 700f, Main.SceneMetrics.EvilTileCount, true);
        humidityFactor *= float.Lerp(1f, 0.85f, evilBiomeInterpolant);

        if (Main.LocalPlayer.ZoneBeach)
            humidityFactor *= 1.56f / desertDryingFactor;

        return humidityFactor;
    }

    /// <summary>
    ///     Calculates the surface temperature, in Fahrenheit, based
    ///     on the current gameplay situation, mostly notable example
    ///     being the current time of day.
    /// </summary>
    private static float CalculateSurfaceTemperatureFahrenheit(SkyProfile profile)
    {
        var dayCompletion = (float)(Main.time / Main.dayLength);
        var nightCompletion = (float)(Main.time / Main.nightLength);
        if (Main.dayTime)
            nightCompletion = 0f;
        else
            dayCompletion = 1f;

        var baseTemperature = Settings.StandardSurfaceTemperatureFahrenheit;
        foreach (var influence in profile.Influences)
        {
            if (influence.OverridingSurfaceTemperature is float f)
            {
                var influenceIntensity = influence.InfluenceFunction(Main.LocalPlayer);
                baseTemperature = float.Lerp(baseTemperature, f, influenceIntensity);
            }
        }

        var dayBump = float.Pow(float.SinPi(dayCompletion) + 0.00001f, 2.04f);
        var dayCycleWarming = dayBump * (1f - Main.maxRaining) * Settings.MaxDayCycleWarmingFahrenheit;

        var rainCooling = Main.maxRaining * Settings.RainTemperatureCoolingFahrenheit;
        var eclipseCooling = Main.eclipseLight * Settings.EclipseTemperatureCoolingFahrenheit;

        var nightBump = float.Clamp(float.SinPi(nightCompletion), 0f, 1f);
        var nightCycleCooling = float.Sqrt(nightBump) * Settings.MaxNightCycleCoolingFahrenheit;
        var surfaceTemperature = baseTemperature + dayCycleWarming - nightCycleCooling - rainCooling - eclipseCooling;

        return surfaceTemperature;
    }

    /// <summary>
    ///     Prepares the humidity scalar field for use in
    ///     density evolution and advection.
    /// </summary>
    private static void PrepareHumidityField()
    {
        var size = BaselineTargetSize.ToPoint();
        HumidityField ??= RenderTargetPool.Shared.Rent(Graphics.Device, size.X, size.Y, RenderTargetDescriptor.Default with
        {
            Format = SurfaceFormat.Single
        });
        using (HumidityField.Scope(clearColor: Color.Transparent))
        {
            var noise = Assets.Noise.CloudyNoise.Asset.Value;

            var viewportArea = Graphics.Device.Viewport.Bounds;
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone);

            var humidityBase = CloudWeatherVarianceSystem.Noise1D(CloudWeatherVarianceSystem.WeatherTimer * 0.018f) * Settings.RandomHumidityVarianceFactor * 0.3f + 0.25f;
            var shader = Assets.Sky.CloudRendering.HumidityShader.CreateAutoloadPass();
            shader.Parameters.noiseAmplitudeVariances = Settings.HumidityNoiseAmplitudeVariances;
            shader.Parameters.noiseFrequencies = Settings.HumidityNoiseFrequencies;
            shader.Parameters.globalAtlasGridSize = GridSize;
            shader.Parameters.volumeSize = TargetVolumeSize;
            shader.Parameters.humidityBase = humidityBase * CalculateHumidityFactor() + float.Sqrt(Main.maxRaining) * 0.85f;
            shader.Parameters.humidityHeightFalloff = Settings.HumidityAltitudeFalloffFactor * 0.56f;
            shader.Parameters.time = Time;
            shader.Parameters.noiseTexture = new HlslSampler3D
            {
                Texture = Noise3D.Value,
                Sampler = SamplerState.LinearWrap,
            };
            shader.Apply();

            Main.spriteBatch.Draw(noise, viewportArea, Color.White);
            Main.spriteBatch.End();
        }
    }

    /// <summary>
    ///     Prepares the temperature scalar field for use in
    ///     density evolution and advection.
    /// </summary>
    private static void PrepareTemperatureField(float surfaceTemperature)
    {
        var size = BaselineTargetSize.ToPoint();
        TemperatureField ??= RenderTargetPool.Shared.Rent(Graphics.Device, size.X, size.Y, RenderTargetDescriptor.Default with
        {
            Format = SurfaceFormat.Single
        });
        using (TemperatureField.Scope(clearColor: Color.Transparent))
        {
            var noise = Assets.Noise.CloudyNoise.Asset.Value;

            var viewportArea = Graphics.Device.Viewport.Bounds;
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone);

            var shader = Assets.Sky.CloudRendering.TemperatureShader.CreateAutoloadPass();
            shader.Parameters.globalAtlasGridSize = GridSize;
            shader.Parameters.volumeSize = TargetVolumeSize;
            shader.Parameters.surfaceTemperature = surfaceTemperature;
            shader.Parameters.spaceTemperature = Settings.SpaceTemperatureFahrenheit;
            shader.Parameters.time = Time;
            shader.Parameters.temperatureBandFrequencies = Settings.TemperatureNoiseFrequencies;
            shader.Parameters.temperatureBandAmplitudes = Settings.TemperatureNoiseAmplitudeVariances;
            shader.Parameters.upperAtmosphereTemperatureDropoff = FahrenheitToKelvin(Settings.SpaceTemperatureRapidFalloffFahrenheit);
            shader.Parameters.noiseTexture = new HlslSampler3D
            {
                Texture = Noise3D.Value,
                Sampler = SamplerState.LinearWrap,
            };
            shader.Apply();

            Main.spriteBatch.Draw(noise, viewportArea, Color.White);
            Main.spriteBatch.End();
        }
    }

    /// <summary>
    ///     Prepares the velocity vector field for use.
    /// </summary>
    /// <remarks>
    ///     This step is precomputational. Advection by the result of this
    ///     field, taking into account vorticity confinement terms, takes
    ///     place in <see cref="AdvectVelocity"/>.
    /// </remarks>
    private static void PrepareVelocityField(float condensationCoefficient)
    {
        if (DensityVelocityField is null || previousDensityVelocityField is null || TemperatureField is null || HumidityField is null)
            return;

        var buoyancyInterpolant = CloudWeatherVarianceSystem.Noise1D(CloudWeatherVarianceSystem.WeatherTimer * 0.017f);
        var flowNoiseScrollSpeeds = Settings.VelocityFlowNoiseScrollSpeeds;
        var velocityFlowData = new Vector4(Settings.VelocityFlowNoiseFrequency, flowNoiseScrollSpeeds.X, flowNoiseScrollSpeeds.Y, flowNoiseScrollSpeeds.Z);
        var windSpeed = Main.windSpeedCurrent;
        var curlInfluenceSpeed = float.Pow(float.Sin(CloudWeatherVarianceSystem.WeatherTimer * 0.019f) * 0.5f + 0.50001f, 2.4f) * Settings.VelocityFlowSpeedFactor * 2.3f;
        var condensationSpeed = Settings.CondensationSpeedFactor * 0.11f;
        var buoyancySpeed = float.Lerp(0.02f, 0.1f, buoyancyInterpolant) * Settings.BuoyancySpeedFactor;
        var speedDataA = new Vector4(windSpeed, curlInfluenceSpeed, buoyancySpeed, condensationSpeed);
        var speedDataB = new Vector4(0f, 0f, 0f, 0f);

        using (previousDensityVelocityField.Scope(clearColor: Color.Transparent))
        {
            var viewportArea = Graphics.Device.Viewport.Bounds;
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone);

            var shader = Assets.Sky.CloudRendering.CloudVelocityShader.CreateAutoloadPass();
            shader.Parameters.globalAtlasGridSize = GridSize;
            shader.Parameters.volumeSize = TargetVolumeSize;
            shader.Parameters.time = Time;
            shader.Parameters.velocityFlowData = velocityFlowData;
            shader.Parameters.velocitySpeedDataA = speedDataA;
            shader.Parameters.velocitySpeedDataB = speedDataB;
            shader.Parameters.condensationCoefficient = condensationCoefficient;
            shader.Parameters.maxWindShearAngle = Settings.MaxAltitudeWindShearAngle;
            shader.Parameters.windShearSpeedRanges = new Vector2(Settings.BottomWindShearSpeedFactor, Settings.TopWindShearSpeedFactor);
            shader.Parameters.buoyancyReferenceTemperature = FahrenheitToKelvin(Settings.BuoyancyReferenceTemperatureFahrenheit);
            shader.Parameters.turbulentRollNoiseInfluenceInterpolant = Settings.TurbulentRollNoiseInfluenceInterpolant;
            shader.Parameters.secondaryMotionSpeedFactor = Settings.SecondaryMotionSpeedFactor;
            shader.Parameters.noiseTexture = new HlslSampler3D
            {
                Texture = Noise3D.Value,
                Sampler = SamplerState.LinearWrap,
            };
            shader.Parameters.temperatureTarget = new HlslSampler2D
            {
                Texture = TemperatureField.Target,
                Sampler = SamplerState.LinearWrap,
            };
            shader.Parameters.humidityTarget = new HlslSampler2D
            {
                Texture = HumidityField.Target,
                Sampler = SamplerState.LinearWrap,
            };
            shader.Apply();

            Main.spriteBatch.Draw(DensityVelocityField.Target, viewportArea, Color.White);
            Main.spriteBatch.End();
        }
    }

    /// <summary>
    ///     Prepares the vorticity field for use in advection.
    /// </summary>
    private static void PrepareVorticityField()
    {
        if (previousDensityVelocityField is null || TemperatureField is null || HumidityField is null)
            return;

        var size = BaselineTargetSize.ToPoint();
        VorticityField ??= RenderTargetPool.Shared.Rent(Graphics.Device, size.X, size.Y, RenderTargetDescriptor.Default with
        {
            Format = SurfaceFormat.Vector4
        });

        using (VorticityField.Scope(clearColor: Color.Transparent))
        {
            var viewportArea = Graphics.Device.Viewport.Bounds;
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone);

            var shader = Assets.Sky.CloudRendering.VorticityShader.CreateAutoloadPass();
            shader.Parameters.globalAtlasGridSize = GridSize;
            shader.Parameters.volumeSize = TargetVolumeSize;
            shader.Apply();

            Main.spriteBatch.Draw(previousDensityVelocityField.Target, viewportArea, Color.White);
            Main.spriteBatch.End();
        }
    }

    /// <summary>
    ///     Evolves the state of the density field by one frame.
    /// </summary>
    private static void EvolveDensityField(float surfaceTemperature, float condensationCoefficient)
    {
        if (DensityVelocityField is null || previousDensityVelocityField is null)
            return;

        var evaporationTemperature = float.Lerp(surfaceTemperature, Settings.SpaceTemperatureFahrenheit, 0.21f);
        using (DensityVelocityField.Scope(clearColor: Color.Transparent))
        {
            var viewportArea = Graphics.Device.Viewport.Bounds;
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);

            var shader = Assets.Sky.CloudRendering.DensityFieldEvolutionShader.CreateAutoloadPass();
            shader.Parameters.globalAtlasGridSize = GridSize;
            shader.Parameters.volumeSize = TargetVolumeSize;
            shader.Parameters.time = Time;
            shader.Parameters.densityGrowthCoefficient = Settings.DensityGrowthFactor * 0.0079f;
            shader.Parameters.densityDecayCoefficient = Settings.DensityDecayFactor * 0.0079f;
            shader.Parameters.condensationCoefficient = condensationCoefficient;
            shader.Parameters.evaporationTemperature = evaporationTemperature;
            shader.Parameters.edgeErosionIntensity = Settings.DensityEdgeErosionIntensityFactor * 0.075f;
            shader.Parameters.noiseInjectionQuantity = Settings.DensityNoiseInjectionFactor * 0.02f;
            shader.Parameters.humidityTarget = new HlslSampler2D
            {
                Texture = HumidityField!.Target,
                Sampler = SamplerState.LinearWrap,
            };
            shader.Parameters.temperatureTarget = new HlslSampler2D
            {
                Texture = TemperatureField!.Target,
                Sampler = SamplerState.LinearWrap,
            };
            shader.Parameters.noiseTexture = new HlslSampler3D
            {
                Texture = Noise3D.Value,
                Sampler = SamplerState.LinearWrap,
            };

            shader.Apply();

            Main.spriteBatch.Draw(previousDensityVelocityField.Target, viewportArea, Color.White);

            Main.spriteBatch.End();
        }
    }

    /// <summary>
    ///     Applies advection of density.
    /// </summary>
    private static void AdvectVelocity()
    {
        if (DensityVelocityField is null || previousDensityVelocityField is null || VorticityField is null)
            return;

        var size = BaselineTargetSize.ToPoint();
        intermediateAdvectedField ??= RenderTargetPool.Shared.Rent(Graphics.Device, size.X, size.Y, RenderTargetDescriptor.Default with
        {
            Format = SurfaceFormat.Vector4
        });

        // Precalculate the ordinary backstep integration result of the
        // density movement. This will be needed soon for a more
        // precise integration update.

        // Note that here and below the sampler state is deliberately
        // marked as nearest neighbor, not linear.
        // Trilinear interpolation is done manually in the shader so
        // as to better handle things along the Z axis and prevent
        // the cloud volume from becoming rapidly smudged
        // due to a buildup of linear sampling artifacts.
        using (intermediateAdvectedField.Scope(clearColor: Color.Transparent))
        {
            var viewportArea = Graphics.Device.Viewport.Bounds;
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);

            var shader = Assets.Sky.CloudRendering.IntegrationBackstepShader.CreateAutoloadPass();
            shader.Parameters.globalAtlasGridSize = GridSize;
            shader.Parameters.volumeSize = TargetVolumeSize;
            shader.Parameters.vorticityConfinementStrength = Settings.VorticityConfinementStrength;
            shader.Parameters.noiseTexture = new HlslSampler2D
            {
                Texture = Assets.Noise.CloudyNoise.Asset.Value,
                Sampler = SamplerState.LinearWrap,
            };
            shader.Parameters.vorticityTarget = new HlslSampler2D
            {
                Texture = VorticityField.Target,
                Sampler = SamplerState.LinearWrap,
            };
            shader.Apply();

            Main.spriteBatch.Draw(previousDensityVelocityField.Target, viewportArea, Color.White);
            Main.spriteBatch.End();
        }

        // Great, the precalculated backstep has been stored.
        // Now, we'll use the MacCormack method to do the actual
        // movement. This is a lot better than the naive approach
        // done in intermediateAdvectedField on account of its
        // better handling of numerical diffusion errors.
        using (DensityVelocityField.Scope(clearColor: Color.Transparent))
        {
            var viewportArea = Graphics.Device.Viewport.Bounds;
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);

            var shader = Assets.Sky.CloudRendering.MacCormackAdvectionShader.CreateAutoloadPass();
            shader.Parameters.globalAtlasGridSize = GridSize;
            shader.Parameters.volumeSize = TargetVolumeSize;
            shader.Parameters.vorticityConfinementStrength = Settings.VorticityConfinementStrength;
            shader.Parameters.nextDensityVelocityFieldTexture = new HlslSampler2D
            {
                Texture = intermediateAdvectedField.Target,
                Sampler = SamplerState.PointClamp,
            };
            shader.Parameters.vorticityTarget = new HlslSampler2D
            {
                Texture = VorticityField!.Target,
                Sampler = SamplerState.LinearWrap,
            };
            shader.Apply();

            Main.spriteBatch.Draw(previousDensityVelocityField.Target, viewportArea, Color.White);
            Main.spriteBatch.End();
        }
        using (previousDensityVelocityField.Scope(clearColor: Color.Transparent))
        {
            var viewportArea = Graphics.Device.Viewport.Bounds;
            Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            Main.spriteBatch.Draw(DensityVelocityField.Target, viewportArea, Color.White);
            Main.spriteBatch.End();
        }
    }

    public override void PostDrawTiles()
    {
        if (Main.gamePaused && DensityVelocityField is not null)
            return;

        if (ShouldBeDisabled)
            return;

        var size = BaselineTargetSize.ToPoint();
        DensityVelocityField ??= RenderTargetPool.Shared.Rent(Graphics.Device, size.X, size.Y, RenderTargetDescriptor.Default with
        {
            Format = SurfaceFormat.Vector4
        });
        previousDensityVelocityField ??= RenderTargetPool.Shared.Rent(Graphics.Device, size.X, size.Y, RenderTargetDescriptor.Default with
        {
            Format = SurfaceFormat.Vector4
        });

        var surfaceTemperature = FahrenheitToKelvin(CalculateSurfaceTemperatureFahrenheit(AtmosphereCloudRenderingSystem.Profile));
        PrepareHumidityField();
        PrepareTemperatureField(surfaceTemperature);

        var condensationInterpolant = CloudWeatherVarianceSystem.Noise1D(CloudWeatherVarianceSystem.WeatherTimer * 0.075f);
        var condensationCoefficient = float.Lerp(1f, Settings.RandomCondensationVarianceFactor, condensationInterpolant) * Settings.CondensationFactor * 0.0089f;
        condensationCoefficient *= 1f + Main.numClouds / (float)Main.maxClouds * 0.5f;
        EvolveDensityField(surfaceTemperature, condensationCoefficient);
        PrepareVelocityField(condensationCoefficient);
        PrepareVorticityField();
        AdvectVelocity();

        // TODO -- Remove later.
        Main.cloudBGAlpha = 0f;
        for (var i = 0; i < Main.maxClouds; i++)
            Main.cloud[i].active = false;
    }
}
