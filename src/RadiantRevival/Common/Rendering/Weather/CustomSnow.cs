using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RadiantRevival.Core;
using RenderReprise.Common;
using System;
using System.Runtime.InteropServices;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Skies;
using Terraria.Graphics.Effects;
using Terraria.ModLoader;
using BitOperations = System.Numerics.BitOperations;

namespace RadiantRevival.Common;

/// <summary>
///     The system responsible for the creation and
///     management of custom snow weather particles.
/// </summary>
public static class CustomSnow
{
    private sealed class Data : IStatic<Data>
    {
        /// <summary>
        ///     The vertex buffer responsible for all snow particles.
        /// </summary>
        public required DynamicVertexBuffer Vertices
        {
            get;
            init;
        }

        /// <summary>
        ///     The index buffer responsible for all snow particles.
        /// </summary>
        public required IndexBuffer Indices
        {
            get;
            init;
        }

        /// <summary>
        ///     The render target responsible for the containment
        ///     of snowflakes on screen.
        /// </summary>
        public required RenderTargetLease SnowflakeTarget
        {
            get;
            init;
        }

        /// <summary>
        ///     The render target responsible for the containment
        ///     of snowflakes normals on screen.
        /// </summary>
        public required RenderTargetLease SnowflakeNormalTarget
        {
            get;
            init;
        }

        /// <summary>
        ///     The render target responsible for the containment
        ///     of snowflakes position data on screen.
        /// </summary>
        public required RenderTargetLease SnowflakePositionTarget
        {
            get;
            init;
        }

        public static Data LoadData(Mod mod)
        {
            return Main.RunOnMainThread(() =>
            {
                var vertices = new DynamicVertexBuffer(Graphics.Device, Vertex.VERTEX_DECLARATION, MAX_SNOWFLAKES * 4, BufferUsage.None);
                var indices = new IndexBuffer(Graphics.Device, IndexElementSize.ThirtyTwoBits, MAX_SNOWFLAKES * 6, BufferUsage.None);
                var indicesSubmission = new int[MAX_SNOWFLAKES * 6];
                for (var i = 0; i < MAX_SNOWFLAKES; i++)
                {
                    var bufferIndex = i * 6;
                    var vertexIndex = i * 4;
                    indicesSubmission[bufferIndex] = vertexIndex;
                    indicesSubmission[bufferIndex + 1] = vertexIndex + 1;
                    indicesSubmission[bufferIndex + 2] = vertexIndex + 2;
                    indicesSubmission[bufferIndex + 3] = vertexIndex + 2;
                    indicesSubmission[bufferIndex + 4] = vertexIndex + 3;
                    indicesSubmission[bufferIndex + 5] = vertexIndex;
                }
                indices.SetData(indicesSubmission);

                return new Data
                {
                    Vertices = vertices,
                    Indices = indices,
                    SnowflakeTarget = ScreenspaceTargetProvider.Shared.Create(Graphics.Device),
                    SnowflakeNormalTarget = ScreenspaceTargetProvider.Shared.Create(Graphics.Device, RenderTargetDescriptor.Default with
                    {
                        Format = SurfaceFormat.Vector4,
                    }),
                    SnowflakePositionTarget = ScreenspaceTargetProvider.Shared.Create(Graphics.Device, RenderTargetDescriptor.Default with
                    {
                        Format = SurfaceFormat.Vector4,
                    }),
                };
            }).GetAwaiter().GetResult();
        }

        public static void UnloadData(Data data)
        {
            Main.RunOnMainThread(() =>
            {
                data.Vertices.Dispose();
                data.Indices.Dispose();
                data.SnowflakeTarget.Dispose();
                data.SnowflakeNormalTarget.Dispose();
                data.SnowflakePositionTarget.Dispose();
            });
        }
    }

