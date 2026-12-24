using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace RenderReprise.Common;

partial class TileLighting
{
    private readonly record struct GlowTextures(
        Asset<Texture2D>? Glow,
        Asset<Texture2D>? GlowMask,
        Asset<Texture2D>? Flame
    )
    {
        public bool Contains(Texture2D texture)
        {
            // TODO: IsLoaded
            return Glow is { IsLoaded: true } && Glow.Value == texture
                || GlowMask is { IsLoaded: true } && GlowMask.Value == texture
                || Flame is { IsLoaded: true } && Flame.Value == texture;
        }
    }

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

        // TODO: This obviously works with the very final bit of data but is it
        //       even worthwhile?
        public bool CanFlushWithLayer(SpriteBatch spriteBatch)
        {
            if (taggedRangeEnd == 0 || spriteBatch.numSprites == 0 || !CanCapture(spriteBatch))
            {
                return false;
            }

            // Mods can end/restart the batch, so we need to be aware of whether
            // the final data in the SpriteBatch is compatible with what we want
            // to render.
            for (var i = 0; i < spriteBatch.numSprites; i++)
            {
                ref var sprite = ref spriteBatch.vertexInfo[i];

                // Ensure Z is within the range we support for default behavior,
                // which is also what it should fall in when Z is used in a
                // SpriteBatch with deferred ordering and depth disabled.
                if (sprite.Position0.Z is < 0f or > 1f)
                {
                    return false;
                }

                if (i < taggedRangeEnd
                 && materialsBySprite[i] is { MaterialCode: not 0f } material
                 && (material.Texture != spriteBatch.textureInfo[i] || material.Position != sprite.Position0 || material.Color != sprite.Color0))
                {
                    return false;
                }
            }

            return true;
        }

        public void FlushWithLayer(SpriteBatch spriteBatch, Effect materialShader)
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

    private static GlowTextures[] glowTexturesByTileType = [];
    private static GlowTextures[] glowTexturesByWallType = [];

    [ModSystemHooks.PostSetupContent]
    private static void FindGlowTextures()
    {
        glowTexturesByTileType = FindTextures<ModTile>(TileLoader.TileCount);
        glowTexturesByWallType = FindTextures<ModWall>(WallLoader.WallCount);
        return;

        static GlowTextures[] FindTextures<T>(int count) where T : ModTileOrWall
        {
            var textures = new GlowTextures[count];
            foreach (var block in ModContent.GetContent<T>())
            {
                var texturePath = block.Texture;
                textures[block.Type] = new GlowTextures(
                    FindTexture(texturePath + "_Glow"),
                    FindTexture(texturePath + "_Glowmask"),
                    FindTexture(texturePath + "_Flame")
                );
            }

            return textures;
        }

        static Asset<Texture2D>? FindTexture(string path)
        {
            return ModContent.RequestIfExists<Texture2D>(path, out var asset, AssetRequestMode.DoNotLoad) ? asset : null;
        }
    }

    private static void CaptureCustomSprites(ILContext il, Type loader)
    {
        var c = new ILCursor(il);
        var firstNewSprite = c.AddVariable<int>();
        var numSpritesField = typeof(SpriteBatch).GetField(nameof(SpriteBatch.numSprites), BindingFlags.Instance | BindingFlags.NonPublic)!;

        // Names also work for WallLoader...
        CaptureHook(nameof(TileLoader.PreDraw));
        CaptureHook(nameof(TileLoader.PostDraw));
        return;

        void CaptureHook(string hookName)
        {
            var tileX = VariableIndex.Invalid;
            var tileY = VariableIndex.Invalid;
            if (!c.TryGotoNext(
                    x => x.MatchLdloc(out tileX),
                    x => x.MatchLdloc(out tileY),
                    x => x.MatchLdloc(out int _),
                    x => x.MatchLdsfld<Main>(nameof(Main.spriteBatch)),
                    x => x.MatchCall(loader, hookName)
                ))
            {
                // TODO: Fuzzier searching
                return;
            }

            c.GotoNext(MoveType.Before, x => x.MatchCall(loader, hookName));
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
        var isWall = layerCapture.IsWall;
        var type = isWall ? tile.WallType : tile.TileType;
        var glowTextures = isWall ? glowTexturesByWallType : glowTexturesByTileType;
        if (type >= glowTextures.Length)
        {
            return;
        }

        var baseTexture = (isWall ? TextureAssets.Wall : TextureAssets.Tile)[type].Value;
        var canRelight = isWall ? !IsFullbrightWall(tile) : tile is { IsTileFullbright: false, IsActuated: false };
        var tileLight = default(Color?);
        var lastRelitSpriteIndex = -1;
        for (var i = firstNewSprite; i < spriteBatch.numSprites; i++)
        {
            ref var sprite = ref spriteBatch.vertexInfo[i];

            var spriteColor = sprite.Color0;
            var spriteTexture = spriteBatch.textureInfo[i];
            if (spriteColor != sprite.Color1 || spriteColor != sprite.Color2 || spriteColor != sprite.Color3)
            {
                continue;
            }

            // Addtive textures and named glowmasks.
            if ((spriteColor.A == 0 && spriteColor.PackedValue != 0) || glowTextures[type].Contains(spriteTexture))
            {
                layerCapture.DeferredSprites.SetMaterial(spriteBatch, i, emission_code);
            }
            // Inferred glowmasks from rendering a white texture exactly over
            // the position of another.
            else if (spriteColor == Color.White
                  && spriteTexture != baseTexture
                  && lastRelitSpriteIndex >= 0 && lastRelitSpriteIndex == i - 1
                  && spriteBatch.textureInfo[lastRelitSpriteIndex] != spriteTexture
                  && HasMatchingCorners(in sprite, in spriteBatch.vertexInfo[lastRelitSpriteIndex]))
            {
                layerCapture.DeferredSprites.SetMaterial(spriteBatch, i, emission_code);
            }
            else if (spriteColor.A == 255
                  && canRelight
                  && (spriteTexture == baseTexture || spriteColor != Color.White)
                  && spriteColor == (tileLight ??= Lighting.GetColor(tileX, tileY)))
            {
                layerCapture.DeferredSprites.SetMaterial(spriteBatch, i, EncodeAlbedoTint(Color.White));
                lastRelitSpriteIndex = i;
            }
        }

        return;

        static bool HasMatchingCorners(in SpriteBatch.VertexPositionColorTexture4 overlay, in SpriteBatch.VertexPositionColorTexture4 baseSprite)
        {
            return overlay.Position0 == baseSprite.Position0
                && overlay.Position1 == baseSprite.Position1
                && overlay.Position2 == baseSprite.Position2
                && overlay.Position3 == baseSprite.Position3;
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
