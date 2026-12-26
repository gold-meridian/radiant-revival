using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.ModLoader;

namespace RenderReprise.Common;

partial class TileLighting
{
    private sealed class TileLayerCapture
    {
        public WorldSceneLayerTarget Layer { get; private set; } = null!;

        public TileDrawingBase BlockRenderer { get; private set; } = null!;

        public RenderScene Render { get; private set; } = null!;

        public Func<WorldSceneLayerTarget, Effect?>? PrepareShader { get; private set; }

        public bool InUse => Render is not null;

        public bool IsWall => BlockRenderer is WallDrawing;

        public bool Solid => Layer == Main.tileTarget;

        public Rectangle UnslicedArea { get; private set; }

        public int TaggedRangeEnd { get; private set; }

        public bool IsWritingMaterialCodes;
        public TileDrawInfo? RelightableTile;
        public Color UnlitTileTint;
        public readonly DeferredTileSprites DeferredSprites = new();
        public float[] MaterialCodesBySprite = [];

        public void Begin(WorldSceneLayerTarget layer, TileDrawingBase blockRenderer, RenderScene renderScene)
        {
            Layer = layer;
            BlockRenderer = blockRenderer;

            var shader = renderScene.HasSingleTarget ? sprite_shaders.GetValueOrDefault(renderScene) : default(SpriteShader);
            UnslicedArea = Solid && shader.GetUnslicedArea is { } getArea ? getArea() : Rectangle.Empty;
            PrepareShader = shader.Prepare;
            Render = renderScene;
        }

        public void ClearTileMaterials()
        {
            Array.Clear(MaterialCodesBySprite, 0, TaggedRangeEnd);
            TaggedRangeEnd = 0;
        }

        public void End()
        {
            ClearTileMaterials();
            DeferredSprites.Clear();
            RelightableTile = null;
            Layer = null!;
            BlockRenderer = null!;
            Render = null!;
            PrepareShader = null;
        }

        public void SetLastSpriteMaterial(float materialCode, TileDrawInfo? drawInfo = null, bool usesSliceLighting = false)
        {
            var tileBatch = Main.tileBatch;
            if (!tileBatch._layeredSortingEnabled || tileBatch._batchCount == 0)
            {
                return;
            }

            ref var batchLayer = ref tileBatch._batches[tileBatch._currentBatchIndex];

            var spriteIndex = batchLayer.NextSprite - 1;
            if (drawInfo is not null
             && (RelightableTile != drawInfo
              || tileBatch._passTextures[batchLayer.Texture] != drawInfo.drawTexture
              || !usesSliceLighting
              && tileBatch._spriteDataQueue[spriteIndex].Colors.TopLeftColor != drawInfo.finalColor))
            {
                return;
            }

            if (spriteIndex >= MaterialCodesBySprite.Length)
            {
                Array.Resize(ref MaterialCodesBySprite, tileBatch._spriteDataQueue.Length);
            }

            MaterialCodesBySprite[spriteIndex] = materialCode;
            TaggedRangeEnd = int.Max(TaggedRangeEnd, spriteIndex + 1);
        }
    }

    private const float emission_code = -1f;

    public static void MarkAlbedo(Color tint)
    {
        activeCapture?.SetLastSpriteMaterial(EncodeAlbedoTint(tint));
    }

    public static void MarkEmission()
    {
        activeCapture?.SetLastSpriteMaterial(emission_code);
    }

    private static float EncodeAlbedoTint(Color tint)
    {
        return (tint.PackedValue & 0xFFFFFF) + 1;
    }

    [OnLoad]
    private static void ApplyMaterialHooks()
    {
        IL_TileDrawing.Draw += static il => CaptureCustomSprites(il, typeof(TileLoader));
        IL_WallDrawing.DrawWalls += DrawWalls_IdentifyMaterials;

        IL_TileDrawing.DrawSingleTile += DrawSingleTile_IdentifyMaterials;
        IL_TileDrawing.DrawSingleTile_Flames += DrawSingleTile_Flames_MarkEmission;

        IL_TileDrawing.DrawBasicTile += MarkRelightableTileDraws;
        IL_TileDrawing.DrawSingleTile_SlicedBlock += DrawSingleTile_SlicedBlock_SkipSlices;
        IL_TileDrawing.DrawSingleTile_SlicedBlock += MarkRelightableTileDraws;

        MonoModHooks.Add(
            typeof(SpriteBatch).GetMethod(nameof(SpriteBatch.PrepRenderState), BindingFlags.Instance | BindingFlags.NonPublic)!,
            PrepRenderState_ClearSpriteMaterials
        );

        MonoModHooks.Modify(
            typeof(TileBatch).GetMethod(nameof(TileBatch.FillVertexBuffer), BindingFlags.Instance | BindingFlags.NonPublic, [typeof(Texture2D), typeof(TileBatch.SpriteData[]), typeof(int), typeof(int), typeof(int)])!,
            FillVertexBuffer_WriteMaterialCodes
        );
    }