    [Serializable]
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct Vertex(Vector3 position, Color color, Vector4 rotationQuaternion, Vector2 textureCoordinate) : IVertexType
    {
        public Vector3 Position = position;

        public Color Color = color;

        public Vector4 RotationQuaternion = rotationQuaternion;

        public Vector2 TextureCoordinate = textureCoordinate;

        public static readonly VertexDeclaration VERTEX_DECLARATION;

        readonly VertexDeclaration IVertexType.VertexDeclaration => VERTEX_DECLARATION;

        static Vertex()
        {
            VERTEX_DECLARATION = new VertexDeclaration(
                new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
                new VertexElement(12, VertexElementFormat.Color, VertexElementUsage.Color, 0),
                new VertexElement(16, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 0),
                new VertexElement(32, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 1)
            );
        }
    }

    /// <summary>
    ///     How many snowflakes are active this frame.
    /// </summary>
    private static int activeSnowflakeCount;
    private static bool foregroundReady;
    private static bool chunkedForeground;

    /// <summary>
    ///     A consistent CPU-bound cache for the holding
    ///     of vertex data for holding snowflakes.
    /// </summary>
    private static readonly Vertex[] vertex_cache = new Vertex[MAX_SNOWFLAKES * 4];

    /// <summary>
    ///     The internal binary mappings that
    ///     determine whether snowflakes are
    ///     active or not.
    /// </summary>
    private static readonly ulong[] activity_bit_chunks = new ulong[(int)Math.Ceiling((double)MAX_SNOWFLAKES / bits_per_chunk)];

    /// <summary>
    ///     The set of all snow particles maintained.
    /// </summary>
    private static readonly SnowParticle[] snowflake_particles = InitializeParticleArray();

    /// <summary>
    ///     The amount of bits contained within each
    ///     chunk in the <see cref="activity_bit_chunks"/> array.
    /// </summary>
    private const int bits_per_chunk = sizeof(ulong) * 8;

    /// <summary>
    ///     The active view-projection matrix in use by this
    ///     system.
    /// </summary>
    internal static Matrix ActiveViewProjection
    {
        get;
        private set;
    } = Matrix.Identity;

    /// <summary>
    ///     The maximum amount of snowflakes supported
    ///     by this system.
    /// </summary>
    public const int MAX_SNOWFLAKES = 4096;

    // TODO -- Make this configurable by the player.
    /// <summary>
    ///     Whether foreground particles are allowed by this system.
    /// </summary>
    public static bool ForegroundParticlesAllowed => true;

    private static SnowParticle[] InitializeParticleArray()
    {
        var particles = new SnowParticle[MAX_SNOWFLAKES];
        for (var i = 0; i < particles.Length; i++)
            particles[i] = new SnowParticle();

        return particles;
    }

    [OnLoad]
    private static void Load()
    {
        On_Main.DoDraw_WallsTilesNPCs += RenderBackground;
        On_Main.snowing += CreateSnowParticles;

        Main.OnPostDraw += RenderForeground;

        // Camera mode finishes rendering without calling OnPostDraw so do it
        // here.
        On_Main.DrawDust += (orig, self) =>
        {
            orig(self);

            if (ChunkedWorldRenderer.CurrentCapture is not null && ChunkedWorldRenderer.ShouldDrawEntities && activeSnowflakeCount > 0)
            {
                using var scope = Main.spriteBatch.Scope();
                Render(foreground: true);
            }
        };
    }

    [OnUnload]
    private static void Unload()
    {
        Main.OnPostDraw -= RenderForeground;
    }

    private static void RenderForeground(GameTime _)
    {
        var ready = foregroundReady;
        {
            foregroundReady = false;
        }

        if (!ready || Main.gamePaused || Main.mapFullscreen || Main.gameMenu)
        {
            return;
        }

        if (chunkedForeground)
        {
            LightingEngine.PopulateTileSpaceBuffer(scaleToView: true);
        }

        Render(foreground: true);
    }

