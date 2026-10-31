using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Diagnostics;
using Terraria;

namespace SariaMod.Items.Strange
{
    public sealed partial class PsychicFieldReserveVisuals
    {
        private const int VertexLimit = 65532;
        private static VertexPositionColor[] vertices;
        private static short[] indices;
        private static int vertexCount, indexCount;
        private static BasicEffect effect;
        private static readonly bool[] visible = new bool[MaximumSpirits];
        private static readonly Vector2[] samples = new Vector2[HistoryLength * 2 + 1];
        private static readonly Vector2[] normals = new Vector2[HistoryLength * 2 + 1];
        private static readonly int[] profileIndices = new int[HistoryLength * 2 + 1];
        private static readonly Vector2[] headDirections = new Vector2[6];
        private static Color headColor;
        private static readonly VertexPositionColor[] headVertices = new VertexPositionColor[112];
        private static int headVertexCount, headAge = -1;
        private static float headOpacity;
        private static readonly float[][] tapers = new float[HistoryLength * 2 + 2][];
        private static readonly Color[][] colors = new Color[HistoryLength * 2 + 2][];
        private static Vector2 viewMin, viewMax;
        private static GraphicsDevice device;

        public override void PostDrawTiles() => DrawVisuals();

        internal static void DrawVisuals()
        {
            if (Main.dedServ || Main.gameMenu) return;
            if (ActiveCount == 0)
            {
                VisibleCount = DrawnHeads = TrailSamples = DrawBatches = HiddenSegments = 0;
                PsychicReserveDiagnostics.RecordDraw(0, 0, 0, 0, 0, 0);
                return;
            }
            using var timing = PsychicReserveDiagnostics.MeasureDraw();
            PrepareRenderer(Main.spriteBatch.GraphicsDevice);
            UpdateView();
            VisibleCount = DrawnHeads = TrailSamples = DrawBatches = HiddenSegments = 0;
            for (int i = 0; i < spirits.Length; i++)
            {
                visible[i] = spirits[i].Active && IsVisible(i, spirits[i]);
                if (visible[i]) VisibleCount++;
            }
            // Reserves draw as free pellets; only ones the free pellet renderer
            // cannot take (its batch hook missing) use the reserve renderer below.
            if (DrawAsPellets() == 0)
            {
                DrawAccents();
                PsychicReserveDiagnostics.RecordDraw(ActiveCount, VisibleCount, DrawnHeads, TrailSamples, DrawBatches, HiddenSegments);
                return;
            }
            for (int i = 0; i < spirits.Length; i++) visible[i] = fallback[i];
            PrepareHeadExposure();
            int subdivisions = VisibleCount <= 268 ? 2 : 1;
            BlendState blend = device.BlendState;
            DepthStencilState depth = device.DepthStencilState;
            RasterizerState rasterizer = device.RasterizerState;
            try
            {
                device.BlendState = BlendState.AlphaBlend;
                device.DepthStencilState = DepthStencilState.None;
                device.RasterizerState = RasterizerState.CullNone;
                effect.World = Main.GameViewMatrix.TransformationMatrix;
                effect.Projection = Matrix.CreateOrthographicOffCenter(0, device.Viewport.Width, device.Viewport.Height, 0, 0, 1);
                float time = Main.GlobalTimeWrappedHourly;
                headAge = -1;
                headColor = Color.Lerp(Color.DeepPink, Color.HotPink, MathF.Sin(time * 2.2f) * .5f + .5f);
                for (int point = 0; point < headDirections.Length; point++)
                {
                    float angle = time * 4.5f + MathHelper.TwoPi * point / 6f;
                    headDirections[point] = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                }
                for (int i = 0; i < spirits.Length; i++)
                {
                    if (!visible[i]) continue;
                    ref Spirit spirit = ref spirits[i];
                    float opacity = Math.Min(1f, spirit.Age / 15f);
                    DrawTrail(i, spirit, subdivisions, opacity);
                    float headExposure = HeadExposure(i);
                    if (headExposure > .001f && InView(spirit.Position, 24f))
                    {
                        DrawHead(spirit.Position, spirit.Age, time, opacity * headExposure);
                        DrawnHeads++;
                    }
                }
                Flush();
                DrawAccents();
            }
            finally
            {
                vertexCount = indexCount = 0;
                device.BlendState = blend; device.DepthStencilState = depth; device.RasterizerState = rasterizer;
            }
            PsychicReserveDiagnostics.RecordDraw(ActiveCount, VisibleCount, DrawnHeads, TrailSamples, DrawBatches, HiddenSegments);
        }

