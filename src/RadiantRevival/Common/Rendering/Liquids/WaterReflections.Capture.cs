using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RenderReprise.Common;
using Terraria;
using Terraria.Graphics.Capture;

namespace RadiantRevival.Common.Rendering.Liquids;

partial class WaterReflections
{
    private sealed class ReflectionCapture(CaptureCamera camera) : IDisposable
    {
        private readonly RenderTargetLease ownedWaterMask = RentMask(camera);
        private readonly RenderTargetLease ownedDepthMask = RentMask(camera);
        private readonly RenderTargetLease ownedTypesMask = RentMask(camera);

        private bool onFirstChunk = true;

        public void CollectMasks(Texture2D waterMask, Texture2D depthMask, Texture2D typeMask)
        {
            if (ChunkedWorldRenderer.CurrentChunk is not { } chunk || ChunkedWorldRenderer.CaptureArea is not { } area)
            {
                return;
            }

            var size = camera._activeSettings.Area.Size() * 16f;
            var scale = float.Min(1f, CaptureCamera.MAX_IMAGE_SIZE / float.Max(size.X, size.Y));
            var tile = (area.TopLeft() - camera._activeSettings.Area.TopLeft()) * (16f * scale);
            var position = tile.Floor() + (chunk.Offset + chunk.Source.Location).ToVector2() * scale;
            {
                CopyMask(waterMask, ownedWaterMask.Target, position, chunk.Source, scale);
                CopyMask(depthMask, ownedDepthMask.Target, position, chunk.Source, scale);
                CopyMask(typeMask, ownedTypesMask.Target, position, chunk.Source, scale);
            }

            onFirstChunk = false;
        }

        private void CopyMask(Texture2D source, RenderTarget2D target, Vector2 position, Rectangle bounds, float scale)
        {
            using var scope = target.Scope(clearColor: onFirstChunk ? Color.Transparent : null);

            var sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            {
                sb.Draw(source, position, bounds, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }
            sb.End();
        }

        public void Finish()
        {
            if (onFirstChunk || camera._outputData is not { } pixels)
            {
                return;
            }

            var size = camera._outputImageSize;

            using (var screen = RenderTargetPool.Shared.Rent(Graphics.Device, size.Width, size.Height))
            using (var result = RenderTargetPool.Shared.Rent(Graphics.Device, size.Width, size.Height))
            {
                screen.Target.SetData(pixels);
                DrawReflections(
                    screen.Target,
                    result.Target,
                    ownedWaterMask.Target,
                    ownedDepthMask.Target,
                    ownedTypesMask.Target,
                    camera._activeSettings.Area.TopLeft() * 16f,
                    Vector2.One,
                    snapshot: true
                );
                result.Target.GetData(pixels);
            }
        }

        public void Dispose()
        {
            ownedTypesMask.Dispose();
            ownedDepthMask.Dispose();
            ownedWaterMask.Dispose();
        }

        private static RenderTargetLease RentMask(CaptureCamera camera)
        {
            var size = camera._outputImageSize;
            return RenderTargetPool.Shared.Rent(Graphics.Device, size.Width, size.Height, RenderTargetDescriptor.DefaultPreserveContents);
        }
    }

    private static ReflectionCapture? capture;

    [OnLoad]
    private static void ApplyCaptureHooks()
    {
        On_CaptureCamera.FinishCapture += (orig, self) =>
        {
            using var pending = capture;
            capture = null;
            pending?.Finish();

            orig(self);
        };

        On_CaptureCamera.Dispose += (orig, self) =>
        {
            capture?.Dispose();
            capture = null;

            orig(self);
        };
    }
}
