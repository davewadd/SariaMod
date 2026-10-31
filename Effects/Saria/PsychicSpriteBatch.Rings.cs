using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Dusts;

namespace SariaMod.Items.Strange
{
    internal static partial class PsychicSpriteBatch
    {
        private static Texture2D ringDust;
        private const int DustSize = 12;
        // Saved outlines at increasing densities. Enlarging a shape selects a
        // fuller outline; all of its samples still belong to one dust carrier.
        private static readonly RingBasis[][] ringCircles = CreateRingCircles();
        private readonly struct RingBasis
        {
            internal readonly Vector2 Unit, Third, Fifth;
            internal RingBasis(float angle)
            {
                Unit = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                Third = new Vector2(MathF.Sin(angle * 3f), MathF.Cos(angle * 3f));
                Fifth = new Vector2(MathF.Sin(angle * 5f), MathF.Cos(angle * 5f));
            }
        }
        private readonly struct RingPhase
        {
            internal readonly Vector2 Third, Fifth, Light, Rotation;
            internal RingPhase(float phase, float rotation)
            {
                Third = new Vector2(MathF.Cos(phase * .7f), -MathF.Sin(phase * .7f));
                Fifth = new Vector2(MathF.Cos(phase), MathF.Sin(phase));
                Light = new Vector2(MathF.Cos(phase * .8f), -MathF.Sin(phase * .8f));
                Rotation = new Vector2(MathF.Cos(rotation), MathF.Sin(rotation));
            }
            internal Vector2 Rotate(Vector2 p) => new(p.X * Rotation.X - p.Y * Rotation.Y, p.X * Rotation.Y + p.Y * Rotation.X);
        }

        private static RingBasis[][] CreateRingCircles()
        {
            var result = new RingBasis[14][];
            for (int i = 0; i < result.Length; i++)
            {
                var circle = result[i] = new RingBasis[PsychicRingShapeDust.PointCount + i * 16];
                for (int point = 0; point < circle.Length; point++)
                    circle[point] = new RingBasis((point + .5f) * MathHelper.TwoPi / circle.Length);
            }
            return result;
        }

        private static RingBasis[] RingCircle(Vector2 radius)
        {
            int level = (int)MathF.Ceiling((Math.Max(radius.X, radius.Y) * (48f / 18f) - 48f) / 16f);
            return ringCircles[Math.Clamp(level, 0, ringCircles.Length - 1)];
        }

        private static void PrepareRingDust()
        {
            if (ringDust != null || Main.dedServ) return;
            InitializeRingDust(ModContent.Request<Texture2D>("SariaMod/Dusts/Psychic3", AssetRequestMode.ImmediateLoad).Value);
        }

        internal static void InitializeRingDust(Texture2D source)
        {
            DisposeRingDust();
            var pixels = new Color[source.Width * source.Height];
            source.GetData(pixels);
            var data = new Color[DustSize * DustSize];
            float Sample(int x, int y) => (uint)x < 8 && (uint)y < 8
                ? pixels[(y + 10) * source.Width + x].R / 255f : 0f;
            // Prepare the existing Psychic dust once. The broad purple falloff
            // and pale pink center use the same soft-light palette as the arms.
            for (int y = 0; y < DustSize; y++)
                for (int x = 0; x < DustSize; x++)
                {
                    float core = Sample(x - 2, y - 2), glow = 0f;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            glow += Sample(x - 2 + dx, y - 2 + dy) * (3 - Math.Abs(dx)) * (3 - Math.Abs(dy)) / 81f;
                    float strength = Math.Min(1f, core * .7f + glow * 1.15f);
                    Color color = Color.Lerp(new Color(182, 54, 225), new Color(255, 192, 239), core);
                    color *= strength;
                    color.A = 0;
                    data[y * DustSize + x] = color;
                }
            ringDust = new Texture2D(source.GraphicsDevice, DustSize, DustSize);
            ringDust.SetData(data);
        }

        internal static void DisposeRingDust() { ringDust?.Dispose(); ringDust = null; }

