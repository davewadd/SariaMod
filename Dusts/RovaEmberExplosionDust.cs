using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Dusts
{
    public class RovaEmberExplosionDust : SmokeDust6
    {
        public override string Texture => "SariaMod/Dusts/SmokeDust6";

        public override bool Update(Dust dust)
        {
            base.Update(dust);
            dust.alpha += 4;
            if (dust.alpha >= 255) dust.active = false;
            return false;
        }

        public override Color? GetAlpha(Dust dust, Color lightColor)
            => new Color(lightColor.R, lightColor.G, lightColor.B, 25)
                * MathHelper.Clamp(1f - dust.alpha / 255f, 0f, 1f);
    }
}
