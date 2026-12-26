using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using RadiantRevival.Core;
using RenderReprise.Common;
using Terraria;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.ModLoader;

namespace RadiantRevival.Common;

internal static class SmoothTileLighting
{
    private sealed class Data : IStatic<Data>
    {
        public static bool LoadOnMainThread => true;

        public required WrapperShaderData<Assets.SmoothLighting.TileLightingSampler.Parameters> Shader { get; init; }

        public required WrapperShaderData<Assets.SmoothLighting.TileSpriteLighting.Parameters> SpriteShader { get; init; }

        private Texture2D? lightMap;
        private Color[] colors = [];
        private LightingEngineExport? uploaded;

        public static Data LoadData(Mod mod)
        {
            return new Data
            {
                Shader = Assets.SmoothLighting.TileLightingSampler.CreateTileLightingShader(),
                SpriteShader = Assets.SmoothLighting.TileSpriteLighting.CreateLightSprites(),
            };
        }

        public static void UnloadData(Data data)
        {
            data.lightMap?.Dispose();
        }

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

    private readonly record struct LayerLighting(
        HlslSampler2D LightMap,
        Vector4 Transform,
        Vector4 Bounds,
        Vector4 Grid
    );

    private static float SliceBlend => float.Clamp(LightingConfig.Instance.SliceBlend, 0f, 1f);

    [OnLoad]
    private static void Load()
    {
        IL_WallDrawing.DrawWalls += DrawWalls_KeepPartiallyLitWalls;
        TileLighting.RegisterSpriteShader(LightLayer, PrepareSpriteShader, GetUnslicedArea);
        TileLighting.OnTileSceneReady += LightLayer;
        TileLighting.OnWallSceneReady += LightLayer;
    }

    [OnUnload]
    private static void Unload()
    {
        TileLighting.UnregisterSpriteShader(LightLayer);
        TileLighting.OnTileSceneReady -= LightLayer;
        TileLighting.OnWallSceneReady -= LightLayer;
    }

    private static Rectangle GetUnslicedArea()
    {
        // The entire processed area doesn't need slices, but anything beyond
        // the export does since the shader won't handle it.
        var area = LightingEngine.EngineExport.Area;
        if (area.Width <= 2 || area.Height <= 2)
        {
            return Rectangle.Empty;
        }

        area.Inflate(-1, -1);
        return area;
    }

    public static bool HasLitNeighbor(int x, int y)
    {
        if (!TileLighting.IsCapturing)
        {
            return false;
        }

        var map = LightingEngine.EngineExport;
        for (var i = x - 1; i <= x + 1; i++)
        for (var j = y - 1; j <= y + 1; j++)
        {
            if (map.GetColor(i, j) != Vector3.Zero)
            {
                return true;
            }
        }

        return false;
    }

    private static void DrawWalls_KeepPartiallyLitWalls(ILContext il)
    {
        var c = new ILCursor(il);

        var xIndex = VariableIndex.Invalid;
        var yIndex = VariableIndex.Invalid;
        c.GotoNext(
            MoveType.Before,
            x => x.MatchLdarg0(),
            x => x.MatchLdflda<WallDrawing>(nameof(WallDrawing.drawBlackHelper)),
            x => x.MatchLdloc(out xIndex),
            x => x.MatchLdloc(out yIndex),
            x => x.MatchCall<DrawBlackHelper>(nameof(DrawBlackHelper.DrawBlack))
        );

        var jumpToWallDrawing = c.DefineLabel();
        c.MoveAfterLabels();
        c.EmitLdloc((int)xIndex);
        c.EmitLdloc((int)yIndex);
        c.EmitStaticDelegateUnsafe(HasLitNeighbor);
        c.EmitBrtrue(jumpToWallDrawing);

        c.GotoNext(
            MoveType.Before,
            x => x.MatchLdsfld<Main>(nameof(Main.instance)),
            x => x.MatchLdloc(out int _),
            x => x.MatchCallOrCallvirt<Main>(nameof(Main.LoadWall))
        );
        c.MarkLabel(jumpToWallDrawing);
    }

    private static LayerLighting? GetLighting(WorldSceneLayerTarget layer)
    {
        var export = LightingEngine.EngineExport;
        var area = export.Area;
        if (area.Width < 2 || area.Height < 2)
        {
            return null;
        }

        var lightMap = Data.Instance.GetLightMap(export);
        var mapSize = lightMap.Size();
        var mapScale = layer.Texture.Size() / (mapSize * 16f);
        var mapOffset = (layer.Position / 16f - area.Location.ToVector2()) / mapSize;
        var mapMin = new Vector2(0.5f) / mapSize;
        var mapMax = (new Vector2(area.Width, area.Height) - new Vector2(0.5f)) / mapSize;

        return new LayerLighting(
            new HlslSampler2D
            {
                Texture = lightMap,
                Sampler = SamplerState.LinearClamp,
            },
            new Vector4(mapScale, mapOffset.X, mapOffset.Y),
            new Vector4(mapMin.X, mapMin.Y, mapMax.X, mapMax.Y),
            new Vector4(mapSize.X, mapSize.Y, 1f / mapSize.X, 1f / mapSize.Y)
        );
    }

    private static Effect? PrepareSpriteShader(WorldSceneLayerTarget layer)
    {
        if (GetLighting(layer) is not { } lighting)
        {
            return null;
        }

        var renderer = Data.Instance.SpriteShader;
        {
            renderer.Parameters.MatrixTransform = Matrix.CreateOrthographicOffCenter(0, layer.Texture.Width, layer.Texture.Height, 0, 0, 1);
            renderer.Parameters.LightMapTransform = lighting.Transform;
            renderer.Parameters.LightMapBounds = lighting.Bounds;
            renderer.Parameters.LightGrid = lighting.Grid;
            renderer.Parameters.SliceBlend = layer == Main.tileTarget ? SliceBlend : 0f;
            renderer.Parameters.GlobalBrightness = Lighting.GlobalBrightness;
            renderer.Parameters.LightMap = lighting.LightMap;
        }
        renderer.Apply();
        return renderer.Shader;
    }

    private static void LightLayer(in TileLightingScene scene, ref Effect? effect)
    {
        if (effect is not null || GetLighting(scene.Layer) is not { } lighting)
        {
            return;
        }

        var renderer = Data.Instance.Shader;
        {
            renderer.Parameters.LightMapTransform = lighting.Transform;
            renderer.Parameters.LightMapBounds = lighting.Bounds;
            renderer.Parameters.LightGrid = lighting.Grid;
            renderer.Parameters.SliceBlend = scene.Solid ? SliceBlend : 0f;
            renderer.Parameters.GlobalBrightness = Lighting.GlobalBrightness;
            renderer.Parameters.LightMap = lighting.LightMap;
            renderer.Parameters.Independent = new HlslSampler2D
            {
                Texture = scene.Independent,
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
