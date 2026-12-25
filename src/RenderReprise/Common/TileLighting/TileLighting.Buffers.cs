using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RenderReprise.Core;
using Terraria;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.ModLoader;

namespace RenderReprise.Common;

partial class TileLighting
{
    private sealed class Buffers : IStatic<Buffers>
    {
        private readonly struct SavedTextureSlot(int index)
        {
            private readonly Texture? texture = Graphics.Device.Textures[index];
            private readonly SamplerState sampler = Graphics.Device.SamplerStates[index];

            public void Restore()
            {
                Graphics.Device.Textures[index] = texture is { IsDisposed: false } ? texture : null;
                Graphics.Device.SamplerStates[index] = sampler;
            }
        }

        private readonly struct SavedRenderState() : IDisposable
        {
            public readonly Viewport Viewport = Graphics.Device.Viewport;
            public readonly Rectangle ScissorRectangle = Graphics.Device.ScissorRectangle;

            private readonly SavedTextureSlot slot1 = new(1);
            private readonly SavedTextureSlot slot2 = new(2);
            private readonly SavedTextureSlot slot3 = new(3);

            public void Dispose()
            {
                slot1.Restore();
                slot2.Restore();
                slot3.Restore();
                Main.tileBatch._spriteBatch.PrepRenderState();
                Graphics.Device.Viewport = Viewport;
                Graphics.Device.ScissorRectangle = ScissorRectangle;
            }
        }

        public static bool LoadOnMainThread => true;

        public required WrapperShaderData<Assets.TileMaterials.Parameters> TileMaterials { get; init; }

        public TileLayerCapture Capture { get; } = new();

        private readonly RenderTargetBinding[] materialTargets = new RenderTargetBinding[4];
        private SpriteBatch? spriteBatch;

        public static Buffers LoadData(Mod mod)
        {
            var data = new Buffers
            {
                TileMaterials = Assets.TileMaterials.CreateDraw(),
            };

            Main.OnRenderTargetsReleased += data.ReleaseMaterialTargets;
            return data;
        }

        public static void UnloadData(Buffers data)
        {
            Main.OnRenderTargetsReleased -= data.ReleaseMaterialTargets;
            data.ReleaseMaterialTargets();
        }

        public void RenderLayer(On_TileDrawingBase.orig_RestartLayeredBatch restartLayeredBatch, bool includeDeferredSprites)
        {
            using var savedState = new SavedRenderState();

            if (Capture.PrepareShader is { } prepareShader)
            {
                Main.tileBatch._spriteBatch.PrepRenderState();

                if (prepareShader(Capture.Layer) is { } shader)
                {
                    FlushSprites(restartLayeredBatch, shader, includeDeferredSprites);
                }
                else
                {
                    restartLayeredBatch(Capture.BlockRenderer);
                }

                return;
            }

            var device = Graphics.Device;
            var layerTarget = (RenderTarget2D)Capture.Layer.Texture;
            var width = layerTarget.Width;
            var height = layerTarget.Height;
            {
                EnsureMaterialTargets(device, width, height);
                {
                    Debug.Assert(spriteBatch is not null);
                }
            }

            var scene = new TileLightingScene(
                Capture.Layer,
                Capture.Solid,
                Original: GetMaterialTarget(0),
                Albedo: GetMaterialTarget(1),
                Independent: GetMaterialTarget(2),
                Emission: GetMaterialTarget(3)
            )
            {
                IsWall = Capture.IsWall,
            };

            try
            {
                TileMaterials.Parameters.MatrixTransform = Matrix.CreateOrthographicOffCenter(0, width, height, 0, 0, 1);
                TileMaterials.Apply();

                device.SetRenderTargets(materialTargets);
                spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, null, null, TileMaterials.Shader);
                {
                    spriteBatch.Draw(layerTarget, Vector2.Zero, Color.White);
                }
                spriteBatch.End();

                Main.tileBatch._spriteBatch.PrepRenderState();
                TileMaterials.Apply(); // Keep applied on purpose
                device.Viewport = savedState.Viewport;
                device.ScissorRectangle = savedState.ScissorRectangle;
                {
                    FlushSprites(restartLayeredBatch, TileMaterials.Shader, includeDeferredSprites);
                }
            }
            finally
            {
                device.SetRenderTarget(layerTarget);
            }

            var lightingEffect = default(Effect);
            try
            {
                Capture.Render(in scene, ref lightingEffect);
            }
            finally
            {
                if (!IsTargetBound(Capture.Layer))
                {
                    device.SetRenderTarget(layerTarget);
                }

                spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, null, null, lightingEffect);
                {
                    spriteBatch.Draw(lightingEffect is null ? scene.Original : scene.Albedo, Vector2.Zero, Color.White);
                }
                spriteBatch.End();
            }
        }

        private void FlushSprites(On_TileDrawingBase.orig_RestartLayeredBatch restartLayeredBatch, Effect shader, bool includeDeferredSprites)
        {
            Capture.IsWritingMaterialCodes = true;
            try
            {
                restartLayeredBatch(Capture.BlockRenderer);

                if (includeDeferredSprites)
                {
                    Capture.DeferredSprites.FlushWithLayer(Main.spriteBatch, shader);
                }
            }
            finally
            {
                Capture.IsWritingMaterialCodes = false;
            }
        }

        private Texture2D GetMaterialTarget(int index)
        {
            return (Texture2D)materialTargets[index].RenderTarget;
        }

        private void EnsureMaterialTargets(GraphicsDevice device, int width, int height)
        {
            if (spriteBatch is not null
             && materialTargets[0].RenderTarget is RenderTarget2D originalTarget
             && materialTargets[^1].RenderTarget is not null
             && !originalTarget.IsDisposed && originalTarget.Width == width && originalTarget.Height == height)
            {
                return;
            }

            ReleaseMaterialTargets();
            spriteBatch = new SpriteBatch(device);
            for (var i = 0; i < materialTargets.Length; i++)
            {
                materialTargets[i] = new RenderTarget2D(device, width, height);
            }
        }

        private void ReleaseMaterialTargets()
        {
            spriteBatch?.Dispose();
            spriteBatch = null;

            foreach (var binding in materialTargets)
            {
                binding.RenderTarget?.Dispose();
            }

            Array.Clear(materialTargets);
        }
    }
}
