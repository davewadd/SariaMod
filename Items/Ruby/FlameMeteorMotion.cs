using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Ruby
{
    internal static class FlameMeteorMotion
    {
        internal static bool TryWaterContact(Projectile projectile, Vector2 previousCenter, out Vector2 contact)
        {
            Vector2 halfSize = projectile.Size * 0.5f;
            Vector2 current = projectile.Center;
            if (previousCenter == current)
            {
                contact = current;
                return WaterBallLiquidSystem.IntersectsExtinguishingLiquid(current - halfSize, current + halfSize);
            }
            // Sample closer than half a body width, so even a shallow liquid cell
            // cannot be skipped by a fast meteor between updates.
            int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(previousCenter, current)
                / Math.Max(1f, Math.Min(halfSize.X, halfSize.Y))));
            for (int step = 0; step <= steps; step++)
            {
                contact = Vector2.Lerp(previousCenter, current, step / (float)steps);
                if (WaterBallLiquidSystem.IntersectsExtinguishingLiquid(contact - halfSize, contact + halfSize)) return true;
            }
            contact = current;
            return false;
        }

        internal static bool TryEnemyContact(Projectile projectile, Vector2 previousCenter, out Vector2 contact)
        {
            contact = projectile.Center;
            if (projectile.velocity.Y <= 0f) return false;
            float nearest = float.MaxValue;
            Vector2 offset = projectile.Center - previousCenter;
            float length = offset.Length();
            Vector2 padding = new Vector2(projectile.width, Math.Max(projectile.width, projectile.height)) + Vector2.One;
            Vector2 minimum = Vector2.Min(previousCenter, contact) - padding;
            Vector2 maximum = Vector2.Max(previousCenter, contact) + padding;
            Rectangle currentHitbox = projectile.Hitbox;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC target = Main.npc[i];
                if (!target.active || target.friendly || target.dontTakeDamage || target.immortal
                    || target.life <= 0) continue;
                // Physical contact is independent of homing eligibility, including
                // flying enemies that temporarily cannot be selected as targets.
                Vector2 targetEnd = target.position + target.Size;
                if (targetEnd.X < minimum.X || target.position.X > maximum.X
                    || targetEnd.Y < minimum.Y || target.position.Y > maximum.Y) continue;
                float distance = 0f;
                bool crossed = length > 0.001f && Collision.CheckAABBvLineCollision(target.position, target.Size,
                    previousCenter, projectile.Center, projectile.width, ref distance);
                if (!crossed && !target.Hitbox.Intersects(currentHitbox)) continue;
                float entry = crossed ? MathHelper.Clamp(distance, 0f, length) : length;
                if (entry >= nearest) continue;
                nearest = entry;
                contact = length > 0.001f ? previousCenter + offset * (entry / length) : projectile.Center;
            }
            return nearest < float.MaxValue;
        }

        internal static bool TryRetimeDescent(Projectile projectile, ref float accelerationX,
            ref float gravity, float speedScale)
        {
            if (projectile.velocity.Y < 0f) return false;
            Vector2 previousAcceleration = new Vector2(accelerationX, gravity);
            accelerationX *= speedScale * speedScale;
            gravity *= speedScale * speedScale;
            // Retain the same ballistic curve and landing area while changing
            // only its descending clock. Velocity stores the last discrete step.
            projectile.velocity = (projectile.velocity + previousAcceleration * 0.5f) * speedScale
                - new Vector2(accelerationX, gravity) * 0.5f;
            return true;
        }
    }
}
