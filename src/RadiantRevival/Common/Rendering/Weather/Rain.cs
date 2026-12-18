using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using RadiantRevival.Core;
using RenderReprise.Common;
using System;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Shaders;
using Terraria.Graphics.Effects;
using Terraria.ModLoader;
using BitOperations = System.Numerics.BitOperations;

namespace RadiantRevival.Common;

// TODO: Config, Retro Lighting, DrawCapture, Main Menu
public static class Rain
{
    private sealed class Data : IStatic<Data>
    {
        public required WrapperShaderData<Assets.Weather.Rain.TileMaskBlur.Parameters> DirectionalBlurShader { get; init; }

        public required WrapperShaderData<Assets.Weather.Rain.Distortion.Parameters> DistortionShader { get; init; }

        public required WrapperShaderData<Assets.Weather.Rain.Background.Parameters> BackgroundShader { get; init; }

        public required RenderTargetLease RainTarget { get; init; }

        public required RenderTargetLease MaskTarget { get; init; }

        public required RenderTargetLease MaskTargetSwap { get; init; }

        public static Data LoadData(Mod mod)
        {
            return Main.RunOnMainThread(
                () => new Data
                {
                    DirectionalBlurShader = Assets.Weather.Rain.TileMaskBlur.CreateTileMaskBlurShader(),
                    DistortionShader = Assets.Weather.Rain.Distortion.CreateDistortionShader(),
                    BackgroundShader = Assets.Weather.Rain.Background.CreateBackgroundShader(),
                    RainTarget = ScreenspaceTargetProvider.Shared.Create(Graphics.Device),
                    MaskTarget = ScreenspaceTargetProvider.Shared.Create(Graphics.Device, GetMaskTargetSize, RenderTargetDescriptor.Default with { Format = SurfaceFormat.Alpha8 }),
                    MaskTargetSwap = ScreenspaceTargetProvider.Shared.Create(Graphics.Device, GetMaskTargetSize, RenderTargetDescriptor.Default with { Format = SurfaceFormat.Alpha8 }),
                }
            ).GetAwaiter().GetResult();

            static (int w, int h) GetMaskTargetSize(int width, int height, int targetWidth, int targetHeight)
            {
                return (targetWidth / 2, targetHeight / 2);
            }
        }

        public static void UnloadData(Data data)
        {
            Main.RunOnMainThread(
                () =>
                {
                    data.RainTarget.Dispose();
                    data.MaskTarget.Dispose();
                    data.MaskTargetSwap.Dispose();
                }
            );
        }
    }

    private record struct Droplet(Vector2 Position, Vector2 EndPosition, Vector2 Velocity, Color Color, float Scale, float Lifetime)
    {
        public bool Update()
        {
            Position += Velocity;

            Lifetime += lifetime_increment;

            return Lifetime <= 1f;
        }
    }

    private record struct Splash(Vector2 Position, Vector2 Velocity, Color Color, float Lifetime)
    {
        public bool Update()
        {
            const float gravity = 1f;

            Position += Velocity;
            Velocity += new Vector2(0, gravity);

            Lifetime += lifetime_increment;

            return Lifetime <= 1f && !(Collision.SolidCollision(Position, 1, 1) && Velocity.Y >= 0);
        }
    }

    private const int bits_per_chunk = sizeof(ulong) * 8;

    private const float lifetime_increment = 0.03f;

    private const int max_droplets = 1024;
    private const int max_splashes = 512;

    private static readonly Droplet[] rain = new Droplet[max_droplets];
    private static readonly ulong[] rain_mask = new ulong[(int)Math.Ceiling((double)max_droplets / bits_per_chunk)];

    private static readonly Droplet[] background_rain = new Droplet[max_droplets];
    private static readonly ulong[] background_rain_mask = new ulong[(int)Math.Ceiling((double)max_droplets / bits_per_chunk)];

    private static readonly Splash[] splashes = new Splash[max_splashes];
    private static readonly ulong[] splashes_mask = new ulong[(int)Math.Ceiling((double)max_splashes / bits_per_chunk)];

    private static int activeParticles;

    private static Color[] rainColors = [];

    private static RenderTargetLease RainTarget => Data.Instance.RainTarget;

    public static RenderTargetLease MaskTarget => Data.Instance.MaskTarget;

    private static RenderTargetLease MaskTargetSwap => Data.Instance.MaskTargetSwap;

