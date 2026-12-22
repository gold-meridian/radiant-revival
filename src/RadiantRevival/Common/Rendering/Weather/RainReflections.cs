using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RadiantRevival.Core;
using RenderReprise.Common;
using Terraria;
using Terraria.Graphics.Effects;
using Terraria.ModLoader;

namespace RadiantRevival.Common;

public static class RainReflections
{
    private sealed class Data : IStatic<Data>
    {
        public required WrapperShaderData<Assets.Weather.Rain.Reflection.Parameters> ReflectionsShader { get; init; }

        public required WrapperShaderData<Assets.Weather.Rain.DistanceMap.Parameters> DistanceProcessorShader { get; init; }
        public required WrapperShaderData<Assets.Weather.Rain.DistanceMap.Parameters> DistanceMapShader { get; init; }

        // public required RenderTargetLease ReflectionTarget { get; init; }

        public required RenderTargetLease DistanceMap { get; init; }

        public static Data LoadData(Mod mod)
        {
            return Main.RunOnMainThread(
                () => new Data
                {
                    ReflectionsShader = Assets.Weather.Rain.Reflection.CreateReflectionShader(),
                    DistanceProcessorShader = Assets.Weather.Rain.DistanceMap.CreateDistanceMapProcessingShader(),
                    DistanceMapShader = Assets.Weather.Rain.DistanceMap.CreateDistanceMapShader(),
                    DistanceMap = ScreenspaceTargetProvider.Shared.Create(Graphics.Device, RenderTargetDescriptor.Default with { Format = SurfaceFormat.HalfVector2 }),
                }
            ).GetAwaiter().GetResult();
        }

        public static void UnloadData(Data data)
        {
            Main.RunOnMainThread(
                () =>
                {
                    // data.ReflectionTarget.Dispose();
                    data.DistanceMap.Dispose();
                }
            );
        }
    }

    private static RenderTargetLease DistanceMap => Data.Instance.DistanceMap;

    private const int max_reflection_length = 16;

    private static RenderTarget2D? previousMap;
    private static Vector2 previousOrigin;
    private static Vector2 previousZoom;

    [ModSystemHooks.ClearWorld]
    private static void ClearHistory()
    {
        previousMap = null;
    }

    [ScreenFilter(EffectPriority.Low)]
    private static bool ApplyShader(
        SpriteBatch sb,
        GraphicsDevice device,
        RenderTarget2D screen,
        RenderTarget2D screenSwap,
        Color color
    )
    {
        if (!Rain.Active && ChunkedWorldRenderer.CurrentCapture is null)
        {
            ClearHistory();
            return false;
        }

        if (!ChunkedWorldRenderer.ShouldDrawEntities || !Rain.Active)
        {
            return false;
        }

        var processorShader = Data.Instance.DistanceProcessorShader;
        var distanceShader = Data.Instance.DistanceMapShader;
        var reflectionsShader = Data.Instance.ReflectionsShader;

        var intensity = Rain.Intensity;

        var deltaTime = (float)Main.gameTimeCache.ElapsedGameTime.TotalSeconds * 60f;

        var view = Main.GameViewMatrix;
        var zoom = view.RenderZoom;
        var zoomedOut = zoom.X < 1f || zoom.Y < 1f;
        var origin = zoomedOut ? Main.Camera.ScaledPosition : Main.screenPosition;
        var mapZoom = zoomedOut ? zoom : Vector2.One;
        var transform = zoomedOut && ChunkedWorldRenderer.GetCompositeLayer(Main.tileTarget) is null
            ? view.ZoomMatrix
            : Matrix.Identity;

        var capturing = ChunkedWorldRenderer.CurrentCapture is not null;
        using var temporary = capturing
            ? RenderTargetPool.Shared.Rent(device, screen.Width, screen.Height, RenderTargetDescriptor.Default with { Format = SurfaceFormat.HalfVector2 })
            : null;
        var map = temporary?.Target ?? DistanceMap.Target;
        var hasHistory = !capturing && map == previousMap && mapZoom == previousZoom;
        var movement = hasHistory ? (previousOrigin - origin) * mapZoom : Vector2.Zero;
        var fadeSpeed = hasHistory ? float.Min(1f, 0.04f * deltaTime) : 1f;

        device.SetRenderTarget(screenSwap);
        device.Clear(Color.Transparent);

        sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, null, transform);
        {
            var tilePosition = Rain.TileOffset;

            var direction = Vector2.Normalize(Terraria.Rain.GetRainFallVelocity());

            direction *= max_reflection_length / direction.Y;

            processorShader.Parameters.FadeSpeed = fadeSpeed;

            processorShader.Parameters.RainMaskOffset = direction - Rain.MaskPixelOffset * 0.5f;
            processorShader.Parameters.RainMask = new HlslSampler2D
            {
                Sampler = SamplerState.PointClamp,
                Texture = Rain.MaskTarget.Target,
            };

            processorShader.Parameters.ScreenPositionDifference = movement;
            processorShader.Parameters.DistanceMap = new HlslSampler2D
            {
                Sampler = SamplerState.PointClamp,
                Texture = map,
            };

            processorShader.Apply();

            sb.Draw(Rain.Tiles, tilePosition, Color.White);
        }
        sb.End();

        device.SetRenderTarget(map);
        device.Clear(Color.Transparent);

        sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend);
        {
            var distance = -1f / Main.screenHeight;

            distanceShader.Parameters.SampleCount = max_reflection_length;
            distanceShader.Parameters.SampleDistance = distance;
            distanceShader.Parameters.ScreenPositionDifference = movement;
            distanceShader.Parameters.FadeSpeed = fadeSpeed;

            distanceShader.Apply();

            sb.Draw(screenSwap, Vector2.Zero, Color.White);
        }
        sb.End();

        device.SetRenderTarget(screenSwap);
        device.Clear(Color.Transparent);

        sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend);
        {
            reflectionsShader.Parameters.DistanceMap = new HlslSampler2D
            {
                Sampler = SamplerState.PointClamp,
                Texture = map,
            };

            reflectionsShader.Parameters.MapScale = mapZoom / zoom;
            reflectionsShader.Parameters.MapOffset = zoomedOut ? Vector2.Zero : view.Translation / screen.Size();
            reflectionsShader.Parameters.Intensity = intensity;

            reflectionsShader.Apply();

            sb.Draw(screen, Vector2.Zero, color);
        }
        sb.End();

        if (!capturing)
        {
            previousMap = map;
            previousZoom = mapZoom;
            previousOrigin = origin;
        }

        return true;
    }
}
