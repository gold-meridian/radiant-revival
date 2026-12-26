using System.ComponentModel;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace RadiantRevival.Common;

// TODO: Daybreak config!!!!
public sealed class LightingConfig : ModConfig
{
    public static LightingConfig Instance => ModContent.GetInstance<LightingConfig>();

    public override ConfigScope Mode => ConfigScope.ClientSide;

    [Range(0f, 1f)]
    [DefaultValue(0.25f)]
    public float SliceBlend { get; set; } = 0.25f;
}
