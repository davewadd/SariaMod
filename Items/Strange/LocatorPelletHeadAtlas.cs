using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Aggressive mode (DEBUG left-click): pellet heads drawn from pre-drawn pieces.
    // At load, the exact line rectangles of LocatorPellet.DrawHexagonHeadWithSparks
    // (hexagon outline, inner outline, four fill lines, and the expanding hexagon
    // at 48 sizes) are rasterized once into a white coverage texture. A head then
    // takes 5 textured quads instead of 28 separate line quads, each tinted with
    // the same color the line version uses. Nothing is generated or imported:
    // the pieces come from the same geometry as the original lines.
    public sealed class LocatorPelletHeadAtlas : ModSystem
    {
        // Pellet heads are drawn at Projectile.scale 0.5 in flight; other scales
        // scale the pieces (every head length and width is proportional to scale).
        internal const float ReferenceScale = .5f;
        // Texels per world pixel at the reference scale.
        internal const float Resolution = 2f;
        internal const int ExpandingFrames = 48;
        private const int Cell = 60, Columns = 10, Samples = 4;
        private const int FrameCount = 3 + ExpandingFrames * 2;
        internal const int Outer = 0, Inner = 1, Fill = 2;
        internal static readonly Vector2 Origin = new(Cell * .5f);
        private static Color[] pixels;
        private static Texture2D texture;
        private static int width, height;

        internal static int ExpandingOuter(int frame) => 3 + frame;
        internal static int ExpandingInner(int frame) => 3 + ExpandingFrames + frame;

        internal static Rectangle Source(int frame)
            => new(frame % Columns * Cell, frame / Columns * Cell, Cell, Cell);

        // expandProgress in [0, 1.5), as LocatorPellet.DrawExpandingHexagon.
        internal static int ExpandingFrame(float expandProgress)
            => Math.Clamp((int)(expandProgress / 1.5f * ExpandingFrames + .5f), 0, ExpandingFrames) % ExpandingFrames;

        internal static Texture2D Texture
        {
            get
            {
                if (texture != null && !texture.IsDisposed) return texture;
                if (pixels == null || Main.dedServ) return null;
                texture = new Texture2D(Main.graphics.GraphicsDevice, width, height);
                texture.SetData(pixels);
                return texture;
            }
        }

        public override void Load()
        {
            if (Main.dedServ) return;
            width = Columns * Cell;
            height = (FrameCount + Columns - 1) / Columns * Cell;
            pixels = new Color[width * height];
            // Reference geometry, as DrawHexagonHeadWithSparks at scale 0.5.
            float radius = 8f * ReferenceScale, lineWidth = 1.75f * ReferenceScale;
            DrawOutline(Outer, radius, lineWidth);
            DrawOutline(Inner, radius, lineWidth * .45f);
            DrawFill(Fill, radius, lineWidth * 2f);
            for (int frame = 0; frame < ExpandingFrames; frame++)
            {
                float progress = frame * 1.5f / ExpandingFrames;
                float expanding = MathHelper.Lerp(radius, radius * 2.5f, progress);
                DrawOutline(ExpandingOuter(frame), expanding, lineWidth * .8f);
                DrawOutline(ExpandingInner(frame), expanding, lineWidth * .3f);
            }
        }

        public override void Unload()
        {
            pixels = null;
            Texture2D old = texture;
            texture = null;
            if (old != null) Main.QueueMainThreadAction(() => old.Dispose());
        }

        private readonly struct Line
        {
            internal readonly Vector2 Mid, Direction;
            internal readonly float HalfLength, HalfWidth;
            internal Line(Vector2 a, Vector2 b, float width)
            {
                Vector2 difference = b - a;
                Mid = (a + b) * .5f;
                HalfLength = difference.Length() * .5f;
                Direction = HalfLength > 0f ? difference / (HalfLength * 2f) : Vector2.UnitX;
                HalfWidth = width * .5f;
            }
            internal bool Contains(Vector2 point)
            {
                Vector2 d = point - Mid;
                return Math.Abs(Vector2.Dot(d, Direction)) <= HalfLength
                    && Math.Abs(d.X * -Direction.Y + d.Y * Direction.X) <= HalfWidth;
            }
        }

        private static Vector2 Corner(float radius, int i)
        {
            float a = MathHelper.TwoPi * (i / 6f);
            return new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * radius;
        }

        private static void DrawOutline(int frame, float radius, float lineWidth)
        {
            Span<Line> lines = stackalloc Line[6];
            for (int i = 0; i < 6; i++) lines[i] = new Line(Corner(radius, i), Corner(radius, (i + 1) % 6), lineWidth);
            Rasterize(frame, lines, radius + lineWidth);
        }

        private static void DrawFill(int frame, float radius, float lineWidth)
        {
            Span<Line> lines = stackalloc Line[4];
            for (int i = 1; i < 5; i++) lines[i - 1] = new Line(Vector2.Zero, Corner(radius, i), lineWidth);
            Rasterize(frame, lines, radius + lineWidth);
        }

        // Coverage of the union of the line rectangles, 4x4 samples per texel,
        // stored as premultiplied white.
        private static void Rasterize(int frame, ReadOnlySpan<Line> lines, float extent)
        {
            Rectangle cell = Source(frame);
            int reach = Math.Min(Cell / 2 - 1, (int)Math.Ceiling(extent * Resolution) + 2);
            for (int y = -reach; y < reach; y++)
            for (int x = -reach; x < reach; x++)
            {
                int inside = 0;
                for (int sy = 0; sy < Samples; sy++)
                for (int sx = 0; sx < Samples; sx++)
                {
                    Vector2 point = new Vector2(x + (sx + .5f) / Samples, y + (sy + .5f) / Samples) / Resolution;
                    foreach (Line line in lines)
                        if (line.Contains(point)) { inside++; break; }
                }
                if (inside == 0) continue;
                byte alpha = (byte)Math.Round(inside * 255f / (Samples * Samples));
                pixels[(cell.Y + Cell / 2 + y) * width + cell.X + Cell / 2 + x] = new Color(alpha, alpha, alpha, alpha);
            }
        }
    }
}
