using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Gores;
using Terraria;

namespace SariaMod.Items.Sapphire
{
    // A bounded forecast, evaluated at attack selection and again at release.
    // It predicts the existing ball physics; it never controls the burst clock.
    // With DEBUG on, TryPlan uses the cheaper planner (SariaWaterShotPlanner.Fast.cs).
    internal static partial class SariaWaterShotPlanner
    {
        internal readonly struct Shot
        {
            internal readonly Vector2 Destination, BurstCenter;
            internal readonly int UsefulHits, DirectHits, BurstTick;
            internal readonly bool TileImpact;
            internal bool Valid => UsefulHits > 0;

            internal Shot(Vector2 destination, Vector2 burstCenter, int useful, int direct, int burstTick, bool tile)
            {
                Destination = destination;
                BurstCenter = burstCenter;
                UsefulHits = useful;
                DirectHits = direct;
                BurstTick = burstTick;
                TileImpact = tile;
            }
        }

        private sealed class Target
        {
            internal NPC Npc;
            internal bool Eligible, Frozen, Chilled;
            internal Rectangle[] Positions;
            internal Vector2 CenterAt(int tick) => Positions[Math.Clamp(tick, 0, Positions.Length - 1)].Center.ToVector2();
        }

        internal static bool TryPlan(Vector2 origin, Vector2 rangeOrigin, int lifetime, float scale, out Shot shot)
        {
            if (global::SariaMod.Diagnostics.PsychicPelletFastMode.Enabled)
                return TryPlanFast(origin, rangeOrigin, lifetime, scale, true, true, out shot);
            int flightTicks = Math.Clamp(lifetime - 2, 0, IceImbuedWaterBall.ChilledLifetimeTicks - 2);
            int burstDelay = WaterBallExpirationVisual.BurstStartTick - 1;
            int horizon = flightTicks + burstDelay;
            List<Target> targets;
            bool up = Collision.up, down = Collision.down, stair = Collision.stair;
            bool stairFall = Collision.stairFall, sloping = Collision.sloping;
            try { targets = ForecastTargets(rangeOrigin, horizon); }
            finally
            {
                Collision.up = up;
                Collision.down = down;
                Collision.stair = stair;
                Collision.stairFall = stairFall;
                Collision.sloping = sloping;
            }
            var seeds = targets.FindAll(t => t.Eligible && !t.Frozen);
            bool frozenOnly = seeds.Count == 0;
            if (frozenOnly) seeds = targets.FindAll(t => t.Eligible && t.Frozen);
            seeds.Sort((a, b) => Vector2.DistanceSquared(origin, a.Npc.Center).CompareTo(Vector2.DistanceSquared(origin, b.Npc.Center)));
            // All enemies still count for collisions and coverage. Only candidate
            // seeds are capped, preventing quadratic work in large invasions.
            if (seeds.Count > 12) seeds.RemoveRange(12, seeds.Count - 12);
            var candidates = new List<Vector2>(100);
            AddCandidates(origin, flightTicks, horizon, seeds, candidates);
            shot = default;
            EvaluateCandidates(origin, scale, flightTicks, burstDelay, targets, candidates, frozenOnly, ref shot);
            if (!shot.Valid && !frozenOnly)
            {
                // A fresh enemy behind unreachable terrain is not a valid shot.
                // Frozen fallback still requires actual direct ball contact.
                candidates.Clear();
                seeds = targets.FindAll(t => t.Eligible && t.Frozen);
                seeds.Sort((a, b) => Vector2.DistanceSquared(origin, a.Npc.Center).CompareTo(Vector2.DistanceSquared(origin, b.Npc.Center)));
                if (seeds.Count > 12) seeds.RemoveRange(12, seeds.Count - 12);
                AddCandidates(origin, flightTicks, horizon, seeds, candidates);
                EvaluateCandidates(origin, scale, flightTicks, burstDelay, targets, candidates, true, ref shot);
            }
            return shot.Valid;
        }

