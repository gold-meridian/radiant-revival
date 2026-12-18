using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using Terraria;
using Terraria.GameContent.UI;
using Terraria.Graphics.Effects;
using Terraria.ModLoader;

namespace RenderReprise.Common;

partial class ChunkedWorldRenderer
{
    private static void DoDraw_ChunkWorld(ILContext il)
    {
        var c = new ILCursor(il);

        // Capture and reinitialize local variables that need to be overridden
        // in camera mode.
        {
            var drawSky = c.DefineLabel();
            var sunIndex = VariableIndex.Invalid;
            var moonIndex = VariableIndex.Invalid;
            var mushroomIndex = VariableIndex.Invalid;
            var useFiltersIndex = VariableIndex.Invalid;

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
                x => x.MatchLdloc(out useFiltersIndex),
                x => x.MatchBrfalse(out _)
            );
            c.MarkLabel(drawSky);

            c.Index = 0;
            c.EmitLdloca((int)sunIndex);
            c.EmitLdloca((int)moonIndex);
            c.EmitLdloca((int)mushroomIndex);
            c.EmitLdloca((int)useFiltersIndex);
            c.EmitDelegate(PrepareCapture);
            c.EmitBrtrue(drawSky);
        }

        // Handle deferring RenderToTargets for chunked rendering.
        {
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
        }

        // Begin the chunked rendering pass.  Skip over background rendering for
        // subsequent chunks since that's rendered independently.
        c.GotoNext(x => x.MatchCall<Main>(nameof(Main.DrawBG)));
        c.GotoNext(MoveType.After, x => x.MatchStsfld<Main>(nameof(Main.screenPosition)));
        c.EmitDelegate(BeginWorld);
        var drawChunk = c.DefineLabel();
        c.MarkLabel(drawChunk);

        // Respect settings to hide (mostly) entities in capture mode.
        {
            c.GotoNext(MoveType.After, x => x.MatchCall(typeof(SystemLoader), nameof(SystemLoader.PostDrawTiles)));
            var afterDust = SkipIfEntitiesHidden(c);
            c.GotoNext(MoveType.After, x => x.MatchCall<Main>(nameof(Main.DrawDust)));
            c.MarkLabel(afterDust);

            c.GotoNext(x => x.MatchLdarg0(), x => x.MatchCall<Main>(nameof(Main.DrawProjectileHitboxes)));
            var afterEntityDebugOverlay = SkipIfEntitiesHidden(c);
            c.GotoNext(MoveType.After, x => x.MatchCallvirt<OverlayManager>(nameof(OverlayManager.Draw)));
            c.MarkLabel(afterEntityDebugOverlay);

            // Both wire rendering checks.
            for (var i = 0; i < 2; i++)
            {
                c.GotoNext(MoveType.After, x => x.MatchCall(typeof(WiresUI.Settings), $"get_{nameof(WiresUI.Settings.DrawWires)}"));
                c.EmitStaticDelegateUnsafe(static (bool drawWires) => capture?.Settings.CaptureMech ?? drawWires);
            }

            // TODO: Still need to figure out how much we care about overlays.
            c.GotoNext(MoveType.After, x => x.MatchCallvirt<OverlayManager>(nameof(OverlayManager.Draw)));
            var afterForegroundEntities = SkipIfEntitiesHidden(c);
            c.GotoNext(MoveType.After, x => x.MatchCall<Main>(nameof(Main.DrawPaladinsShield)));
            c.MarkLabel(afterForegroundEntities);
        }

        // TODO: Better docs here later since this is sort of hard to follow.

        // Complete chunk rendering.  Once chunks are finished we can apply
        // actual screen effects, but for camera mode the screen effects should
        // be applied each time instead of at the end.
        var drawEffects = c.DefineLabel();
        c.GotoNext(MoveType.After, x => x.MatchCallvirt<SpriteBatch>(nameof(SpriteBatch.End)));
        c.EmitStaticDelegateUnsafe(static () => capture is { Settings: { CaptureBackground: true, CameraSpaceEffects: true } });
        c.EmitBrtrue(drawEffects);
        c.EmitDelegate(AdvanceWorldPass);
        c.EmitBrtrue(drawChunk);
        c.EmitStaticDelegateUnsafe(static () => capture is not null);
        c.EmitBrfalse(drawEffects);
        c.EmitRet();
        c.MarkLabel(drawEffects);

        // Screen effect application, continue chunk rendering in camera mode or
        // regular DoDraw stuff outside camera mode.
        var resumeActualDoDraw = c.DefineLabel();
        c.GotoNext(x => x.MatchCall<Main>(nameof(Main.DrawLensFlare)));
        c.GotoNext(MoveType.After, x => x.MatchCallvirt<OverlayManager>(nameof(OverlayManager.Draw)));
        c.EmitStaticDelegateUnsafe(static () => capture is not null);
        c.EmitBrfalse(resumeActualDoDraw);
        c.EmitDelegate(AdvanceWorldPass);
        c.EmitBrtrue(drawChunk);
        c.EmitRet();
        c.MarkLabel(resumeActualDoDraw);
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

    private static void DoDraw_WallsTilesNPCs_RespectCaptureSettings(ILContext il)
    {
        var c = new ILCursor(il);

        c.GotoNext(MoveType.Before, x => x.MatchCall<Main>(nameof(Main.CacheNPCDraws)));
        var skipEntityCachingAndNpcsBehindTiles = SkipIfEntitiesHidden(c);
        c.GotoNext(MoveType.Before, x => x.MatchCall<Main>(nameof(Main.DoDraw_WallsAndBlacks)));
        c.MarkLabel(skipEntityCachingAndNpcsBehindTiles);

        c.Index++;
        var skipWofAndBackGoreAndNpcsOverTiles = SkipIfEntitiesHidden(c);
        c.GotoNext(MoveType.Before, x => x.MatchLdarg0(), x => x.MatchCall<Main>(nameof(Main.DoDraw_Tiles_NonSolid)));
        c.MarkLabel(skipWofAndBackGoreAndNpcsOverTiles);

        c.GotoNext(MoveType.After, x => x.MatchCall<Main>(nameof(Main.DoDraw_Tiles_NonSolid)));
        var skipWaterfalls = SkipIfEntitiesHidden(c);
        c.GotoNext(MoveType.After, x => x.MatchCall<Main>(nameof(Main.DoDraw_Waterfalls)));
        c.MarkLabel(skipWaterfalls);

        // 2 for hunter potion
        for (var i = 0; i < 2; i++)
        {
            c.GotoNext(MoveType.Before, x => x.MatchLdarg0(), x => x.MatchCall<Main>(nameof(Main.DoDraw_DrawNPCsBehindTiles)));
            var skipDrawNpcsBehindTiles = SkipIfEntitiesHidden(c);
            c.GotoNext(MoveType.After, x => x.MatchCall<Main>(nameof(Main.DoDraw_DrawNPCsBehindTiles)));
            c.MarkLabel(skipDrawNpcsBehindTiles);
        }

        c.MoveAfterLabels();
        var skipDrawNpcsOverTiles = SkipIfEntitiesHidden(c);
        c.GotoNext(MoveType.After, x => x.MatchCall<Main>(nameof(Main.DoDraw_DrawNPCsOverTiles)));
        c.MarkLabel(skipDrawNpcsOverTiles);
    }

    private static ILLabel SkipIfEntitiesHidden(ILCursor c)
    {
        var target = c.DefineLabel();
        c.EmitStaticDelegateUnsafe(static () => ShouldDrawEntities);
        c.EmitBrfalse(target);
        return target;
    }
}
