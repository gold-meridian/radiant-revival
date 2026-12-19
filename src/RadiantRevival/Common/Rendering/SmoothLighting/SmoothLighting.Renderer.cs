using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RadiantRevival.Core;
using RenderReprise.Common;
using Terraria;
using Terraria.ModLoader;

namespace RadiantRevival.Common;

/// <summary>
///     Scoped override to apply a smooth lighting shader to some known
///     rendering paths.
/// </summary>
public static class SmoothLightingRenderer
{
    private sealed class Data : IStatic<Data>
    {
        public required WrapperShaderData<Assets.SmoothLighting.VanillaSmoothLightingSampler.Parameters> EntityLightingShader { get; init; }

        public required RenderTargetLease LightMap { get; init; }

        public static Data LoadData(Mod mod)
        {
            return Main.RunOnMainThread(
                () => new Data
                {
                    LightMap = LightingEngine.TileSpaceBuffer,
                    EntityLightingShader = Assets.SmoothLighting.VanillaSmoothLightingSampler.CreateSmoothLightingShader(),
                }
            ).GetAwaiter().GetResult();
        }

        public static void UnloadData(Data data) { }
    }

    private sealed record ApplicationState(
        Vector2 DrawOffset,
        float DrawZoom,
        bool FlipScreen,
        Texture[] Targets
    );

    private sealed class ApplicationScope : IDisposable
    {
        public ApplicationScope(Vector2 drawOffset, float drawZoom, bool flipScreen)
        {
            var targets = GetNonNullTextures(Graphics.Device.GetRenderTargets()).ToArray();
            var state = new ApplicationState(drawOffset, drawZoom, flipScreen, targets);
            currently_applied.Push(state);
        }

        public void Dispose()
        {
            currently_applied.Pop();
        }
    }

    private static readonly Stack<ApplicationState> currently_applied = [];

    public static bool IsCurrentlyApplied => currently_applied.Count > 0;

    public static IDisposable BeginScope(Vector2? drawOffset = null, float? drawZoom = null, bool? flipScreen = null)
    {
        var screenPosition = Main.screenPosition;
        drawOffset ??= new Vector2(screenPosition.X % 16, screenPosition.Y % 16);

        drawZoom ??= 1f / Main.GameZoomTarget;

        flipScreen ??= Main.BackgroundViewMatrix.Effects.HasFlag(SpriteEffects.FlipVertically);

        return new ApplicationScope(drawOffset.Value, drawZoom.Value, flipScreen.Value);
    }

#pragma warning disable CA2255
    [ModuleInitializer]
    public static void ApplyHooks()
    {
        MonoModHooks.Add(
            typeof(SpriteBatch).GetMethod(nameof(SpriteBatch.PrepRenderState), BindingFlags.NonPublic | BindingFlags.Instance),
            PrepRenderState_InterceptEffect
        );
    }
#pragma warning restore CA2255

    // TODO: Maybe check if == Main.spriteBatch
    private static void PrepRenderState_InterceptEffect(Action<SpriteBatch> orig, SpriteBatch self)
    {
        // PrepRenderState is called in the SpriteBatch constructor in
        // ImmediateMode and shortly before rendering during a flush in any
        // other mode.  Both cases guarantee we can set customEffect before it's
        // used, which is what we need.
        // I tried hooking SpriteBatch::.ctor, but it seemingly wouldn't
        // apply -- possibly due to inlining -- and the constructors are used
        // everywhere (so I can't selectively re-JIT affected methods).

        if (ShouldInterceptEffect(self, out var state))
        {
            var effect = Data.Instance.EntityLightingShader;
            {
                effect.Parameters.OffscreenTiles = LightingEngine.BufferOffscreenTileRange;
                effect.Parameters.GlobalBrightness = Lighting.GlobalBrightness;
                effect.Parameters.DrawOffset = state.DrawOffset;
                effect.Parameters.DrawZoom = state.DrawZoom;
                effect.Parameters.DrawFlipped = state.FlipScreen;
                effect.Parameters.LightMap = new HlslSampler2D
                {
                    Sampler = SamplerState.LinearClamp,
                    Texture = Data.Instance.LightMap.Target,
                };

                effect.Apply();
            }
            self.customEffect = effect.Shader;
        }

        orig(self);
    }

    private static bool ShouldInterceptEffect(SpriteBatch sb, [NotNullWhen(returnValue: true)] out ApplicationState? state)
    {
        state = null;

        if (!IsCurrentlyApplied)
        {
            return false;
        }

        if (sb != Main.spriteBatch)
        {
            return false;
        }

        if (sb.customEffect is not null)
        {
            return false;
        }

        // TODO: Do we want to keep this?
        if (sb.blendState != BlendState.AlphaBlend)
        {
            return false;
        }

        // Shouldn't be possible.
        if (!currently_applied.TryPeek(out state))
        {
            return false;
        }

        var targets = GetNonNullTextures(Graphics.Device.renderTargetBindings).ToArray();
        if (!targets.SequenceEqual(state.Targets))
        {
            return false;
        }

        return true;
    }

    private static IEnumerable<Texture> GetNonNullTextures(RenderTargetBinding[] bindings)
    {
        return bindings.Where(x => x.RenderTarget is not null)
                       .Select(x => x.RenderTarget);
    }
}
