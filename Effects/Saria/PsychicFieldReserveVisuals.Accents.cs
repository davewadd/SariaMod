using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;

namespace SariaMod.Items.Strange
{
    public sealed partial class PsychicFieldReserveVisuals
    {
        private const int LightningCapacity = 32, TriangleCapacity = 48, SparkCapacity = 96, PointsPerAccent = 28;
        private struct Accent
        {
            internal int Count, Spirit;
            internal uint Generation;
            internal ulong ClusterKey;
            internal Vector2 Velocity;
            internal float Rotation;
        }
        private struct AccentPoint
        {
            internal Vector2 Position;
            internal Color Color, Secondary;
            internal float Scale, FadeIn;
            internal byte Frame;
        }
        private static readonly Accent[] accents = new Accent[LightningCapacity + TriangleCapacity + SparkCapacity];
        private static readonly AccentPoint[] accentPoints = new AccentPoint[accents.Length * PointsPerAccent];
        internal static int AccentCount { get; private set; }

        private static void ClearAccents()
        {
            Array.Clear(accents, 0, accents.Length); Array.Clear(accentPoints, 0, accentPoints.Length);
            AccentCount = 0;
        }

        private static void UpdateAccents()
        {
            UpdateView();
            AccentCount = 0;
            for (int i = 0; i < accents.Length; i++)
            {
                ref Accent accent = ref accents[i];
                if (accent.Count == 0) continue;
                ref Spirit source = ref spirits[accent.Spirit];
                if (!source.Active || source.Generation != accent.Generation || source.ClusterKey != accent.ClusterKey)
                { accent.Count = 0; continue; }
                Vector2 movement = accent.Velocity;
                accent.Rotation += movement.X < 0f ? -1f : 1f;
                accent.Velocity *= new Vector2(.98f * .99f, .98f);
                accent.Rotation += accent.Velocity.X * .5f;
                accent.Velocity *= .92f;
                bool any = false;
                for (int j = 0; j < accent.Count; j++)
                {
                    ref AccentPoint point = ref accentPoints[i * PointsPerAccent + j];
                    if (point.Scale < .1f) continue;
                    point.Position += movement;
                    point.Scale += .02f;
                    if (point.FadeIn > 0f)
                    { point.Scale += .03f; if (point.Scale > point.FadeIn) point.FadeIn = 0f; }
                    else point.Scale -= .01f;
                    if (point.FadeIn == 0f) point.Scale -= .04f;
                    if (!InView(point.Position, 400f)) point.Scale = 0f;
                    any |= point.Scale >= .1f;
                }
                if (!any) accent.Count = 0; else AccentCount++;
            }
            int triangles = 4, bolts = 2, sparks = 4;
            for (int checkedCount = 0; checkedCount < spirits.Length; checkedCount++)
            {
                int index = accentCursor; accentCursor = (accentCursor + 1) % spirits.Length;
                ref Spirit spirit = ref spirits[index];
                if (!spirit.Active || spirit.Age < 4 || !InView(spirit.Position, 700f)) continue;
                if (triangles > 0 && (spirit.Age + spirit.Ordinal) % 3 == 0
                    && EmitAccent(index, LightningCapacity, TriangleCapacity, 1)) triangles--;
                if (bolts > 0 && (spirit.Age + spirit.Ordinal) % 6 == 0
                    && EmitAccent(index, 0, LightningCapacity, 0)) bolts--;
                if (sparks > 0 && (spirit.Age + spirit.Ordinal) % 5 == 0
                    && EmitAccent(index, LightningCapacity + TriangleCapacity, SparkCapacity, 2)) sparks--;
                if (triangles == 0 && bolts == 0 && sparks == 0) break;
            }
        }