    public static bool Active =>
        Main.cloudAlpha > 0f
     && !Main.dedServ
     && !Main.gameMenu // TODO: Allow on main menu when config is introduced
     && Main.SceneMetrics.ZoneRain
     && Main.shimmerAlpha == 0f;

    public static float Intensity
    {
        get
        {
            var snow = Utils.Clamp(Main.SceneMetrics.SnowTileCount / (float)SceneMetrics.SnowTileThreshold, 0f, 1f);

            var intensity = Main.cloudAlpha;
            intensity *= MathF.Pow(Main.atmo, 3);
            intensity *= 1 - MathF.Pow(snow, 2);

            return intensity;
        }
    }

    public static Texture2D Tiles => CompositeTiles ?? Main.tileTarget.Texture;

    public static Vector2 TileOffset => CompositeTiles is null ? Main.tileTarget.Position - Main.screenPosition : new Vector2(-Main.offScreenRange);

    public static float DrawZoom => CompositeTiles is null ? 1f / Main.GameZoomTarget : 1f;

    private static RenderTarget2D? CompositeTiles => ChunkedWorldRenderer.GetCompositeLayer(Main.tileTarget);

    [OnLoad]
    private static void Load()
    {
        On_Rain.MakeRain += MakeRain_Spawn;
        On_Main.DrawRain += DrawRain_Update;

        On_Main.RenderTiles += RenderTiles_MaskTarget;
        On_Main.RenderToTargets += RenderToTargets_CollectWeatherLayers;

        IL_Main.DoDraw += DoDraw_DrawBackgroundRain;
    }

    [ModSystemHooks.ResizeArrays]
    private static void ResizeArrays()
    {
        Main.RunOnMainThread(
            static () =>
            {
                var waterStyles = LoaderManager.Get<WaterStylesLoader>();

                rainColors = new Color[waterStyles.TotalCount];

                // Vanilla
                {
                    var rain = TextureAssets.Rain.Value;
                    var colors = new Color[rain.Width * rain.Height];

                    rain.GetData(colors, 0, rain.Width);

                    for (var i = 0; i < waterStyles.VanillaCount; i++)
                    {
                        var color = colors[i * 4 * 3];

                        if (color.A == 0)
                        {
                            color = Color.White;
                        }

                        rainColors[i] = color;
                    }
                }

                // Modded
                {
                    for (var i = waterStyles.VanillaCount; i < waterStyles.TotalCount; i++)
                    {
                        var rain = waterStyles.Get(i).GetRainTexture().Value;
                        var colors = new Color[rain.Width * rain.Height];

                        rain.GetData(colors, 0, 1);

                        var color = colors[0];

                        if (color.A == 0)
                        {
                            color = Color.White;
                        }

                        rainColors[i] = color;
                    }
                }
            }
        ).GetAwaiter().GetResult();
    }

    private static void RenderToTargets_CollectWeatherLayers(On_Main.orig_RenderToTargets orig, Main self)
    {
        orig(self);

        if (!ChunkedWorldRenderer.IsChunkedGameplay || (!Active && activeParticles <= 0))
        {
            return;
        }

        _ = ChunkedWorldRenderer.CompositeLayer(Main.tileTarget);
        _ = ChunkedWorldRenderer.CompositeLayer(Main.waterTarget);
    }

    private static void RenderTiles_MaskTarget(On_Main.orig_RenderTiles orig, Main self)
    {
        orig(self);

        if (ChunkedWorldRenderer.IsChunkedGameplay || !ChunkedWorldRenderer.ShouldDrawEntities || activeParticles <= 0)
        {
            return;
        }

        DrawMask(Main.tileTarget.Texture, Main.tileTarget.Position, Main.waterTarget.Texture, Main.waterTarget.Position);
    }

