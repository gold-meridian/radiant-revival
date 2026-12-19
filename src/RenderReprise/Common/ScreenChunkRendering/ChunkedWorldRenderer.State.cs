using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Terraria;

namespace RenderReprise.Common;

partial class ChunkedWorldRenderer
{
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

    private sealed class SavedState
    {
        private readonly List<(Action Save, Action Restore, Action Release)> entries = [];
        private int saved;

        public void Register<T>(Func<T> save, Action<T> restore, Action<T>? release)
        {
            var value = default(T)!;
            entries.Add((() => value = save(), () => restore(value), Release));
            return;

            void Release()
            {
                var snapshot = value;
                value = default(T)!;
                release?.Invoke(snapshot);
            }
        }

        public void Save()
        {
            for (; saved < entries.Count; saved++)
            {
                entries[saved].Save();
            }
        }

        public void Restore()
        {
            for (var i = saved - 1; i >= 0; i--)
            {
                entries[i].Restore();
            }
        }

        public void Finish(bool restore)
        {
            var ex = default(Exception);
            while (saved > 0)
            {
                var entry = entries[--saved];
                if (restore)
                {
                    Run(entry.Restore);
                }

                Run(entry.Release);
            }

            if (ex is not null)
            {
                ExceptionDispatchInfo.Throw(ex);
            }

            return;

            void Run(Action action)
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    ex ??= e;
                }
            }
        }
    }

    private static readonly SavedState animation_state = new();
    private static readonly SavedState capture_state = new();

    public static void RegisterAnimationState<T>(
        Func<T> save,
        Action<T> restore,
        Action<T>? release = null
    )
    {
        animation_state.Register(save, restore, release);
    }

    public static void RegisterCaptureState<T>(
        Func<T> save,
        Action<T> restore,
        Action<T>? release = null
    )
    {
        capture_state.Register(save, restore, release);
    }
}