    private static void CreateSnowParticles(On_Main.orig_snowing orig)
    {
        if (Main.remixWorld)
            return;
        return;

        if (Main.gamePaused || Main.SceneMetrics.SnowTileCount <= 0)
            return;

        var snowfallIntensity = MathF.Pow(Main.SceneMetrics.SnowTileCount / (float)SceneMetrics.SnowTileMax, 2.4f);
        var particleCount = (int)MathF.Round(snowfallIntensity * 2f + MathF.Abs(Main.windSpeedCurrent) * 7f + Main.cloudAlpha * 8f) + 1;
        var screenTop = new Vector3(Main.screenPosition + new Vector2(Main.screenWidth * 0.5f - Main.windSpeedCurrent * 900f, 0f), 0f);
        for (var i = 0; i < particleCount; i++)
        {
            var dx = Main.rand.NextFloatDirection() * 1000f;
            var dy = Main.rand.NextFloat(-200f, 200f);
            var z = Main.rand.NextFloat(325f, 700f);
            var spawnPosition = screenTop + new Vector3(dx, dy, z);
            var scale = Main.rand.NextFloat(2f, 4f);
            scale *= Utils.Remap(MathF.Abs(Main.windSpeedCurrent), 0f, 0.25f, 0.66f, 1f);

            var velocity = new Vector3(Main.rand.NextFloatDirection() * 1.6f, Main.rand.NextFloat(1f, 1.5f), Main.rand.NextFloatDirection() * 2.5f) / scale * 8f;
            velocity.X += Main.windSpeedCurrent * Main.rand.NextFloat(23.5f, 39.5f);
            velocity.Y += MathF.Abs(Main.windSpeedCurrent) * Main.rand.NextFloat(25f);
            velocity.Z *= Utils.GetLerpValue(0.25f, 0.65f, MathF.Abs(Main.windSpeedCurrent), true);
            velocity *= Utils.Remap(MathF.Abs(Main.windSpeedCurrent), 0f, 0.25f, 0.5f, 1f);

            var rotation = Quaternion.CreateFromYawPitchRoll(Main.rand.NextFloat(MathF.Tau), Main.rand.NextFloat(MathF.Tau), Main.rand.NextFloat(MathF.Tau));
            var lifetime = (int)(scale * 50f) + Main.rand.Next(40, 75);

            TryCreate(spawnPosition, velocity, Vector2.One * scale, rotation, lifetime);
        }
    }

    [ModSystemHooks.ClearWorld]
    private static void OnClearWorld()
    {
        activeSnowflakeCount = 0;
        foregroundReady = false;
        for (var i = 0; i < activity_bit_chunks.Length; i++)
            activity_bit_chunks[i] = 0uL;
    }

    [ModSystemHooks.PostUpdateDusts]
    private static void Update()
    {
        activeSnowflakeCount = 0;

        for (var i = 0; i < activity_bit_chunks.Length; i++)
        {
            var bits = activity_bit_chunks[i];
            while (bits != 0)
            {
                var bitIndex = BitOperations.TrailingZeroCount(bits);
                var snowflakeIndex = i * bits_per_chunk + bitIndex;

                ref var snowflake = ref snowflake_particles[snowflakeIndex];
                snowflake.Update();

                // Flip off the activity bit if this snowflake
                // needs to restore honor to its ancestors and die.
                if (snowflake.KillIfNecessary())
                    activity_bit_chunks[i] ^= 1uL << bitIndex;

                // Clear the lowest set bit, gradually
                // whittling down until all active snowflakes
                // are accounted for.
                bits &= bits - 1;
            }

            activeSnowflakeCount += BitOperations.PopCount(activity_bit_chunks[i]);
        }
    }

    /// <summary>
    ///     Attempts to find and return the first
    ///     available index for a new snowflake.
    /// </summary>
    private static int? SelectFirstAvailableIndex()
    {
        for (var i = 0; i < activity_bit_chunks.Length; i++)
        {
            var offset = BitOperations.TrailingZeroCount(~activity_bit_chunks[i]);
            var allBitsAreOccupied = offset == bits_per_chunk;
            if (allBitsAreOccupied)
                continue;

            return offset + i * bits_per_chunk;
        }

        return null;
    }

