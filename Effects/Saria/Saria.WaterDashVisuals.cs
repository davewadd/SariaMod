using System;
using Microsoft.Xna.Framework;
using SariaMod.Dusts;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private void UpdateWaterDashVisuals()
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server) return;
            UpdateWaterDashAfterimages();
            bool burst = waterDashBubbleBurstPending;
            waterDashBubbleBurstPending = false;
            bool braking = (waterDashVisual & WaterDashBrake) != 0;
            bool active = (waterDashVisual & 56) != 0 && _linkCableManual && Transform == 1 && IsSubmergedToShoulders();
            if (!burst && !active) { waterDashBubbleTimer = 0; return; }
            if (!burst && waterDashBubbleTimer-- > 0) return;
            waterDashBubbleTimer = 2;
            Vector2 direction = WaterDashVector(waterDashVisual & 7);
            int count = burst ? (braking ? 20 : (waterDashVisual & WaterDashLaunch) != 0 ? 36 : 28) : 4;
            for (int i = 0; i < count; i++)
            {
                Vector2 position = Projectile.Center + new Vector2(
                    Main.rand.NextFloat(-Projectile.width * 0.45f, Projectile.width * 0.45f),
                    Main.rand.NextFloat(-Projectile.height * 0.35f, Projectile.height * 0.45f));
                if (braking) position += direction * 10f;
                if (!WaterBallLiquidSystem.TryGetLiquidAtPoint(position, out _)) continue;
                if (!VisualDustLimiter.TryReserveHalfCapacitySlot()) break;
                Vector2 velocity = direction * (braking ? 1f : -1f) * Main.rand.NextFloat(0.8f, burst ? 3.5f : 2f)
                    + Main.rand.NextVector2Circular(1.3f, 1.3f);
                velocity.Y = Math.Min(-0.25f, velocity.Y - 0.5f);
                Dust bubble = Dust.NewDustPerfect(position, ModContent.DustType<WaterBallAirBubbleDust>(), velocity);
                bubble.velocity = velocity;
                bubble.scale = Main.rand.NextFloat(burst ? 0.8f : 0.6f, burst ? 1.5f : 1.1f);
                bubble.alpha = 60;
                bubble.noGravity = true;
            }
        }
    }
}
