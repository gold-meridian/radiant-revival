using System;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonoMod.Cil;
using Terraria;
using Terraria.ModLoader;

namespace RenderReprise.Common;

partial class LightingEngine
{
    private sealed class Buffers : IStatic<Buffers>
    {
        public static bool LoadOnMainThread => true;

        public RenderTargetLease? TileSpaceBuffer { get; set; }

        public RenderTargetLease? ScreenSpaceBuffer { get; set; }

        public RenderTargetLease GetTileSpaceBuffer()
        {
            return TileSpaceBuffer ??= ScreenspaceTargetProvider.Shared.Create(Graphics.Device, GetBufferSize);

            static (int, int) GetBufferSize(int width, int height)
            {
                return (
                    (int)Math.Ceiling(width / 16f) + BufferOffscreenTileRange * 2,
                    (int)Math.Ceiling(height / 16f) + BufferOffscreenTileRange * 2
                );
            }
        }

        public static Buffers LoadData(Mod mod)
        {
            return new Buffers();
        }

        public static void UnloadData(Buffers data)
        {
            data.TileSpaceBuffer?.Dispose();
            data.ScreenSpaceBuffer?.Dispose();
        }
    }

    /// <summary>
    ///     The number of additional tiles to include offscreen on each side of
    ///     the 2-dimensional <see cref="TileSpaceBuffer"/>.
    ///     <br />
    ///     This is to help with rendering of partially-offscreen entities.
    /// </summary>
    public static int BufferOffscreenTileRange => 1 + ChunkedWorldRenderer.MaxViewPadding / 16;

    /// <summary>
    ///     The light map buffer in tile-space.  This is the canonical buffer,
    ///     where each tile corresponds to a single pixel in a 2-dimensional
    ///     grid.
    /// </summary>
    public static RenderTargetLease TileSpaceBuffer
    {
        get
        {
            if (Buffers.Instance.TileSpaceBuffer is { } buffer)
            {
                return buffer;
            }

            buffer = Buffers.Instance.GetTileSpaceBuffer();

            if (!Main.gameMenu)
            {
                PopulateTileSpaceBuffer();
            }

            return buffer;
        }
    }

    private static RenderTargetLease ScreenSpaceBuffer => Buffers.Instance.ScreenSpaceBuffer ??= ScreenspaceTargetProvider.Shared.Create(Graphics.Device);

    private static Color[] colorBuffer = [];
    private static bool debugLightMap;

    [OnLoad]
    private static void ApplyBufferHooks()
    {
        // This target is selected because it's right after lighting updates and
        // before anything else is drawn.  We need to be rather early since the
        // light map is sampled for early rendering operations such as
        // background rendering.
        IL_Main.DoDraw += il =>
        {
            var c = new ILCursor(il);

            c.GotoNext(x => x.MatchStsfld<Main>(nameof(Main.onlyDrawFancyUI)));
            c.GotoNext(MoveType.After, x => x.MatchCall<Lighting>(nameof(Lighting.LightTiles)));
            c.EmitStaticDelegateUnsafe(
                static () =>
                {
                    if (Buffers.Instance.TileSpaceBuffer is not null || debugLightMap)
                    {
                        PopulateTileSpaceBuffer();
                    }

                    if (debugLightMap)
                    {
                        TransferBuffers();
                    }
                }
            );
        };

        On_Main.DoDraw_Tiles_Solid += (orig, self) =>
        {
            orig(self);
            DebugDrawLightmap(Main.spriteBatch);
        };
    }
    
    /// <summary>
    ///     Creates a transformation that maps screen pixels to UV coordinates
    ///     in the padded, unscaled tile buffer.
    /// </summary>
    /// <returns>
    ///     Multiply by XY, then add ZW.
    /// </returns>
    public static Vector4 GetTileSpaceTransform(Vector2? drawOffset = null, float? drawZoom = null, bool? flipScreen = null)
    {
        var view = Main.GameViewMatrix;
        var scale = drawZoom is { } zoom ? new Vector2(zoom) : Vector2.One / view.RenderZoom;
        var translation = drawZoom.HasValue ? Main.ScreenSize.ToVector2() * (Vector2.One - scale) * 0.5f : view.Translation;
        if (flipScreen ?? view.Effects.HasFlag(SpriteEffects.FlipVertically))
        {
            scale.Y = -scale.Y;
            translation.Y = Main.screenHeight - translation.Y;
        }

        var position = Main.screenPosition;
        var offset = drawOffset ?? position - (position / 16f).Floor() * 16f;
        var size = TileSpaceBuffer.Target.Size() * 16f;
        var origin = (translation + offset + new Vector2(BufferOffscreenTileRange * 16)) / size;
        return new Vector4(scale / size, origin.X, origin.Y);
    }

