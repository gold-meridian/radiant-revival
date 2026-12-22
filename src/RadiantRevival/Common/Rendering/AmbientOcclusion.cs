using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RadiantRevival.Core;
using Terraria;
using Terraria.Graphics;
using Terraria.ModLoader;

namespace RadiantRevival.Common;

// TODO: Config

public static class AmbientOcclusion
{
    private sealed class Data : IStatic<Data>
    {
        public required WrapperShaderData<Assets.SmoothLighting.TileBlur.Parameters> HorizontalShader { get; init; }

        public required WrapperShaderData<Assets.SmoothLighting.TileBlur.Parameters> VerticalShader { get; init; }

        public required WrapperShaderData<Assets.SmoothLighting.AmbientOcclusionSampler.Parameters> MaskShader { get; init; }

        public required RenderTargetLease BlurTarget { get; init; }

        public required RenderTargetLease BlurTargetSwap { get; init; }

        public static Data LoadData(Mod mod)
        {
            return Main.RunOnMainThread(
                () => new Data
                {
                    HorizontalShader = Assets.SmoothLighting.TileBlur.CreateHorizontalShader(),
                    VerticalShader = Assets.SmoothLighting.TileBlur.CreateVerticalShader(),
                    MaskShader = Assets.SmoothLighting.AmbientOcclusionSampler.CreateMaskShader(),
                    BlurTarget = ScreenspaceTargetProvider.Shared.Create(Graphics.Device, GetBlurTargetSize, RenderTargetDescriptor.Default with { Format = SurfaceFormat.Alpha8 }),
                    BlurTargetSwap = ScreenspaceTargetProvider.Shared.Create(Graphics.Device, GetBlurTargetSize, RenderTargetDescriptor.Default with { Format = SurfaceFormat.Alpha8 }),
                }
            ).GetAwaiter().GetResult();

            static (int w, int h) GetBlurTargetSize(int width, int height, int targetWidth, int targetHeight)
            {
                return (targetWidth / 2, targetHeight / 2);
            }
        }

        public static void UnloadData(Data data)
        {
            Main.RunOnMainThread(
                () =>
                {
                    data.BlurTarget.Dispose();
                    data.BlurTargetSwap.Dispose();
                }
            );
        }
    }

    public sealed class WallRenderer : IVanillaPipelineStep
    {
        public List<WorldSceneLayerTarget> Inputs => [Main.wallTarget];

        public List<WorldSceneLayerTarget> Apply(in VanillaTargetRendererContext ctx)
        {
            var position = Main.tileTarget.Position;

            // Align half-resolution grid to even world pixels.
            var offset = new Vector2(-((int)position.X & 1), -((int)position.Y & 1)) * 0.5f;
            BlurTiles(offset);

            RenderToWallTarget(ctx.WorldSceneTargetSwap, offset);
            return [Main.wallTarget];
        }
    }

    private static RenderTargetLease BlurTarget => Data.Instance.BlurTarget;

    private static RenderTargetLease BlurTargetSwap => Data.Instance.BlurTargetSwap;

    private static void BlurTiles(Vector2 offset)
    {
        var horizShader = Data.Instance.HorizontalShader;
        var vertShader = Data.Instance.VerticalShader;

        var sb = Main.spriteBatch;
        var device = Graphics.Device;

        const int sample_count = 16;

        var blurSize = new Vector2(16f) / Main.tileTarget.Texture.Size();

        using (BlurTargetSwap.Scope(clearColor: Color.Transparent))
        {
            horizShader.Parameters.SampleCount = sample_count;
            horizShader.Parameters.BlurSize = blurSize;

            horizShader.Apply();

            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullCounterClockwise, horizShader.Shader);
            {
                sb.Draw(Main.tileTarget.Texture, offset, null, Color.White, 0, Vector2.Zero, 0.5f, SpriteEffects.None, 0f);
            }
            sb.End();
        }

        using (BlurTarget.Scope(clearColor: Color.Transparent))
        {
            vertShader.Parameters.SampleCount = sample_count;
            vertShader.Parameters.BlurSize = blurSize;

            vertShader.Apply();

            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullCounterClockwise, vertShader.Shader);
            {
                sb.Draw(BlurTargetSwap.Target, device.Viewport.Bounds, Color.White);
            }
            sb.End();
        }
    }

    private static void RenderToWallTarget(RenderTargetLease wallTargetSwap, Vector2 offset)
    {
        var sb = Main.spriteBatch;

        using (wallTargetSwap.Scope(clearColor: Color.Transparent))
        {
            var tileOffset = (Main.wallTarget.Position - Main.tileTarget.Position) * 0.5f + offset;
            var color = Color.Black * 0.36f;
            var maskShader = Data.Instance.MaskShader;
            maskShader.Parameters.OcclusionColor = color.ToVector4();
            maskShader.Parameters.TilePixelOffset = tileOffset;
            maskShader.Parameters.TileTexture = new HlslSampler2D
            {
                Texture = BlurTarget.Target,
                Sampler = SamplerState.LinearClamp,
            };
            maskShader.Apply();

            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullCounterClockwise, maskShader.Shader);
            sb.Draw(Main.wallTarget.Texture, Vector2.Zero, Color.White);
            sb.End();
        }

        using (Main.wallTarget._target.Scope(clearColor: Color.Transparent))
        {
            sb.Begin();
            sb.Draw(wallTargetSwap.Target, Vector2.Zero, Color.White);
            sb.End();
        }
    }
}
