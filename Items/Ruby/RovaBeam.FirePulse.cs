using Microsoft.Xna.Framework;
using SariaMod.Dusts;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public partial class RovaBeam
    {
        private int lastCoreFirePulse;

        private void EmitCoreFirePulse()
        {
            if (Main.dedServ || BeamEnding || BeamActiveTimer <= 0 || BeamActiveTimer % 36 != 0
                || lastCoreFirePulse == BeamActiveTimer) return;
            lastCoreFirePulse = BeamActiveTimer;
            float phase = BeamActiveTimer * 0.037f;
            for (int i = 0; i < 8; i++)
            {
                Vector2 outward = (phase + MathHelper.TwoPi * i / 8f).ToRotationVector2();
                Dust flame = Dust.NewDustPerfect(Projectile.Center + outward * 42f,
                    ModContent.DustType<FlameDust2>(), outward * 2.4f);
                flame.velocity = outward * 2.4f;
                flame.scale = 1.15f;
                flame.noGravity = true;
            }
        }
    }
}
