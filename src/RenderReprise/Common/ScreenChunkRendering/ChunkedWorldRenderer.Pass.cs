using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameInput;
using Terraria.Graphics;
using Terraria.Testing;

namespace RenderReprise.Common;

partial class ChunkedWorldRenderer
{
    private sealed partial class WorldPass(CameraCapture? camera, ChunkGrid grid) : IDisposable
    {
        public bool HasLighting { get; private set; }

        public Vector2 MouseScale => Vector2.One / renderZoom;

        public Vector2 MouseOffset
        {
            get
            {
                var delta = screenPosition - Main.screenPosition;
                if (gameViewMatrix.Effects.HasFlag(SpriteEffects.FlipVertically))
                {
                    delta.Y = -delta.Y;
                }

                return delta + Viewport.ToVector2() * 0.5f * (Vector2.One - Vector2.One / renderZoom);
            }
        }

        public Vector2 Anchor => camera?.Anchor ?? screenPosition;

        public Point Viewport => grid.Viewport;

        public bool ShowOverlayMap => mapStyle == 2;

        public WorldChunk? CurrentChunk =>
            chunk.Source.IsEmpty
                ? null
                : new WorldChunk(chunkIndex, grid.Count, origin, grid.Size, chunk.Offset, chunk.Source, renderZoom);

        public bool IsLastChunk => chunkIndex == grid.Count - 1;

        private readonly Vector2 screenPosition = Main.screenPosition;
        private readonly SpriteViewMatrix gameViewMatrix = Main.GameViewMatrix;
        private readonly float gameZoomTarget = Main.GameZoomTarget;
        private readonly Vector2 renderZoom = Main.GameViewMatrix.RenderZoom;
        private readonly Vector2 translation = Main.GameViewMatrix.Translation;
        private readonly Vector2 origin = camera?.Origin ?? Main.Camera.ScaledPosition;

        private readonly SpriteViewMatrix chunkView = GetChunkView();
        private readonly RenderTargetLease scratch = RenderTargetPool.Shared.Rent(Graphics.Device, grid.Viewport.X, grid.Viewport.Y);
        private readonly int mapStyle = Main.mapStyle;
        private readonly bool alreadyDrawn = WorldUpdateStepper.DrawnThisUpdate;

        private int chunkIndex;
        private ChunkGrid.Chunk chunk;
        private ChunkTargetScope? scratchScope;

        public void BeginChunk()
        {
            if (chunkIndex == 0)
            {
                animation_state.Save();
                camera?.SaveBackground();
                PrepareLighting();
                HasLighting = true;

                Main.instance.ApplyPendingBackgroundTargetSwap();
                if (camera is null)
                {
                    TrimGameplayLayers(grid.Count);
                }
            }
            else
            {
                animation_state.Restore();
            }

            WorldUpdateStepper.DrawnThisUpdate = alreadyDrawn || chunkIndex > 0 || camera is not null;

            chunk = grid[chunkIndex];
            Main.screenPosition = origin + chunk.Offset.ToVector2();
            Main.GameViewMatrix = chunkView;
            Main.GameZoomTarget = 1f;
            Main.mapStyle = 0;
            PlayerInput.SetZoom_World();

            if (camera is null)
            {
                SelectChunkLayers();
                scratchScope = new ChunkTargetScope(scratch.Target);
            }

            RenderChunkLayers();

            if (camera is not null)
            {
                camera.BeginChunk(chunk.Offset);
            }
            else
            {
                Graphics.Device.Clear(Color.Transparent);
            }
        }

        public bool EndChunk()
        {
            if (camera is not null)
            {
                camera.EndChunk(scratch.Target, chunk);
            }
            else
            {
                OnChunkRendered?.Invoke();
                scratchScope?.Dispose();
                scratchScope = null;

                DrawChunk(scratch.Target, BlendState.AlphaBlend);
            }

            return ++chunkIndex < grid.Count;
        }

        public void DrawChunk(Texture2D texture, BlendState blend)
        {
            var source = chunk.Source;
            var location = chunk.Destination;
            if (gameViewMatrix.Effects.HasFlag(SpriteEffects.FlipVertically))
            {
                source.Y = Viewport.Y - source.Bottom;
                location.Y = Viewport.Y - 2f * translation.Y - location.Y - source.Height;
            }

            var sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, blend, PresentationSampler, DepthStencilState.None, RasterizerState.CullNone);
            {
                sb.Draw(texture, location * renderZoom, source, Color.White, 0f, Vector2.Zero, renderZoom, SpriteEffects.None, 0f);
            }
            sb.End();
        }

        public void Dispose()
        {
            try
            {
                scratchScope?.Dispose();
                RestoreLayers();
            }
            finally
            {
                vanillaLayersDirty = true;
                scratch.Dispose();

                Main.mapStyle = mapStyle;
                Main.screenPosition = screenPosition;
                Main.GameViewMatrix = gameViewMatrix;
                Main.GameZoomTarget = gameZoomTarget;
                PlayerInput.SetZoom_Unscaled();
                PlayerInput.SetZoom_MouseInWorld();
                WorldUpdateStepper.DrawnThisUpdate = alreadyDrawn;

                animation_state.Finish(restore: camera is not null || chunkIndex < grid.Count);
            }
        }
    }

    private static SpriteViewMatrix? cachedChunkView;

    private static SpriteViewMatrix GetChunkView()
    {
        var view = cachedChunkView ??= new SpriteViewMatrix(Graphics.Device);
        {
            view.ClearViewportOverride();
            view.Zoom = Vector2.One;
            view.Effects = Main.GameViewMatrix.Effects;
        }
        return view;
    }
}
