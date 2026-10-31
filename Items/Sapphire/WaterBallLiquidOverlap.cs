using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Sapphire
{
    public sealed partial class WaterBallLiquidSystem
    {
        internal static bool IsExposedFieldSurface(Projectile source, Vector2 point)
        {
            if (Collision.SolidCollision(point - new Vector2(5f), 10, 10)) return false;
            Vector2 normal = (point - source.Center).SafeNormalize(Vector2.UnitX);
            Vector2 outside = point + normal * 14f;
            return !TryGetLiquidAtPoint(outside, out _);
        }

        internal static float GetNativeSurfaceBlend(Vector2 point)
        {
            Refresh();
            float blend = 0f;
            foreach (WaterBall ball in candidates)
            {
                if (ball is not WaterSummonField field) continue;
                Projectile projectile = field.Projectile;
                if (!projectile.active || !ReferenceEquals(projectile.ModProjectile, field)
                    || !ReferenceEquals(Main.projectile[projectile.whoAmI], projectile)) continue;
                if (!field.IsExpiring && !IsActive(field)) continue;
                float opacity = field.IsExpiring ? field.ExpirationVisualOpacity : 1f;
                float depth = WaterBall.HitboxRadius * projectile.scale - 5f - Vector2.Distance(point, projectile.Center);
                float coverage = MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp(depth / 32f, 0f, 1f));
                blend = Math.Max(blend, coverage * opacity);
            }
            return blend;
        }

        internal static void FillVisualOverlap(Projectile source, Vector2 origin, int size, float[] coverage)
        {
            int step = WaterSummonFieldOverlap.PixelSize;
            int left = Math.Max(0, (int)MathF.Floor(origin.X / 16f));
            int top = Math.Max(0, (int)MathF.Floor(origin.Y / 16f));
            int right = Math.Min(Main.maxTilesX - 1, (int)MathF.Floor((origin.X + size * step) / 16f));
            int bottom = Math.Min(Main.maxTilesY - 1, (int)MathF.Floor((origin.Y + size * step) / 16f));
            for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
            {
                if (!TryLiquidBounds(x, y, out Vector2 min, out Vector2 max)) continue;
                int x0 = Math.Max(0, (int)MathF.Floor((min.X - origin.X) / step));
                int y0 = Math.Max(0, (int)MathF.Floor((min.Y - origin.Y) / step));
                int x1 = Math.Min(size - 1, (int)MathF.Ceiling((max.X - origin.X) / step) - 1);
                int y1 = Math.Min(size - 1, (int)MathF.Ceiling((max.Y - origin.Y) / step) - 1);
                for (int row = y0; row <= y1; row++)
                for (int col = x0; col <= x1; col++)
                {
                    float px = origin.X + col * step, py = origin.Y + row * step;
                    float width = Math.Max(0, Math.Min(px + step, max.X) - Math.Max(px, min.X));
                    float height = Math.Max(0, Math.Min(py + step, max.Y) - Math.Max(py, min.Y));
                    coverage[row * size + col] = Math.Min(1f, coverage[row * size + col] + width * height / (step * step));
                }
            }

            Refresh();
            foreach (WaterBall ball in candidates)
            {
                if (ball.Projectile == source || !IsActive(ball)) continue;
                Vector2 center = ball.Projectile.Center - origin;
                float radius = WaterBall.HitboxRadius * ball.Projectile.scale;
                int x0 = Math.Max(0, (int)MathF.Floor((center.X - radius - step) / step));
                int y0 = Math.Max(0, (int)MathF.Floor((center.Y - radius - step) / step));
                int x1 = Math.Min(size - 1, (int)MathF.Ceiling((center.X + radius + step) / step));
                int y1 = Math.Min(size - 1, (int)MathF.Ceiling((center.Y + radius + step) / step));
                for (int row = y0; row <= y1; row++)
                for (int col = x0; col <= x1; col++)
                {
                    float distance = Vector2.Distance(new Vector2((col + 0.5f) * step, (row + 0.5f) * step), center);
                    float amount = MathHelper.Clamp(0.5f + (radius - distance) / step, 0f, 1f);
                    coverage[row * size + col] = Math.Max(coverage[row * size + col], amount);
                }
            }
        }
    }
}