    private static void DrawSingleTile_IdentifyMaterials(ILContext il)
    {
        var c = new ILCursor(il);

        // I want to cache/pool TileDrawInfo later so explicitly find the local
        // variable.
        var drawInfoLocal = VariableIndex.Invalid;
        c.GotoNext(
            x => x.MatchLdloc(out drawInfoLocal),
            x => x.MatchLdfld<TileDrawInfo>(nameof(TileDrawInfo.tileCache))
        );

        // Save original tile light.
        var originalTileLight = c.AddVariable<Color>();
        c.GotoNext(MoveType.Before, x => x.MatchStfld<TileDrawInfo>(nameof(TileDrawInfo.tileLight)));
        c.EmitDup();
        c.EmitStloc(originalTileLight);

        // Before drawing, compare old tile light.
        c.GotoNext(MoveType.Before, x => x.MatchCallOrCallvirt<TileDrawing>(nameof(TileDrawing.DrawBasicTile)));
        c.EmitLdloc((int)drawInfoLocal);
        c.EmitLdloc(originalTileLight);
        c.EmitStaticDelegateUnsafe(IdentifyRelightableTile);

        c.GotoNext(x => x.MatchLdsfld<Main>(nameof(Main.tileGlowMask)));
        while (c.TryGotoNext(MoveType.After, x => x.MatchCallOrCallvirt<TileBatch>(nameof(TileBatch.Draw))))
        {
            c.EmitLdloc((int)drawInfoLocal);
            c.EmitStaticDelegateUnsafe(MarkGlowMask);
        }

        return;

        static void IdentifyRelightableTile(TileDrawInfo drawInfo, Color originalTileLight)
        {
            if (activeCapture is not { } layerCapture)
            {
                return;
            }

            layerCapture.RelightableTile = null;

            var tile = drawInfo.tileCache;
            if (tile.IsTileFullbright || tile.IsActuated || drawInfo.tileLight != originalTileLight || TileDrawing.ShouldTileShine(drawInfo.typeCache, tile.TileFrameX))
            {
                return;
            }

            if (drawInfo.colorTint != Color.White && drawInfo.finalColor == originalTileLight.MultiplyRGB(drawInfo.colorTint))
            {
                layerCapture.UnlitTileTint = drawInfo.colorTint;
            }
            else if (drawInfo.finalColor == originalTileLight)
            {
                layerCapture.UnlitTileTint = Color.White;
            }
            else
            {
                return;
            }

            layerCapture.RelightableTile = drawInfo;
        }

        static void MarkGlowMask(TileDrawInfo drawInfo)
        {
            var tileBatch = Main.tileBatch;
            if (!IsCapturing || tileBatch._batchCount == 0)
            {
                return;
            }

            var texture = tileBatch._passTextures[tileBatch._batches[tileBatch._currentBatchIndex].Texture];
            var glowmask = Main.tileGlowMask[drawInfo.tileCache.TileType];
            if (texture == drawInfo.glowTexture || (uint)glowmask < TextureAssets.GlowMask.Length && texture == TextureAssets.GlowMask[glowmask].Value)
            {
                MarkEmission();
            }
        }
    }

    private static void DrawSingleTile_Flames_MarkEmission(ILContext il)
    {
        var c = new ILCursor(il);
        while (c.TryGotoNext(MoveType.After, x => x.MatchCallOrCallvirt<TileBatch>(nameof(TileBatch.Draw))))
        {
            c.EmitStaticDelegateUnsafe(MarkEmission);
        }
    }

