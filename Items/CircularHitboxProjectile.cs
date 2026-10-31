using Microsoft.Xna.Framework;
using System;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod
{
    /// <summary>
    /// Shared circular projectile collision contract.
    /// Specialized projectiles only need to provide their circular diameter.
    /// </summary>
    public abstract class CircularHitboxProjectile : ModProjectile
    {
        /// <summary>
        /// Supplies the unscaled diameter used by the circular hitbox.
        /// Override this when the circle is intentionally different from the
        /// projectile's current width.
        /// </summary>
        protected virtual float GetCircularHitboxDiameter()
        {
            return Projectile.width;
        }

        internal float GetCircularHitboxRadius()
        {
            return CircularHitboxUtility.GetRadius(
                GetCircularHitboxDiameter(),
                Projectile.scale);
        }

        public override bool? Colliding(
            Rectangle projHitbox,
            Rectangle targetHitbox)
        {
            return CircularHitboxUtility.Intersects(
                projHitbox,
                targetHitbox,
                GetCircularHitboxRadius());
        }
    }

    internal static class CircularHitboxUtility
    {
        internal static float GetRadius(float diameter, float scale)
        {
            return Math.Max(0f, diameter * 0.5f * scale);
        }

        internal static bool Intersects(
            Rectangle circularHitbox,
            Rectangle targetHitbox,
            float radius)
        {
            if (radius <= 0f)
                return false;

            Vector2 circleCenter = new Vector2(
                circularHitbox.Center.X,
                circularHitbox.Center.Y);
            return Intersects(circleCenter, targetHitbox, radius);
        }

        internal static bool Intersects(
            Vector2 circleCenter,
            Rectangle targetHitbox,
            float radius)
        {
            if (radius <= 0f)
                return false;

            float closestX = MathHelper.Clamp(
                circleCenter.X,
                targetHitbox.Left,
                targetHitbox.Right);
            float closestY = MathHelper.Clamp(
                circleCenter.Y,
                targetHitbox.Top,
                targetHitbox.Bottom);
            float distanceX = circleCenter.X - closestX;
            float distanceY = circleCenter.Y - closestY;
            return (distanceX * distanceX) + (distanceY * distanceY)
                <= radius * radius;
        }
    }
}