        private static LocatorPellet standIn;
        private static bool standInUnavailable;
        private static LocatorShimmerVisuals standInTail;
        private static readonly bool[] fallback = new bool[MaximumSpirits];

        // Every visible reserve through the free pellet renderer (2026-10-31, the
        // user: pellets going around barriers should look like the free ones).
        // Returns how many it could not draw; those are marked in fallback.
        private static int DrawAsPellets()
        {
            if (standIn == null && !standInUnavailable)
            {
                standIn = LocatorPellet.CreateReserveStandIn();
                standInUnavailable = standIn == null;
            }
            if (standIn == null)
            {
                Array.Copy(visible, fallback, visible.Length);
                return VisibleCount;
            }
            standInTail ??= LocatorShimmerVisuals.CreateDrawOnly();
            Projectile projectile = standIn.Projectile;
            Vector2 halfSize = projectile.Size * .5f;
            Vector2[] oldPos = projectile.oldPos;
            int missed = 0;
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            try
            {
                for (int i = 0; i < spirits.Length; i++)
                {
                    fallback[i] = false;
                    if (!visible[i]) continue;
                    ref Spirit spirit = ref spirits[i];
                    standIn.LoadReserveStandIn(spirit.Position, spirit.Velocity, spirit.Age, Math.Min(1f, spirit.Age / 15f));
                    // oldPos holds top-left corners, newest first, Zero past the end.
                    for (int k = 0; k < oldPos.Length; k++)
                        oldPos[k] = k < spirit.HistoryCount ? History(i, spirit, k + 1) - halfSize : Vector2.Zero;
                    if (LocatorTrailRenderer.TryDrawFlightPellet(standIn, standInTail)) { DrawnHeads++; continue; }
                    fallback[i] = true;
                    missed++;
                }
            }
            finally
            {
                projectile.active = false;
                Main.spriteBatch.End();
            }
            return missed;
        }

        private static void PrepareRenderer(GraphicsDevice graphicsDevice)
        {
            device = graphicsDevice;
            vertices ??= new VertexPositionColor[VertexLimit];
            indices ??= new short[VertexLimit * 6];
            effect ??= new BasicEffect(device) { VertexColorEnabled = true };
        }

        private static void DisposeRenderer()
        {
            effect?.Dispose(); effect = null; device = null;
            standIn = null; standInUnavailable = false; standInTail = null;
            vertices = null; indices = null;
            Array.Clear(tapers, 0, tapers.Length); Array.Clear(colors, 0, colors.Length);
            vertexCount = indexCount = 0;
        }

        private static void UpdateView()
        {
            Matrix inverse = Matrix.Invert(Main.GameViewMatrix.TransformationMatrix);
            Vector2 a = Vector2.Transform(Vector2.Zero, inverse) + Main.screenPosition;
            Vector2 b = Vector2.Transform(new Vector2(Main.screenWidth, Main.screenHeight), inverse) + Main.screenPosition;
            viewMin = Vector2.Min(a, b); viewMax = Vector2.Max(a, b);
        }

        private static bool InView(Vector2 point, float padding)
            => point.X + padding >= viewMin.X && point.Y + padding >= viewMin.Y
                && point.X - padding <= viewMax.X && point.Y - padding <= viewMax.Y;

