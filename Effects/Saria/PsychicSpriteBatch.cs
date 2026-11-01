using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Diagnostics;
using SariaMod.Performance;

namespace SariaMod.Items.Strange
{
    // All instances share a small atlas of the user's sprites and one fixed mesh.
    // Shapes, masks, colors and halos travel in vertex data, without per-ring flushes.
    internal static partial class PsychicSpriteBatch
    {
        internal const int Dust = 12, Shimmer = 13, Left9 = 14, Right9 = 15,
            Left10 = 16, Right10 = 17, Curl8 = 18, RingDust = 19;
        private const int Cell = 112, AtlasWidth = Cell * 4, AtlasHeight = Cell * 7;
        private static readonly Vector4[] bounds = new Vector4[26];
        private static readonly Vector4[] artworkBounds = new Vector4[26];
        private static readonly Vector2[] dimensions = new Vector2[26];
        private static readonly PsychicVertex[] vertices = new PsychicVertex[16384];
        private static Texture2D atlas;
        private static Effect effect;
        private static EffectTechnique defaultTechnique, unblurredTechnique;
        private static bool unblurred;
        private static BlendState screenBlend;
        private static int vertexCount;
        private static bool screen;
        private static RasterizerState drawRasterizer;
        private static Matrix transform;
        private static Vector2 origin;
        private static float worldScale, overallOpacity;
        // How many identical layers one draw stands for (PsychicVisuals stacks).
        // N identical layers of alpha a blend to 1 - (1 - a)^N, so one layer at
        // that alpha gives the same picture; ribbons and rings add a shader
        // strength on top, so for them it is very close rather than exact.
        internal static float StackWeight = 1f;