        private static void CopyRingDust(Color[] data)
        {
            if (ringDust == null) return;
            var pixels = new Color[DustSize * DustSize];
            ringDust.GetData(pixels);
            int x0 = (RingDust - 1) % 4 * Cell + 12, y0 = (RingDust - 1) / 4 * Cell + 12;
            dimensions[RingDust] = new Vector2(DustSize);
            bounds[RingDust] = new Vector4(x0 / (float)AtlasWidth, y0 / (float)AtlasHeight,
                DustSize / (float)AtlasWidth, DustSize / (float)AtlasHeight);
            for (int y = 0; y < DustSize; y++) Array.Copy(pixels, y * DustSize, data, (y0 + y) * AtlasWidth + x0, DustSize);
        }

        private static void RingPoint(RingBasis[] circle, int i, Vector2 radius, in RingPhase phase, float width,
            out Vector2 point, out Vector2 size, out Vector2 tangent, out float strength)
        {
            RingBasis basis = circle[i];
            float ripple = Vector2.Dot(basis.Fifth, phase.Fifth) * .18f + Vector2.Dot(basis.Third, phase.Third) * .08f;
            tangent = new Vector2(-basis.Unit.Y * radius.X, basis.Unit.X * radius.Y);
            float length = tangent.Length();
            tangent /= Math.Max(.001f, length);
            Vector2 normal = new(tangent.Y, -tangent.X);
            point = phase.Rotate(basis.Unit * radius + normal * (ripple * width));
            tangent = phase.Rotate(tangent);
            size = new Vector2(Math.Max(.32f, length * MathHelper.TwoPi / circle.Length * .5f), width * .8f);
            float light = Vector2.Dot(basis.Third, phase.Light);
            strength = .74f + .26f * light * light;
        }

        private static bool InArc(int point, int count, float startAngle, float sweep)
        {
            float angle = (point + .5f) * MathHelper.TwoPi / count - startAngle;
            angle = (angle % MathHelper.TwoPi + MathHelper.TwoPi) % MathHelper.TwoPi;
            return angle < sweep;
        }

        private static void DrawRingDustArc(Vector2 center, Vector2 radius, float phase, float width, float opacity,
            float startAngle, float sweep, float rotation)
        {
            if (opacity * overallOpacity <= .0001f || radius.X <= 0 || radius.Y <= 0 || width <= 0) return;
            if (screen) Flush();
            screen = false;
            var ringPhase = new RingPhase(phase, rotation);
            RingBasis[] circle = RingCircle(radius);
            for (int i = 0; i < circle.Length; i++)
            {
                if (!InArc(i, circle.Length, startAngle, sweep)) continue;
                RingPoint(circle, i, radius, ringPhase, width, out Vector2 point, out Vector2 size, out Vector2 tangent, out float strength);
                WriteRingDust(center + point, tangent * (size.X * DustSize * .5f),
                    new Vector2(-tangent.Y, tangent.X) * (size.Y * DustSize * .5f), opacity * strength);
            }
        }

        private static void WriteRingDust(Vector2 center, Vector2 x, Vector2 y, float opacity)
        {
            Vector2 position = origin + center * worldScale;
            x *= worldScale; y *= worldScale;
            Color tint = new(255,255,255,(byte)Math.Clamp((int)MathF.Round(Layered(opacity * overallOpacity) * 255f),0,255));
            PsychicVertex Make(Vector2 p, Vector2 uv) => new()
            {
                Position = p, Local = uv, Color = tint, Bounds = bounds[RingDust], Parameters = new Vector4(0f,0f,1f,1f)
            };
            PsychicVertex a = Make(position - x - y, Vector2.Zero), b = Make(position + x - y, Vector2.UnitX);
            PsychicVertex c = Make(position + x + y, Vector2.One), d = Make(position - x + y, Vector2.UnitY);
            AppendQuad(a, b, c, d);
            SubmittedSprites++;
        }