        private static List<Target> ForecastTargets(Vector2 rangeOrigin, int horizon)
        {
            var result = new List<Target>();
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active || !npc.CanBeChasedBy()) continue;
                bool eligible = Vector2.DistanceSquared(npc.Center, rangeOrigin) < 800f * 800f;
                var target = new Target { Npc = npc, Eligible = eligible,
                    Frozen = NpcFrozenController.HasFrozenEffect(npc),
                    Chilled = FrozenNPCVisualManager.HasChilledGoreEffect(i),
                    Positions = new Rectangle[horizon + 1] };
                Vector2 position = npc.position;
                Vector2 velocity = target.Frozen ? Vector2.Zero : npc.velocity;
                for (int tick = 0; tick <= horizon; tick++)
                {
                    target.Positions[tick] = new Rectangle((int)position.X, (int)position.Y, npc.width, npc.height);
                    // Constant current velocity, clipped by actual terrain for
                    // solid NPCs. No invented future AI decisions or learning.
                    position += npc.noTileCollide ? velocity
                        : Collision.TileCollision(position, velocity, npc.width, npc.height, true, true);
                }
                result.Add(target);
            }
            return result;
        }

        private static void AddCandidates(Vector2 origin, int flightTicks, int horizon, List<Target> seeds, List<Vector2> candidates)
        {
            if (seeds.Count == 0) return;
            float reach = flightTicks * IceImbuedWaterBall.ReleaseSpeed;
            foreach (Target target in seeds)
            {
                // Earliest intercept at the ball's real speed. A fast target
                // leading away from the crowd does not dictate every candidate.
                for (int tick = 1; tick <= flightTicks; tick++)
                    if (Vector2.DistanceSquared(origin, target.CenterAt(tick)) <= MathF.Pow(tick * IceImbuedWaterBall.ReleaseSpeed, 2f))
                    {
                        candidates.Add(target.CenterAt(tick));
                        break;
                    }
                candidates.Add(target.CenterAt(horizon));
                Vector2 cluster = Vector2.Zero;
                int count = 0;
                foreach (Target other in seeds)
                {
                    if (Vector2.DistanceSquared(target.CenterAt(horizon), other.CenterAt(horizon)) > IceBurst.HitboxRadius * IceBurst.HitboxRadius) continue;
                    cluster += other.CenterAt(horizon);
                    count++;
                }
                if (count > 1) candidates.Add(cluster / count);
                // This ray can intentionally stop against the first intervening
                // wall rather than claiming an unobstructed shot behind it.
                candidates.Add(origin + (target.Npc.Center - origin).SafeNormalize(Vector2.UnitX) * reach);
            }
            // Include the floor/ceiling and surrounding walls, even when no NPC
            // lies directly along those rays (the shoot-at-her-feet case).
            for (int i = 0; i < 16; i++)
                candidates.Add(origin + (MathHelper.TwoPi * i / 16f).ToRotationVector2() * reach);
            candidates.Add(origin);
        }

        private static void EvaluateCandidates(Vector2 origin, float scale, int flightTicks, int burstDelay,
            List<Target> targets, List<Vector2> candidates, bool frozenOnly, ref Shot best)
        {
            foreach (Vector2 destination in candidates)
            {
                Shot candidate = Evaluate(origin, destination, scale, flightTicks, burstDelay, targets, frozenOnly);
                if (!candidate.Valid) continue;
                if (!best.Valid || candidate.UsefulHits > best.UsefulHits
                    || candidate.UsefulHits == best.UsefulHits && (candidate.DirectHits > best.DirectHits
                    || candidate.DirectHits == best.DirectHits && (candidate.BurstTick < best.BurstTick
                    || candidate.BurstTick == best.BurstTick && Vector2.DistanceSquared(origin, candidate.Destination) < Vector2.DistanceSquared(origin, best.Destination))))
                    best = candidate;
            }
        }

        private static Shot Evaluate(Vector2 origin, Vector2 destination, float scale, int flightTicks,
            int burstDelay, List<Target> targets, bool frozenOnly)
        {
            // Terraria advances the top-left position and truncates it for
            // Projectile.Hitbox. A float-center circle can incorrectly count a
            // grazing NPC hit just before the inner circle meets a tile edge.
            Vector2 halfSize = new Vector2(WaterBall.ProjectileSize * 0.5f);
            Vector2 projectilePosition = origin - halfSize;
            Vector2 position = projectilePosition + halfSize;
            Rectangle damageHitbox = new Rectangle((int)projectilePosition.X, (int)projectilePosition.Y,
                WaterBall.ProjectileSize, WaterBall.ProjectileSize);
            bool[] direct = new bool[targets.Count];
            int expirationTick = flightTicks;
            bool tileImpact = false;
            float innerRadius = IceImbuedWaterBall.InnerCollisionRadius * scale;
            for (int tick = 0; tick <= flightTicks; tick++)
            {
                Vector2 remaining = destination - position;
                Vector2 velocity = remaining.LengthSquared() <= IceImbuedWaterBall.ReleaseSpeed * IceImbuedWaterBall.ReleaseSpeed
                    ? remaining : Vector2.Normalize(remaining) * IceImbuedWaterBall.ReleaseSpeed;
                // Match the live ball: tile checks stop at the CURRENT center,
                // and precede inner NPC contact and ordinary projectile damage.
                if (IceImbuedWaterBall.IntersectsSolidTileCircle(position, innerRadius)
                    || IceImbuedWaterBall.IntersectsSolidTileCircle(position + velocity, innerRadius))
                {
                    expirationTick = tick;
                    tileImpact = true;
                    break;
                }
                bool innerContact = false;
                for (int i = 0; i < targets.Count; i++)
                {
                    Rectangle hitbox = targets[i].Positions[tick];
                    innerContact |= CircularHitboxUtility.Intersects(damageHitbox, hitbox, innerRadius);
                }
                if (innerContact || tick == flightTicks)
                {
                    expirationTick = tick;
                    break;
                }
                projectilePosition += velocity;
                position = projectilePosition + halfSize;
                damageHitbox.X = (int)projectilePosition.X;
                damageHitbox.Y = (int)projectilePosition.Y;
                for (int i = 0; i < targets.Count; i++)
                    direct[i] |= CircularHitboxUtility.Intersects(damageHitbox, targets[i].Positions[tick], WaterBall.HitboxRadius * scale);
            }
            int burstTick = expirationTick + burstDelay;
            int useful = 0, directCount = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                Target target = targets[i];
                if (!target.Eligible || target.Frozen != frozenOnly) continue;
                bool physicalHit = direct[i];
                bool burstHit = !frozenOnly && !target.Chilled
                    && CircularHitboxUtility.Intersects(position, target.Positions[burstTick], IceBurst.HitboxRadius);
                if (physicalHit || burstHit) useful++;
                if (physicalHit) directCount++;
            }
            // A point beyond this lifetime is still useful for a tile collision,
            // but an open-air plan must arrive before natural expiration.
            if (!tileImpact && expirationTick == flightTicks && Vector2.DistanceSquared(position, destination) > 0.01f)
                return default;
            return new Shot(destination, position, useful, directCount, burstTick, tileImpact);
        }
    }
}
