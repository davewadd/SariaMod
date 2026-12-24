using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private SariaFireShotPlanner.Shot fireShot;
        private ulong firePlanTick = ulong.MaxValue;
        private Vector2 firePlanOrigin;
        private Vector2? fireCommandedPoint;
        private bool fireHasManualGuide;
        private SariaFireShotPlanner.Shot committedFireShot;
        private bool committedFireManual;

        private bool TryGetFireLaunchPosition(out Vector2 position)
        {
            position = Projectile.Center;
            if (SariaAttackMarkedSpot.TryGetMarkedSpotPosition(Projectile, 48, out Vector2 hand))
            {
                if (SariaFireShotPlanner.IsClear(position))
                    position = SariaFireShotPlanner.VisibleDestination(position, hand);
                else if (SariaFireShotPlanner.IsClear(hand)) position = hand;
            }
            return SariaFireShotPlanner.IsClear(position);
        }

        private void SelectFireSeekerTarget(bool hasGuide, ref bool foundTarget, ref Vector2 targetCenter, ref bool canSee)
        {
            if (Transform != 2 || Main.myPlayer != Projectile.owner) return;
            Player player = Main.player[Projectile.owner];
            bool selectedNpc = foundTarget && !player.Fairy().LinkCable && player.HasMinionAttackTargetNPC
                && player.HeldItem.type == ModContent.ItemType<HealBall>();
            Vector2? command = hasGuide || selectedNpc ? targetCenter : null;
            bool commandChanged = hasGuide != fireHasManualGuide || command.HasValue != fireCommandedPoint.HasValue
                || command.HasValue && Vector2.DistanceSquared(command.Value, fireCommandedPoint.Value) > 16f * 16f;
            fireCommandedPoint = command;
            fireHasManualGuide = hasGuide;

            if (commandChanged || firePlanTick == ulong.MaxValue || Main.GameUpdateCount - firePlanTick >= 12
                || Vector2.DistanceSquared(firePlanOrigin, Projectile.Center) > 48f * 48f)
            {
                firePlanTick = Main.GameUpdateCount;
                firePlanOrigin = Projectile.Center;
                RubyPsychicSeeker seeker = null;
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile child = Main.projectile[i];
                    if (child.active && child.owner == Projectile.owner && child.ModProjectile is RubyPsychicSeeker ruby
                        && ruby.IsDirectedBy(Projectile)) { seeker = ruby; break; }
                }
                bool hasOrigin = TryGetFireLaunchPosition(out Vector2 origin);
                if (seeker != null) { origin = seeker.Projectile.Center; hasOrigin = true; }
                fireShot = default;
                if (hasOrigin && SariaFireShotPlanner.TryPlan(origin, seeker?.Projectile.velocity ?? Vector2.Zero,
                    RangesFromHerself ? Projectile.Center : player.Center,
                    seeker?.Projectile.timeLeft ?? RubyPsychicSeeker.LifetimeTicks,
                    RubyPsychicSeeker.GetSteeringSpeed(player), command, out fireShot) && seeker != null)
                    seeker.SetDestination(Projectile, fireShot.Destination, !fireHasManualGuide);
            }
            foundTarget = fireShot.Valid;
            canSee = foundTarget;
            if (foundTarget) targetCenter = fireShot.Destination;
        }

        internal bool PrepareFireSeekerAttack()
        {
            committedFireShot = default;
            if (Main.myPlayer != Projectile.owner || !TryGetFireLaunchPosition(out Vector2 origin)) return false;
            Player player = Main.player[Projectile.owner];
            committedFireManual = fireHasManualGuide;
            return SariaFireShotPlanner.TryPlan(origin, Vector2.Zero,
                RangesFromHerself ? Projectile.Center : player.Center,
                RubyPsychicSeeker.LifetimeTicks, RubyPsychicSeeker.GetSteeringSpeed(player),
                fireCommandedPoint, out committedFireShot);
        }

        internal bool TryFireRubySeeker()
        {
            SariaFireShotPlanner.Shot committed = committedFireShot;
            committedFireShot = default;
            if (Main.myPlayer != Projectile.owner) return false;
            if (!TryGetFireLaunchPosition(out Vector2 origin))
            {
                return false;
            }
            Player player = Main.player[Projectile.owner];
            bool manual = fireHasManualGuide;
            // Revalidate at the actual firing frame, after facing and hand motion.
            if (!SariaFireShotPlanner.TryPlan(origin, Vector2.Zero,
                RangesFromHerself ? Projectile.Center : player.Center,
                RubyPsychicSeeker.LifetimeTicks, RubyPsychicSeeker.GetSteeringSpeed(player), fireCommandedPoint, out var shot))
            {
                // An enemy can leave acquisition range during the windup. Finish
                // the committed cast, still checking the route from the current hand.
                if (!committed.Valid || !SariaFireShotPlanner.TryPlan(origin, Vector2.Zero, origin,
                    RubyPsychicSeeker.LifetimeTicks, RubyPsychicSeeker.GetSteeringSpeed(player),
                    committed.Destination, out shot))
                {
                    return false;
                }
                manual = committedFireManual;
            }
            int index = Projectile.NewProjectile(Projectile.GetSource_FromThis(), origin, Vector2.Zero,
                ModContent.ProjectileType<RubyPsychicSeeker>(), Projectile.damage, 0f,
                Projectile.owner, player.whoAmI, Projectile.whoAmI);
            if (index >= 0 && index < Main.maxProjectiles && Main.projectile[index].ModProjectile is RubyPsychicSeeker seeker)
                seeker.SetDestination(Projectile, shot.Destination, !manual);
            firePlanTick = ulong.MaxValue;
            return index >= 0 && index < Main.maxProjectiles;
        }
    }
}
