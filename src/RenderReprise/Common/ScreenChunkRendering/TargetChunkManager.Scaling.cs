using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using Terraria.Graphics.Capture;

namespace RenderReprise.Common;

partial class TargetChunkManager
{
    // DrawTick ScaledArea can stop short of the last tile needed to fill the
    // last column or row of a captured image so we need to scale it ourselves.
    private static void DrawTick_ScaleCapture(ILContext il)
    {
        var c = new ILCursor(il);

        var chunkIndex = VariableIndex.Invalid;
        c.GotoNext(
            x => x.MatchLdloc(out chunkIndex),
            x => x.MatchLdfld<CaptureCamera.CaptureChunk>(nameof(CaptureCamera.CaptureChunk.ScaledArea))
        );

        c.GotoPrev(x => x.MatchCallvirt<SpriteBatch>(nameof(SpriteBatch.Draw)));
        c.Remove(); // TODO: lazy remove
        c.EmitLdarg0();
        c.EmitLdloca((int)chunkIndex);
        c.EmitDelegate(ScaleCapture);
    }

    private static void ScaleCapture(
        SpriteBatch sb,
        Texture2D texture,
        Rectangle destination,
        Color color,
        CaptureCamera camera,
        ref CaptureCamera.CaptureChunk chunk
    )
    {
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

        chunk = new CaptureCamera.CaptureChunk(area, scaled);

        var source = new Rectangle(0, 0, area.Width * 16, area.Height * 16);
        destination.Width = scaled.Width;
        destination.Height = scaled.Height;
        {
            sb.Draw(texture, destination, source, color);
        }
    }
}
