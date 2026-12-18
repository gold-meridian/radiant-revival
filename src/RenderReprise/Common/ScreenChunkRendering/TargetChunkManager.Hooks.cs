using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using Terraria;
using Terraria.Graphics.Capture;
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
    }

    private static void DoDraw_ChunkWorld(ILContext il)
    {
        var c = new ILCursor(il);

        var jumpWorldTarget = c.DefineLabel();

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

        c.GotoNext(x => x.MatchCall<Main>(nameof(Main.DrawPaladinsShield)));
        c.GotoNext(MoveType.After, x => x.MatchCallvirt<SpriteBatch>(nameof(SpriteBatch.End)));
        c.EmitDelegate(NextChunk);
        c.EmitBrtrue(jumpWorldTarget);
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
