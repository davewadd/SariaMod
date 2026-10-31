using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Shaders;
using Terraria.Graphics.Effects;
using Terraria.ID;

namespace SariaMod.Items.Sapphire
{
    public sealed partial class WaterBallLiquidSystem
    {
        internal static bool TryGetLiquidAtPoint(Vector2 point, out int liquidType)
        {
            int x = (int)MathF.Floor(point.X / 16f), y = (int)MathF.Floor(point.Y / 16f);
            if (x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY)
            {
                Tile tile = Main.tile[x, y];
                float surface = (y + 1) * 16f - tile.LiquidAmount * (16f / 255f);
                if (tile.LiquidAmount > 0 && point.Y >= surface)
                {
                    liquidType = tile.LiquidType;
                    return true;
                }
            }
            liquidType = LiquidID.Water;
            return Intersects(point, 0f, 0f);
        }

        internal static void DisturbSurface(Vector2 point, Vector2 normal, float strength)
        {
            if (Main.dedServ || Main.GameUpdateCount % 8 != 0 || strength <= 0.005f) return;
            Refresh();
            bool touchedBall = false;
            foreach (WaterBall ball in candidates)
            {
                if (!IsActive(ball)) continue;
                float radius = WaterBall.HitboxRadius * ball.Projectile.scale;
                if (Math.Abs(Vector2.Distance(point, ball.Projectile.Center) - radius) > 1f) continue;
                ball.DisturbSurface(point, strength);
                touchedBall = true;
            }
            if (!touchedBall && Filters.Scene["WaterDistortion"]?.GetShader() is WaterShaderData waterShader)
                waterShader.QueueRipple(point - normal * 4f, 0.6f * strength, new Vector2(24f, 12f),
                    RippleShape.Circle, normal.ToRotation());
        }

        internal static bool IntersectsExtinguishingLiquid(Vector2 minimum, Vector2 maximum)
        {
            if (Intersects(minimum, maximum.X - minimum.X, maximum.Y - minimum.Y)) return true;
            int left = Math.Max(0, (int)MathF.Floor(minimum.X / 16));
            int top = Math.Max(0, (int)MathF.Floor(minimum.Y / 16));
            int right = Math.Min(Main.maxTilesX - 1, (int)MathF.Floor(maximum.X / 16));
            int bottom = Math.Min(Main.maxTilesY - 1, (int)MathF.Floor(maximum.Y / 16));
            for (int x = left; x <= right; x++)
            for (int y = top; y <= bottom; y++)
                if (TryLiquidBounds(x, y, out Vector2 min, out Vector2 max)
                    && maximum.X >= min.X && minimum.X <= max.X && maximum.Y >= min.Y && minimum.Y <= max.Y) return true;
            return false;
        }

        internal static bool ContainsExtinguishingLiquid(Vector2 point)
        {
            if (Intersects(point, 0, 0)) return true;
            int x = (int)MathF.Floor(point.X / 16), y = (int)MathF.Floor(point.Y / 16);
            return TryLiquidBounds(x, y, out Vector2 minimum, out Vector2 maximum)
                && point.Y >= minimum.Y && point.Y <= maximum.Y;
        }

        private static bool TryLiquidBounds(int x, int y, out Vector2 minimum, out Vector2 maximum)
        {
            minimum = maximum = Vector2.Zero;
            if (x < 0 || y < 0 || x >= Main.maxTilesX || y >= Main.maxTilesY) return false;
            Tile tile = Main.tile[x, y];
            if (tile.LiquidAmount == 0 || tile.LiquidType == LiquidID.Lava) return false;
            minimum = new Vector2(x * 16, y * 16 + (256 - tile.LiquidAmount) / 16f);
            maximum = new Vector2(x * 16 + 16, y * 16 + 16);
            return true;
        }

