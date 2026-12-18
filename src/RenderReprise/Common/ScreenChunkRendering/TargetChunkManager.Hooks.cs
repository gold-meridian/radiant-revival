using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using Terraria;
using Terraria.GameContent.UI;
using Terraria.Graphics.Capture;
using Terraria.Graphics.Effects;
using Terraria.ModLoader;

namespace RenderReprise.Common;

partial class TargetChunkManager
{
    private static Vector2 SnapshotSelectionPadding => Vector2.Max(-Main.GameViewMatrix.Translation, Vector2.Zero);

    private static void ApplyCaptureHooks()
    {
        IL_CaptureCamera.DrawTick += DrawTick_ScaleCapture;
        IL_CaptureInterface.ModeEdgeSelection.DrawCursors += DrawCursors_ExpandBounds;
        IL_CaptureInterface.ModeEdgeSelection.DrawMarkedArea += ExpandSelectionBounds;
        IL_CaptureInterface.ModeDragBounds.DrawMarkedArea += ExpandSelectionBounds;
        IL_CaptureInterface.ModeDragBounds.DragBounds += ExpandSelectionBounds;

        // TODO: could be made an IL edit, arguably better
        On_Main.DoDraw_WallsTilesNPCs += (orig, self) =>
        {
            if (DrawEntities)
            {
                orig(self);
                return;
            }

            self.DoDraw_WallsAndBlacks();
            self.DoDraw_Tiles_NonSolid();
            Main.spriteBatch.End();
            self.DoDraw_Tiles_Solid();
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
        };

        On_Main.DrawBackgroundBlackFill += (orig, self) =>
        {
            if (capture is not { Settings.CaptureBackground: false })
            {
                orig(self);
            }
        };

        On_Main.CalculateWaterStyle += (orig, ignoreFountains) => capture?.Settings.Biome.WaterStyle ?? orig(ignoreFountains);
        On_Main.GetPreferredBGStyleForPlayer += orig => capture?.Settings.Biome.BackgroundIndex ?? orig();
    }