        private static float Layered(float alpha)
            => StackWeight <= 1f || alpha <= 0f ? alpha : 1f - MathF.Pow(1f - Math.Min(alpha, 1f), StackWeight);
        internal static int SubmittedSprites { get; private set; }
        internal static int SubmittedBatches { get; private set; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct PsychicVertex : IVertexType
        {
            public Vector2 Position;
            public Color Color;
            public Vector2 Local;
            public Vector4 Bounds;
            public Vector4 Parameters;
            public Vector2 Blur;
            public VertexDeclaration VertexDeclaration => Declaration;
            private static readonly VertexDeclaration Declaration = new(
                new VertexElement(0, VertexElementFormat.Vector2, VertexElementUsage.Position, 0),
                new VertexElement(8, VertexElementFormat.Color, VertexElementUsage.Color, 0),
                new VertexElement(12, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
                new VertexElement(20, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 1),
                new VertexElement(36, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 2),
                new VertexElement(52, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 3));
        }

        internal static void Prepare()
        {
            if (atlas != null || Main.dedServ) return;
            PrepareRingDust();
            effect = ModContent.Request<Effect>("SariaMod/Effects/PsychicSprites", AssetRequestMode.ImmediateLoad).Value;
            var textures = new Texture2D[14];
            for (int i = 1; i <= 11; i++)
                textures[i] = ModContent.Request<Texture2D>("SariaMod/Items/Strange/Psychic" + i, AssetRequestMode.ImmediateLoad).Value;
            textures[Dust] = ModContent.Request<Texture2D>("SariaMod/Dusts/StaticDustNormalBlue", AssetRequestMode.ImmediateLoad).Value;
            textures[Shimmer] = ModContent.Request<Texture2D>("SariaMod/Dusts/PsychicShimmerDust", AssetRequestMode.ImmediateLoad).Value;
            Initialize(Main.spriteBatch.GraphicsDevice, textures, effect);
        }

        internal static void Initialize(GraphicsDevice device, Texture2D[] textures, Effect shader)
        {
            Dispose();
            effect = shader;
            defaultTechnique = effect.Techniques["PsychicSprites"];
            unblurredTechnique = effect.Techniques["PsychicUnblurredSprites"];
            var data = new Color[AtlasWidth * AtlasHeight];
            var sourcePixels = new Color[14][];
            bool straightAlpha = false;
            for (int i = 1; i <= 13; i++)
            {
                Texture2D texture = textures[i];
                sourcePixels[i] = new Color[texture.Width * texture.Height];
                texture.GetData(sourcePixels[i]);
                foreach (Color pixel in sourcePixels[i])
                    if (pixel.R > pixel.A || pixel.G > pixel.A || pixel.B > pixel.A) { straightAlpha = true; break; }
            }
            // tML's content pipeline supplies premultiplied textures; direct PNG
            // readers can supply straight alpha. Normalize once, never per frame.
            if (straightAlpha)
                for (int i = 1; i <= 13; i++)
                    for (int p = 0; p < sourcePixels[i].Length; p++)
                    {
                        Color pixel = sourcePixels[i][p];
                        sourcePixels[i][p] = new Color(pixel.R * pixel.A / 255, pixel.G * pixel.A / 255,
                            pixel.B * pixel.A / 255, pixel.A);
                    }
            for (int id = 1; id <= 18; id++)
            {
                int source = id switch { Left9 or Right9 => 9, Left10 or Right10 => 10, Curl8 => 8, _ => id };
                Texture2D texture = textures[source];
                int width = source == Dust ? 8 : source == Shimmer ? 22 : 88;
                int height = width, sourceY = source == Shimmer ? 44 : 0;
                Color[] pixels = sourcePixels[source];
                int x0 = (id - 1) % 4 * Cell + 12, y0 = (id - 1) / 4 * Cell + 12;
                dimensions[id] = new Vector2(width, height);
                bounds[id] = new Vector4(x0 / (float)AtlasWidth, y0 / (float)AtlasHeight,
                    width / (float)AtlasWidth, height / (float)AtlasHeight);
                int minX = width, minY = height, maxX = -1, maxY = -1;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        float mask = 1f;
                        if (id == Left9 || id == Left10) mask = x < 44 ? 1f : 0f;
                        if (id == Right9 || id == Right10) mask = x >= 44 ? 1f : 0f;
                        if (id == Curl8)
                        {
                            float angle = MathF.Atan2(y - 43.5f, x - 43.5f);
                            mask = PsychicVisuals.Smooth((MathF.Cos(angle - 0.25f) + 0.45f) / 1.45f);
                        }
                        Color pixel = pixels[(y + sourceY) * texture.Width + x] * mask;
                        data[(y0 + y) * AtlasWidth + x0 + x] = pixel;
                        if (pixel.A > 0)
                        {
                            minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                            maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
                        }
                    }
                artworkBounds[id] = maxX < 0 ? new Vector4(0, 0, 1, 1) : new Vector4(
                    Math.Max(0, minX - 1) / (float)width, Math.Max(0, minY - 1) / (float)height,
                    Math.Min(width, maxX + 2) / (float)width, Math.Min(height, maxY + 2) / (float)height);
            }
            CopyRingDust(data);
            CopySoftFieldArtwork(data);
            MeasureContentRadii(data);
            atlas = new Texture2D(device, AtlasWidth, AtlasHeight);
            atlas.SetData(data);
            screenBlend = new BlendState
            {
                ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.InverseSourceColor,
                AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.InverseSourceAlpha
            };
            effect.Parameters["AtlasSize"].SetValue(new Vector2(AtlasWidth, AtlasHeight));
            effect.Parameters["BlueRingBounds"].SetValue(bounds[5]);
        }

        internal static void Begin(Vector2 center, float scale, float opacity)
        {
            Prepare();
            origin = center;
            worldScale = scale;
            overallOpacity = opacity;
            vertexCount = 0;
            indexCount = 0;
            indexed = false;
            unblurred = false;
            originalRequiredInBatch = false;
            screen = false;
            drawRasterizer = RasterizerState.CullNone;
            SubmittedSprites = SubmittedBatches = 0;
        }

        internal static void SetTransform(Matrix matrix) => transform = matrix;
        internal static void SetRasterizer(RasterizerState state) => drawRasterizer = state;

        internal readonly struct LocalSpace : IDisposable
        {
            private readonly Vector2 previousOrigin;
            private readonly float previousScale, previousOpacity;
            internal LocalSpace(Vector2 translation, float scale, float opacity)
            {
                previousOrigin = origin; previousScale = worldScale; previousOpacity = overallOpacity;
                origin += translation * worldScale;
                worldScale *= scale; overallOpacity *= opacity;
            }
            public void Dispose()
            { origin = previousOrigin; worldScale = previousScale; overallOpacity = previousOpacity; }
        }

        internal static void HandRing(Vector2 center, Vector2 radius, float phase, float width, float opacity, int segments)
            => HandRingArc(center, radius, phase, width, opacity, segments, 0f, MathHelper.TwoPi, 0f);

        internal static void HandRingArc(Vector2 center, Vector2 radius, float phase, float width, float opacity,
            int segments, float startAngle, float sweep, float rotation)
            => DrawRingDustArc(center, radius, phase, width, opacity, startAngle, sweep, rotation);

        internal static void FootRingArc(Vector2 center, Vector2 radius, float phase, float width, float opacity,
            int segments, float startAngle, float sweep, float rotation)
            => DrawRingDustArc(center, radius, phase, width, opacity, startAngle, sweep, rotation);

        internal static void HandRingLightArc(Vector2 center, Vector2 radius, float phase, float width,
            float opacity, int segments, float startAngle, float sweep, float rotation)
            => DrawRingLightArc(center, radius, phase, width, opacity, segments, startAngle, sweep, rotation, false);

        internal static void FootRingLightArc(Vector2 center, Vector2 radius, float phase, float width,
            float opacity, int segments, float startAngle, float sweep, float rotation)
            => DrawRingLightArc(center, radius, phase, width, opacity, segments, startAngle, sweep, rotation, true);

        private static void DrawRingLightArc(Vector2 center, Vector2 radius, float phase, float width,
            float opacity, int segments, float startAngle, float sweep, float rotation, bool foot)
            => DrawRingDustLightArc(center, radius, phase, width, opacity, startAngle, sweep, rotation, foot);

        private static void DrawCastRingArc(Vector2 center, Vector2 radius, float phase, float width, float opacity,
            int segments, float startAngle, float sweep, float rotation, bool footColors)
        {
            if (opacity <= 0f) return;
            if (screen) Flush();
            screen = false;
            Span<float> offsets = stackalloc float[] { -2f, -1f, -0.35f, 0f, 0.35f, 1f, 2f };
            Span<float> strengths = stackalloc float[] { 0f, 0.18f, 0.6f, 0.85f, 0.6f, 0.18f, 0f };
            Span<PsychicVertex> previous = stackalloc PsychicVertex[7];
            Span<PsychicVertex> current = stackalloc PsychicVertex[7];
            Span<Color> colors = stackalloc Color[7];
            int previousRow = -1;
            for (int band = 0; band < 7; band++)
            {
                float edge = Math.Abs(offsets[band]);
                Color core = footColors ? Color.Lerp(Color.HotPink, Color.White, 0.35f) : Color.LightPink;
                Color color = edge < 1f ? Color.Lerp(core, Color.HotPink, edge)
                    : Color.Lerp(Color.HotPink, Color.DeepPink, edge - 1f);
                color.A = (byte)Math.Clamp((int)MathF.Round(Layered(opacity * overallOpacity) * 255f), 0, 255);
                colors[band] = color;
            }
            for (int i = 0; i <= segments; i++)
            {
                float angle = startAngle + i * sweep / segments;
                float cosine = MathF.Cos(angle), sine = MathF.Sin(angle);
                Vector2 normal = new Vector2(cosine * radius.Y, sine * radius.X)
                    .SafeNormalize(Vector2.UnitY);
                float wave = (MathF.Sin(angle * 5f + phase) * 0.1f + MathF.Sin(angle * 3f - phase * 0.7f) * 0.04f) * width;
                Vector2 position = center + new Vector2(cosine * radius.X, sine * radius.Y) + normal * wave;
                for (int band = 0; band < 7; band++)
                {
                    Vector2 local = position + normal * (offsets[band] * width);
                    if (rotation != 0f) local = center + (local - center).RotatedBy(rotation);
                    current[band] = new PsychicVertex
                    {
                        Position = origin + local * worldScale,
                        Color = colors[band], Parameters = new Vector4(3f, 0f, strengths[band], 0f)
                    };
                }
                if (i > 0)
                    AppendStrip(previous, current, ref previousRow);
                current.CopyTo(previous);
            }
            SubmittedSprites++;
        }

        internal static void Ribbon(ReadOnlySpan<Vector2> points, float width, float opacity)
            => RibbonPath(points, width, opacity, false, default);

        internal static void ClosedRibbon(ReadOnlySpan<Vector2> points, ReadOnlySpan<float> exposure, float width, float opacity)
            => RibbonPath(points, width, opacity, true, exposure);

        internal static void FieldTail(ReadOnlySpan<Vector2> points, ReadOnlySpan<float> exposure, float width, float opacity)
            => RibbonPath(points, width, opacity, false, exposure);

        internal static void FieldEdge(ReadOnlySpan<Vector2> points, ReadOnlySpan<float> exposure, float width, float opacity, float angle, float sweep = .82f)
            => RibbonPath(points, width, opacity, false, exposure, true, angle, sweep);

        private static void RibbonPath(ReadOnlySpan<Vector2> points, float width, float opacity, bool closed, ReadOnlySpan<float> exposure,
            bool fieldPalette = false, float fieldAngle = 0f, float fieldSweep = .82f)
        {
            opacity = Layered(opacity * overallOpacity);
            if (points.Length < 2 || opacity <= 0.0001f) return;
            if (indexed && MathF.Round(opacity * 255f) <= 0f) return;
            if (screen) Flush();
            screen = false;
            int bands = LocatorTrailRenderer.BandCount;
            RibbonProfile profile = GetRibbonProfile(points.Length);
            FieldPaletteProfile palette = fieldPalette ? GetFieldPalette(profile, fieldAngle, fieldSweep) : null;
            // Two row buffers that swap roles after each row (2026-11-01), instead of
            // copying the finished row into the previous one: the same rows, no copy.
            Span<PsychicVertex> rows = stackalloc PsychicVertex[bands * 2];
            Span<PsychicVertex> previous = rows.Slice(0, bands);
            Span<PsychicVertex> current = rows.Slice(bands, bands);
            Span<Color> ribbonColors = stackalloc Color[bands];
            int previousRow = -1;
            for (int band = 0; band < bands; band++)
            {
                Color color = LocatorTrailRenderer.BandColor(band);
                color.A = (byte)Math.Clamp((int)MathF.Round(opacity * 255f), 0, 255);
                ribbonColors[band] = color;
            }
            for (int i = 0; i < points.Length + (closed ? 1 : 0); i++)
            {
                int point = i % points.Length;
                int after = closed ? (point + 1) % points.Length : Math.Min(points.Length - 1, point + 1);
                int before = closed ? (point + points.Length - 1) % points.Length : Math.Max(0, point - 1);
                if (fieldPalette && !exposure.IsEmpty && exposure[point] == 0f
                    && exposure[before] == 0f && exposure[after] == 0f)
                { previousRow = -1; continue; }
                float progress = profile == null ? point / (float)(points.Length - 1) : profile.Progress[point];
                float fade = closed ? 1f : profile == null
                    ? MathF.Pow(1f - progress, 1.3f) * PsychicVisuals.Smooth(progress / 0.12f) : profile.Fade[point];
                if (!exposure.IsEmpty) fade *= exposure[point];
                float taper = closed ? width : (profile == null ? MathHelper.Lerp(1f, 0.12f, progress) : profile.Taper[point]) * width;
                Color fieldColor = default;
                float highlight = 0f;
                if (fieldPalette)
                {
                    float buildup;
                    if (palette != null) buildup = palette.Buildup[point];
                    else FieldPalette(progress, fieldAngle, fieldSweep, out fieldColor, out buildup, out highlight);
                    taper *= buildup;
                }
                Vector2 tangent = (points[after] - points[before])
                    .SafeNormalize(Vector2.UnitX);
                Vector2 normal = new(-tangent.Y, tangent.X);
                for (int band = 0; band < bands; band++)
                {
                    Color color = ribbonColors[band];
                    if (fieldPalette)
                    {
                        color = palette == null ? FieldBandColor(fieldColor, highlight, band, bands)
                            : palette.Colors[point * bands + band];
                        color.A = ribbonColors[band].A;
                    }
                    current[band] = new PsychicVertex
                    {
                        Position = origin + (points[point] + normal * (LocatorTrailRenderer.BandOffset(band) * taper)) * worldScale,
                        Color = color,
                        Parameters = new Vector4(3f, 0f, LocatorTrailRenderer.BandStrength(band) * fade, 0f)
                    };
                }
                if (i > 0 && (exposure.IsEmpty || exposure[point] > 0f || exposure[(point + points.Length - 1) % points.Length] > 0f))
                    AppendStrip(previous, current, ref previousRow);
                else previousRow = -1;
                Span<PsychicVertex> finished = current;
                current = previous;
                previous = finished;
            }
        }

        internal static void Sprite(int texture, Vector2 position, float scale, Color tint,
            float alpha = 1f, float rotation = 0f, float aspect = 1f, float light = 0f,
            float halo = 0f, int mask = 0, float parameter = 0f, bool originalColor = false, bool crop = false)
        {
            alpha = Layered(alpha * overallOpacity);
            if (alpha <= 0.0001f || scale <= 0.001f) return;
            if (halo > 0f)
                Quad(texture, position, scale, tint, alpha, rotation, aspect, halo, mask, parameter, originalColor, true, true);
            Quad(texture, position, scale, tint, alpha, rotation, aspect, light > 0f ? light : 1f,
                mask, parameter, originalColor, false, light > 0f, crop);
        }

        private static void Quad(int texture, Vector2 position, float scale, Color tint, float alpha,
            float rotation, float aspect, float strength, int mask, float parameter,
            bool originalColor, bool blur, bool screenMode, bool crop = false)
        {
            Color color = new Color(tint.R, tint.G, tint.B, (byte)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255));
            if (indexed && color.A == 0) return;
            Vector2 size = dimensions[texture];
            Vector2 pixelScale = new Vector2(scale, scale * aspect);
            Vector2 spread = blur ? new Vector2(3.4f) / pixelScale : Vector2.Zero;
            Vector2 pad = spread * 3f / size;
            Vector2 low = -pad, high = Vector2.One + pad;
            if (crop && !blur && mask == 0)
            {
                Vector4 content = artworkBounds[texture];
                low = new Vector2(content.X, content.Y); high = new Vector2(content.Z, content.W);
            }
            float c = MathF.Cos(rotation), s = MathF.Sin(rotation);
            Vector2 center = origin + position * worldScale;
            PsychicVertex Make(Vector2 local)
            {
                Vector2 p = (local - new Vector2(0.5f)) * size * pixelScale * worldScale;
                return new PsychicVertex
                {
                    Position = center + new Vector2(p.X * c - p.Y * s, p.X * s + p.Y * c),
                    Color = color, Local = local, Bounds = bounds[texture],
                    Parameters = new Vector4(mask, parameter, strength, originalColor ? 1f : 0f), Blur = spread / size
                };
            }
            PsychicVertex a = Make(low), b = Make(new Vector2(high.X, low.Y));
            PsychicVertex c0 = Make(high), d = Make(new Vector2(low.X, high.Y));
            if (indexed && QuadOutsideViewport(a.Position, b.Position, c0.Position, d.Position)) return;
            if (screen != screenMode) Flush();
            screen = screenMode;
            if (!blur && (mask == 0 || mask == 4) && TryAppendShapeMesh(texture, center, size * pixelScale * worldScale, c, s,
                    color, a.Parameters, mask, parameter, (high.X - low.X) * (high.Y - low.Y)))
            {
                SubmittedSprites++;
                return;
            }
            AppendQuad(a, b, c0, d);
            SubmittedSprites++;
        }

