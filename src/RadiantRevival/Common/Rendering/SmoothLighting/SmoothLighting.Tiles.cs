using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using RadiantRevival.Core;
using RenderReprise.Common;
using Terraria;
using Terraria.ModLoader;

namespace RadiantRevival.Common;

internal static class SmoothTileLighting
{
    private sealed class Data : IStatic<Data>
    {
        public static bool LoadOnMainThread => true;

        public required WrapperShaderData<Assets.SmoothLighting.TileLightingSampler.Parameters> Shader { get; init; }

        private Texture2D? lightMap;
        private Color[] colors = [];
        private LightingEngineExport? uploaded;

        public static Data LoadData(Mod mod)
        {
            return new Data
            {
                Shader = Assets.SmoothLighting.TileLightingSampler.CreateTileLightingShader(),
            };
        }

        public static void UnloadData(Data data)
        {
            data.lightMap?.Dispose();
        }

        // TODO: RenderToTargets is run before the normal light texture is
        //       populated so some work is duplicated here.
        public Texture2D GetLightMap(LightingEngineExport export)
        {
            var area = export.Area;
            if (lightMap is null || lightMap.IsDisposed || lightMap.Width < area.Width || lightMap.Height < area.Height)
            {
                var width = int.Max(lightMap?.Width ?? 0, area.Width);
                var height = int.Max(lightMap?.Height ?? 0, area.Height);
                lightMap?.Dispose();
                lightMap = new Texture2D(Graphics.Device, width, height);
                colors = new Color[width * height];
                uploaded = null;
            }

            if (uploaded == export)
            {
                return lightMap;
            }

            for (var x = 0; x < area.Width; x++)
            for (var y = 0; y < area.Height; y++)
            {
                colors[y * area.Width + x] = new Color(export.GetColorLocalUnsafe(x, y));
            }

            lightMap.SetData(0, new Rectangle(0, 0, area.Width, area.Height), colors, 0, area.Width * area.Height);
            uploaded = export;
            return lightMap;
        }
    }

    [OnLoad]
    private static void Load()
    {
        TileLighting.OnSceneReady += LightTiles;
    }

    [OnUnload]
    private static void Unload()
    {
        TileLighting.OnSceneReady -= LightTiles;
    }

    private static void LightTiles(in TileLightingScene scene, ref Effect? effect)
    {
        var export = LightingEngine.EngineExport;
        var area = export.Area;
        if (effect is not null || area.Width < 2 || area.Height < 2)
        {
            return;
        }

        var lightMap = Data.Instance.GetLightMap(export);
        var mapSize = lightMap.Size();
        var mapScale = scene.Albedo.Size() / (mapSize * 16f);
        var mapOffset = (scene.Layer.Position / 16f - area.Location.ToVector2()) / mapSize;
        var mapMin = new Vector2(0.5f) / mapSize;
        var mapMax = (new Vector2(area.Width, area.Height) - new Vector2(0.5f)) / mapSize;

        var previewEmission = Main.keyState.IsKeyDown(Keys.RightShift);
        var renderer = Data.Instance.Shader;
        {
            renderer.Parameters.LightMapTransform = new Vector4(mapScale, mapOffset.X, mapOffset.Y);
            renderer.Parameters.LightMapBounds = new Vector4(mapMin.X, mapMin.Y, mapMax.X, mapMax.Y);
            renderer.Parameters.GlobalBrightness = previewEmission ? 0f : Lighting.GlobalBrightness;
            renderer.Parameters.LightMap = new HlslSampler2D
            {
                Texture = lightMap,
                Sampler = SamplerState.LinearClamp,
            };
            renderer.Parameters.Independent = new HlslSampler2D
            {
                Texture = previewEmission ? scene.Emission : scene.Independent,
                Sampler = SamplerState.PointClamp,
            };
            renderer.Parameters.Original = new HlslSampler2D
            {
                Texture = scene.Original,
                Sampler = SamplerState.PointClamp,
            };
        }
        renderer.Apply();
        effect = renderer.Shader;
    }
}