        internal static void RingDustGlow(Vector2 center, float scale, float opacity)
        {
            if (opacity * overallOpacity <= .0001f) return;
            if (screen) Flush();
            screen = false;
            WriteRingDust(center, new Vector2(DustSize * scale, 0f), new Vector2(0f, DustSize * scale), opacity);
        }

        internal static void HandSourceDustArc(Vector2 center, float scale, float phase, int part,
            float opacity, float startAngle, float sweep, float rotation)
        {
            if (opacity * overallOpacity <= .0001f || scale <= 0f) return;
            if (screen) Flush();
            screen = false;
            Vector2 radius = (part == 0 ? new Vector2(6f, 9f)
                : part == 1 ? new Vector2(9f, 6f) : new Vector2(12f, 13f)) * scale;
            float spin = part == 0 ? phase * .65f : part == 1 ? -phase * .5f : 0f;
            var ringPhase = new RingPhase(phase + part, rotation + spin);
            RingBasis[] circle = RingCircle(radius);
            Vector2 offset = new Vector2(part == 0 ? -1f : 1f, part == 1 ? 1.5f : 0f) * scale;
            center += ringPhase.Rotate(offset);
            for (int i = 0; i < circle.Length; i++)
            {
                if (!InArc(i, circle.Length, startAngle, sweep)) continue;
                RingPoint(circle, i, radius, ringPhase, (part == 2 ? .6f : .85f) * scale,
                    out Vector2 point, out Vector2 size, out Vector2 tangent, out float strength);
                if (part == 2)
                    point += ringPhase.Rotate(circle[i].Unit * (scale * (.65f * Vector2.Dot(circle[i].Fifth, ringPhase.Fifth)
                        + .3f * Vector2.Dot(circle[i].Third, ringPhase.Third))));
                WriteRingDust(center + point, tangent * (size.X * DustSize * .5f),
                    new Vector2(-tangent.Y, tangent.X) * (size.Y * DustSize * .5f),
                    opacity * strength * (part == 2 ? .65f : 1f));
            }
        }

        private static void DrawRingDustLightArc(Vector2 center, Vector2 radius, float phase, float width,
            float opacity, float startAngle, float sweep, float rotation, bool foot)
        {
            if (opacity * overallOpacity <= .0001f || radius.X <= 0 || radius.Y <= 0) return;
            if (screen) Flush();
            screen = false;
            var ringPhase = new RingPhase(phase, rotation);
            RingBasis[] circle = RingCircle(radius);
            Vector2 axis = ringPhase.Rotate(foot ? Vector2.UnitY : Vector2.UnitX)
                * ((foot ? radius.X : radius.Y) * 1.4f);
            for (int i = 0; i < circle.Length; i++)
            {
                if (!InArc(i, circle.Length, startAngle, sweep)) continue;
                RingPoint(circle, i, radius, ringPhase, width, out Vector2 point, out Vector2 size, out Vector2 tangent, out float strength);
                Vector2 along = tangent * (size.X * DustSize * .5f);
                // Psychic3's cross is half a texel right and above its cell
                // center. Center it before stretching the glow along the axis.
                WriteRingDust(center + point + (axis - along) / DustSize, along, axis, opacity * strength * .55f);
            }
        }

        internal static void DrawFootDustHalf(SpriteBatch batch, Vector2 center, Vector2 radius, float phase,
            float width, float opacity, bool front)
        {
            if (opacity <= .0001f) return;
            PrepareRingDust();
            var ringPhase = new RingPhase(phase, 0f);
            RingBasis[] circle = RingCircle(radius);
            int first = front ? 0 : circle.Length / 2, last = first + circle.Length / 2;
            for (int i = first; i < last; i++)
            {
                RingPoint(circle, i, radius, ringPhase, width, out Vector2 point, out Vector2 size, out Vector2 tangent, out float strength);
                batch.Draw(ringDust, center + point, null, Color.White * (opacity * strength), tangent.ToRotation(),
                    new Vector2(DustSize * .5f), size, SpriteEffects.None, 0f);
            }
        }
    }
}
