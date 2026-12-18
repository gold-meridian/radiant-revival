using System.Collections.Generic;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics;

namespace RenderReprise.Common;

partial class TargetChunkManager
{
    public static bool IsChunkedGameplay => pass is not null && capture is null;

    // TODO: Sort of an oversight in pooling, usage can be changed when pooled
    //       so shouldn't factor in but currently does.  Request as
    //       DiscardContents to benefit from existing pooled targets but set to
    //       PreserveContents for actual usage.
    private const RenderTargetUsage request_usage = RenderTargetUsage.DiscardContents;
    private const RenderTargetUsage practical_usage = RenderTargetUsage.PreserveContents;

    private static readonly Dictionary<WorldSceneLayerTarget, RenderTargetLease> composites = [];

    public static RenderTarget2D? CompositeLayer(WorldSceneLayerTarget layer)
    {
        if (pass is null || capture is not null)
        {
            return null;
        }

        if (!composites.TryGetValue(layer, out var lease))
        {
            var margin = Main.offScreenRange * 2;
            var size = pass.Viewport;
            {
                lease = RenderTargetPool.Shared.Rent(Graphics.Device, size.X + margin, size.Y + margin);
                {
                    lease.Target.RenderTargetUsage = practical_usage;
                }
            }
            composites.Add(layer, lease);
        }

        pass.CompositeLayer(layer, lease.Target);
        return lease.Target;
    }

    private static void ReleaseComposites()
    {
        foreach (var lease in composites.Values)
        {
            lease.Target.RenderTargetUsage = request_usage;
            lease.Dispose();
        }

        composites.Clear();
    }
}
