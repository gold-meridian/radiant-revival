using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.Graphics.Capture;
using Terraria.Graphics.Effects;

namespace RenderReprise.Common;

partial class ChunkedWorldRenderer
{
    partial class CameraCapture
    {
        private Vector2 backgroundScale;
        private Vector2 backgroundOrigin;
        private RenderTargetLease? skyTarget;
        private RenderTargetLease? screenTarget;
        private Vector2 celestialBodyPosition;

        public void PrepareSky(out Color sunColor, out Color moonColor, out float mushroomBiomeInfluence)
        {
            var biome = settings.Biome;
            {
                mushroomBiomeInfluence = biome.TileColor == CaptureBiome.TileColorStyle.Mushroom ? 1f : 0f;
            }

            Main.SetBackColor(
                new Main.InfoToSetBackColor
                {
                    CorruptionBiomeInfluence = biome.TileColor == CaptureBiome.TileColorStyle.Corrupt ? 1f : 0f,
                    CrimsonBiomeInfluence = biome.TileColor == CaptureBiome.TileColorStyle.Crimson ? 1f : 0f,
                    JungleBiomeInfluence = biome.TileColor == CaptureBiome.TileColorStyle.Jungle ? 1f : 0f,
                    MushroomBiomeInfluence = mushroomBiomeInfluence,
                    GraveyardInfluence = Main.GraveyardVisualIntensity,
                    BloodMoonActive = biome.WaterStyle == CaptureBiome.Sets.WaterStyles.BloodMoon,
                    LanternNightActive = LanternNight.LanternsUp,
                },
                out sunColor,
                out moonColor
            );

            Main.ApplyColorOfTheSkiesToTiles();
            Main.UpdateAtmosphereTransparencyToSkyColor(settings.CameraSpaceEffects ? screenPosition.Y + screenSize.Y / 2f : settings.Area.Center.Y * 16f);
        }

        public void SaveBackground()
        {
            if (!settings.CaptureBackground)
            {
                return;
            }

            skyTarget = RenderTargetPool.Shared.Rent(Graphics.Device, screenSize.X, screenSize.Y);
            screenTarget = RenderTargetPool.Shared.Rent(Graphics.Device, screenSize.X, screenSize.Y);
            {
                CopyBackgroundLayer(Main.skyTarget, skyTarget.Target, Vector2.Zero, Vector2.One);
                CopyBackgroundLayer(Main.screenTarget, screenTarget.Target, Vector2.Zero, Vector2.One);
            }

            celestialBodyPosition = Main.LastCelestialBodyPosition;
            Graphics.Device.SetRenderTarget(null);
        }

        private static void CopyBackgroundLayer(Texture2D texture, RenderTarget2D target, Vector2 position, Vector2 scale)
        {
            Graphics.Device.SetRenderTarget(target);
            Graphics.Device.Clear(Color.Transparent);

            var sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
            {
                sb.Draw(texture, position, null, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }
            sb.End();
        }

        public void BeginChunk(Point offset)
        {
            var chunkSize = screenSize.ToVector2();
            var chunkOffset = backgroundOrigin - Origin - offset.ToVector2();
            {
                Main.LastCelestialBodyPosition = (celestialBodyPosition * chunkSize * backgroundScale + chunkOffset) / Main.ScreenSize.ToVector2();
            }

            if (skyTarget is not null && screenTarget is not null)
            {
                CopyBackgroundLayer(skyTarget.Target, Main.skyTarget, chunkOffset, backgroundScale);
                Filters.Scene.BeginCapture(Main.screenTarget);
                CopyBackgroundLayer(screenTarget.Target, Main.screenTarget, chunkOffset, backgroundScale);
            }
            else
            {
                Graphics.Device.SetRenderTarget(Main.skyTarget);
                Graphics.Device.Clear(Color.Transparent);

                Filters.Scene.BeginCapture(Main.screenTarget);
            }
        }
    }
}
