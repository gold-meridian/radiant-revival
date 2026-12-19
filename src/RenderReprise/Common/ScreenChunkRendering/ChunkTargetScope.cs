using System;
using Microsoft.Xna.Framework.Graphics;

namespace RenderReprise.Common;

// TODO: semi-optmized mostly for allocations, would be nice for RtScope to
//       benefit from a non-allocating single-target case too later

internal readonly struct ChunkTargetScope : IDisposable
{
    private readonly RenderTarget2D? previous;
    private readonly RenderTargetScope fallback;

    public ChunkTargetScope(RenderTarget2D target)
    {
        var device = Graphics.Device;
        if (device.renderTargetCount == 1 && device.renderTargetBindings[0].RenderTarget is RenderTarget2D current)
        {
            previous = current;
            device.SetRenderTarget(target);
        }
        else
        {
            fallback = target.Scope();
        }
    }

    public void Dispose()
    {
        if (previous is null)
        {
            fallback.Dispose();
            return;
        }

        var oldRenderTargetUsage = previous.RenderTargetUsage;
        try
        {
            previous.RenderTargetUsage = RenderTargetUsage.PreserveContents;
            Graphics.Device.SetRenderTarget(previous);
        }
        finally
        {
            previous.RenderTargetUsage = oldRenderTargetUsage;
        }
    }
}