    private static void DrawMask(Texture2D tileTexture, Vector2 tilePos, Texture2D waterTexture, Vector2 waterPos)
    {
        var blurShader = Data.Instance.DirectionalBlurShader;

        var sb = Main.spriteBatch;
        var device = Graphics.Device;

        var direction = Vector2.Normalize(Terraria.Rain.GetRainFallVelocity());

        direction *= 8;

        using (MaskTargetSwap.Scope(clearColor: Color.Transparent))
        {
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
            {
                var tileOffset = new Vector2(
                    IsIntegerOdd(tilePos.X) ? -0.5f : 0,
                    IsIntegerOdd(tilePos.Y) ? -0.5f : 0
                );

                var waterOffset = new Vector2(
                    IsIntegerOdd(waterPos.X) ? -0.5f : 0,
                    IsIntegerOdd(waterPos.Y) ? -0.5f : 0
                );
                waterOffset += (waterPos - tilePos) * 0.5f;

                var stepCount = Math.Min(tileTexture.Width / (direction.X + float.Epsilon), tileTexture.Height / direction.Y);
                stepCount = Math.Abs(stepCount);

                for (var i = 0; i <= stepCount; i++)
                {
                    var tilePosition = tileOffset + (direction * i);
                    sb.Draw(tileTexture, tilePosition, null, Color.White, 0, Vector2.Zero, 0.5f, SpriteEffects.None, 0f);
                }

                for (var i = 0; i <= stepCount; i++)
                {
                    var waterPosition = waterOffset + (direction * i);
                    sb.Draw(waterTexture, waterPosition, null, Color.White, 0, Vector2.Zero, 0.5f, SpriteEffects.None, 0f);
                }
            }
            sb.End();
        }

        using (MaskTarget.Scope(clearColor: Color.Transparent))
        {
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend);
            {
                blurShader.Parameters.BlurSize = -direction;
                blurShader.Parameters.SampleCount = 8;

                blurShader.Apply();

                sb.Draw(MaskTargetSwap.Target, Vector2.Zero, Color.White);
            }
            sb.End();
        }

        return;

        static bool IsIntegerOdd(float f)
        {
            return (int)f % 2 == 1;
        }
    }