    public static Vector4 GetScaledTileSpaceTransform()
    {
        var position = Main.Camera.ScaledPosition * Main.GameViewMatrix.RenderZoom / 16f;
        var size = TileSpaceBuffer.Target.Size();
        var offset = (position - position.Floor() + new Vector2(BufferOffscreenTileRange)) / size;
        return new Vector4(Vector2.One / (size * 16f), offset.X, offset.Y);
    }

    public static unsafe void PopulateTileSpaceBuffer(bool scaleToView = false)
    {
        var lightingBuffer = Buffers.Instance.GetTileSpaceBuffer().Target;

        var bufferSize = lightingBuffer.Width * lightingBuffer.Height;
        if (colorBuffer.Length < bufferSize)
        {
            Array.Resize(ref colorBuffer, bufferSize);
        }

        var step = scaleToView ? Vector2.One / Main.GameViewMatrix.RenderZoom : Vector2.One;
        var origin = scaleToView
            ? ((Main.Camera.ScaledPosition * Main.GameViewMatrix.RenderZoom / 16f).Floor() + new Vector2(0.5f)) * step
            : (Main.screenPosition / 16f).Floor();
        {
            origin -= step * BufferOffscreenTileRange;
        }
        if (TryGetCurrentEngine(out var engine))
        {
            var export = engine.GetExport();
            Parallel.For(
                0,
                lightingBuffer.Width,
                x =>
                {
                    var tileX = (int)(origin.X + x * step.X);

                    for (var y = 0; y < lightingBuffer.Height; y++)
                    {
                        var tileY = (int)(origin.Y + y * step.Y);

                        var color = export.GetColor(tileX, tileY);
                        colorBuffer[y * lightingBuffer.Width + x] = new Color(color);
                    }
                }
            );
        }
        else
        {
            var oldBrightness = Lighting.GlobalBrightness;
            Lighting.GlobalBrightness = 1f;
            try
            {
                Parallel.For(
                    0,
                    lightingBuffer.Width,
                    x =>
                    {
                        var tileX = (int)(origin.X + x * step.X);

                        for (var y = 0; y < lightingBuffer.Height; y++)
                        {
                            var tileY = (int)(origin.Y + y * step.Y);

                            colorBuffer[y * lightingBuffer.Width + x] = Lighting.GetColor(tileX, tileY);
                        }
                    }
                );
            }
            finally
            {
                Lighting.GlobalBrightness = oldBrightness;
            }
        }

        fixed (Color* pColorBuffer = &colorBuffer[0])
        {
            lightingBuffer.SetDataPointerEXT(0, null, (nint)pColorBuffer, bufferSize * 4);
        }
    }

    private static void TransferBuffers()
    {
        var sb = Main.spriteBatch;
        using (sb.Scope())
        using (ScreenSpaceBuffer.Scope())
        {
            sb.Begin(
                SpriteSortMode.Immediate,
                BlendState.AlphaBlend,
                SamplerState.PointClamp,
                DepthStencilState.None,
                RasterizerState.CullNone,
                null,
                Main.GameViewMatrix.TransformationMatrix
            );

            var offset = Main.screenPosition - (Main.screenPosition / 16f).Floor() * 16f;
            sb.Draw(
                TileSpaceBuffer.Target,
                new Vector2(-BufferOffscreenTileRange * 16) - offset,
                null,
                Color.White,
                0,
                Vector2.Zero,
                16,
                SpriteEffects.None,
                0
            );

            sb.End();
        }
    }

    [ModSystemHooks.PostUpdateInput]
    private static void UpdateDebugInputs()
    {
        const Keys light_map_key = Keys.F6;

        if (Main.keyState.IsKeyDown(light_map_key) && !Main.oldKeyState.IsKeyDown(light_map_key))
        {
            debugLightMap = !debugLightMap;
            Main.NewText($"Light Map ({light_map_key}): " + (debugLightMap ? "Shown" : "Hidden"), debugLightMap ? Color.Green : Color.Red);
        }
    }

    private static void DebugDrawLightmap(SpriteBatch sb)
    {
        if (!debugLightMap)
        {
            return;
        }

        using (sb.Scope())
        {
            sb.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                SamplerState.PointClamp,
                DepthStencilState.None,
                RasterizerState.CullNone
            );

            sb.Draw(ScreenSpaceBuffer.Target, Vector2.Zero, Color.White);

            sb.End();
        }
    }
}
