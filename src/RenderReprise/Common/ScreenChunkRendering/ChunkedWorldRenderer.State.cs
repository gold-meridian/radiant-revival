using System;
using System.Buffers;
using Terraria;

namespace RenderReprise.Common;

partial class ChunkedWorldRenderer
{
    // TODO: Enable mods to record data to the "animation" state as well, maybe?

    // Record animation state to avoid mutations until the final frame.  We try
    // our best to not make changes but this is convenient, too.
    private readonly struct AnimationState : IDisposable
    {
        private readonly int magmaFrame = Main.magmaBGFrame;
        private readonly int magmaCounter = Main.magmaBGFrameCounter;
        private readonly float essenceScale = Main.essScale;
        private readonly int essenceDirection = Main.essDir;
        private readonly bool drawBackGore = Main.drawBackGore;
        private readonly int undergroundBackground = Main.undergroundBackground;
        private readonly int previousUndergroundBackground = Main.oldUndergroundBackground;
        private readonly float backgroundTransition = Main.ugBackTransition;
        private readonly int liquidCount = Main.liquidAlpha.Length;
        private readonly float[] liquidAlpha;

        public AnimationState()
        {
            liquidAlpha = ArrayPool<float>.Shared.Rent(liquidCount);
            {
                Main.liquidAlpha.CopyTo(liquidAlpha, 0);
            }
        }

        public void Restore()
        {
            Main.magmaBGFrame = magmaFrame;
            Main.magmaBGFrameCounter = magmaCounter;
            Main.essScale = essenceScale;
            Main.essDir = essenceDirection;
            Main.drawBackGore = drawBackGore;
            Main.undergroundBackground = undergroundBackground;
            Main.oldUndergroundBackground = previousUndergroundBackground;
            Main.ugBackTransition = backgroundTransition;

            var count = int.Min(liquidCount, Main.liquidAlpha.Length);
            {
                liquidAlpha.AsSpan(0, count).CopyTo(Main.liquidAlpha);
            }
        }

        public void Dispose()
        {
            ArrayPool<float>.Shared.Return(liquidAlpha);
        }
    }
}
