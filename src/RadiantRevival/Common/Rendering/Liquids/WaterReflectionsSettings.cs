namespace RadiantRevival.Common.Rendering.Liquids;


/// <summary>
///     Represents a collection of settings that can be
///     applied to water reflections in totality.
/// </summary>
/// <param name="PerspectiveWarpIntensity">A 0-1 value indicating how strong perspective warping should be on the reflections from a simple Y flip.</param>
/// <param name="MaxReflectionIntensity">A 0-1 value indicating how strong reflections should be. A value of 1 would indicate a perfect mirror, for example.</param>
/// <param name="SurfaceWindTurbulenceIntensity">The factor used to determine how strongly wind turbulence affects the surface of the water.</param>
/// <param name="SurfaceWindTurbulenceSpeed">The factor used to determine how fast wind turbulence movements happen overall.</param>
/// <param name="WaterLightDecayUndoing">A 0-1 value indicating how much standard water light decay should be undone. A value of 1 would indicate no light decay in water.</param>
/// <param name="ReflectionVerticalScrunchingFactor">A factor indicating how visually compressed reflections should be.</param>
/// <param name="ReflectionLightSharpnessFactor">A factor indicating how sharply relatively bright parts of reflections should be brightened further.</param>
public readonly record struct WaterReflectionsSettings(float PerspectiveWarpIntensity, float MaxReflectionIntensity,
                                                       float SurfaceWindTurbulenceIntensity, float SurfaceWindTurbulenceSpeed,
                                                       float WaterLightDecayUndoing, float ReflectionVerticalScrunchingFactor,
                                                       float ReflectionLightSharpnessFactor);
