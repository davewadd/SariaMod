using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
namespace SariaMod.Dusts
{
    public class SnowRing : ModDust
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
        public override bool Update(Dust dust)
        {
            // IceBurst uses noLight as a local marker for its center-emitted
            // SmokeDust6-style snow accent. Ordinary SnowRing particles keep
            // the vanilla update path below.
            if (!dust.noLight)
            {
                return true;
            }

            dust.position += dust.velocity;
            dust.scale *= 0.95f;
            dust.alpha += 2;
            Lighting.AddLight(
                dust.position,
                new Vector3(0.25f, 0.55f, 1f) * 0.01f);
            if (dust.alpha >= 300)
            {
                dust.active = false;
            }

            return false;
        }
        public override bool MidUpdate(Dust dust)
        {
            if (dust.noLight)
            {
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
        {
            if (dust.noLight)
            {
                return new Color(190, 230, 255, 25);
            }

            return new Color(lightColor.R, lightColor.G, lightColor.B, 2);
        }
    }
}
