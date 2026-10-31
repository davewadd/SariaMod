using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Items.Sapphire;
namespace SariaMod.Dusts
{
    public class BubbleDust2 : ModDust
    {
        public override void OnSpawn(Dust dust)
        {
            {
                float num105 = dust.scale * 0.3f;
                if (num105 > 1f)
                {
                    num105 = 1f;
                }
                float light = 0.15f * dust.scale;
                Lighting.AddLight(dust.position, light, light, light);
            }
        }
        public override bool MidUpdate(Dust dust)
        {
            if (dust.customData is WaterSummonChargeRing ring)
            {
                ring.Update(dust);
                return false;
            }
            if (!dust.noGravity)
            {
                dust.velocity.Y += 0.05f;
            }
            if (dust.noLight)
            {
                return false;
            }
            if (dust.customData is WaterSummonBubbleLight light)
            {
                light.Update(dust);
                return false;
            }
            float strength = dust.scale * 1.4f;
            if (strength > 1f)
            {
                strength = 1f;
            }
            Lighting.AddLight(dust.position, 0.1f * strength, 0.2f * strength, 0.7f * strength);
            return false;
        }
        public override Color? GetAlpha(Dust dust, Color lightColor)
            => dust.customData is WaterSummonBubbleLight light ? light.GetColor(lightColor)
                : dust.customData is WaterSummonChargeRing ring ? new Color(lightColor.R, lightColor.G, lightColor.B, 2) * ring.Opacity
                : new Color(lightColor.R, lightColor.G, lightColor.B, 2);
    }
}
