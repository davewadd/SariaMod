using Microsoft.Xna.Framework;

namespace SariaMod.Performance
{
    public sealed partial class TrainingDimensionOverlay
    {
        private static Vector2 PlaceDotLabel(Vector2 dot, Vector2 size, Rectangle? saria)
        {
            Vector2 above = dot + new Vector2(-size.X * 0.5f, -size.Y - 12f);
            if (!saria.HasValue) return above;
            bool Overlaps(Vector2 point) => new Rectangle((int)point.X - 2, (int)point.Y - 2,
                (int)System.Math.Ceiling(size.X) + 4, (int)System.Math.Ceiling(size.Y) + 4).Intersects(saria.Value);
            if (!Overlaps(above)) return above;
            Vector2 below = dot + new Vector2(-size.X * 0.5f, 14f);
            if (!Overlaps(below)) return below;
            // If she overlaps both vertical choices, use the clear side of the dot.
            Rectangle body = saria.Value;
            return body.Center.X <= dot.X
                ? new Vector2(System.Math.Max(dot.X + 14f, body.Right + 6f), dot.Y - size.Y * 0.5f)
                : new Vector2(System.Math.Min(dot.X - 14f - size.X, body.Left - 6f - size.X), dot.Y - size.Y * 0.5f);
        }
    }
}
