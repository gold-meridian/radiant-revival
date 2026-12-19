using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using Terraria.Graphics.Capture;

namespace RenderReprise.Common;

/// <summary>
///     Fixes inaccuracies in camera scaling that cause output snapshot images
///     to potentially cut off a row or column of tiles on the edge of an image.
/// </summary>
internal static class CameraScaling
{
    [OnLoad]
    private static void ApplyHooks()
    {
        IL_CaptureCamera.DrawTick += DrawTick_ScaleCapture;
    }

    private static void DrawTick_ScaleCapture(ILContext il)
    {
        var c = new ILCursor(il);

        var chunkIndex = VariableIndex.Invalid;
        c.GotoNext(
            x => x.MatchLdloc(out chunkIndex),
            x => x.MatchLdfld<CaptureCamera.CaptureChunk>(nameof(CaptureCamera.CaptureChunk.ScaledArea))
        );

        c.GotoPrev(x => x.MatchCallvirt<SpriteBatch>(nameof(SpriteBatch.Draw)));
        c.GotoPrev(
            MoveType.Before,
            x => x.MatchLdarg0(),
            x => x.MatchLdfld<CaptureCamera>(nameof(CaptureCamera._spriteBatch))
        );

        var afterDraw = c.DefineLabel();
        c.EmitLdarg0();
        c.EmitLdloca((int)chunkIndex);
        c.EmitDelegate(TryDrawPartialChunk);
        c.EmitBrtrue(afterDraw);
        c.GotoNext(MoveType.After, x => x.MatchCallvirt<SpriteBatch>(nameof(SpriteBatch.Draw)));
        c.MarkLabel(afterDraw);
    }

    private static bool TryDrawPartialChunk(CaptureCamera camera, ref CaptureCamera.CaptureChunk chunk)
    {
        var source = new Rectangle(0, 0, chunk.Area.Width * 16, chunk.Area.Height * 16);
        if (source == camera._frameBuffer.Bounds)
        {
            return false;
        }

        // Vanilla specifically rounds the origin and width independently which
        // can leave pixels unaccounted for at the edges, so we need to make
        // sure the output and scale sizes are aligned.
        var destination = camera._scaledFrameBuffer.Bounds;
        var selection = camera._activeSettings.Area;
        var area = chunk.Area;
        var scaled = chunk.ScaledArea;

        if (area.Right == selection.Right)
        {
            scaled.Width = int.Min(destination.Width, camera._outputImageSize.Width - scaled.X);
        }

        if (area.Bottom == selection.Bottom)
        {
            scaled.Height = int.Min(destination.Height, camera._outputImageSize.Height - scaled.Y);
        }

        if (scaled != chunk.ScaledArea)
        {
            chunk = new CaptureCamera.CaptureChunk(area, scaled);
        }

        destination.Width = scaled.Width;
        destination.Height = scaled.Height;
        camera._spriteBatch.Draw(camera._frameBuffer, destination, source, Color.White);
        return true;
    }
}