        internal static void Flush()
        {
            if (vertexCount == 0) { originalRequiredInBatch = false; return; }
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.PsychicSpriteSubmit);
            GraphicsDevice device = atlas.GraphicsDevice;
            device.BlendState = screen ? screenBlend : BlendState.AlphaBlend;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = drawRasterizer ?? RasterizerState.CullNone;
            device.SamplerStates[0] = SamplerState.LinearClamp;
            device.Textures[0] = atlas;
            Matrix projection = Matrix.CreateOrthographicOffCenter(0, device.Viewport.Width, device.Viewport.Height, 0, 0, 1);
            effect.Parameters["MatrixTransform"].SetValue(transform * projection);
            effect.CurrentTechnique = unblurred ? unblurredTechnique : defaultTechnique;
            effect.CurrentTechnique.Passes[0].Apply();
            if (indexed)
            {
                if (!TryDrawStream(device))
                    device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertices, 0, vertexCount, indices, 0, indexCount / 3);
            }
            else device.DrawUserPrimitives(PrimitiveType.TriangleList, vertices, 0, vertexCount / 3);
            SubmittedBatches++;
            vertexCount = 0;
            indexCount = 0;
            originalRequiredInBatch = false;
        }

        internal static void Dispose()
        {
            DisposeStream();
            paletteCount = 0; paletteClock = float.NaN;
            atlas?.Dispose(); atlas = null;
            screenBlend?.Dispose(); screenBlend = null;
            effect = null;
            defaultTechnique = unblurredTechnique = null;
            unblurred = false;
            originalRequiredInBatch = false;
            drawRasterizer = null;
            vertexCount = 0;
            indexCount = 0;
            indexed = false;
        }
    }
}