        private static bool EmitAccent(int spiritIndex, int start, int capacity, int kind)
        {
            int index = -1;
            for (int i = start; i < start + capacity; i++) if (accents[i].Count == 0) { index = i; break; }
            if (index < 0) return false;
            ref Spirit spirit = ref spirits[spiritIndex];
            int historyAge = kind == 0 ? 0 : (int)(Random(ref spirit.Random) * spirit.HistoryCount);
            Vector2 position = History(spiritIndex, spirit, historyAge);
            if (!InView(position, 64f)) return false;
            ref Accent accent = ref accents[index];
            accent = new Accent { Spirit = spiritIndex, Generation = spirit.Generation, ClusterKey = spirit.ClusterKey,
                Velocity = spirit.Velocity * (kind == 0 ? .25f : kind == 1 ? .15f : .025f) };
            Color tint = (int)(Random(ref spirit.Random) * 3f) switch { 0 => Color.LimeGreen, 1 => Color.Cyan, _ => new Color(200, 100, 255) };
            float angle = Random(ref spirit.Random) * MathHelper.TwoPi;
            if (kind == 1)
            {
                float size = 1f + Random(ref spirit.Random) * 1.5f;
                Span<Vector2> points = stackalloc Vector2[3];
                for (int i = 0; i < 3; i++)
                {
                    float a = angle + i * MathHelper.TwoPi / 3f;
                    points[i] = position + new Vector2(MathF.Cos(a), MathF.Sin(a)) * size;
                }
                for (int point = 0; point < 3; point++)
                    for (int edge = 0; edge < 3; edge++)
                        AddAccentPoint(index, Vector2.Lerp(points[edge], points[(edge + 1) % 3], point / 3f), tint, .8f, 1f, ref spirit.Random);
            }
            else if (kind == 0)
            {
                int segments = 4 + (int)(Random(ref spirit.Random) * 4f);
                float size = 4f + Random(ref spirit.Random) * 5f;
                angle = spirit.Velocity.ToRotation();
                for (int segment = 0; segment < segments; segment++)
                {
                    float a = angle + (Random(ref spirit.Random) - .5f) * .7f;
                    Vector2 next = position + new Vector2(MathF.Cos(a), MathF.Sin(a)) * size;
                    for (int point = 0; point < 4; point++)
                        AddAccentPoint(index, Vector2.Lerp(position, next, point / 3f),
                            Color.Lerp(Color.DarkViolet, Color.MediumPurple, point / 3f) * (1f - segment / (float)segments),
                            1f + Random(ref spirit.Random) * .6f, 1.5f, ref spirit.Random);
                    position = next;
                }
            }
            else
            {
                Vector2 normal = new(-spirit.Velocity.Y, spirit.Velocity.X);
                normal = normal.SafeNormalize(Vector2.UnitY) * (Random(ref spirit.Random) < .5f ? -1f : 1f);
                position += normal * (5f + Random(ref spirit.Random) * 17f);
                accent.Velocity += normal * (.35f + Random(ref spirit.Random) * .5f);
                AddAccentPoint(index, position, Color.Lerp(tint, Color.HotPink, .35f), .55f, .8f, ref spirit.Random);
            }
            AccentCount++;
            return true;
        }

        private static void AddAccentPoint(int index, Vector2 position, Color color, float scale, float fade, ref uint random)
        {
            int point = index * PointsPerAccent + accents[index].Count++;
            accentPoints[point] = new AccentPoint { Position = position,
                Color = new Color(color.R, color.G, color.B, 0),
                Secondary = new Color(Math.Max(0, color.R * 2 - 255), Math.Max(0, color.G * 2 - 255), Math.Max(0, color.B * 2 - 255), 0),
                Scale = scale * (.8f + Random(ref random) * .4f), FadeIn = fade, Frame = (byte)(Random(ref random) * 3f) };
        }

        private static void DrawAccents()
        {
            if (AccentCount == 0) return;
            Texture2D texture = TextureAssets.Dust.Value;
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null, Main.GameViewMatrix.TransformationMatrix);
            try
            {
                for (int i = 0; i < accents.Length; i++)
                {
                    ref Accent accent = ref accents[i];
                    for (int j = 0; j < accent.Count; j++)
                    {
                        ref AccentPoint point = ref accentPoints[i * PointsPerAccent + j];
                        if (point.Scale < .1f || !InView(point.Position, point.Scale * 8f)) continue;
                        Rectangle frame = new(670, 60 + 10 * point.Frame, 8, 8);
                        Vector2 screen = point.Position - Main.screenPosition;
                        Main.spriteBatch.Draw(texture, screen, frame, point.Color, accent.Rotation, new Vector2(4f), point.Scale, SpriteEffects.None, 0f);
                        if (point.Secondary.PackedValue != 0)
                            Main.spriteBatch.Draw(texture, screen, frame, point.Secondary, accent.Rotation, new Vector2(4f), point.Scale, SpriteEffects.None, 0f);
                    }
                }
            }
            finally { Main.spriteBatch.End(); }
        }
    }
}
