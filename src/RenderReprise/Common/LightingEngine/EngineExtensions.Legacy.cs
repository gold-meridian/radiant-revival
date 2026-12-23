using System;
using System.Collections.Generic;
using GoldMeridian.CodeAnalysis;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.Graphics.Light;

namespace RenderReprise.Common;

partial class LightingEngine
{
    [ExtensionDataFor<LegacyLighting>]
    internal sealed class LegacyLightingData
    {
        public LightMap ExposedLightMap { get; } = new();
    }

    private sealed class LegacyLightingAdvanced(LegacyLighting engine) : IAdvancedLightingEngine, ILightingEngine
    {
        private sealed class OverrideScope(LegacyLightingAdvanced owner, LightingEngineExport? previous) : IDisposable
        {
            public void Dispose()
            {
                owner.RestoreOverride(previous);
            }
        }

        private LightingEngineExport? activeOverride;
        private LightingEngineExport? fullbright;

        private Rectangle Area => new(
            engine._expandedRectLeft,
            engine._expandedRectTop,
            engine._expandedRectRight - engine._expandedRectLeft,
            engine._expandedRectBottom - engine._expandedRectTop
        );

        public LightingEngineExport GetExport()
        {
            if (activeOverride is not null)
            {
                return activeOverride;
            }

            return engine.Data is { } data ? new LightingEngineExport(data.ExposedLightMap, Area) : empty_export;
        }

        public IDisposable OverrideLightMap(LightMap lightMap)
        {
            return OverrideLightMap(new LightingEngineExport(lightMap, Area));
        }

        public IDisposable OverrideLightMapFullbright()
        {
            var area = Area;
            if (fullbright is null || fullbright.Area != area)
            {
                fullbright = new LightingEngineExport(FullbrightLightMap.GetLightMap(area.Width, area.Height), area);
            }

            return OverrideLightMap(fullbright);
        }

        private IDisposable OverrideLightMap(LightingEngineExport map)
        {
            var scope = new OverrideScope(this, activeOverride);
            {
                activeOverride = map;
                if (ReferenceEquals(Lighting._activeEngine, engine))
                {
                    Lighting._activeEngine = this;
                }
            }
            return scope;
        }

        private void RestoreOverride(LightingEngineExport? previous)
        {
            activeOverride = previous;
            if (previous is null && ReferenceEquals(Lighting._activeEngine, this))
            {
                Lighting._activeEngine = engine;
            }
        }

        Vector3 ILightingEngine.GetColor(int x, int y)
        {
            return activeOverride?.GetColor(x, y) ?? engine.GetColor(x, y);
        }

        void ILightingEngine.AddLight(int x, int y, Vector3 color)
        {
            engine.AddLight(x, y, color);
        }

        void ILightingEngine.ProcessArea(Rectangle area)
        {
            engine.ProcessArea(area);
        }

        void ILightingEngine.Rebuild()
        {
            engine.Rebuild();
        }

        void ILightingEngine.Clear()
        {
            engine.Clear();
        }

        public void PrepareLighting(Rectangle area, bool isCapture)
        {
            // See LegacyLighting.Rebuild for padding
            const int padding = 2 * 45 + 10;
            if (engine._states is null || engine._states.Length < Main.screenWidth / 16 + padding || engine._states[0].Length < Main.screenHeight / 16 + padding)
            {
                var lights = engine._tempLights;
                engine.Rebuild();
                engine._tempLights = lights;
                Main.renderCount = 99;
            }

            PrepareDefaultLighting(area, isCapture);
        }

        public ILightingEngine CreateCaptureEngine()
        {
            var copy = new LegacyLighting(Main.Camera)
            {
                Mode = engine.Mode,
                _tempLights = new Dictionary<Point16, LegacyLighting.ColorTriplet>(engine._tempLights),
            };
            copy.Rebuild();
            Main.renderCount = 99;
            return copy;
        }
    }

    [OnLoad]
    private static void LoadLegacyImplementation()
    {
        var vanilla = new LegacyLightingAdvanced(Lighting.LegacyEngine);
        RegisterAdvancedEngineConverter<LegacyLighting>(engine => ReferenceEquals(engine, Lighting.LegacyEngine) ? vanilla : new LegacyLightingAdvanced(engine));

        On_LegacyLighting.Rebuild += (orig, self) =>
        {
            orig(self);

            var data = self.Data ??= new LegacyLightingData();

            // Use _states array instead of _lightMap since Rebuild can shrink
            // the latter while it always retains the former.
            data.ExposedLightMap.SetSize(self._states.Length, self._states[0].Length);
        };

        On_LegacyLighting.ProcessArea += (orig, self, area) =>
        {
            orig(self, area);

            if (self.Data is not { } data)
            {
                self.Data = data = new LegacyLightingData();

                // Use _states array instead of _lightMap since Rebuild can shrink
                // the latter while it always retains the former.
                data.ExposedLightMap.SetSize(self._states.Length, self._states[0].Length);
            }

            // ProcessArea already accounts for camera movement so we can read
            // from _states directly here without extra calculations.
            var width = self._expandedRectRight - self._expandedRectLeft;
            var height = self._expandedRectBottom - self._expandedRectTop;
            for (var x = 0; x < width; x++)
            {
                var column = self._states[x];
                for (var y = 0; y < height; y++)
                {
                    data.ExposedLightMap[x, y] = column[y].ToVector3();
                }
            }
        };

        On_LegacyLighting.Clear += (orig, self) =>
        {
            orig(self);
            self.Data?.ExposedLightMap.Clear();
        };
    }
}
