using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Dusts
{
    public class StaticDustNormalGreen : BaseStaticDustNormal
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
