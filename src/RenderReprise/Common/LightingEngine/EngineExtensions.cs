using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Graphics.Light;

namespace RenderReprise.Common;

/// <summary>
///     The contract for an advanced lighting engine implementation.
/// </summary>
public interface IAdvancedLightingEngine
{
    /// <summary>
    ///     Whether the lighting engine reads screen dimensions directly and
    ///     needs the unscaled dimensions of the entire view during preparation.
    ///     Whether the lighting engine uses screen dimensions directly.  If
    ///     <see langword="true"/>, the engine needs the unscaled dimensions of
    ///     the visible screen during preparation.  If <see langword="false"/>,
    ///     the engine only needs the tile area.
    /// </summary>
    bool UsesUnscaledView => true;

    /// <summary>
    ///     Retrieves the export for this engine.
    /// </summary>
    LightingEngineExport GetExport();

    /// <summary>
    ///     Overrides the presented lightmap for a frame.
    /// </summary>
    /// <remarks>
    ///     An object that, when disposed, undoes the map override.
    /// </remarks>
    IDisposable OverrideLightMap(LightMap lightMap);

    /// <summary>
    ///     A special case of <see cref="OverrideLightMap"/> which overrides the
    ///     lightmap to be an all-white (fullbright) map.  This API is provided
    ///     separately for scenarios where the engine may provide optimized
    ///     support for it.
    /// </summary>
    /// <remarks>
    ///     An object that, when disposed, undoes the map override.
    /// </remarks>
    IDisposable OverrideLightMapFullbright();

    void PrepareLighting(Rectangle area, bool isCapture)
    {
        LightingEngine.PrepareDefaultLighting(area, isCapture);
    }

    /// <summary>
    ///     Initializes a cloned engine for a camera snapshot chunk.
    /// </summary>
    /// <returns></returns>
    ILightingEngine? CreateCaptureEngine()
    {
        return null;
    }
}

/// <summary>
///     Converts an <see cref="ILightingEngine"/> implementation to an
///     <see cref="IAdvancedLightingEngine"/> implementation.
/// </summary>
public interface ILightingEngineConverter
{
    /// <summary>
    ///     Attempts to perform a conversion from a vanilla lighting engine
    ///     implementation to an advanced implementation.
    /// </summary>
    bool TryConvert(
        ILightingEngine engine,
        [NotNullWhen(returnValue: true)] out IAdvancedLightingEngine? advanced
    );
}

/// <summary>
///     Provides APIs for interfacing with the vanilla lighting engine and our
///     various extensions to its capabilities.
/// </summary>
partial class LightingEngine
{
    private sealed class DefaultLightingEngineConverter<T>(Func<T, IAdvancedLightingEngine> converter) : ILightingEngineConverter
        where T : ILightingEngine
    {
        public bool TryConvert(
            ILightingEngine engine,
            [NotNullWhen(returnValue: true)] out IAdvancedLightingEngine? advanced
        )
        {
            if (engine is not T tEngine)
            {
                advanced = null;
                return false;
            }

            advanced = converter(tEngine);
            return true;
        }
    }

    private static readonly Dictionary<Type, ILightingEngineConverter> engine_converters = [];

    /// <summary>
    ///     Attempts to interpret the currently active lighting engine as an
    ///     <see cref="IAdvancedLightingEngine"/>.
    /// </summary>
    public static bool TryGetCurrentEngine([NotNullWhen(returnValue: true)] out IAdvancedLightingEngine? engine)
    {
        var activeEngine = Lighting._activeEngine;

        // Probably not possible (at least, it *definitely* isn't in vanilla,
        // but who knows about other mods?).
        if (activeEngine is null)
        {
            engine = null;
            return false;
        }

        // Best case for modded engines.
        if (activeEngine is IAdvancedLightingEngine advancedLightingEngine)
        {
            engine = advancedLightingEngine;
            return true;
        }

        // Vanilla engines and weak-referenced modded engines.
        for (var type = activeEngine.GetType(); type is not null; type = type.BaseType)
        {
            if (engine_converters.TryGetValue(type, out var converter))
            {
                return converter.TryConvert(activeEngine, out engine);
            }
        }

        engine = null;
        return false;
    }

    public static void PrepareDefaultLighting(Rectangle area, bool isCapture)
    {
        var steps = isCapture || Main.renderCount == 99 ? 3 : 1;
        for (var i = 0; i < steps; i++)
        {
            Lighting.LightTiles(area);
        }
    }

    /// <summary>
    ///     Gets the currently active lighting engine as an
    ///     <see cref="IAdvancedLightingEngine"/>, throwing if the conversion
    ///     fails.
    /// </summary>
    public static IAdvancedLightingEngine GetCurrentEngine()
    {
        return TryGetCurrentEngine(out var engine)
            ? engine
            : throw new InvalidOperationException($"Failed to get current engine: the engine '{Lighting._activeEngine?.GetType().FullName ?? "<null>"}' is not convertible to our advanced engine!");
    }

    /// <inheritdoc cref="RegisterAdvancedEngineConverter"/>
    public static void RegisterAdvancedEngineConverter<T>(ILightingEngineConverter converter)
        where T : ILightingEngine
    {
        RegisterAdvancedEngineConverter(typeof(T), converter);
    }

    /// <inheritdoc cref="RegisterAdvancedEngineConverter"/>
    public static void RegisterAdvancedEngineConverter<T>(Func<T, IAdvancedLightingEngine> converter)
        where T : ILightingEngine
    {
        RegisterAdvancedEngineConverter(typeof(T), new DefaultLightingEngineConverter<T>(converter));
    }

    /// <summary>
    ///     Registers a factory method for creating an
    ///     <see cref="IAdvancedLightingEngine"/> instance from an existing
    ///     <see cref="ILightingEngine"/>.
    /// </summary>
    public static void RegisterAdvancedEngineConverter(Type lightingEngineType, ILightingEngineConverter converter)
    {
        engine_converters[lightingEngineType] = converter;
    }
}
