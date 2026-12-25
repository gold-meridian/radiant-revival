using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RadiantRevival.Core;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics.Effects;
using Terraria.ModLoader;

namespace RadiantRevival.Common.Rendering.Mist;

/// <summary>
///     The sky responsible for the background
///     rendering of mist visuals.
/// </summary>
public sealed class MistSky : ModSky
{
    public override void Draw(SpriteBatch spriteBatch, float minDepth, float maxDepth)
    {
        var ss = new SpriteBatchSnapshot(Main.spriteBatch);
        var behindBackground = maxDepth >= float.MaxValue && minDepth < float.MaxValue;
        var pixel = TextureAssets.MagicPixel.Value;
        var viewportSize = new Vector2(Graphics.Device.Viewport.Width, Graphics.Device.Viewport.Height);
        var ambientColor = Main.ColorOfTheSkies;
        var brightness = (ambientColor.R + ambientColor.G + ambientColor.B) / 765f;
        brightness = float.Clamp(brightness, 0f, 0.7f);

        if (behindBackground)
        {
            Main.spriteBatch.Draw(pixel, Vector2.Zero, null, ambientColor * FadeOpacity * 0.75f, 0f, Vector2.Zero, viewportSize / pixel.Size(), 0, 0f);
            return;
        }

        using (Main.spriteBatch.Scope())
        {
            Main.spriteBatch.Begin(ss with
            {
                SortMode = SpriteSortMode.Immediate,
                TransformMatrix = Matrix.Identity
            });

            var logarithmBase = 2f;
            var parallax = 1f / float.Log(float.Abs(maxDepth) + logarithmBase, logarithmBase);
            var shader = Assets.Weather.Mist.MistBackgroundLayerShader.CreateAutoloadPass();
            shader.Parameters.time = Main.GlobalTimeWrappedHourly * 0.3f;
            shader.Parameters.ambientLight = ambientColor.ToVector4();
            shader.Parameters.sunDirection = (Main.LastCelestialBodyPosition - Vector2.One * 0.5f).SafeNormalize(Vector2.UnitY);
            shader.Parameters.parallax = Vector2.One * parallax;
            shader.Parameters.zoom = Main.GameViewMatrix.Zoom;
            shader.Parameters.noiseTexture = new HlslSampler2D
            {
                Texture = Assets.Noise.CloudyNoise.Asset.Value,
                Sampler = SamplerState.LinearWrap
            };
            shader.Apply();

            var opacity = FadeOpacity * (1f - parallax) * 0.33f;
            Main.spriteBatch.Draw(pixel, Vector2.Zero, null, new Color(brightness, brightness, brightness) * opacity, 0f, Vector2.Zero, viewportSize / pixel.Size(), 0, 0f);

            Main.spriteBatch.End();
        }
    }

    [ModSystemHooks.ModifySunLightColor]
    internal static void ModifyLightColors(ref Color tileColor, ref Color backgroundColor)
    {
        var opacity = ModContent.GetInstance<MistSky>().FadeOpacity;
        var brightness = (tileColor.R + tileColor.G + tileColor.B) / 765f;
        tileColor = Color.Lerp(tileColor, Color.Black, opacity * brightness * 0.6f);

        brightness = (backgroundColor.R + backgroundColor.G + backgroundColor.B) / 765f;
        backgroundColor = Color.Lerp(backgroundColor, new Color(brightness, brightness, brightness), opacity * 0.8f);
    }
}

public sealed class ModSkySceneEffect : ModSceneEffect
{
    public override bool IsSceneEffectActive(Player player) => true;

    public override void SpecialVisuals(Player player, bool isActive) => SkyManager.Instance.Toggle<MistSky>(isActive);
}