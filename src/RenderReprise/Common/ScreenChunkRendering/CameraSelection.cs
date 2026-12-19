using Microsoft.Xna.Framework;
using MonoMod.Cil;
using Terraria;
using Terraria.Graphics.Capture;

namespace RenderReprise.Common;

/// <summary>
///     Fixes camera mode snapshot selection to acknowledge larger visible
///     screen areas.
/// </summary>
internal static class CameraSelection
{
    public static Vector2 SelectionPadding => Vector2.Max(-Main.GameViewMatrix.Translation, Vector2.Zero);

    [OnLoad]
    private static void ApplyHooks()
    {
        IL_CaptureInterface.ModeEdgeSelection.DrawCursors += DrawCursors_ExpandBounds;
        IL_CaptureInterface.ModeEdgeSelection.DrawMarkedArea += ExpandSelectionBounds;
        IL_CaptureInterface.ModeDragBounds.DrawMarkedArea += ExpandSelectionBounds;
        IL_CaptureInterface.ModeDragBounds.DragBounds += ExpandSelectionBounds;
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
        c.EmitStaticDelegateUnsafe(
            static (ref Vector2 min, ref Vector2 max) =>
            {
                if (Main.mapFullscreen)
                {
                    return;
                }

                var padding = SelectionPadding;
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
        var expandedViewport = il.AddVariable<Rectangle>();

        c.GotoNext(
            x => x.MatchLdloca(out int _),
            x => x.MatchLdloca(out int _),
            x => x.MatchLdloca(out int _),
            x => x.MatchCall<Rectangle>(nameof(Rectangle.Intersect))
        );

        c.Index++;
        c.EmitStaticDelegateUnsafe(
            static (ref Rectangle viewport) =>
            {
                var bounds = viewport;
                var padding = SelectionPadding;
                {
                    bounds.Inflate((int)padding.X, (int)padding.Y);
                }
                return bounds;
            }
        );
        c.EmitStloc(expandedViewport);
        c.EmitLdloca(expandedViewport);
    }
}