    /// <summary>
    ///     Tries to create a new snow particle in the world.
    /// </summary>
    /// <param name="spawnPosition">The position to spawn the snow particle.</param>
    /// <param name="velocity">The velocity to spawn the snow particle with.</param>
    /// <param name="scale">The scale of the snow particle.</param>
    /// <param name="rotation">The starting rotation of the snow particle.</param>
    /// <param name="lifetime">How long the snow particle should exist for, in frames.</param>
    public static void TryCreate(Vector3 spawnPosition, Vector3 velocity, Vector2 scale, Quaternion rotation, int lifetime)
    {
        var index = SelectFirstAvailableIndex();
        if (!index.HasValue)
            return;

        ref var snowParticle = ref snowflake_particles[index.Value];
        snowParticle.Position = spawnPosition;
        snowParticle.Velocity = velocity;
        snowParticle.Scale = scale;
        snowParticle.Rotation = rotation;
        snowParticle.Lifetime = lifetime;

        var chunkIndex = index.Value / bits_per_chunk;
        var bitIndex = index.Value % bits_per_chunk;
        activity_bit_chunks[chunkIndex] |= 1uL << bitIndex;
        activeSnowflakeCount++;
    }

    private static void PrepareBuffers()
    {
        var snowflakeCounter = 0;
        for (var i = 0; i < activity_bit_chunks.Length; i++)
        {
            var bits = activity_bit_chunks[i];
            while (bits != 0)
            {
                var bitIndex = BitOperations.TrailingZeroCount(bits);
                var snowflakeIndex = i * bits_per_chunk + bitIndex;

                snowflake_particles[snowflakeIndex].PrepareRender(new Span<Vertex>(vertex_cache, snowflakeCounter * 4, 4));
                snowflakeCounter++;

                // Clear the lowest set bit, gradually
                // whittling down until all active snowflakes
                // are accounted for.
                bits &= bits - 1;
            }
        }

        Data.Instance.Vertices.SetData(vertex_cache, 0, snowflakeCounter * 4);
    }