#region Particles
    private static void MakeRain_Spawn(On_Rain.orig_MakeRain orig)
    {
        if (!Active || !FocusHelper.AllowRain)
        {
            return;
        }

        var intensity = Intensity;

        var chance = (int)MathHelper.Lerp(2, -2, intensity);

        if (chance <= 1)
        {
            var count = (int)MathHelper.Lerp(0, 20, intensity);

            for (var i = 0; i <= count; i++)
            {
                SpawnDroplets();
            }

            return;
        }

        if (Main.rand.NextBool(chance))
        {
            SpawnDroplets();
        }

        return;

        static void SpawnDroplets()
        {
            CreateDroplet();

            if (Main.rand.NextBool())
            {
                CreateBackgroundDroplet();
            }
        }
    }

    private static void DrawRain_Update(On_Main.orig_DrawRain orig, Main self)
    {
        if (!ChunkedWorldRenderer.CanAdvanceAnimations || !FocusHelper.AllowRain)
        {
            return;
        }

        activeParticles = 0;

        for (var i = 0; i < rain_mask.Length; i++)
        {
            var bits = rain_mask[i];

            while (bits != 0)
            {
                var bitIndex = BitOperations.TrailingZeroCount(bits);
                var index = i * bits_per_chunk + bitIndex;

                ref var droplet = ref rain[index];

                if (!droplet.Update())
                {
                    SplashEffect(droplet);

                    rain_mask[i] ^= 1uL << bitIndex;
                }
                else
                {
                    activeParticles++;
                }

                bits &= bits - 1;
            }
        }

        for (var i = 0; i < background_rain_mask.Length; i++)
        {
            var bits = background_rain_mask[i];

            while (bits != 0)
            {
                var bitIndex = BitOperations.TrailingZeroCount(bits);
                var index = i * bits_per_chunk + bitIndex;

                ref var droplet = ref background_rain[index];

                if (!droplet.Update())
                {
                    background_rain_mask[i] ^= 1uL << bitIndex;
                }
                else
                {
                    activeParticles++;
                }

                bits &= bits - 1;
            }
        }

        for (var i = 0; i < splashes_mask.Length; i++)
        {
            var bits = splashes_mask[i];

            while (bits != 0)
            {
                var bitIndex = BitOperations.TrailingZeroCount(bits);
                var index = i * bits_per_chunk + bitIndex;

                ref var splash = ref splashes[index];

                if (!splash.Update())
                {
                    splashes_mask[i] ^= 1uL << bitIndex;
                }
                else
                {
                    activeParticles++;
                }

                bits &= bits - 1;
            }
        }

        return;

        static void SplashEffect(Droplet droplet)
        {
            const int splash_spawn_chance = 3;
            const int ripple_chance = 2;

            var intensity = Intensity;

            if (Main.rand.NextBool(splash_spawn_chance))
            {
                var splashVelocity = droplet.Velocity;
                splashVelocity.X *= 0.3f;
                splashVelocity.Y *= 0.8f;
                splashVelocity *= Main.rand.NextFloat(0.07f, 0.2f);

                splashVelocity = splashVelocity.RotatedByRandom(0.24f);

                CreateSplash(droplet.EndPosition, splashVelocity, droplet.Color);
            }

            if (Main.rand.NextBool(ripple_chance))
            {
                var strength = MathF.Min(droplet.Scale * 2.3f, 0.6f);

                var scale = 1 - MathF.Pow(1 - intensity, 6);
                scale *= 14f;

                WaterShaderData.QueueRipple(droplet.EndPosition, strength, new Vector2(scale), RippleShape.Circle);
            }
        }
    }

    private static int GetFirstInactive(ulong[] bitChunks)
    {
        for (var i = 0; i < bitChunks.Length; i++)
        {
            var offset = BitOperations.TrailingZeroCount(~bitChunks[i]);

            var allBitsAreOccupied = offset == bits_per_chunk;

            if (allBitsAreOccupied)
            {
                continue;
            }

            return offset + i * bits_per_chunk;
        }

        return -1;
    }

    private static void CreateDroplet()
    {
        var index = GetFirstInactive(rain_mask);

        if (index == -1)
        {
            return;
        }

        const float min_velocity = 40f;
        const float max_velocity = 90f;

        const float min_scale = 0.14f;
        const float max_scale = 0.7f;

        const float top = 310f;

        var intensity = Intensity;

        var direction = Vector2.Normalize(Terraria.Rain.GetRainFallVelocity()).RotatedByRandom(0.03f);

        var position = DropletPosition(top);

        if (Collision.SolidCollision(position, 2, 2))
        {
            return;
        }

        var length = RayCast(Math.Max(Main.Camera.ScaledSize.Y, Main.screenHeight) * 1.5f);

        var velocity = direction * MathHelper.Lerp(min_velocity, max_velocity, intensity);

        var endPosition = position + direction * length;

        var scale = Main.rand.NextFloat(min_scale, max_scale) * MathF.Max(intensity, 0.4f);

        var lifetime = 1 - ((length / velocity.Length()) * lifetime_increment);

        var color = rainColors[Main.waterStyle];

        rain[index] = new Droplet(position, endPosition, velocity, color, scale, lifetime);

        var chunkIndex = index / bits_per_chunk;
        var bitIndex = index % bits_per_chunk;
        rain_mask[chunkIndex] ^= 1uL << bitIndex;

        return;

        float RayCast(float maxDistance)
        {
            var step = direction * 8f;

            for (var i = 0; i < maxDistance / step.Length(); i++)
            {
                var tilePosition = (position + step * i).ToTileCoordinates();

                if (!WorldGen.InWorld(tilePosition.X, tilePosition.Y))
                {
                    return step.Length() * i;
                }

                var tile = Main.tile[tilePosition];

                if (WorldGen.SolidTile(tile) || tile.LiquidAmount >= 1)
                {
                    return (step * i).Length();
                }
            }

            return maxDistance;
        }
    }

    private static void CreateBackgroundDroplet()
    {
        var index = GetFirstInactive(background_rain_mask);

        if (index == -1)
        {
            return;
        }

        const float min_velocity = 25f;
        const float max_velocity = 75f;

        const float min_scale = 0.11f;
        const float max_scale = 0.6f;

        const float top = 20f;

        var intensity = Intensity;

        var direction = Vector2.Normalize(Terraria.Rain.GetRainFallVelocity()).RotatedByRandom(0.03f);

        var position = DropletPosition(top);

        var length = Math.Max(Main.Camera.ScaledSize.Y, Main.screenHeight) * 1.5f;

        var velocity = direction * MathHelper.Lerp(min_velocity, max_velocity, intensity);

        var endPosition = position + direction * length;

        var scale = Main.rand.NextFloat(min_scale, max_scale) * MathF.Max(intensity, 0.5f);

        var lifetime = 1 - ((length / velocity.Length()) * lifetime_increment);

        var color = rainColors[Main.waterStyle];
        color *= 0.05f;
        color.A = byte.MaxValue;

        background_rain[index] = new Droplet(position, endPosition, velocity, color, scale, lifetime);

        var chunkIndex = index / bits_per_chunk;
        var bitIndex = index % bits_per_chunk;
        background_rain_mask[chunkIndex] ^= 1uL << bitIndex;
    }

    private static Vector2 DropletPosition(float top)
    {
        var direction = Vector2.Normalize(Terraria.Rain.GetRainFallVelocity()).RotatedByRandom(0.03f);

        var size = Vector2.Max(Main.Camera.ScaledSize, Main.ScreenSize.ToVector2());
        var height = size.Y + top;

        var offset = height * direction.X * 2f;

        offset += Main.LocalPlayer.velocity.X;

        var position = Main.Camera.Center;
        position.Y -= size.Y * 0.5f;
        position.X -= offset * 0.5f;

        var range = size.X + Math.Abs(offset);
        range *= 0.5f;

        position.X += Main.rand.NextFloat(-range, range);
        position.Y -= top;

        return position;
    }

    private static void CreateSplash(Vector2 position, Vector2 velocity, Color color)
    {
        var index = GetFirstInactive(splashes_mask);

        if (index == -1)
        {
            return;
        }

        velocity.Y = -velocity.Y;

        splashes[index] = new Splash(position + velocity, velocity, color, 0f);

        var chunkIndex = index / bits_per_chunk;
        var bitIndex = index % bits_per_chunk;
        background_rain_mask[chunkIndex] ^= 1uL << bitIndex;
    }
