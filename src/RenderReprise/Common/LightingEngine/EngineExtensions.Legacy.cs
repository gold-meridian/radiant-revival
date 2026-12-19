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
        public required LightMap ExposedLightMap { get; set; }
    }

    private sealed class LegacyLightingAdvanced(LegacyLighting engine) : IAdvancedLightingEngine
    {
        public LightingEngineExport GetExport()
        {
            if (engine.Data is not { } data)
            {
                return empty_export;
            }

            return new LightingEngineExport(
                data.ExposedLightMap,
                new Rectangle(
                    engine._expandedRectLeft,
                    engine._expandedRectTop,
                    engine._expandedRectRight - engine._expandedRectLeft,
                    engine._expandedRectBottom - engine._expandedRectTop
                )
            );
        }

        public IDisposable OverrideLightMap(LightMap lightMap)
        {
            if (engine.Data is not { } data)
            {
                engine.Data = data = new LegacyLightingData { ExposedLightMap = new LightMap() };
                data.ExposedLightMap.SetSize(engine._lightMap.Width, engine._lightMap.Height);
            }

            var oldMap = data.ExposedLightMap;
            data.ExposedLightMap = lightMap;

            // TODO: Support overriding underlying buffer (see
            //       OverrideMapFullbright).

            return DisposableBuilder
                  .Create()
                  .AddAction(() => data.ExposedLightMap = oldMap)
                  .Build();
        }

        public IDisposable OverrideLightMapFullbright()
        {
            if (engine.Data is not { } data)
            {
                engine.Data = data = new LegacyLightingData { ExposedLightMap = new LightMap() };
                data.ExposedLightMap.SetSize(engine._lightMap.Width, engine._lightMap.Height);
            }

            var fbMap = FullbrightLightMap.GetLightMap(data.ExposedLightMap.Width, data.ExposedLightMap.Height);
            var oldMap = data.ExposedLightMap;
            data.ExposedLightMap = fbMap;

            var oldStates = engine._states;
            engine._states = FullbrightLightMap.GetLegacyStates(oldStates);

            return DisposableBuilder
                  .Create()
                  .AddAction(
                       () =>
                       {
                           data.ExposedLightMap = oldMap;
                           engine._states = oldStates;
                       }
                   )
                  .Build();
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

            var data = self.Data ??= new LegacyLightingData { ExposedLightMap = new LightMap() };
            data.ExposedLightMap.SetSize(self._lightMap.Width, self._lightMap.Height);
        };

        On_LegacyLighting.ProcessArea += (orig, self, area) =>
        {
            orig(self, area);

            if (self.Data is not { } data)
            {
                self.Data = data = new LegacyLightingData { ExposedLightMap = new LightMap() };
                data.ExposedLightMap.SetSize(self._lightMap.Width, self._lightMap.Height);
            }

            var unscaledSize = self._camera.UnscaledSize;
            var offscreenTiles = Lighting.OffScreenTiles * 2;
            var maxLightArrayX = (int)unscaledSize.X / 16 + offscreenTiles;
            var maxLightArrayY = (int)unscaledSize.Y / 16 + offscreenTiles;
            var unscaledPosition = self._camera.UnscaledPosition;
            var num = (int)Math.Floor(unscaledPosition.X / 16f) - self._scrX;
            var num2 = (int)Math.Floor(unscaledPosition.Y / 16f) - self._scrY;
            if (num > 16)
            {
                num = 0;
            }

            if (num2 > 16)
            {
                num2 = 0;
            }

            var xStart = 0;
            var num4 = maxLightArrayX;
            var yStart = 0;
            var num6 = maxLightArrayY;
            if (num < 0)
            {
                xStart -= num;
            }
            else
            {
                num4 -= num;
            }

            if (num2 < 0)
            {
                yStart -= num2;
            }
            else
            {
                num6 -= num2;
            }

            var xEnd = num4;
            if (self._states.Length <= xEnd + num)
            {
                xEnd = self._states.Length - num - 1;
            }

            for (var x = xStart; x < xEnd; x++)
            {
                LegacyLighting.LightingState[] row = self._states[x];
                LegacyLighting.LightingState[] array4 = self._states[x + num];
                var yEnd = num6;
                if (array4.Length <= yEnd + num)
                {
                    yEnd = array4.Length - num2 - 1;
                }

                for (var y = yStart; y < yEnd; y++)
                {
                    var state = row[y];
                    data.ExposedLightMap[x, y] = state.ToVector3();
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
