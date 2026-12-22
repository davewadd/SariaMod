using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        // She cannot attack during the dash, and this much longer.
        internal const int ElectricDashAttackCooldown = 120;
        private const float ElectricDashReach = 1000f;
        private const float ElectricBallPull = 0.35f;
        private const int ElectricBallArrivalTicks = 8;

        private ulong electricBallTick;
        private int electricBallAge;

        // The ball calls StayInElectricBall in every one of its updates.
        internal bool IsInElectricBall => electricBallAge > 0 && Main.GameUpdateCount - electricBallTick <= 1;

        internal bool CanElectricDash(Player player)
            => Transform == 3 && !IsTransforming && !IsTestSaria && !IsSummonWeakened && !Sleep && !Cursed && !CursedValue && Eating <= 0
                && ChannelState <= 0 && IsCharging <= 0 && ChannelAttack == 0 && !_linkCableManual && !_linkCableFollow
                && Vector2.Distance(Projectile.Center, player.Center) < ElectricDashReach;

        // Whatever she was attacking with is dropped.
        internal void BeginElectricDash()
        {
            if (Projectile.ai[0] == 1f || Projectile.ai[0] == 2f)
            {
                Projectile.ai[0] = Projectile.ai[1] = 0f;
                Projectile.frame = Projectile.frameCounter = 0;
            }
            CantAttackTimer = Math.Max(CantAttackTimer, ElectricDashAttackCooldown);
            Projectile.netUpdate = true;
        }

        internal void StayInElectricBall()
        {
            if (!IsInElectricBall) electricBallAge = 0;
            electricBallAge++;
            electricBallTick = Main.GameUpdateCount;
            if (Main.myPlayer == Projectile.owner) CantAttackTimer = Math.Max(CantAttackTimer, ElectricDashAttackCooldown);
        }

        // Right behind the player, after all of her own movement. She gets there within the first few ticks.
        private void HoldInElectricBall()
        {
            if (!IsInElectricBall) return;
            Player player = Main.player[Projectile.owner];
            Vector2 spot = player.Center + new Vector2(player.direction * -26f, -10f + player.gfxOffY);
            Projectile.Center = electricBallAge < ElectricBallArrivalTicks ? Vector2.Lerp(Projectile.Center, spot, ElectricBallPull) : spot;
            Projectile.velocity = player.velocity;
            Projectile.spriteDirection = player.direction;
        }
    }
}
