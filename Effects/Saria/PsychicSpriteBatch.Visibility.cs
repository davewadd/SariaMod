using System;
using Microsoft.Xna.Framework;

namespace SariaMod.Items.Strange
{
    internal static partial class PsychicSpriteBatch
    {
        private static bool QuadOutsideViewport(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            // Retain the original quad and UV interpolation whenever it can touch the viewport.
            if (transform.M14 != 0f || transform.M24 != 0f || transform.M44 != 1f) return false;
            a = Vector2.Transform(a, transform); b = Vector2.Transform(b, transform);
            c = Vector2.Transform(c, transform); d = Vector2.Transform(d, transform);
            Vector2 min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
            Vector2 max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
            if (!float.IsFinite(min.X) || !float.IsFinite(min.Y) || !float.IsFinite(max.X) || !float.IsFinite(max.Y)
                || Math.Abs(min.X) > 16777216f || Math.Abs(min.Y) > 16777216f
                || Math.Abs(max.X) > 16777216f || Math.Abs(max.Y) > 16777216f) return false;
            var device = atlas.GraphicsDevice;
            var viewport = device.Viewport;
            float left = 0f, top = 0f, right = viewport.Width, bottom = viewport.Height;
            if (drawRasterizer != null && drawRasterizer.ScissorTestEnable)
            {
                Rectangle clip = device.ScissorRectangle;
                left = Math.Max(left, clip.Left - viewport.X); top = Math.Max(top, clip.Top - viewport.Y);
                right = Math.Min(right, clip.Right - viewport.X); bottom = Math.Min(bottom, clip.Bottom - viewport.Y);
            }
            const float guard = 2f;
            return max.X < left - guard || max.Y < top - guard || min.X > right + guard || min.Y > bottom + guard;
        }
    }
}
