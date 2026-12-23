using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics;

namespace RenderReprise.Common;

partial class TileLighting
{
    private sealed class Buffers : IDisposable
    {
        private RenderTarget2D? scratch;
        private SpriteBatch? sb;

        public void Render(WorldSceneLayerTarget layer)
        {
            var device = Graphics.Device;

            var oldTexture = device.Textures[1];
            var oldSampler = device.SamplerStates[1];
            var oldViewport = device.Viewport;
            var oldScissorRectangle = device.ScissorRectangle;

            try
            {
                var effect = default(Effect);
                {
                    OnSceneReady?.Invoke(layer, layer == Main.tileTarget, ref effect);
                }

                if (effect is null)
                {
                    return;
                }

                var tilesTexture = (RenderTarget2D)layer.Texture;
                if (scratch is null || scratch.IsDisposed || scratch.GraphicsDevice != device || scratch.Bounds != tilesTexture.Bounds)
                {
                    Dispose();
                    scratch = new RenderTarget2D(device, tilesTexture.Width, tilesTexture.Height);
                    sb = new SpriteBatch(device);
                }

                Debug.Assert(sb is not null);

                try
                {
                    device.SetRenderTarget(scratch);
                    sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, null, null, null);
                    {
                        sb.Draw(tilesTexture, Vector2.Zero, Color.White);
                    }
                    sb.End();
                }
                finally
                {
                    device.SetRenderTarget(tilesTexture);
                }

                sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, null, null, effect);
                {
                    sb.Draw(scratch, Vector2.Zero, Color.White);
                }
                sb.End();
            }
            finally
            {
                device.Textures[1] = oldTexture;
                device.SamplerStates[1] = oldSampler;
                Main.tileBatch._spriteBatch.PrepRenderState();
                device.Viewport = oldViewport;
                device.ScissorRectangle = oldScissorRectangle;
            }
        }

        public void Dispose()
        {
            scratch?.Dispose();
            scratch = null;

            sb?.Dispose();
            sb = null;
        }
    }
}