        internal static bool TryRaycastExtinguishingLiquid(Vector2 origin, Vector2 direction, float maximumDistance,
            float halfWidth, out float distance, out Vector2 point, out Vector2 normal)
        {
            direction = direction.SafeNormalize(Vector2.UnitX);
            distance = maximumDistance;
            point = origin + direction * distance;
            normal = -direction;
            // An already submerged source has no dry beam segment. Keep its
            // contact at the source instead of projecting it onto a distant
            // sphere edge, which can jump around as the aim or water moves.
            if (ContainsExtinguishingLiquid(origin))
            {
                distance = 0f;
                point = origin;
                return true;
            }
            bool found = false;
            Vector2 tangent = new Vector2(-direction.Y, direction.X);
            Refresh();
            foreach (WaterBall ball in candidates)
            {
                if (!IsActive(ball)) continue;
                Vector2 center = ball.Projectile.Center;
                float radius = WaterBall.HitboxRadius * ball.Projectile.scale;
                Vector2 offset = center - origin;
                float forward = Vector2.Dot(offset, direction);
                float side = Vector2.Dot(offset, tangent);
                float beamSide = MathHelper.Clamp(side, -halfWidth, halfWidth);
                float separation = side - beamSide;
                float discriminant = radius * radius - separation * separation;
                if (discriminant < 0) continue;
                float reach = MathF.Sqrt(discriminant);
                if (forward + reach < 0) continue;
                float entry = Math.Max(0, forward - reach);
                if (entry > distance) continue;
                normal = (origin + direction * entry + tangent * beamSide - center).SafeNormalize(-direction);
                point = center + normal * radius;
                distance = entry;
                found = true;
            }

            // Visit crossed cells plus the beam's width. A thin or partial
            // liquid cell cannot disappear between fixed-distance samples.
            int tileX = (int)MathF.Floor(origin.X / 16), tileY = (int)MathF.Floor(origin.Y / 16);
            int stepX = Math.Sign(direction.X), stepY = Math.Sign(direction.Y);
            float deltaX = stepX == 0 ? float.PositiveInfinity : 16 / Math.Abs(direction.X);
            float deltaY = stepY == 0 ? float.PositiveInfinity : 16 / Math.Abs(direction.Y);
            float nextX = stepX == 0 ? float.PositiveInfinity : ((tileX + (stepX > 0 ? 1 : 0)) * 16 - origin.X) / direction.X;
            float nextY = stepY == 0 ? float.PositiveInfinity : ((tileY + (stepY > 0 ? 1 : 0)) * 16 - origin.Y) / direction.Y;
            int neighbors = (int)Math.Ceiling(halfWidth / 16f);
            float walked = 0;
            while (walked <= distance + halfWidth)
            {
                for (int x = tileX - neighbors; x <= tileX + neighbors; x++)
                for (int y = tileY - neighbors; y <= tileY + neighbors; y++)
                {
                    if (!TryLiquidBounds(x, y, out Vector2 min, out Vector2 max)
                        || !BeamBox(origin, direction, tangent, halfWidth, min, max, distance,
                            out float entry, out Vector2 waterPoint, out Vector2 waterNormal)) continue;
                    normal = waterNormal;
                    point = waterPoint;
                    distance = entry;
                    found = true;
                }
                if (nextX < nextY) { walked = nextX; nextX += deltaX; tileX += stepX; }
                else { walked = nextY; nextY += deltaY; tileY += stepY; }
            }
            return found;
        }

        private static bool BeamBox(Vector2 origin, Vector2 direction, Vector2 tangent, float halfWidth,
            Vector2 min, Vector2 max, float limit, out float distance, out Vector2 point, out Vector2 normal)
        {
            distance = limit;
            point = origin + direction * limit;
            normal = -direction;
            // Terraria's thick line is a rectangle with a flat end, not a
            // capsule. Test its front and sides against the actual liquid.
            if (RayBox(origin - tangent * halfWidth, tangent, min, max, halfWidth * 2,
                out float across, out _))
            {
                distance = 0;
                point = origin + tangent * (across - halfWidth);
                return true;
            }
            bool found = false;
            for (int sample = 0; sample < 3; sample++)
            {
                int side = sample == 0 ? -1 : sample == 1 ? 1 : 0;
                Vector2 start = origin + tangent * (side * halfWidth);
                if (!RayBox(start, direction, min, max, distance, out float entry, out Vector2 hitNormal)) continue;
                distance = entry;
                point = start + direction * entry;
                normal = hitNormal;
                found = true;
            }
            for (int corner = 0; corner < 4; corner++)
            {
                Vector2 candidate = new Vector2((corner & 1) == 0 ? min.X : max.X,
                    (corner & 2) == 0 ? min.Y : max.Y);
                Vector2 offset = candidate - origin;
                float entry = Vector2.Dot(offset, direction);
                if (entry < 0 || entry > distance || (found && entry == distance)
                    || Math.Abs(Vector2.Dot(offset, tangent)) > halfWidth) continue;
                distance = entry;
                point = candidate;
                normal = -direction;
                found = true;
            }
            return found;
        }

        private static bool RayBox(Vector2 origin, Vector2 direction, Vector2 min, Vector2 max, float limit,
            out float entry, out Vector2 normal)
        {
            entry = 0;
            normal = -direction;
            float exit = limit;
            for (int axis = 0; axis < 2; axis++)
            {
                float p = axis == 0 ? origin.X : origin.Y;
                float d = axis == 0 ? direction.X : direction.Y;
                float low = axis == 0 ? min.X : min.Y;
                float high = axis == 0 ? max.X : max.Y;
                if (Math.Abs(d) < 0.000001f) { if (p < low || p > high) return false; continue; }
                float a = (low - p) / d, b = (high - p) / d;
                float near = Math.Min(a, b);
                if (near > entry)
                {
                    entry = near;
                    normal = axis == 0 ? new Vector2(-Math.Sign(d), 0) : new Vector2(0, -Math.Sign(d));
                }
                exit = Math.Min(exit, Math.Max(a, b));
                if (entry > exit) return false;
            }
            return true;
        }
    }
}