    private static void DrawSingleTile_SlicedBlock_SkipSlices(ILContext il)
    {
        var c = new ILCursor(il);

        c.GotoNext(x => x.MatchLdfld<TileDrawInfo>(nameof(TileDrawInfo.finalColor)));
        c.GotoPrev(MoveType.Before, x => x.MatchLdsfld<Main>(nameof(Main.tileBatch)));
        var singleSprite = c.MarkLabel();

        c.Index = 0;
        c.EmitLdarg2(); // tileX
        c.EmitLdarg3(); // tileY
        c.EmitLdarg(4); // drawData
        c.EmitStaticDelegateUnsafe(CanSkipSlices);
        c.EmitBrtrue(singleSprite);
        return;

        static bool CanSkipSlices(int x, int y, TileDrawInfo drawInfo)
        {
            return activeCapture is { } capture
                && capture.RelightableTile == drawInfo
                && capture.UnslicedArea.Contains(x, y)
                && drawInfo is { tileWidth: 16, tileHeight: 16, tileSpriteEffect: SpriteEffects.None }
                && capture.UnlitTileTint == drawInfo.colorTint
                && IsCapturing;
        }
    }

    private static void MarkRelightableTileDraws(ILContext il)
    {
        var c = new ILCursor(il);
        var drawInfoParameter = c.Method.Parameters.Single(x => x.ParameterType.FullName == typeof(TileDrawInfo).FullName);

        while (c.TryGotoNext(x => x.MatchLdfld<TileDrawInfo>(nameof(TileDrawInfo.finalColor)) || x.MatchCall<TileDrawing>(nameof(TileDrawing.GetFinalLight))))
        {
            if (c.Next is null)
            {
                break;
            }

            var usesSliceLighting = c.Next.MatchCall<TileDrawing>(nameof(TileDrawing.GetFinalLight));
            c.GotoNext(MoveType.After, x => x.MatchCallOrCallvirt<TileBatch>(nameof(TileBatch.Draw)));
            c.EmitLdarg(drawInfoParameter);
            c.EmitLdcI4(usesSliceLighting ? 1 : 0);
            c.EmitStaticDelegateUnsafe(MarkLastTileDraw);
        }

        return;

        static void MarkLastTileDraw(TileDrawInfo drawInfo, bool usesSliceLighting)
        {
            if (activeCapture is not { } layerCapture)
            {
                return;
            }

            var unlitTint = usesSliceLighting ? drawInfo.colorTint : layerCapture.UnlitTileTint;
            {
                layerCapture.SetLastSpriteMaterial(EncodeAlbedoTint(unlitTint), drawInfo, usesSliceLighting);
            }
        }
    }

    private static void FillVertexBuffer_WriteMaterialCodes(ILContext il)
    {
        var c = new ILCursor(il);
        c.GotoNext(MoveType.AfterLabel, x => x.MatchRet());
        c.MoveAfterLabels();
        c.EmitLdarg0(); // this
        c.EmitLdarg3(); // offset
        c.EmitLdarg(4); // count
        c.EmitLdarg(5); // vbSpriteOffset
        c.EmitStaticDelegateUnsafe(WriteMaterialCodesToVertices);
        return;

        static void WriteMaterialCodesToVertices(TileBatch tileBatch, int sourceSpriteOffset, int spriteCount, int vertexBufferSpriteOffset)
        {
            if (activeCapture is not { TaggedRangeEnd: > 0 } layerCapture || tileBatch != Main.tileBatch)
            {
                return;
            }

            if (!layerCapture.IsWritingMaterialCodes)
            {
                layerCapture.ClearTileMaterials();
                return;
            }

            var vertices = tileBatch._vertices;
            var taggedCount = int.Min(spriteCount, layerCapture.TaggedRangeEnd - sourceSpriteOffset);
            for (var i = 0; i < taggedCount; i++)
            {
                var materialCode = layerCapture.MaterialCodesBySprite[sourceSpriteOffset + i];
                if (materialCode == 0f)
                {
                    continue;
                }

                var firstVertex = (vertexBufferSpriteOffset + i) * 4;
                {
                    vertices[firstVertex + 0].Position.Z = materialCode;
                    vertices[firstVertex + 1].Position.Z = materialCode;
                    vertices[firstVertex + 2].Position.Z = materialCode;
                    vertices[firstVertex + 3].Position.Z = materialCode;
                }
            }
        }
    }
}
