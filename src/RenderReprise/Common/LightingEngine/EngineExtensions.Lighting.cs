using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Graphics.Light;
using VanillaEngine = Terraria.Graphics.Light.LightingEngine;

namespace RenderReprise.Common;

partial class LightingEngine
{
    private sealed class LightingEngineAdvanced(VanillaEngine engine) : IAdvancedLightingEngine
    {
        private sealed class OverrideScope(VanillaEngine engine) : IDisposable
        {
            private readonly LightMap map = engine._activeLightMap;
            private readonly Rectangle area = engine._activeProcessedArea;

            public void Dispose()
            {
                engine._activeLightMap = map;
                engine._activeProcessedArea = area;
            }
        }

        public bool UsesUnscaledView => false;

        public LightingEngineExport GetExport()
        {
            return new LightingEngineExport(engine._activeLightMap, engine._activeProcessedArea);
        }

        public IDisposable OverrideLightMap(LightMap lightMap)
        {
            var scope = new OverrideScope(engine);
            {
                engine._activeLightMap = lightMap;
                engine._activeProcessedArea.Width = int.Min(engine._activeProcessedArea.Width, lightMap.Width);
                engine._activeProcessedArea.Height = int.Min(engine._activeProcessedArea.Height, lightMap.Height);
            }
            return scope;
        }

        public IDisposable OverrideLightMapFullbright()
        {
            var fbMap = FullbrightLightMap.GetLightMap(engine._activeLightMap.Width, engine._activeLightMap.Height);
            return OverrideLightMap(fbMap);
        }

        public void PrepareLighting(Rectangle area, bool isCapture)
        {
            if (!isCapture)
            {
                Lighting.LightTiles(area);

                if (engine._activeProcessedArea.Contains(area))
                {
                    return;
                }
            }

            engine._state = VanillaEngine.EngineState.Scan;
            Lighting.LightTiles(area);
            Lighting.LightTiles(area);
        }

        public ILightingEngine CreateCaptureEngine()
        {
            return new VanillaEngine
            {
                _perFrameLights = [.. engine._perFrameLights],
                _oldPerFrameLights = [.. engine._oldPerFrameLights],
                _perFrameLightSwapUpdateCount = engine._perFrameLightSwapUpdateCount,
            };
        }
    }

    [OnLoad]
    private static void LoadLightingImplementation()
    {
        var vanilla = new LightingEngineAdvanced(Lighting.NewEngine);
        RegisterAdvancedEngineConverter<VanillaEngine>(engine => ReferenceEquals(engine, Lighting.NewEngine) ? vanilla : new LightingEngineAdvanced(engine));
    }
}