        private static bool SegmentInView(Vector2 a, Vector2 b, float padding)
            => Math.Max(a.X, b.X) + padding >= viewMin.X && Math.Max(a.Y, b.Y) + padding >= viewMin.Y
                && Math.Min(a.X, b.X) - padding <= viewMax.X && Math.Min(a.Y, b.Y) - padding <= viewMax.Y;

        private static bool IsVisible(int index, in Spirit spirit)
        {
            if (InView(spirit.Position, 24f)) return true;
            Vector2 previous = spirit.Position;
            for (int age = 1; age <= spirit.HistoryCount; age++)
            {
                Vector2 next = History(index, spirit, age);
                if (SegmentInView(previous, next, 24f)) return true;
                previous = next;
            }
            return false;
        }

        private static void DrawTrail(int index, in Spirit spirit, int subdivisions, float opacity)
        {
            if (spirit.HistoryCount < 2) return;
            int count = 1;
            samples[0] = spirit.Position;
            profileIndices[0] = 0;
            Matrix transform = Main.GameViewMatrix.TransformationMatrix;
            float zoomSquared = Math.Max(.0001f, transform.M11 * transform.M11 + transform.M12 * transform.M12);
            for (int age = 0; age < spirit.HistoryCount; age++)
            {
                Vector2 b = History(index, spirit, age), c = History(index, spirit, age + 1);
                if (subdivisions == 2)
                {
                    Vector2 a = History(index, spirit, Math.Max(0, age - 1));
                    Vector2 d = History(index, spirit, Math.Min(spirit.HistoryCount, age + 2));
                    Vector2 middle = Vector2.CatmullRom(a, b, c, d, .5f);
                    if (Vector2.DistanceSquared(middle, (b + c) * .5f) * zoomSquared > .0225f)
                    {
                        profileIndices[count] = age * 2 + 1;
                        samples[count++] = middle;
                    }
                }
                profileIndices[count] = age * 2 + 2;
                samples[count++] = c;
            }
            TrailSamples += count;
            int profileCount = spirit.HistoryCount * 2 + 1;
            if (tapers[profileCount] == null)
            {
                tapers[profileCount] = new float[profileCount]; colors[profileCount] = new Color[profileCount * 9];
                for (int i = 0; i < profileCount; i++)
                {
                    float progress = i / (float)(profileCount - 1), fade = MathF.Pow(1f - progress, 1.3f);
                    tapers[profileCount][i] = MathHelper.Lerp(1f, .12f, progress) * .5f;
                    for (int band = 0; band < 9; band++)
                        colors[profileCount][i * 9 + band] = LocatorTrailRenderer.BandColor(band) * (LocatorTrailRenderer.BandStrength(band) * fade);
                }
            }
            float width = 1f + .18f * Math.Min(1f, spirit.Age / 600f);
            for (int i = 0; i < count; i++)
            {
                Vector2 tangent = (samples[Math.Min(count - 1, i + 1)] - samples[Math.Max(0, i - 1)]).SafeNormalize(Vector2.UnitX);
                normals[i] = new Vector2(-tangent.Y, tangent.X) * (tapers[profileCount][profileIndices[i]] * width);
            }
            bool previousVisible = false;
            int previousStart = 0;
            for (int i = 1; i < count; i++)
            {
                if (!SegmentInView(samples[i - 1], samples[i], 24f))
                { HiddenSegments++; previousVisible = false; continue; }
                if (vertexCount + 18 > VertexLimit) { Flush(); previousVisible = false; }
                if (!previousVisible) previousStart = AddTrailRow(profileCount, i - 1, opacity);
                int currentStart = AddTrailRow(profileCount, i, opacity);
                for (int band = 0; band < 8; band++) QuadIndices(previousStart + band, currentStart + band,
                    currentStart + band + 1, previousStart + band + 1);
                previousVisible = true; previousStart = currentStart;
            }
        }

        private static int AddTrailRow(int count, int sample, float opacity)
        {
            int start = vertexCount;
            Vector2 center = samples[sample] - Main.screenPosition;
            for (int band = 0; band < 9; band++)
            {
                Vector2 point = center + normals[sample] * LocatorTrailRenderer.BandOffset(band);
                Color color = colors[count][profileIndices[sample] * 9 + band];
                vertices[vertexCount++] = new VertexPositionColor(new Vector3(point, 0f), opacity == 1f ? color : color * opacity);
            }
            return start;
        }