    // TODO: This is getting advanced enough that the concept of a DoDraw
    //       rewrite might be its own feature in Render Reprise for convenience?
    private static void DoDraw_ChunkWorld(ILContext il)
    {
        var c = new ILCursor(il);

        var jumpSkyTarget = c.DefineLabel();
        var jumpWorldTarget = c.DefineLabel();
        var jumpCameraEffectsTarget = c.DefineLabel();

        var sunIndex = VariableIndex.Invalid;
        var moonIndex = VariableIndex.Invalid;
        var mushroomIndex = VariableIndex.Invalid;
        var filterIndex = VariableIndex.Invalid;

        c.GotoNext(
            x => x.MatchLdloca(out sunIndex),
            x => x.MatchLdloca(out moonIndex),
            x => x.MatchCall<Main>(nameof(Main.SetBackColor))
        );

        c.GotoPrev(
            x => x.MatchLdloc(out mushroomIndex),
            x => x.MatchStsfld<Main>(nameof(Main.SmoothedMushroomLightInfluence))
        );

        c.GotoNext(x => x.MatchLdsfld<Main>(nameof(Main.skyTarget)));
        c.GotoPrev(
            x => x.MatchLdloc(out filterIndex),
            x => x.MatchBrfalse(out _)
        );
        c.MarkLabel(jumpSkyTarget);

        c.Index = 0;
        c.EmitLdloca((int)sunIndex);
        c.EmitLdloca((int)moonIndex);
        c.EmitLdloca((int)mushroomIndex);
        c.EmitLdloca((int)filterIndex);
        c.EmitDelegate(PrepareCapture);
        c.EmitBrtrue(jumpSkyTarget);

        var skipTargets = default(ILLabel?);
        c.GotoNext(x => x.MatchCall<Main>(nameof(Main.RenderToTargets)));
        c.GotoPrev(MoveType.After, x => x.MatchBrtrue(out skipTargets));
        {
            Debug.Assert(skipTargets is not null);
        }

        c.EmitDelegate(DeferTargets);
        c.EmitBrtrue(skipTargets);

        c.GotoNext(MoveType.After, x => x.MatchCall(typeof(SystemLoader), nameof(SystemLoader.ModifyTransformMatrix)));
        c.EmitDelegate(RenderDeferredTargets);

        c.GotoNext(x => x.MatchCall<Main>(nameof(Main.DrawBG)));
        c.GotoNext(MoveType.After, x => x.MatchStsfld<Main>(nameof(Main.screenPosition)));
        c.EmitDelegate(BeginWorld);
        c.MarkLabel(jumpWorldTarget);

        c.GotoNext(MoveType.After, x => x.MatchCall(typeof(SystemLoader), nameof(SystemLoader.PostDrawTiles)));

        var skipEntities = c.DefineLabel();
        {
            c.EmitStaticDelegateUnsafe(static () => !DrawEntities);
            c.EmitBrtrue(skipEntities);
            c.GotoNext(MoveType.After, x => x.MatchCall<Main>(nameof(Main.DrawDust)));
            c.MarkLabel(skipEntities);
        }

        // TODO: I'd argue these should never draw in camera mode regardless of
        //       entities but what do I know?
        //       (for context, they aren't drawn in regular camera mode)
        // This also includes the NPC aggro debug thingy.
        var skipHitboxes = c.DefineLabel();
        {
            c.GotoNext(x => x.MatchCall<Main>(nameof(Main.DrawProjectileHitboxes)));
            c.GotoPrev(x => x.MatchLdarg0());
            c.EmitStaticDelegateUnsafe(static () => !DrawEntities);
            c.EmitBrtrue(skipHitboxes);
            // TODO: I don't really know what to do about Overlays right now
            //       since they aren't captured in camera mode at all normally.
            //       Should probably restrict this to match after DrawNPCAggro
            //       instead and look into adding an option for overlays or not
            //       (easier to check without excessive edits because it passes
            //       in RenderLayers [yay!]).
            c.GotoNext(MoveType.After, x => x.MatchCallvirt<OverlayManager>(nameof(OverlayManager.Draw)));
            c.MarkLabel(skipHitboxes);
        }

        for (var i = 0; i < 2; i++)
        {
            c.GotoNext(MoveType.After, x => x.MatchCall(typeof(WiresUI.Settings), $"get_{nameof(WiresUI.Settings.DrawWires)}"));
            c.EmitStaticDelegateUnsafe(static (bool drawWires) => capture?.Settings.CaptureMech ?? drawWires);
        }

        c.GotoNext(x => x.MatchCall<Main>(nameof(Main.DrawPaladinsShield)));
        c.GotoPrev(
            x => x.MatchLdarg0(),
            x => x.MatchLdarg0(),
            x => x.MatchLdfld<Main>(nameof(Main.DrawCacheProjsOverWiresUI))
        );
        var skipReallyReallyNicheExtraDumbProjectiles = c.DefineLabel();
        {
            c.EmitStaticDelegateUnsafe(static () => !DrawEntities);
            c.EmitBrtrue(skipReallyReallyNicheExtraDumbProjectiles);
            c.GotoNext(MoveType.After, x => x.MatchCall<Main>(nameof(Main.DrawPaladinsShield)));
            c.MarkLabel(skipReallyReallyNicheExtraDumbProjectiles);
        }

        // Make sure the actual world scene is built in capture mode before
        // applying camera effects/post-processing stuff.

        c.GotoNext(MoveType.After, x => x.MatchCallvirt<SpriteBatch>(nameof(SpriteBatch.End)));
        c.EmitStaticDelegateUnsafe(static () => capture is { Settings: { CaptureBackground: true, CameraSpaceEffects: true } });
        c.EmitBrtrue(jumpCameraEffectsTarget);
        c.EmitDelegate(NextChunk);
        c.EmitBrtrue(jumpWorldTarget);

        c.EmitStaticDelegateUnsafe(static () => capture is not null);
        c.EmitBrfalse(jumpCameraEffectsTarget);
        c.EmitRet();
        c.MarkLabel(jumpCameraEffectsTarget);

        // Avoid rendering the rest in camera capture.
        var actualGameStuffAgain = c.DefineLabel();
        c.GotoNext(x => x.MatchCall<Main>(nameof(Main.DrawLensFlare)));
        c.GotoNext(MoveType.After, x => x.MatchCallvirt<OverlayManager>(nameof(OverlayManager.Draw)));
        c.EmitStaticDelegateUnsafe(static () => capture is not null);
        c.EmitBrfalse(actualGameStuffAgain);
        c.EmitDelegate(NextChunk);
        c.EmitBrtrue(jumpWorldTarget);
        c.EmitRet();
        c.MarkLabel(actualGameStuffAgain);
    }

    private static bool PrepareCapture(ref Color sunColor, ref Color moonColor, ref float mushroomBiomeInfluence, ref bool filter)
    {
        if (capture is null)
        {
            return false;
        }

        filter = true;
        capture.PrepareSky(out sunColor, out moonColor, out mushroomBiomeInfluence);
        return true;
    }

    private static void DrawCursors_ExpandBounds(ILContext il)
    {
        var c = new ILCursor(il);

        var minIndex = VariableIndex.Invalid;
        var maxIndex = VariableIndex.Invalid;
        c.GotoNext(
            x => x.MatchStloc(out minIndex),
            x => x.MatchLdloc(minIndex),
            x => x.MatchLdsfld<Main>(nameof(Main.screenWidth))
        );

        c.GotoNext(MoveType.After, x => x.MatchStloc(out maxIndex));
        c.EmitLdloca((int)minIndex);
        c.EmitLdloca((int)maxIndex);
        c.EmitDelegate(
            static (ref Vector2 min, ref Vector2 max) =>
            {
                if (Main.mapFullscreen)
                {
                    return;
                }

                var padding = SnapshotSelectionPadding;
                {
                    min -= padding;
                    max += padding;
                }
            }
        );
    }

    private static void ExpandSelectionBounds(ILContext il)
    {
        var c = new ILCursor(il);

        c.GotoNext(x => x.MatchCall<Rectangle>(nameof(Rectangle.Intersect)));
        c.Remove(); // TODO: lazy remove
        c.EmitDelegate(
            static (ref Rectangle viewport, ref Rectangle selection, out Rectangle result) =>
            {
                var bounds = viewport;
                var padding = SnapshotSelectionPadding;
                {
                    bounds.Inflate((int)padding.X, (int)padding.Y);
                }
                Rectangle.Intersect(ref bounds, ref selection, out result);
            }
        );
    }
}
