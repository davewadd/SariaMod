using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Dusts
{
    public class StaticDustGreen : BaseStaticDust
    {
        public override string Texture => "SariaMod/Dusts/StaticDust";

        public override void OnSpawn(Dust dust)
        {
            base.OnSpawn(dust);
            StaticDustGreenTint.ChooseShade(dust);
        }

        // The other colors fade the way the game does it by itself. This does the same and adds the tint.
        public override Color? GetAlpha(Dust dust, Color lightColor)
        {
            Color faded = lightColor * ((255 - dust.alpha) / 255f);
            faded.A = (byte)Math.Clamp(lightColor.A - dust.alpha, 0, 255);
            return StaticDustGreenTint.Apply(dust, faded);
        }
    }
}
