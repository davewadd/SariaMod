using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    internal static partial class PsychicSpriteBatch
    {
        internal static void GapQuad(int texture, Vector2 a, Vector2 b, Vector2 c, Vector2 d,
            Vector2 center, float scale, float rotation, Color tint, float opacity)
        {
            Color color = tint;
            color.A = (byte)Math.Clamp((int)MathF.Round(opacity * overallOpacity * 255), 0, 255);
            if (color.A == 0) return;
            float cosine = MathF.Cos(rotation), sine = MathF.Sin(rotation);
            Vector2 size = dimensions[texture] * scale;
            PsychicVertex Vertex(Vector2 point)
            {
                Vector2 local = point - center;
                return new PsychicVertex { Position = point - Main.screenPosition, Color = color,
                    Local = new Vector2(local.X * cosine + local.Y * sine, -local.X * sine + local.Y * cosine) / size + new Vector2(.5f),
                    Bounds = bounds[texture], Parameters = new Vector4(0, 0, 1, 0) };
            }
            PsychicVertex va = Vertex(a), vb = Vertex(b), vc = Vertex(c), vd = Vertex(d);
            if (QuadOutsideViewport(va.Position, vb.Position, vc.Position, vd.Position)) return;
            if (screen) Flush();
            screen = false;
            AppendQuad(va, vb, vc, vd);
        }
    }
}
