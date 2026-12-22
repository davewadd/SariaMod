using Microsoft.Xna.Framework;
using SariaMod.Items.Topaz;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        // The line appears as her attack starts. The strike comes when her arm is fully out.
        internal const int LightningLineFrame = 44;
        internal const int LightningStrikeFrame = 50;
        private const int LightningReplanTicks = 12;
        private const int LightningRetryTicks = 30; // nobody in reach: the full search ran for nothing

        private SariaLightningPlanner.Route lightningRoute;
        private SariaLightningPlanner.Route committedLightningRoute;
        private ulong lightningPlanTick = ulong.MaxValue;
        private Rectangle? lightningCommandedTarget;
        private bool lightningCommandIsEnemy;
        private SariaLightningStrike lightningLine;
        private int lightningSide;
        private ulong lightningSideTick;

        internal bool IsWindingUpLightning => Transform == 3 && ChannelAttack == 0 && Projectile.ai[0] == 2f
            && Projectile.frame is >= LightningLineFrame and <= LightningStrikeFrame;

        // Where her hand is on the frame of the strike when she faces this side, or as far out as tiles let it be.
        private Vector2 LightningHand(int side)
        {
            if (!SariaAttackMarkedSpot.TryGetMarkedSpotPosition(Projectile, LightningStrikeFrame, out Vector2 hand)) return Projectile.Center;
            if (side != Projectile.spriteDirection) hand.X = 2f * Projectile.Center.X - hand.X;
            return SariaLightningPlanner.FarthestClear(Projectile.Center, hand);
        }

        // While her line or strike is there. It calls FaceLightning in every one of its updates.
        private bool IsFacingLightning => lightningSide != 0 && Main.GameUpdateCount - lightningSideTick <= 1;

        // Keeps her outstretched arm on the side of her lightning, also while she follows a moving player.
        // Other players get her direction from the owner. Steering her with the Link Cable still turns her.
        internal void FaceLightning(int side)
        {
            lightningSide = side;
            lightningSideTick = Main.GameUpdateCount;
            bool steered = _linkCableManual && _linkCableLastInput.X != 0f;
            if (Main.myPlayer == Projectile.owner && !steered) Projectile.spriteDirection = side;
        }

        private int SideOf(Vector2 target) => target.X < Projectile.Center.X ? -1 : 1;

        // An enemy behind tiles counts as reachable when the lightning finds a way around them.
        // Routes are only searched while she is free to attack, and not on every tick.
        private void SelectLightningTarget(bool hasGuide, ref bool foundTarget, ref Vector2 targetCenter, ref bool canSee)
        {
            if (Transform != 3 || Main.myPlayer != Projectile.owner) return;
            if (!foundTarget)
            {
                lightningRoute = default;
                lightningPlanTick = ulong.MaxValue;
                return;
            }

            Player player = Main.player[Projectile.owner];
            bool selectedNpc = !hasGuide && !player.Fairy().LinkCable && player.HasMinionAttackTargetNPC
                && player.HeldItem.type == ModContent.ItemType<HealBall>();
            lightningCommandedTarget = hasGuide ? new Rectangle((int)targetCenter.X - 1, (int)targetCenter.Y - 1, 2, 2)
                : selectedNpc ? Main.npc[player.MinionAttackTargetNPC].Hitbox : null;
            lightningCommandIsEnemy = selectedNpc;

            bool freeToAttack = Projectile.ai[0] == 0f && CantAttackTimer <= 0
                && player.ownedProjectileCounts[ModContent.ProjectileType<SariaLightningStrike>()] <= 0;
            int wait = lightningRoute.Valid ? LightningReplanTicks : LightningRetryTicks;
            if (freeToAttack && (lightningPlanTick == ulong.MaxValue || Main.GameUpdateCount - lightningPlanTick >= (ulong)wait))
            {
                lightningPlanTick = Main.GameUpdateCount;
                TryPlanLightning(Projectile.spriteDirection, 0, out lightningRoute);
            }
            canSee = lightningRoute.Valid;
            if (canSee) targetCenter = lightningRoute.Target;
        }

        private bool TryPlanLightning(int handSide, int preferredSide, out SariaLightningPlanner.Route route)
        {
            Vector2 rangeOrigin = _linkCableFollow || IsPinnedTestSaria ? Projectile.Center : Main.player[Projectile.owner].Center;
            return lightningCommandedTarget is Rectangle target
                ? SariaLightningPlanner.TryPlanTo(LightningHand(handSide), target, mustReach: lightningCommandIsEnemy, out route)
                : SariaLightningPlanner.TryPlan(LightningHand(handSide), rangeOrigin, preferredSide, out route);
        }

        internal bool PrepareLightningAttack()
        {
            if (Main.myPlayer != Projectile.owner || !TryPlanLightning(Projectile.spriteDirection, 0, out committedLightningRoute)) return false;
            lightningRoute = committedLightningRoute; // she turns to this one
            return true;
        }

        // The line starts at the hand on the side it goes to, and she turns there. If the enemy is
        // out of reach by now, she finishes the attack at the spot she chose.
        internal void LaunchLightning()
        {
            SariaLightningPlanner.Route chosen = committedLightningRoute;
            committedLightningRoute = default;
            if (Main.myPlayer != Projectile.owner) return;
            lightningPlanTick = ulong.MaxValue;
            int side = chosen.Valid ? SideOf(chosen.Target) : Projectile.spriteDirection;
            if (!TryPlanLightning(side, side, out SariaLightningPlanner.Route route))
            {
                var spot = new Rectangle((int)chosen.Target.X - 1, (int)chosen.Target.Y - 1, 2, 2);
                if (!chosen.Valid || !SariaLightningPlanner.TryPlanTo(LightningHand(side), spot, mustReach: false, out route)) return;
            }
            // Nobody is left on that side.
            else if (SideOf(route.Target) != side && TryPlanLightning(-side, -side, out SariaLightningPlanner.Route otherSide)) route = otherSide;
            side = SideOf(route.Target);
            lightningLine = SariaLightningStrike.Launch(Projectile, route, side);
            if (lightningLine != null) FaceLightning(side);
        }

        internal void StrikeLightning()
        {
            SariaLightningStrike waiting = lightningLine;
            lightningLine = null;
            // Its slot may belong to another projectile by now.
            if (waiting == null || !waiting.Projectile.active || waiting.Projectile.ModProjectile != waiting) return;
            waiting.Strike(Projectile.Center, LightningHand(Projectile.spriteDirection));
        }
    }
}
