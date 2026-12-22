using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using Terraria;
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

        var scaled = GetScaledArea(camera, chunk.Area);
        if (scaled != chunk.ScaledArea)
        {
            chunk = new CaptureCamera.CaptureChunk(chunk.Area, scaled);
        }

        var destination = new Rectangle(0, 0, scaled.Width, scaled.Height);
        camera._spriteBatch.Draw(camera._frameBuffer, destination, source, Color.White);
        return true;
    }

    public static Rectangle GetScaledArea(CaptureCamera camera, Rectangle area)
    {
        var captureSelection = camera._activeSettings.Area;
        var selectionSize = captureSelection.Size() * 16f;
        var captureScale = float.Min(1f, CaptureCamera.MAX_IMAGE_SIZE / float.Max(selectionSize.X, selectionSize.Y));
        var captureOffset = (area.Location - captureSelection.Location).ToVector2() * (16f * captureScale);
        var captureSize = area.Size() * (16f * captureScale);
        var scaledArea = new Rectangle((int)captureOffset.X, (int)captureOffset.Y, (int)captureSize.X, (int)captureSize.Y);
        var targetBuffer = camera._scaledFrameBuffer;
        if (area.Right == captureSelection.Right)
        {
            scaledArea.Width = int.Min(targetBuffer.Width, camera._outputImageSize.Width - scaledArea.X);
        }

        if (area.Bottom == captureSelection.Bottom)
        {
            scaledArea.Height = int.Min(targetBuffer.Height, camera._outputImageSize.Height - scaledArea.Y);
        }

        return scaledArea;
    }
}
