using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Topaz;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        // She cannot attack during the dash, and this much longer.
        internal const int ElectricDashAttackCooldown = 120;
        private const float ElectricDashReach = 1000f;
        private const float ElectricBallPull = 0.35f;
        // How far in front of the player she is.
        private static readonly Vector2 ElectricBallAhead = new Vector2(26f, 28f);
        private const float ElectricBallLift = -10f;
        private const int ElectricBallBody = 20;

        private ulong electricBallTick = ulong.MaxValue;
        private Vector2 electricBallHeading;
        private Vector2 electricBallOffset;

        // The ball calls StayInElectricBall in every one of its updates.
        internal bool IsInElectricBall => Main.GameUpdateCount - electricBallTick <= 1;

        internal bool CanElectricDash(Player player)
            => Transform == 3 && !IsTransforming && !IsTestSaria && !IsSummonWeakened && !Sleep && !Cursed && !CursedValue && Eating <= 0
                && ChannelState <= 0 && IsCharging <= 0 && ChannelAttack == 0 && !_linkCableManual && !_linkCableFollow
                && !IsWounded && roamOrder is not (SariaRoamOrder.OnHerOwn or SariaRoamOrder.Guard)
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
            SpendElectricCharge(ElectricDashCharge);
            Projectile.netUpdate = true;
        }

        internal void StayInElectricBall(Vector2 heading)
        {
            if (!IsInElectricBall) electricBallOffset = Projectile.Center - Main.player[Projectile.owner].Center;
            electricBallHeading = heading;
            electricBallTick = Main.GameUpdateCount;
            if (Main.myPlayer == Projectile.owner) CantAttackTimer = Math.Max(CantAttackTimer, ElectricDashAttackCooldown);
        }

        // In front of the player, after all of her own movement. She swings around when the dash turns, and tiles keep her close.
        private void HoldInElectricBall()
        {
            if (!IsInElectricBall) return;
            Player player = Main.player[Projectile.owner];
            Vector2 ahead = electricBallHeading * ElectricBallAhead;
            if (electricBallHeading.Y == 0f) ahead.Y = ElectricBallLift;
            electricBallOffset = Vector2.Lerp(electricBallOffset, ahead, ElectricBallPull);
            Projectile.Center = SariaLightningPlanner.FarthestClear(player.Center, player.Center + electricBallOffset, ElectricBallBody)
                + new Vector2(0f, player.gfxOffY);
            Projectile.velocity = player.velocity;
            Projectile.spriteDirection = player.direction;
        }
    }
}
