using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Gores;
using Terraria;

namespace SariaMod.Items.Sapphire
{
    // The DEBUG planner (the user, 2026-11-02). It makes the same choices as
    // TryPlan above: same seeds, candidates, physics and ranking, with these
    // savings (the Nov 2 stress test measured 2.7 ms per update, up to 50 ms
    // per plan, with 150 to 200 NPCs):
    //  - NPCs that can never reach the ball's area are not forecast at all;
    //  - the others are forecast only as far as a candidate needs, and an NPC
    //    blocked by a wall is not run through tile collision again;
    //  - each candidate only checks NPCs that can come near its path;
    //  - a parked ball's tiles are not checked again;
    //  - buffers are reused, nothing is allocated per plan.
    // Two changes on top, both asked for: the ball eases into its stop point
    // (IceImbuedWaterBall.GetPlannedVelocity), and a shot that would park in the
    // air just in front of a tile flies into that tile instead when it still
    // hits at least as many enemies, so it bursts right away.
    internal static partial class SariaWaterShotPlanner
    {
        // A parked ball within this distance of a tile along its path tries the tile.
        internal const float TileSiblingSearch = 64f;
        // The sibling aims this far past the first contact, so it hits at full speed.
        internal const float TileSiblingOvershoot = 48f;
        private const int MaximumCandidates = 128;
        private static readonly NPC[] fastNpcs = new NPC[Main.maxNPCs];
        private static readonly bool[] fastEligible = new bool[Main.maxNPCs], fastFrozen = new bool[Main.maxNPCs],
            fastChilled = new bool[Main.maxNPCs], fastBlocked = new bool[Main.maxNPCs], fastDirect = new bool[Main.maxNPCs];
        private static readonly Vector2[] fastPosition = new Vector2[Main.maxNPCs], fastVelocity = new Vector2[Main.maxNPCs];
        private static readonly int[] fastForecastTick = new int[Main.maxNPCs], fastSeeds = new int[Main.maxNPCs],
            fastNear = new int[Main.maxNPCs];
        // Per tick bound on an NPC's movement on each axis (tile collision only shortens it).
        private static readonly float[] fastSpeedX = new float[Main.maxNPCs], fastSpeedY = new float[Main.maxNPCs];
        private static readonly Vector2[] fastCandidates = new Vector2[MaximumCandidates];
        private static readonly SeedDistance seedDistance = new SeedDistance();
        private static Rectangle[] fastPositions = Array.Empty<Rectangle>();
        private static int fastStride, fastCount, fastCandidateCount;

        private sealed class SeedDistance : IComparer<int>
        {
            internal Vector2 Origin;
            public int Compare(int a, int b) => Vector2.DistanceSquared(Origin, fastNpcs[a].Center)
                .CompareTo(Vector2.DistanceSquared(Origin, fastNpcs[b].Center));
        }

        internal static bool TryPlanFast(Vector2 origin, Vector2 rangeOrigin, int lifetime, float scale,
            bool ease, bool tileSiblings, out Shot shot)
        {
            int flightTicks = Math.Clamp(lifetime - 2, 0, IceImbuedWaterBall.ChilledLifetimeTicks - 2);
            int burstDelay = WaterBallExpirationVisual.BurstStartTick - 1;
            int horizon = flightTicks + burstDelay;
            bool up = Collision.up, down = Collision.down, stair = Collision.stair;
            bool stairFall = Collision.stairFall, sloping = Collision.sloping;
            try
            {
                CollectTargets(origin, rangeOrigin, flightTicks, horizon, scale);
                bool frozenOnly = !CollectSeeds(origin, false, out int seedCount);
                if (frozenOnly) CollectSeeds(origin, true, out seedCount);
                AddCandidatesFast(origin, flightTicks, horizon, seedCount);
                shot = default;
                EvaluateCandidatesFast(origin, scale, flightTicks, burstDelay, frozenOnly, ease, tileSiblings, ref shot);
                if (!shot.Valid && !frozenOnly)
                {
                    CollectSeeds(origin, true, out seedCount);
                    AddCandidatesFast(origin, flightTicks, horizon, seedCount);
                    EvaluateCandidatesFast(origin, scale, flightTicks, burstDelay, true, ease, tileSiblings, ref shot);
                }
                return shot.Valid;
            }
            finally
            {
                Collision.up = up;
                Collision.down = down;
                Collision.stair = stair;
                Collision.stairFall = stairFall;
                Collision.sloping = sloping;
            }
        }

