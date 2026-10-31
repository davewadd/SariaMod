using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Ruby
{
    internal static class SariaFireShotPlanner
    {
        internal readonly struct Shot
        {
            internal readonly Vector2 Destination;
            internal readonly int FlightTicks;
            internal readonly bool Valid;

            internal Shot(Vector2 destination, int flightTicks)
            {
                Destination = destination;
                FlightTicks = flightTicks;
                Valid = true;
            }
        }

        internal static bool IsClear(Vector2 center)
        {
            float half = RubyPsychicSeeker.BodySize * 0.5f;
            return float.IsFinite(center.X) && float.IsFinite(center.Y)
                && center.X >= 16f + half && center.Y >= 16f + half
                && center.X < (Main.maxTilesX - 1) * 16f - half
                && center.Y < (Main.maxTilesY - 1) * 16f - half
                && !Collision.SolidCollision(center - new Vector2(half),
                    RubyPsychicSeeker.BodySize, RubyPsychicSeeker.BodySize);
        }

        // Check the whole 30-pixel body, including the motion between endpoints.
        // Platforms are passable, just as they are for the flying projectile.
        internal static Vector2 VisibleDestination(Vector2 origin, Vector2 destination)
        {
            if (!IsClear(origin)) return origin;
            Vector2 offset = destination - origin;
            int steps = Math.Max(1, (int)MathF.Ceiling(offset.Length() / 8f));
            Vector2 position = origin;
            for (int i = 1; i <= steps; i++)
            {
                Vector2 next = Vector2.Lerp(origin, destination, i / (float)steps);
                if (!IsClear(next))
                {
                    // Refine the contact so the chosen point sits beside the wall.
                    Vector2 blocked = next;
                    for (int j = 0; j < 5; j++)
                    {
                        Vector2 middle = (position + blocked) * 0.5f;
                        if (IsClear(middle)) position = middle;
                        else blocked = middle;
                    }
                    return position;
                }
                position = next;
            }
            return position;
        }

        internal static Vector2 SteeringVelocity(Vector2 position, Vector2 velocity, Vector2 destination, float speed)
        {
            Vector2 remaining = destination - position;
            Vector2 next = (velocity * 18f + remaining.SafeNormalize(Vector2.Zero) * speed) / 20f;
            // Keep the original inertia, but do not coast past the assigned spot.
            if (next.LengthSquared() > remaining.LengthSquared()) next = remaining;
            return next;
        }

        internal static bool TryPlan(Vector2 origin, Vector2 velocity, Vector2 rangeOrigin,
            int lifetime, float speed, Vector2? commandedPoint, out Shot shot)
        {
            shot = default;
            if (!IsClear(origin) || lifetime <= 2) return false;
            if (commandedPoint.HasValue)
                return TryPoint(origin, velocity, commandedPoint.Value, lifetime, speed, out shot);

            var targets = new List<NPC>();
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (npc.active && npc.CanBeChasedBy()
                    && Vector2.DistanceSquared(npc.Center, rangeOrigin) < 800f * 800f)
                    targets.Add(npc);
            }
            targets.Sort((a, b) => Vector2.DistanceSquared(origin, a.Center).CompareTo(Vector2.DistanceSquared(origin, b.Center)));
            int bestHits = 0;
            for (int i = 0; i < Math.Min(12, targets.Count); i++)
            {
                NPC target = targets[i];
                // Replanning from the seeker's position handles moving enemies;
                // the short lead avoids guessing their AI far into the future.
                if (!TryEnemy(origin, velocity, target, lifetime, speed, out Shot next)) continue;
                int hits = 0;
                foreach (NPC other in targets)
                    if (CircularHitboxUtility.Intersects(next.Destination, other.Hitbox, Explosion.BlastDiameter * 0.5f)) hits++;
                if (hits > bestHits || hits == bestHits && hits > 0 && next.FlightTicks < shot.FlightTicks)
                {
                    bestHits = hits;
                    shot = next;
                }
            }
            return shot.Valid;
        }

        private static bool TryEnemy(Vector2 origin, Vector2 velocity, NPC target,
            int lifetime, float speed, out Shot shot)
        {
            if (TryPoint(origin, velocity, target.Center + target.velocity * 12f,
                lifetime, speed, out shot, target.Hitbox)) return true;
            if (target.velocity != Vector2.Zero && TryPoint(origin, velocity, target.Center,
                lifetime, speed, out shot, target.Hitbox)) return true;

            // The blast can reach around terrain even when the seeker cannot.
            // Search visible detonation positions within its existing damage circle,
            // starting on the side closest to the seeker. No waypoint crosses a wall.
            float towardOrigin = (origin - target.Center).ToRotation();
            for (int ring = 0; ring < 2; ring++)
            {
                float radius = Explosion.BlastDiameter * 0.5f * (ring == 0 ? 0.96f : 0.5f);
                for (int sample = 0; sample < 16; sample++)
                {
                    int step = (sample + 1) / 2 * (sample % 2 == 0 ? -1 : 1);
                    Vector2 direction = (towardOrigin + step * MathHelper.TwoPi / 16f).ToRotationVector2();
                    Vector2 candidate = target.Center + direction * radius;
                    if (TryPoint(origin, velocity, candidate, lifetime, speed, out shot, target.Hitbox)) return true;
                }
            }
            shot = default;
            return false;
        }

        private static bool TryPoint(Vector2 origin, Vector2 velocity, Vector2 requested,
            int lifetime, float speed, out Shot shot, Rectangle? requiredTarget = null)
        {
            shot = default;
            if (!float.IsFinite(requested.X) || !float.IsFinite(requested.Y)) return false;
            // The old steering reaches half the requested speed at equilibrium.
            // Reserve its acceleration time and arrival margin within the same lifetime.
            float reach = Math.Max(0f, (lifetime - 12) * speed * 0.5f);
            Vector2 offset = requested - origin;
            if (offset.LengthSquared() > reach * reach) requested = origin + offset.SafeNormalize(Vector2.Zero) * reach;
            Vector2 destination = VisibleDestination(origin, requested);
            if (requiredTarget.HasValue && !CircularHitboxUtility.Intersects(destination,
                requiredTarget.Value, Explosion.BlastDiameter * 0.5f)) return false;
            Vector2 position = origin;
            for (int tick = 0; tick < lifetime - 1; tick++)
            {
                if (Vector2.DistanceSquared(position, destination) <= 0.01f)
                {
                    shot = new Shot(destination, tick);
                    return true;
                }
                velocity = SteeringVelocity(position, velocity, destination, speed);
                Vector2 next = position + velocity;
                // A visible point alone is insufficient when an existing seeker
                // has sideways momentum. Reject turns that would clip a corner.
                if (Vector2.DistanceSquared(VisibleDestination(position, next), next) > 0.01f) return false;
                position = next;
            }
            return false;
        }
    }
}
