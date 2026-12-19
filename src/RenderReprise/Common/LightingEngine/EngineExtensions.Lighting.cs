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
        public bool UsesUnscaledView => false;

        public LightingEngineExport GetExport()
        {
            return new LightingEngineExport(engine._activeLightMap, engine._activeProcessedArea);
        }

        public IDisposable OverrideLightMap(LightMap lightMap)
        {
            var activeLightMap = engine._activeLightMap;
            {
                engine._activeLightMap = lightMap;
            }

            return DisposableBuilder
                  .Create()
                  .AddAction(() => engine._activeLightMap = activeLightMap)
                  .Build();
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