        // Same targets as ForecastTargets, minus NPCs that can never matter: not
        // eligible (so never counted by a burst) and never within reach of any
        // ball position. Positions are filled lazily by Forecast.
        private static void CollectTargets(Vector2 origin, Vector2 rangeOrigin, int flightTicks, int horizon, float scale)
        {
            fastStride = horizon + 1;
            if (fastPositions.Length < Main.maxNPCs * fastStride)
                fastPositions = new Rectangle[Main.maxNPCs * fastStride];
            float ballReach = flightTicks * IceImbuedWaterBall.ReleaseSpeed
                + Math.Max(WaterBall.HitboxRadius, IceImbuedWaterBall.InnerCollisionRadius) * scale + 2f;
            fastCount = 0;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active || !npc.CanBeChasedBy()) continue;
                bool eligible = Vector2.DistanceSquared(npc.Center, rangeOrigin) < 800f * 800f;
                bool frozen = NpcFrozenController.HasFrozenEffect(npc);
                Vector2 velocity = frozen ? Vector2.Zero : npc.velocity;
                if (!eligible)
                {
                    float travel = velocity.Length() * horizon;
                    float halfDiagonal = 0.5f * (float)Math.Sqrt(npc.width * npc.width + npc.height * npc.height);
                    if (Vector2.Distance(npc.Center, origin) - travel - halfDiagonal - 2f > ballReach) continue;
                }
                int t = fastCount++;
                fastNpcs[t] = npc;
                fastEligible[t] = eligible;
                fastFrozen[t] = frozen;
                fastChilled[t] = FrozenNPCVisualManager.HasChilledGoreEffect(i);
                fastPosition[t] = npc.position;
                fastVelocity[t] = velocity;
                fastBlocked[t] = false;
                fastForecastTick[t] = 0;
                fastSpeedX[t] = Math.Abs(velocity.X) + 0.01f;
                fastSpeedY[t] = Math.Abs(velocity.Y) + 0.01f;
                fastPositions[t * fastStride] = new Rectangle((int)npc.position.X, (int)npc.position.Y, npc.width, npc.height);
            }
        }

        // ForecastTargets one tick at a time, only as far as asked. A blocked NPC
        // (tile collision returned zero) gets the same zero again every tick.
        private static Rectangle Forecast(int t, int tick)
        {
            int start = t * fastStride;
            if (fastForecastTick[t] >= tick) return fastPositions[start + tick];
            while (fastForecastTick[t] < tick)
            {
                NPC npc = fastNpcs[t];
                if (!fastBlocked[t])
                {
                    Vector2 step = npc.noTileCollide ? fastVelocity[t]
                        : Collision.TileCollision(fastPosition[t], fastVelocity[t], npc.width, npc.height, true, true);
                    if (!npc.noTileCollide && step == Vector2.Zero) fastBlocked[t] = true;
                    fastPosition[t] += step;
                }
                int next = ++fastForecastTick[t];
                fastPositions[start + next] = new Rectangle((int)fastPosition[t].X, (int)fastPosition[t].Y, npc.width, npc.height);
            }
            return fastPositions[start + tick];
        }

        private static Vector2 CenterAtFast(int t, int tick)
            => Forecast(t, Math.Clamp(tick, 0, fastStride - 1)).Center.ToVector2();

        // The bound on where an NPC can be by a tick, from its speed alone.
        private static Rectangle ReachBox(int t, int tick)
        {
            Rectangle start = fastPositions[t * fastStride];
            int growX = (int)Math.Ceiling(fastSpeedX[t] * tick) + 1, growY = (int)Math.Ceiling(fastSpeedY[t] * tick) + 1;
            return new Rectangle(start.X - growX, start.Y - growY, start.Width + 2 * growX, start.Height + 2 * growY);
        }

        // Whether the NPC's speed alone could bring its hitbox within the circle
        // by this tick. False means Intersects is false, without a forecast.
        private static bool MayTouch(int t, int tick, Vector2 center, float radius)
        {
            Rectangle start = fastPositions[t * fastStride];
            float growX = fastSpeedX[t] * tick + 1f, growY = fastSpeedY[t] * tick + 1f;
            float dx = Math.Max(Math.Max(start.Left - growX - center.X, center.X - (start.Right + growX)), 0f);
            float dy = Math.Max(Math.Max(start.Top - growY - center.Y, center.Y - (start.Bottom + growY)), 0f);
            return dx * dx + dy * dy <= (radius + 1f) * (radius + 1f);
        }

        // Whether every place the NPC could be by this tick is inside the circle.
        // True means Intersects is true, without a forecast.
        private static bool SurelyInside(int t, int tick, Vector2 center, float radius)
        {
            Rectangle start = fastPositions[t * fastStride];
            float growX = fastSpeedX[t] * tick + 1f, growY = fastSpeedY[t] * tick + 1f;
            float fx = Math.Max(Math.Abs(start.Left - growX - center.X), Math.Abs(start.Right + growX - center.X));
            float fy = Math.Max(Math.Abs(start.Top - growY - center.Y), Math.Abs(start.Bottom + growY - center.Y));
            return radius > 1f && fx * fx + fy * fy <= (radius - 1f) * (radius - 1f);
        }

        // TryPlan's seeds: eligible, frozen or not, nearest 12, in the same order.
        private static bool CollectSeeds(Vector2 origin, bool frozen, out int count)
        {
            count = 0;
            for (int t = 0; t < fastCount; t++)
                if (fastEligible[t] && fastFrozen[t] == frozen) fastSeeds[count++] = t;
            seedDistance.Origin = origin;
            Array.Sort(fastSeeds, 0, count, seedDistance);
            if (count > 12) count = 12;
            return count > 0;
        }

        private static void AddCandidatesFast(Vector2 origin, int flightTicks, int horizon, int seedCount)
        {
            fastCandidateCount = 0;
            if (seedCount == 0) return;
            float reach = flightTicks * IceImbuedWaterBall.ReleaseSpeed;
            for (int s = 0; s < seedCount; s++)
            {
                int target = fastSeeds[s];
                for (int tick = 1; tick <= flightTicks; tick++)
                    if (Vector2.DistanceSquared(origin, CenterAtFast(target, tick)) <= MathF.Pow(tick * IceImbuedWaterBall.ReleaseSpeed, 2f))
                    {
                        AddCandidate(CenterAtFast(target, tick));
                        break;
                    }
                Vector2 end = CenterAtFast(target, horizon);
                AddCandidate(end);
                Vector2 cluster = Vector2.Zero;
                int count = 0;
                for (int o = 0; o < seedCount; o++)
                {
                    Vector2 other = CenterAtFast(fastSeeds[o], horizon);
                    if (Vector2.DistanceSquared(end, other) > IceBurst.HitboxRadius * IceBurst.HitboxRadius) continue;
                    cluster += other;
                    count++;
                }
                if (count > 1) AddCandidate(cluster / count);
                AddCandidate(origin + (fastNpcs[target].Center - origin).SafeNormalize(Vector2.UnitX) * reach);
            }
            for (int i = 0; i < 16; i++)
                AddCandidate(origin + (MathHelper.TwoPi * i / 16f).ToRotationVector2() * reach);
            AddCandidate(origin);
        }

        private static void AddCandidate(Vector2 destination)
        {
            if (fastCandidateCount < MaximumCandidates) fastCandidates[fastCandidateCount++] = destination;
        }

        private static void EvaluateCandidatesFast(Vector2 origin, float scale, int flightTicks, int burstDelay,
            bool frozenOnly, bool ease, bool tileSiblings, ref Shot best)
        {
            for (int c = 0; c < fastCandidateCount; c++)
            {
                Vector2 destination = fastCandidates[c];
                Shot candidate = EvaluateFast(origin, destination, scale, flightTicks, burstDelay, frozenOnly, ease);
                if (tileSiblings && !candidate.TileImpact
                    && TryFindTileSibling(origin, destination, scale, out Vector2 sibling))
                {
                    Shot intoTile = EvaluateFast(origin, sibling, scale, flightTicks, burstDelay, frozenOnly, ease);
                    if (intoTile.Valid && (!candidate.Valid || intoTile.UsefulHits >= candidate.UsefulHits))
                        candidate = intoTile;
                }
                if (!candidate.Valid) continue;
                if (!best.Valid || candidate.UsefulHits > best.UsefulHits
                    || candidate.UsefulHits == best.UsefulHits && (candidate.DirectHits > best.DirectHits
                    || candidate.DirectHits == best.DirectHits && (candidate.BurstTick < best.BurstTick
                    || candidate.BurstTick == best.BurstTick && Vector2.DistanceSquared(origin, candidate.Destination) < Vector2.DistanceSquared(origin, best.Destination))))
                    best = candidate;
            }
        }

        // A tile within TileSiblingSearch past the stop point, along the same line.
        private static bool TryFindTileSibling(Vector2 origin, Vector2 destination, float scale, out Vector2 sibling)
        {
            sibling = default;
            Vector2 direction = destination - origin;
            if (direction.LengthSquared() < 1f) return false;
            direction.Normalize();
            float radius = IceImbuedWaterBall.InnerCollisionRadius * scale;
            for (float distance = 4f; distance <= TileSiblingSearch; distance += 4f)
            {
                if (!IceImbuedWaterBall.IntersectsSolidTileCircle(destination + direction * distance, radius)) continue;
                sibling = destination + direction * (distance + TileSiblingOvershoot);
                return true;
            }
            return false;
        }

        // Evaluate, on the cached targets. Identical results with ease off.
        private static Shot EvaluateFast(Vector2 origin, Vector2 destination, float scale, int flightTicks,
            int burstDelay, bool frozenOnly, bool ease)
        {
            Vector2 halfSize = new Vector2(WaterBall.ProjectileSize * 0.5f);
            Vector2 projectilePosition = origin - halfSize;
            Vector2 position = projectilePosition + halfSize;
            Rectangle damageHitbox = new Rectangle((int)projectilePosition.X, (int)projectilePosition.Y,
                WaterBall.ProjectileSize, WaterBall.ProjectileSize);
            float innerRadius = IceImbuedWaterBall.InnerCollisionRadius * scale;
            float hitRadius = WaterBall.HitboxRadius * scale;
            // Every ball position lies between origin and destination.
            float margin = Math.Max(innerRadius, hitRadius) + 2f;
            int left = (int)Math.Floor(Math.Min(origin.X, destination.X) - margin);
            int top = (int)Math.Floor(Math.Min(origin.Y, destination.Y) - margin);
            var pathBox = new Rectangle(left, top,
                (int)Math.Ceiling(Math.Max(origin.X, destination.X) + margin) - left,
                (int)Math.Ceiling(Math.Max(origin.Y, destination.Y) + margin) - top);
            int near = 0;
            for (int t = 0; t < fastCount; t++)
            {
                fastDirect[t] = false;
                if (ReachBox(t, flightTicks).Intersects(pathBox)) fastNear[near++] = t;
            }
            int expirationTick = flightTicks;
            bool tileImpact = false;
            bool parkedClear = false, parkedNear = false;
            Vector2 parkedAt = default;
            for (int tick = 0; tick <= flightTicks; tick++)
            {
                Vector2 remaining = destination - position;
                Vector2 velocity = IceImbuedWaterBall.GetPlannedVelocity(remaining, ease);
                // A parked ball on an already clear spot stays clear.
                bool parked = velocity == Vector2.Zero && parkedClear && position == parkedAt;
                if (parked && !parkedNear)
                {
                    // From here on only NPCs that can reach the parked spot can touch it.
                    parkedNear = true;
                    var spot = new Rectangle((int)Math.Floor(position.X - margin), (int)Math.Floor(position.Y - margin),
                        (int)Math.Ceiling(2f * margin) + 1, (int)Math.Ceiling(2f * margin) + 1);
                    int kept = 0;
                    for (int n = 0; n < near; n++)
                        if (ReachBox(fastNear[n], flightTicks).Intersects(spot)) fastNear[kept++] = fastNear[n];
                    near = kept;
                }
                if (!parked)
                {
                    if (IceImbuedWaterBall.IntersectsSolidTileCircle(position, innerRadius)
                        || IceImbuedWaterBall.IntersectsSolidTileCircle(position + velocity, innerRadius))
                    {
                        expirationTick = tick;
                        tileImpact = true;
                        break;
                    }
                    parkedClear = velocity == Vector2.Zero;
                    parkedAt = position;
                }
                bool innerContact = false;
                Vector2 hitCenter = new Vector2(damageHitbox.Center.X, damageHitbox.Center.Y);
                for (int n = 0; n < near && !innerContact; n++)
                {
                    int t = fastNear[n];
                    innerContact = MayTouch(t, tick, hitCenter, innerRadius)
                        && CircularHitboxUtility.Intersects(damageHitbox, Forecast(t, tick), innerRadius);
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
                hitCenter = new Vector2(damageHitbox.Center.X, damageHitbox.Center.Y);
                for (int n = 0; n < near; n++)
                {
                    int t = fastNear[n];
                    if (!fastDirect[t] && MayTouch(t, tick, hitCenter, hitRadius))
                        fastDirect[t] = CircularHitboxUtility.Intersects(damageHitbox, Forecast(t, tick), hitRadius);
                }
            }
            int burstTick = expirationTick + burstDelay;
            int useful = 0, directCount = 0;
            for (int t = 0; t < fastCount; t++)
            {
                if (!fastEligible[t] || fastFrozen[t] != frozenOnly) continue;
                bool physicalHit = fastDirect[t];
                bool burstHit = !frozenOnly && !fastChilled[t]
                    && MayTouch(t, burstTick, position, IceBurst.HitboxRadius)
                    && (SurelyInside(t, burstTick, position, IceBurst.HitboxRadius)
                        || CircularHitboxUtility.Intersects(position, Forecast(t, burstTick), IceBurst.HitboxRadius));
                if (physicalHit || burstHit) useful++;
                if (physicalHit) directCount++;
            }
            if (!tileImpact && expirationTick == flightTicks && Vector2.DistanceSquared(position, destination) > 0.01f)
                return default;
            return new Shot(destination, position, useful, directCount, burstTick, tileImpact);
        }
    }
}