    private static void PrepareTargets()
    {
        var gd = Graphics.Device;

        using var _ = new RenderTargetScope(
            [
                Data.Instance.SnowflakeTarget.Target,
                Data.Instance.SnowflakeNormalTarget.Target,
                Data.Instance.SnowflakePositionTarget.Target,
            ], clearColor: Color.Transparent);

        var fov = MathF.PI * 0.5f;
        var cameraSize = Main.ScreenSize.ToVector2();
        var center = ChunkedWorldRenderer.ViewCenter;
        var cameraPosition = new Vector3(center, 0f);
        var renderZoom = ChunkedWorldRenderer.CurrentChunk?.Zoom ?? Main.GameViewMatrix.RenderZoom;
        var zoom = Matrix.CreateScale(renderZoom.X, renderZoom.Y, 1f);
        var view = Matrix.CreateLookAt(cameraPosition - Vector3.UnitZ, cameraPosition, -Vector3.UnitY) * zoom;
        var aspectRatio = Graphics.Device.Viewport.AspectRatio;
        var projection = Matrix.CreatePerspectiveFieldOfView(fov, aspectRatio, 0.1f, 5000f);
        // Camera snapshots can extend past the screen; crop the projection
        // after perspective is accounted for.
        if (ChunkedWorldRenderer.CurrentCapture is not null)
        {
            var offset = (center - Main.Camera.Center) / cameraSize;
            {
                projection *= Matrix.CreateTranslation(offset.X * 2f, -offset.Y * 2f, 0f);
            }
        }
        ActiveViewProjection = view * projection;

        var shader = Assets.Weather.Snow.SnowflakeShader.CreateAutoloadPass();
        shader.Parameters.viewProjectionMatrix = ActiveViewProjection;
        shader.Parameters.baseTexture = new HlslSampler2D
        {
            Texture = Assets.Weather.Snow.Snowflake.Asset.Value,
            Sampler = SamplerState.LinearClamp,
        };
        shader.Parameters.normalTexture = new HlslSampler2D
        {
            Texture = Assets.Weather.Snow.SnowflakeNormal.Asset.Value,
            Sampler = SamplerState.LinearClamp,
        };
        shader.Apply();

        var previousRasterizer = gd.RasterizerState;
        gd.RasterizerState = RasterizerState.CullNone;
        gd.Indices = Data.Instance.Indices;
        gd.SetVertexBuffer(Data.Instance.Vertices);
        gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, activeSnowflakeCount * 4, 0, activeSnowflakeCount * 2);
        gd.RasterizerState = previousRasterizer;
    }

    private static void Render(bool foreground)
    {
        if (!ChunkedWorldRenderer.ShouldDrawEntities || activeSnowflakeCount <= 0)
            return;

        var skyOpacity = 0f;
        if (SkyManager.Instance["Aurora"] is AuroraSky { _opacity: var opacity })
            skyOpacity = opacity;

        Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.EffectMatrix);

        var shader = Assets.Weather.Snow.SnowflakeReflectionShader.CreateAutoloadPass();
        shader.Parameters.snowNormalTexture = new HlslSampler2D
        {
            Texture = Data.Instance.SnowflakeNormalTarget.Target,
            Sampler = SamplerState.LinearClamp
        };
        shader.Parameters.reflectionColorTexture = new HlslSampler2D
        {
            Texture = AuroraReplacement.auroraLease?.Target ?? TextureAssets.BlackTile.Value,
            Sampler = SamplerState.LinearClamp
        };
        shader.Parameters.reflectionDepthTexture = new HlslSampler2D
        {
            Texture = AuroraReplacement.depthLease?.Target ?? TextureAssets.BlackTile.Value,
            Sampler = SamplerState.LinearClamp
        };
        shader.Parameters.lightMapTexture = new HlslSampler2D
        {
            Texture = LightingEngine.TileSpaceBuffer.Target,
            Sampler = SamplerState.LinearClamp
        };
        shader.Parameters.positionTexture = new HlslSampler2D
        {
            Texture = Data.Instance.SnowflakePositionTarget.Target,
            Sampler = SamplerState.LinearClamp
        };
        shader.Parameters.reflectivityInterpolant = skyOpacity * 0.74f;
        shader.Parameters.renderOnlyForeground = foreground;
        shader.Parameters.lightMapTransform = foreground && ChunkedWorldRenderer.CurrentCapture is null && chunkedForeground
            ? LightingEngine.GetScaledTileSpaceTransform()
            : LightingEngine.GetTileSpaceTransform();
        shader.Apply();

        var snow = Data.Instance.SnowflakeTarget.Target;
        if (ChunkedWorldRenderer.IsChunkedGameplay && ChunkedWorldRenderer.CurrentChunk is { } chunk)
        {
            Main.spriteBatch.Draw(snow, -chunk.Offset.ToVector2(), null, Color.White, 0f, Vector2.Zero, Vector2.One / chunk.Zoom, SpriteEffects.None, 0f);
        }
        else
        {
            Main.spriteBatch.Draw(snow, Graphics.Device.Viewport.Bounds, Color.White);
        }

        Main.spriteBatch.End();
    }

    private static void RenderBackground(On_Main.orig_DoDraw_WallsTilesNPCs orig, Main self)
    {
        if (!ChunkedWorldRenderer.ShouldDrawEntities || activeSnowflakeCount <= 0)
        {
            orig(self);
            return;
        }

        if (!ChunkedWorldRenderer.IsChunkedGameplay || ChunkedWorldRenderer.CurrentChunk is { Index: 0 })
        {
            PrepareBuffers();
            PrepareTargets();
        }

        if (ChunkedWorldRenderer.CurrentCapture is null)
        {
            foregroundReady = true;
            chunkedForeground = ChunkedWorldRenderer.IsChunkedGameplay;
        }

        {
            using var _ = Main.spriteBatch.Scope();
            Render(false);
        }
        orig(self);
    }
}
