using Microsoft.Xna.Framework;
using Terraria;

namespace RadiantRevival.Common.Rendering.Sky;

/// <summary>
///     The set of all density-updating settings that dictate
///     how clouds formation rules apply.
/// </summary>
public readonly record struct CloudDensityEvolutionSettings
{
    /// <summary>
    ///     The standard temperature of the surface, in Fahrenheit.
    /// </summary>
    public required float StandardSurfaceTemperatureFahrenheit
    {
        get;
        init;
    }

    /// <summary>
    ///     The temperature of the upper atmosphere, in Fahrenheit.
    /// </summary>
    public required float SpaceTemperatureFahrenheit
    {
        get;
        init;
    }

    /// <summary>
    ///     The amount by which rain should cool the surface
    ///     temperature down in factoral relation to <see cref="Main.maxRaining"/>, in Fahrenheit.
    /// </summary>
    public required float RainTemperatureCoolingFahrenheit
    {
        get;
        init;
    }

    /// <summary>
    ///     The amount by which solar eclipses should cool the surface
    ///     temperature down in factoral relation to <see cref="Main.eclipseLight"/>, in Fahrenheit.
    /// </summary>
    public required float EclipseTemperatureCoolingFahrenheit
    {
        get;
        init;
    }

    /// <summary>
    ///     The maximum amount by which daylight should warm the surface
    ///     temperature up.
    /// </summary>
    public required float MaxDayCycleWarmingFahrenheit
    {
        get;
        init;
    }

    /// <summary>
    ///     The maximum amount by which night should cool the surface
    ///     temperature down.
    /// </summary>
    public required float MaxNightCycleCoolingFahrenheit
    {
        get;
        init;
    }

    /// <summary>
    ///     The amount by which to rapidly decrease atmospheric temperature
    ///     around 50% up, in Fahrenheit.
    /// </summary>
    public required float SpaceTemperatureRapidFalloffFahrenheit
    {
        get;
        init;
    }

    /// <summary>
    ///     The reference stabilizing temperature for corrective cloud
    ///     buoyancy forces, in Fahrenheit.
    /// </summary>
    public required float BuoyancyReferenceTemperatureFahrenheit
    {
        get;
        init;
    }

    /// <summary>
    ///     A factor which dictates how strongly humidity naturally
    ///     tapers into the upper atmosphere.
    /// </summary>
    public required float HumidityAltitudeFalloffFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     A factor which dictates how strongly humidity can
    ///     randomly vary.
    /// </summary>
    public required float RandomHumidityVarianceFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     The amplitude sets for noise sampling in the humidity
    ///     field.
    /// </summary>
    public required Vector2 HumidityNoiseAmplitudeVariances
    {
        get;
        init;
    }

    /// <summary>
    ///     The frequency sets for noise sampling in the humidity
    ///     field.
    /// </summary>
    public required Vector2 HumidityNoiseFrequencies
    {
        get;
        init;
    }

    /// <summary>
    ///     The amplitude sets for noise sampling in the temperature
    ///     field.
    /// </summary>
    public required Vector4 TemperatureNoiseAmplitudeVariances
    {
        get;
        init;
    }

    /// <summary>
    ///     The frequency sets for noise sampling in the temperature
    ///     field.
    /// </summary>
    public required Vector4 TemperatureNoiseFrequencies
    {
        get;
        init;
    }

    /// <summary>
    ///     A factor which dictates the prevalence of condensation globally.
    /// </summary>
    public required float CondensationFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     A factor which dictates how strongly condensation can
    ///     randomly vary.
    /// </summary>
    public required float RandomCondensationVarianceFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     A factor determining how quickly cloud density growth
    ///     should occur overall.
    /// </summary>
    public required float DensityGrowthFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     A factor determining how quickly cloud density decay
    ///     should occur overall.
    /// </summary>
    public required float DensityDecayFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     The sampling frequency of noise-driven advection perturbations.
    /// </summary>
    public required float VelocityFlowNoiseFrequency
    {
        get;
        init;
    }

    /// <summary>
    ///     The strength of advection perturbation forces generated by
    ///     noise.
    /// </summary>
    public required float VelocityFlowSpeedFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     The axial scroll speed factors for noise that
    ///     drives small advection perturbations.
    /// </summary>
    public required Vector3 VelocityFlowNoiseScrollSpeeds
    {
        get;
        init;
    }

    /// <summary>
    ///     A factor determining how strong buoyancy forces
    ///     should be overall.
    /// </summary>
    public required float BuoyancySpeedFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     A factor determining how strong condensation forces
    ///     should be overall.
    /// </summary>
    public required float CondensationSpeedFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     A factor determining how strong vorticity confinement forces
    ///     should be overall.
    /// </summary>
    public required float VorticityConfinementStrength
    {
        get;
        init;
    }

    /// <summary>
    ///     The maximum angular amount by which shear skew
    ///     forces can be rotated with altitude.
    /// </summary>
    public required float MaxAltitudeWindShearAngle
    {
        get;
        init;
    }

    /// <summary>
    ///     The speed factor by which should wind should be affected
    ///     at the bottom of the cloud volume.
    /// </summary>
    public required float BottomWindShearSpeedFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     The speed factor by which should wind should be affected
    ///     at the top of the cloud volume.
    /// </summary>
    public required float TopWindShearSpeedFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     How strongly, in a 0-1 interpolant range, turbulent rolling
    ///     motion is influenced by noise instead of forward rolling motion
    ///     according to the local density gradient.
    /// </summary>
    public required float TurbulentRollNoiseInfluenceInterpolant
    {
        get;
        init;
    }

    /// <summary>
    ///     The factor which dictates how strongly dry air
    ///     edge erosion effects should occur on clouds.
    /// </summary>
    public required float DensityEdgeErosionIntensityFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     The factor which dictates how much should be added
    ///     randomly to the density field over time via noise parcels.
    /// </summary>
    public required float DensityNoiseInjectionFactor
    {
        get;
        init;
    }

    /// <summary>
    ///     The global speed factor of everything in the cloud
    ///     advection except wind speed.
    /// </summary>
    public required float SecondaryMotionSpeedFactor
    {
        get;
        init;
    }
}
