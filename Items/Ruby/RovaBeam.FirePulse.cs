using Microsoft.Xna.Framework;
using SariaMod.Dusts;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public partial class RovaBeam
    {
        internal const int CoreFireRingIntervalTicks = 72; // 1.2 seconds
        internal const int CoreFireRingFlames = 24;
        internal const float CoreFireRingRadius = 42f;
        private int lastCoreFirePulse;

        private void EmitCoreFirePulse()
        {
            if (Main.dedServ || BeamEnding || BeamActiveTimer <= 0 || BeamActiveTimer % CoreFireRingIntervalTicks != 0
                || lastCoreFirePulse == BeamActiveTimer) return;
            lastCoreFirePulse = BeamActiveTimer;
            // One full ring shooting outward from the core edge.
            float phase = BeamActiveTimer * 0.037f;
            for (int i = 0; i < CoreFireRingFlames; i++)
            {
                Vector2 outward = (phase + MathHelper.TwoPi * i / CoreFireRingFlames).ToRotationVector2();
                Vector2 velocity = outward * Main.rand.NextFloat(3.8f, 4.6f);
                Dust flame = Dust.NewDustPerfect(Projectile.Center + outward * CoreFireRingRadius,
                    ModContent.DustType<FlameDust2>(), velocity);
                flame.velocity = velocity;
                flame.scale = Main.rand.NextFloat(1.25f, 1.5f);
                flame.noGravity = true;
            }
        }
    }
}
