using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.ModLoader;

namespace RenderReprise.Common;

partial class TileLighting
{
    private sealed class DeferredTileSprites
    {
        private readonly record struct SpriteMaterial(
            Texture2D Texture,
            Vector3 Position,
            Color Color,
            float MaterialCode
        );

        private SpriteMaterial[] materialsBySprite = [];
        private int taggedRangeEnd;

        public void SetMaterial(SpriteBatch spriteBatch, int spriteIndex, float materialCode)
        {
            if (spriteIndex >= materialsBySprite.Length)
            {
                Array.Resize(ref materialsBySprite, spriteBatch.vertexInfo.Length);
            }

            ref var sprite = ref spriteBatch.vertexInfo[spriteIndex];
            {
                materialsBySprite[spriteIndex] = new SpriteMaterial(spriteBatch.textureInfo[spriteIndex], sprite.Position0, sprite.Color0, materialCode);
            }
            taggedRangeEnd = int.Max(taggedRangeEnd, spriteIndex + 1);
        }

        public void Clear()
        {
            Array.Clear(materialsBySprite, 0, taggedRangeEnd);
            taggedRangeEnd = 0;
        }

        public bool CanFlushWithTileLayer(SpriteBatch spriteBatch)
        {
            if (taggedRangeEnd == 0 || spriteBatch.numSprites == 0 || !CanCapture(spriteBatch))
            {
                return false;
            }

            // A mod can end/restart the batch. Leave any replacement sprites
            // alone. With deferred ordering and depth disabled, Z only clips.
            for (var i = 0; i < spriteBatch.numSprites; i++)
            {
                ref var sprite = ref spriteBatch.vertexInfo[i];
                if (sprite.Position0.Z is < 0 or > 1)
                {
                    return false;
                }

                if (i < taggedRangeEnd && materialsBySprite[i] is { MaterialCode: not 0 } material
                                       && (material.Texture != spriteBatch.textureInfo[i] || material.Position != sprite.Position0 || material.Color != sprite.Color0))
                {
                    return false;
                }
            }

            return true;
        }

        public void FlushWithTileLayer(SpriteBatch spriteBatch, Effect materialShader)
        {
            for (var i = 0; i < spriteBatch.numSprites; i++)
            {
                ref var sprite = ref spriteBatch.vertexInfo[i];
                var materialCode = i < taggedRangeEnd ? materialsBySprite[i].MaterialCode : 0f;
                {
                    sprite.Position0.Z = materialCode;
                    sprite.Position1.Z = materialCode;
                    sprite.Position2.Z = materialCode;
                    sprite.Position3.Z = materialCode;
                }
            }

            try
            {
                spriteBatch.customEffect = materialShader;
                spriteBatch.FlushBatch();
            }
            finally
            {
                spriteBatch.customEffect = null;
            }
        }
    }

    [OnLoad]
    private static void ApplyCustomHooks()
    {
        IL_TileDrawing.Draw += Draw_CaptureCustomTileSprites;
    }

    private static void Draw_CaptureCustomTileSprites(ILContext il)
    {
        var c = new ILCursor(il);
        var firstNewSprite = c.AddVariable<int>();
        var numSpritesField = typeof(SpriteBatch).GetField(nameof(SpriteBatch.numSprites), BindingFlags.Instance | BindingFlags.NonPublic)!;

        CaptureTileHook(nameof(TileLoader.PreDraw));
        CaptureTileHook(nameof(TileLoader.PostDraw));
        return;

        void CaptureTileHook(string hookName)
        {
            var tileX = VariableIndex.Invalid;
            var tileY = VariableIndex.Invalid;
            if (!c.TryGotoNext(
                    x => x.MatchLdloc(out tileX),
                    x => x.MatchLdloc(out tileY),
                    x => x.MatchLdloc(out int _),
                    x => x.MatchLdsfld<Main>(nameof(Main.spriteBatch)),
                    x => x.MatchCall(typeof(TileLoader), hookName)
                ))
            {
                // TODO: Fuzzier searching
                return;
            }

            c.GotoNext(MoveType.Before, x => x.MatchCall(typeof(TileLoader), hookName));
            c.EmitDup();
            c.EmitLdfld(numSpritesField);
            c.EmitStloc(firstNewSprite);
            c.Index++;

            var skipSpriteClassification = c.DefineLabel();
            c.EmitLdsfld(typeof(Main).GetField(nameof(Main.spriteBatch))!);
            c.EmitLdfld(numSpritesField);
            c.EmitLdloc(firstNewSprite);
            c.EmitBle(skipSpriteClassification);
            c.EmitLdloc((int)tileX);
            c.EmitLdloc((int)tileY);
            c.EmitLdloc(firstNewSprite);
            c.EmitStaticDelegateUnsafe(ClassifySpriteBatchSprites);
            c.MarkLabel(skipSpriteClassification);
        }
    }

    private static void ClassifySpriteBatchSprites(int tileX, int tileY, int firstNewSprite)
    {
        var spriteBatch = Main.spriteBatch;
        if (activeCapture is not { } layerCapture || !CanCapture(spriteBatch))
        {
            return;
        }

        var tile = Main.tile[tileX, tileY];
        var tileType = tile.TileType;
        var tileTexture = TextureAssets.Tile[tileType].Value;
        var tileLight = default(Color?);
        for (var i = firstNewSprite; i < spriteBatch.numSprites; i++)
        {
            ref var sprite = ref spriteBatch.vertexInfo[i];

            var spriteColor = sprite.Color0;
            var spriteTexture = spriteBatch.textureInfo[i];
            if (spriteColor != sprite.Color1 || spriteColor != sprite.Color2 || spriteColor != sprite.Color3)
            {
                continue;
            }

            // Guess emissive here since this is probably a premultiplied
            // texture being drawn additively, which is glowy (flames use this).
            if (spriteColor.A == 0 && spriteColor.PackedValue != 0)
            {
                layerCapture.DeferredSprites.SetMaterial(spriteBatch, i, -1f);
            }
            else if (spriteColor.A == 255
                  && tile is { IsTileFullbright: false, IsActuated: false }
                  && (spriteTexture == tileTexture || spriteColor != Color.White)
                  && spriteColor == (tileLight ??= Lighting.GetColor(tileX, tileY)))
            {
                layerCapture.DeferredSprites.SetMaterial(spriteBatch, i, EncodeAlbedoTint(Color.White));
            }
        }
    }

    private static bool CanCapture(SpriteBatch spriteBatch)
    {
        return spriteBatch is { beginCalled: true, sortMode: SpriteSortMode.Deferred, customEffect: null }
            && spriteBatch.blendState == BlendState.AlphaBlend
            && spriteBatch.depthStencilState == DepthStencilState.None
            && spriteBatch.transformMatrix == Matrix.Identity;
    }
}