#endregion

    private static void DoDraw_DrawBackgroundRain(ILContext il)
    {
        var c = new ILCursor(il);

        c.GotoNext(
            MoveType.Before,
            i => i.MatchLdcI4(1),
            i => i.MatchCall<Main>(nameof(Main.DrawWaters))
        );

        c.GotoPrev(
            MoveType.Before,
            i => i.MatchLdsfld<Main>(nameof(Main.drawToScreen))
        );

        c.EmitDelegate(
            static () =>
            {
                if (!ChunkedWorldRenderer.ShouldDrawEntities)
                {
                    return;
                }

                var sb = Main.spriteBatch;
                using (sb.Scope())
                {
                    var backgroundShader = Data.Instance.BackgroundShader;

                    var intensity = Intensity;
                    var screenPosition = Main.screenPosition;

                    backgroundShader.Parameters.Intensity = intensity;

                    backgroundShader.Parameters.LightOffset = new Vector2(screenPosition.X % 16, screenPosition.Y % 16);
                    backgroundShader.Parameters.OffscreenTiles = LightingEngine.BufferOffscreenTileRange;
                    backgroundShader.Parameters.GlobalBrightness = Lighting.GlobalBrightness;
                    backgroundShader.Parameters.LightMap = new HlslSampler2D
                    {
                        Sampler = SamplerState.LinearClamp,
                        Texture = LightingEngine.TileSpaceBuffer.Target,
                    };

                    backgroundShader.Apply();

                    sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearWrap, DepthStencilState.None, Main.Rasterizer, backgroundShader.Shader, Main.Transform);
                    {
                        DrawRain(sb, false);
                    }
                    sb.End();
                }
            }
        );
    }

    [ScreenFilter(EffectPriority.VeryLow)]
    private static bool ApplyShader(
        SpriteBatch sb,
        GraphicsDevice device,
        RenderTarget2D screen,
        RenderTarget2D screenSwap,
        Color color
    )
    {
        if (Main.gameMenu || !ChunkedWorldRenderer.ShouldDrawEntities || activeParticles <= 0)
        {
            return false;
        }

        var tiles = CompositeTiles;
        var water = ChunkedWorldRenderer.GetCompositeLayer(Main.waterTarget);
        if (tiles is not null && water is not null)
        {
            DrawMask(tiles, Vector2.Zero, water, Vector2.Zero);
            LightingEngine.PopulateBuffers(scaleToView: true);
        }

        var distortionShader = Data.Instance.DistortionShader;

        var intensity = Intensity;

        device.SetRenderTarget(RainTarget.Target);
        device.Clear(Color.Transparent);

        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, null, null, null, null, tiles is null ? Matrix.Identity : Main.GameViewMatrix.ZoomMatrix);
        {
            DrawRain(sb, true);
        }
        sb.End();

        device.SetRenderTarget(screenSwap);
        device.Clear(Color.Transparent);

        sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend);
        {
            var tilePos = tiles is null ? Main.tileTarget.Position : Vector2.Zero;
            var tileOffset = new Vector2(
                IsIntegerOdd(tilePos.X) ? -0.5f : 0,
                IsIntegerOdd(tilePos.Y) ? -0.5f : 0
            );
            var screenPosition = Main.screenPosition;
            var direction = Vector2.Normalize(Terraria.Rain.GetRainFallVelocity());

            distortionShader.Parameters.Time = (float)Main.timeForVisualEffects;
            distortionShader.Parameters.Direction = direction;
            distortionShader.Parameters.Intensity = intensity;

            distortionShader.Parameters.TilePixelOffset = tileOffset;
            distortionShader.Parameters.DrawZoom = DrawZoom;

            distortionShader.Parameters.MaskOffset = TileOffset;
            distortionShader.Parameters.MaskTexture = new HlslSampler2D
            {
                Sampler = SamplerState.PointClamp,
                Texture = MaskTarget.Target,
            };

            distortionShader.Parameters.LightOffset = tiles is null ? new Vector2(screenPosition.X % 16, screenPosition.Y % 16) : Vector2.Zero;
            distortionShader.Parameters.OffscreenTiles = LightingEngine.BufferOffscreenTileRange;
            distortionShader.Parameters.GlobalBrightness = Lighting.GlobalBrightness;
            distortionShader.Parameters.LightMap = new HlslSampler2D
            {
                Sampler = SamplerState.LinearClamp,
                Texture = LightingEngine.TileSpaceBuffer.Target,
            };

            distortionShader.Parameters.RainTexture = new HlslSampler2D
            {
                Sampler = SamplerState.LinearClamp,
                Texture = RainTarget.Target,
            };

            distortionShader.Parameters.NoiseTexture = new HlslSampler2D
            {
                Sampler = SamplerState.LinearWrap,
                Texture = Assets.Weather.Rain.Noise.Asset.Value,
            };

            distortionShader.Apply();

            sb.Draw(screen, Vector2.Zero, color);
        }
        sb.End();

        return true;

        static bool IsIntegerOdd(float f)
        {
            return (int)f % 2 == 1;
        }
    }

    private static void DrawRain(SpriteBatch sb, bool foreground)
    {
        var intensity = Intensity;

        var rainParticles = foreground ? rain : background_rain;
        var mask = foreground ? rain_mask : background_rain_mask;

        var rainTexture = Assets.Weather.Rain.Droplet.Asset.Value;
        var rainOrigin = new Vector2(11, 138);

        var splashTexture = Assets.Weather.Rain.Splash.Asset.Value;
        var splashOrigin = splashTexture.Size() * 0.5f;

        var intensityMultiplier = foreground ? 6.5f : 7.5f;
        var colorMultiplier = foreground ? Color.White : Color.Black;

        for (var i = 0; i < mask.Length; i++)
        {
            var bits = mask[i];

            while (bits != 0)
            {
                var bitIndex = BitOperations.TrailingZeroCount(bits);
                var index = i * bits_per_chunk + bitIndex;

                var droplet = rainParticles[index];

                var rotation = Angle.FromVector(droplet.Velocity) - Angle.HalfPi;

                var scale = new Vector2(droplet.Scale);
                scale.Y *= 1 + (intensityMultiplier * intensity);

                scale.X = MathF.Min(scale.X, 0.27f);

                var color = droplet.Color.MultiplyRGB(colorMultiplier);

                sb.Draw(
                    new DrawParameters(rainTexture)
                    {
                        Position = droplet.Position - Main.screenPosition,
                        Color = color,
                        Rotation = rotation,
                        Scale = scale,
                        Origin = rainOrigin,
                    }
                );

                bits &= bits - 1;
            }
        }

        if (!foreground)
        {
            return;
        }

        for (var i = 0; i < splashes_mask.Length; i++)
        {
            var bits = splashes_mask[i];

            while (bits != 0)
            {
                var bitIndex = BitOperations.TrailingZeroCount(bits);
                var index = i * bits_per_chunk + bitIndex;

                var splash = splashes[index];

                var scale = new Vector2(MathHelper.Lerp(0.4f, 0.9f, MathF.Pow(intensity, 2)));

                sb.Draw(
                    new DrawParameters(splashTexture)
                    {
                        Position = splash.Position - Main.screenPosition,
                        Color = splash.Color,
                        Scale = scale,
                        Origin = splashOrigin,
                    }
                );

                bits &= bits - 1;
            }
        }
    }
}
