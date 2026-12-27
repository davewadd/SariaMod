using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
namespace SariaMod.Dusts
{
    // The ring while she calls her thundercloud, in the colors of her charge.
    public abstract class StaticDustRing : ModDust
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
        public override Color? GetAlpha(Dust dust, Color lightColor)
            => new Color(lightColor.R, lightColor.G, lightColor.B, 25);
    }

    public class StaticDustRingRed : StaticDustRing { public override string Texture => "SariaMod/Dusts/StaticDustNormalRed"; }
    public class StaticDustRingYellow : StaticDustRing { public override string Texture => "SariaMod/Dusts/StaticDust"; }
    public class StaticDustRingBlue : StaticDustRing { public override string Texture => "SariaMod/Dusts/StaticDustNormalBlue"; }
    public class StaticDustRingPurple : StaticDustRing { public override string Texture => "SariaMod/Dusts/StaticDustNormalPurple"; }
    public class StaticDustRingPink : StaticDustRing { public override string Texture => "SariaMod/Dusts/StaticDustNormalPink"; }

    public class StaticDustRingGreen : StaticDustRing
    {
        public override string Texture => "SariaMod/Dusts/StaticDust";

        public override void OnSpawn(Dust dust)
        {
            base.OnSpawn(dust);
            StaticDustGreenTint.ChooseShade(dust);
        }

        public override Color? GetAlpha(Dust dust, Color lightColor) => StaticDustGreenTint.Apply(dust, base.GetAlpha(dust, lightColor).Value);
    }
}
