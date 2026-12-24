using Microsoft.Xna.Framework;
using MonoMod.Cil;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;

namespace RenderReprise.Common;

partial class TileLighting
{
    private static void DrawWalls_IdentifyMaterials(ILContext il)
    {
        CaptureCustomSprites(il, typeof(WallLoader));

        var c = new ILCursor(il);

        var tile = VariableIndex.Invalid;
        var wallTexture = VariableIndex.Invalid;
        c.GotoNext(
            MoveType.After,
            x => x.MatchLdloc(out tile),
            x => x.MatchCallOrCallvirt<WallDrawing>(nameof(WallDrawing.GetWallDrawTexture)),
            x => x.MatchStloc(out wallTexture)
        );

        while (c.TryGotoNext(
                   x => x.MatchLdsfld<Main>(nameof(Main.tileBatch)),
                   x => x.MatchLdloc(wallTexture)
               ))
        {
            c.GotoNext(MoveType.After, x => x.MatchCallOrCallvirt<TileBatch>(nameof(TileBatch.Draw)));
            c.EmitLdloc((int)tile);
            c.EmitStaticDelegateUnsafe(MarkWall);
        }

        // Emission
        c.Index = 0;
        while (c.TryGotoNext(x => x.MatchLdsfld(typeof(TextureAssets), nameof(TextureAssets.GlowMask))))
        {
            c.GotoNext(MoveType.After, x => x.MatchCallOrCallvirt<TileBatch>(nameof(TileBatch.Draw)));
            c.EmitStaticDelegateUnsafe(MarkEmission);
        }

        // Outline
        c.Index = 0;
        while (c.TryGotoNext(MoveType.After, x => x.MatchCallOrCallvirt<WallDrawing>(nameof(WallDrawing.DrawOutline))))
        {
            c.EmitLdloc((int)tile);
            c.EmitStaticDelegateUnsafe(MarkOutline);
        }

        return;

        static void MarkWall(Tile tile)
        {
            // TODO: Set to reflect walls with drawing that's too custom to
            //       cleanly represent here.
            if (activeCapture is not { IsWall: true }
             || IsFullbrightWall(tile)
             || tile.WallType is WallID.RainbowBrick or WallID.RainbowMossBlockWall or >= WallID.LavaMossBlockWall and <= WallID.VioletMossBlockWall)
            {
                return;
            }

            MarkAlbedo(Color.White);
        }

        static void MarkOutline(Tile tile)
        {
            var spriteBatch = Main.spriteBatch;
            if (activeCapture is not { IsWall: true } capture
             || IsFullbrightWall(tile)
             || spriteBatch.numSprites == 0 || spriteBatch.textureInfo[spriteBatch.numSprites - 1] != TextureAssets.WallOutline.Value
             || !CanCapture(spriteBatch))
            {
                return;
            }

            capture.DeferredSprites.SetMaterial(spriteBatch, spriteBatch.numSprites - 1, EncodeAlbedoTint(Color.White));
        }
    }

    private static bool IsFullbrightWall(Tile tile)
    {
        return tile.IsWallFullbright || tile.WallType == WallID.EchoWall;
    }
}