        private static void QuadIndices(int a, int b, int c, int d)
        {
            indices[indexCount++] = (short)a; indices[indexCount++] = (short)b; indices[indexCount++] = (short)c;
            indices[indexCount++] = (short)a; indices[indexCount++] = (short)c; indices[indexCount++] = (short)d;
        }

        private static void DrawHead(Vector2 center, int age, float time, float opacity)
        {
            if (headAge != age || headOpacity != opacity)
            {
                headVertexCount = 0;
                BuildHead(age, opacity);
                headAge = age; headOpacity = opacity;
            }
            if (vertexCount + headVertexCount > VertexLimit) Flush();
            int start = vertexCount;
            Vector3 offset = new(center - Main.screenPosition, 0f);
            for (int i = 0; i < headVertexCount; i++)
            {
                VertexPositionColor vertex = headVertices[i];
                vertex.Position += offset;
                vertices[vertexCount++] = vertex;
            }
            for (int i = 0; i < headVertexCount; i += 4) QuadIndices(start + i, start + i + 1, start + i + 2, start + i + 3);
        }

        private static void BuildHead(int age, float opacity)
        {
            const float radius = 4f, width = .875f;
            Vector2 center = Vector2.Zero;
            Color color = headColor;
            Span<Vector2> points = stackalloc Vector2[6];
            for (int i = 0; i < 6; i++)
            {
                points[i] = center + headDirections[i] * radius;
            }
            for (int i = 1; i < 5; i++) Line(center, points[i], Color.MediumPurple * (.35f * opacity), width * 2f);
            Polygon(points, color * opacity, Color.Lerp(color, Color.White, .5f) * (.9f * opacity), width, width * .45f);
            float progress = age * .02f % 1.5f;
            float expandRadius = MathHelper.Lerp(radius, radius * 2.5f, progress);
            float fade = MathHelper.Clamp(1f - progress * .8f, 0f, 1f);
            Color expand = (progress < .5f ? Color.Lerp(color, Color.White, progress * 2f)
                : Color.Lerp(Color.White, Color.MediumPurple, (progress - .5f) * 2f)) * fade;
            for (int i = 0; i < 6; i++)
            {
                points[i] = center + headDirections[i] * expandRadius;
            }
            Polygon(points, expand * opacity, Color.Lerp(expand, Color.White, .4f) * (fade * .6f * opacity), width * .8f, width * .3f);
        }

        private static void Polygon(ReadOnlySpan<Vector2> points, Color outer, Color inner, float outerWidth, float innerWidth)
        {
            for (int i = 0; i < points.Length; i++) Line(points[i], points[(i + 1) % points.Length], outer, outerWidth);
            for (int i = 0; i < points.Length; i++) Line(points[i], points[(i + 1) % points.Length], inner, innerWidth);
        }

        private static void Line(Vector2 a, Vector2 b, Color color, float width)
        {
            Vector2 direction = b - a;
            float length = direction.Length();
            if (length < .001f) return;
            Vector2 offset = new Vector2(-direction.Y, direction.X) * (width * .5f / length);
            headVertices[headVertexCount++] = new VertexPositionColor(new Vector3(a - offset, 0f), color);
            headVertices[headVertexCount++] = new VertexPositionColor(new Vector3(b - offset, 0f), color);
            headVertices[headVertexCount++] = new VertexPositionColor(new Vector3(b + offset, 0f), color);
            headVertices[headVertexCount++] = new VertexPositionColor(new Vector3(a + offset, 0f), color);
        }

        private static void Flush()
        {
            if (indexCount == 0) return;
            foreach (EffectPass pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertices, 0, vertexCount, indices, 0, indexCount / 3);
            }
            DrawBatches++;
            vertexCount = indexCount = 0;
        }
    }
}
