using Microsoft.Xna.Framework;
using SariaMod.Dusts;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private bool underwaterSneezeBubblesEmitted;
        private bool fireSneezeEmitted;

        private void UpdateNormalSneezeVisuals(bool sneezeDustFrame)
        {
            if (!sneezeDustFrame)
            {
                underwaterSneezeBubblesEmitted = false;
                fireSneezeEmitted = false;
                return;
            }
            if (Main.dedServ || Main.netMode == NetmodeID.Server) return;

            Vector2 sneezeSpot = Projectile.Center
                + new Vector2(Projectile.spriteDirection > 0 ? 3f : -12f, -10f);
            bool underwater = Collision.WetCollision(sneezeSpot, 2, 2)
                && !Collision.LavaCollision(sneezeSpot, 2, 2);
            if (!underwater)
            {
                if (Transform == 2)
                {
                    if (fireSneezeEmitted) return;
                    fireSneezeEmitted = true;
                    EmitFireSneeze(sneezeSpot);
                    return;
                }
                Projectile.SneezeDust(ModContent.DustType<Sneeze>(), 1, 1, -10, 3, -12);
                return;
            }
            // Frame 22 lasts several updates and may arrive more than once in
            // remote snapshots. Each viewer emits just one local burst.
            if (underwaterSneezeBubblesEmitted) return;
            underwaterSneezeBubblesEmitted = true;
            for (int i = 0; i < 18; i++)
            {
                if (!VisualDustLimiter.TryReserveColdDustSlot()) break;
                Vector2 velocity = new Vector2(Main.rand.NextFloat(-1.8f, 1.8f),
                    Main.rand.NextFloat(0.4f, 0.95f));
                Dust bubble = Dust.NewDustPerfect(sneezeSpot + Main.rand.NextVector2Circular(1.5f, 1.5f),
                    ModContent.DustType<SariaSneezeBubbleDust>(), velocity);
                bubble.scale = Main.rand.NextFloat(0.55f, 1f);
                bubble.alpha = 70;
                bubble.noGravity = true;
            }
        }

        private void EmitFireSneeze(Vector2 sneezeSpot)
        {
            int facing = Projectile.spriteDirection < 0 ? -1 : 1;
            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Ignite")
                { Volume = 0.22f, Pitch = 0.15f }, sneezeSpot);
            for (int i = 0; i < 12; i++)
            {
                if (!VisualDustLimiter.TryReserveHalfCapacitySlot()) break;
                Vector2 velocity = new Vector2(facing, -0.08f)
                    .RotatedBy(Main.rand.NextFloat(-0.35f, 0.35f)) * Main.rand.NextFloat(3f, 6f);
                Dust flame = Dust.NewDustPerfect(sneezeSpot + Main.rand.NextVector2Circular(1.5f, 1.5f),
                    ModContent.DustType<FlameDustSaria>(), velocity);
                flame.velocity = velocity;
                flame.scale = Main.rand.NextFloat(1.2f, 1.8f);
                flame.noGravity = true;
            }
            TrySpawnFireSneeze(sneezeSpot, facing);
        }
    }
}
