using System;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using Terraria.ID;
using SariaMod.Diagnostics;
using SariaMod.Performance;

namespace SariaMod.Items.Strange
{
    public sealed partial class LocatorTrailRenderer : ModSystem
    {
        private const int MaxHistory = 101;
        private const int MaxSamples = MaxHistory * 12;
        private static readonly Vector2[] history = new Vector2[MaxHistory];
        private static readonly Vector2[] samples = new Vector2[MaxSamples];
        private static readonly Vector3[] depthSamples = new Vector3[MaxSamples];
        private static readonly Vector3[] depthHistory = new Vector3[MaxHistory];
        private static readonly VertexPositionColor[] vertices = new VertexPositionColor[MaxSamples * 9];
        private static readonly short[] indices = new short[(MaxSamples - 1) * 8 * 6];
        private static readonly float[] bandOffsets = { -24f, -14f, -6f, -2.4f, 0f, 2.4f, 6f, 14f, 24f };
        private static readonly float[] bandStrengths = { 0f, 0.07f, 0.22f, 0.48f, 0.7f, 0.48f, 0.22f, 0.07f, 0f };
        private static BasicEffect effect;
        private static readonly Color[] bandColors = CreateBandColors();
        private static readonly short[] fullIndices = CreateIndices();

        private static Color[] CreateBandColors()
        {
            var colors = new Color[9];
            for (int i = 0; i < colors.Length; i++)
                colors[i] = Color.Lerp(new Color(255, 125, 215, 0), new Color(145, 55, 215, 0), Math.Abs(bandOffsets[i]) / 24f);
            return colors;
        }

        private static short[] CreateIndices()
        {
            var result = new short[(MaxSamples - 1) * 48];
            int n = 0;
            for (int i = 1; i < MaxSamples; i++)
                for (int band = 0; band < 8; band++)
                {
                    short a = (short)((i - 1) * 9 + band), b = (short)(i * 9 + band);
                    result[n++] = a; result[n++] = b; result[n++] = (short)(b + 1);
                    result[n++] = a; result[n++] = (short)(b + 1); result[n++] = (short)(a + 1);
                }
            return result;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Color TrailAlpha(Projectile projectile, Color color)
        {
            if (projectile.type < ProjectileID.Count) return projectile.GetAlpha(color);
            Color? custom = ProjectileLoader.GetAlpha(projectile, color);
            if (custom.HasValue) return custom.Value;
            return projectile.alpha == 0 ? color : FadeTrailAlpha(projectile, color);
        }

        private static Color FadeTrailAlpha(Projectile projectile, Color color)
        {
            // Mod types reach this default branch after the vanilla type-specific cases.
            float opacity = (255 - projectile.alpha) / 255f;
            return new Color((int)(color.R * opacity), (int)(color.G * opacity), (int)(color.B * opacity),
                Math.Clamp(color.A - projectile.alpha, 0, 255));
        }
        internal static Color ApplyAlpha(Projectile projectile, Color color) => TrailAlpha(projectile, color);

        // Pellet tails ask the alpha hooks once with their first row of band
        // colors. When none returns a color, every vertex takes the same
        // default alpha path without calling the hooks.
        private static bool NeedsHookedAlpha(Projectile projectile, TrailProfile profile)
        {
            if (projectile.type < ProjectileID.Count
                || projectile.ModProjectile is not LocatorPellet) return true;
            for (int band = 0; band < bandOffsets.Length; band++)
                if (ProjectileLoader.GetAlpha(projectile, profile.Colors[band]).HasValue) return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Color VertexAlpha(Projectile projectile, Color color, bool hooked)
            => hooked ? TrailAlpha(projectile, color) : projectile.alpha == 0 ? color : FadeTrailAlpha(projectile, color);
        internal static int BandCount => bandOffsets.Length;
        internal static float BandOffset(int band) => bandOffsets[band];
        internal static float BandStrength(int band) => bandStrengths[band];
        internal static Color BandColor(int band) => bandColors[band];

        public override void Unload()
        {
            UnloadFlightBatch();
            Array.Clear(pelletProfiles, 0, pelletProfiles.Length);
            Array.Clear(profiles, 0, profiles.Length);
            Main.QueueMainThreadAction(() =>
            {
                effect?.Dispose();
                effect = null;
            });
        }

        private static int BuildTrail(Projectile projectile) => BuildTrailCore(projectile, true);

        private static int BuildTrailCore(Projectile projectile, bool buildIndices)
        {
            using var measurement = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailBuild);
            int sampleCount = SampleTrail(projectile);
            if (sampleCount < 2) return 0;
            if (buildIndices) Array.Copy(fullIndices, indices, (sampleCount - 1) * 48);
            WriteTrailVertices(projectile, sampleCount, vertices, 0);
            return sampleCount;
        }

        // History and Catmull-Rom samples into samples[]; returns the count.
        private static int SampleTrail(Projectile projectile)
        {
            int historyCount = 1;
            Vector2 projectileCenter = projectile.Center, halfSize = projectile.Size * .5f;
            history[0] = projectileCenter;
            foreach (Vector2 oldPosition in projectile.oldPos)
            {
                if (oldPosition == Vector2.Zero || historyCount == MaxHistory) break;
                Vector2 center = oldPosition + halfSize;
                float distance = Vector2.DistanceSquared(history[historyCount - 1], center);
                if (distance > 160f * 160f || Vector2.DistanceSquared(center, projectileCenter) > 5000f * 5000f) break;
                if (distance < 0.01f) continue;
                history[historyCount++] = center;
            }
            if (historyCount < 2) return 0;

            int sampleCount = 1;
            // 4 px normally; coarser only for dense pellet volleys in fast mode.
            int detailDivisor = LocatorPelletFastPath.TailDetailDivisor(projectile);
            float sampleSpacing = 4f * detailDivisor;
            using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailSampling))
            {
                // Aggressive mode: dense volleys share a fixed sample budget,
                // so a long tail is spaced to fit its share.
                int sampleBudget = LocatorPelletFastPath.TailSampleBudget(projectile);
                if (sampleBudget > 0)
                {
                    float length = 0f;
                    for (int i = 1; i < historyCount; i++) length += Vector2.Distance(history[i - 1], history[i]);
                    sampleSpacing = Math.Max(sampleSpacing, length / sampleBudget);
                }
                // Coarse tails also skip history points closer than the sample
                // spacing (always keeping the head and the tail end), so slow
                // pellets do not keep one sample per history point.
                if (sampleSpacing > 4f && historyCount > 2)
                {
                    int kept = 1;
                    float travelled = 0f;
                    for (int i = 1; i < historyCount; i++)
                    {
                        travelled += Vector2.Distance(history[i - 1], history[i]);
                        if (travelled < sampleSpacing && i < historyCount - 1) continue;
                        history[kept++] = history[i];
                        travelled = 0f;
                    }
                    historyCount = kept;
                }
                samples[0] = history[0];
                for (int i = 0; i < historyCount - 1; i++)
                {
                    Vector2 a = history[Math.Max(0, i - 1)], b = history[i];
                    Vector2 c = history[i + 1], d = history[Math.Min(historyCount - 1, i + 2)];
                    int steps = Math.Clamp((int)MathF.Ceiling(Vector2.Distance(b, c) / sampleSpacing), 1, 12);
                    for (int step = 1; step <= steps; step++)
                        samples[sampleCount++] = Vector2.CatmullRom(a, b, c, d, step / (float)steps);
                }
            }

            sampleCount = LimitPelletTail(projectile, sampleCount, false);
            return sampleCount < 2 ? 0 : sampleCount;
        }

        // Tail vertices for the first sampleCount samples, into target from offset.
        private static void WriteTrailVertices(Projectile projectile, int sampleCount, VertexPositionColor[] target, int offset)
        {
            using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailVertices))
            {
                TrailProfile profile = GetProfile(sampleCount);
                bool hookedAlpha = NeedsHookedAlpha(projectile, profile);
                LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorTrailAlphaCalls, sampleCount * 9L);
                for (int i = 0; i < sampleCount; i++)
                {
                    float taper = profile.Tapers[i] * projectile.scale;
                    Vector2 tangent = (samples[Math.Min(sampleCount - 1, i + 1)] - samples[Math.Max(0, i - 1)])
                        .SafeNormalize(Vector2.UnitX);
                    Vector2 normal = new Vector2(-tangent.Y, tangent.X);
                    Vector2 center = samples[i] - Main.screenPosition + new Vector2(0f, projectile.gfxOffY);
                    for (int band = 0; band < bandOffsets.Length; band++)
                    {
                        Color color = VertexAlpha(projectile, profile.Colors[i * 9 + band], hookedAlpha);
                        float bandOffset = bandOffsets[band] * taper;
                        target[offset + i * 9 + band] = new VertexPositionColor(
                            new Vector3(center.X + normal.X * bandOffset, center.Y + normal.Y * bandOffset, 0f), color);
                    }
                }
            }
        }

        private static int BuildDepthTrail(Projectile projectile, Vector3[] positions, int count, bool front, out int indexCount)
            => BuildDepthTrailCore(projectile, positions, count, front, true, out indexCount);

        private static int LimitPelletTail(Projectile projectile, int count, bool depth)
        {
            if (projectile.ModProjectile is not LocatorPellet { IsPsychicPellet: true } pellet || count < 2) return count;
            float retract = pellet.TailRetraction;
            float flightGrowth = pellet.TailFlightGrowth;
            if (retract >= 1f && flightGrowth >= 1f) return count;
            if (retract <= 0f) return 0;
            float length = 0f;
            for (int i = 1; i < count; i++)
                length += depth ? Vector2.Distance(new Vector2(depthSamples[i - 1].X, depthSamples[i - 1].Y),
                    new Vector2(depthSamples[i].X, depthSamples[i].Y)) : Vector2.Distance(samples[i - 1], samples[i]);
            float limit = MathHelper.Lerp(Math.Min(length, LocatorPellet.WaitingTailMaximumLength), length, flightGrowth) * retract;
            float travelled = 0f;
            for (int i = 1; i < count; i++)
            {
                float segment = depth ? Vector2.Distance(new Vector2(depthSamples[i - 1].X, depthSamples[i - 1].Y),
                    new Vector2(depthSamples[i].X, depthSamples[i].Y)) : Vector2.Distance(samples[i - 1], samples[i]);
                if (travelled + segment > limit)
                {
                    float fraction = (limit - travelled) / Math.Max(.0001f, segment);
                    if (depth) depthSamples[i] = Vector3.Lerp(depthSamples[i - 1], depthSamples[i], fraction);
                    else samples[i] = Vector2.Lerp(samples[i - 1], samples[i], fraction);
                    return i + 1;
                }
                travelled += segment;
            }
            return count;
        }

        private static int BuildDepthTrailCore(Projectile projectile, Vector3[] positions, int count,
            bool front, bool buildIndices, out int indexCount)
        {
            indexCount = 0;
            if (count == 0) return 0;
            using var measurement = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailBuild);
            int kept = 1;
            depthHistory[0] = new Vector3(projectile.Center, positions[0].Z);
            for (int i = 0; i < Math.Min(count, MaxHistory - 1); i++)
            {
                if (kept > 0 && Vector3.DistanceSquared(positions[i], depthHistory[kept - 1]) < .0001f) continue;
                depthHistory[kept++] = positions[i];
            }
            if (kept < 2) return 0;
            int sampleCount = 1;
            using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailSampling))
            {
                depthSamples[0] = depthHistory[0];
                for (int i = 0; i < kept - 1; i++)
                {
                    Vector3 a = depthHistory[Math.Max(0, i - 1)], b = depthHistory[i];
                    Vector3 c = depthHistory[i + 1], d = depthHistory[Math.Min(kept - 1, i + 2)];
                    int steps = Math.Clamp((int)MathF.Ceiling(Vector3.Distance(b, c) / 4f), 1, 12);
                    for (int step = 1; step <= steps && sampleCount < MaxSamples - 2; step++)
                    {
                        Vector3 next = Vector3.CatmullRom(a, b, c, d, step / (float)steps);
                        Vector3 previous = depthSamples[sampleCount - 1];
                        if (previous.Z * next.Z < 0f)
                        {
                            Vector3 crossing = Vector3.Lerp(previous, next, previous.Z / (previous.Z - next.Z));
                            crossing.Z = 0f;
                            depthSamples[sampleCount++] = crossing;
                        }
                        depthSamples[sampleCount++] = next;
                    }
                }
            }
            sampleCount = LimitPelletTail(projectile, sampleCount, true);
            if (sampleCount < 2) return 0;
            using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailVertices))
            {
                TrailProfile profile = GetProfile(sampleCount);
                bool hookedAlpha = NeedsHookedAlpha(projectile, profile);
                LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorTrailAlphaCalls, sampleCount * 9L);
                for (int i = 0; i < sampleCount; i++)
                {
                    float taper = profile.Tapers[i] * projectile.scale;
                    Vector3 difference = depthSamples[Math.Min(sampleCount - 1, i + 1)] - depthSamples[Math.Max(0, i - 1)];
                    Vector2 tangent = new Vector2(difference.X, difference.Y).SafeNormalize(Vector2.UnitX);
                    Vector2 normal = new(-tangent.Y, tangent.X);
                    Vector2 center = new Vector2(depthSamples[i].X, depthSamples[i].Y) - Main.screenPosition
                        + new Vector2(0f, projectile.gfxOffY);
                    bool include = buildIndices && i > 0 && ((depthSamples[i - 1].Z + depthSamples[i].Z >= 0f) == front);
                    for (int band = 0; band < bandOffsets.Length; band++)
                    {
                        Color color = VertexAlpha(projectile, profile.Colors[i * 9 + band], hookedAlpha);
                        float offset = bandOffsets[band] * taper;
                        vertices[i * 9 + band] = new VertexPositionColor(
                            new Vector3(center.X + normal.X * offset, center.Y + normal.Y * offset, 0f), color);
                        if (!include || band == 8) continue;
                        short a = (short)((i - 1) * 9 + band), b = (short)(i * 9 + band);
                        indices[indexCount++] = a; indices[indexCount++] = b; indices[indexCount++] = (short)(b + 1);
                        indices[indexCount++] = a; indices[indexCount++] = (short)(b + 1); indices[indexCount++] = (short)(a + 1);
                    }
                }
            }
            return sampleCount;
        }

        // Caller flushes once for all orbiting pellets in this depth pass.
        internal static void DrawDepthTrail(Projectile projectile, Vector3[] positions, int count, bool front, Matrix transform,
            DepthTrailCache cache = null, int revision = 0)
        {
            int sampleCount, indexCount;
            VertexPositionColor[] drawVertices = vertices;
            short[] drawIndices = indices;
            Vector3[] lightSamples = depthSamples;
            if (cache == null) sampleCount = BuildDepthTrail(projectile, positions, count, front, out indexCount);
            else
            {
                cache.Prepare(projectile, positions, count, revision);
                sampleCount = cache.SampleCount;
                indexCount = front ? cache.FrontCount : cache.BackCount;
                drawVertices = cache.Vertices;
                drawIndices = front ? cache.FrontIndices : cache.BackIndices;
                lightSamples = cache.Samples;
            }
            if (indexCount == 0) return;
            GraphicsDevice device = Main.spriteBatch.GraphicsDevice;
            effect ??= new BasicEffect(device) { VertexColorEnabled = true };
            device.BlendState = BlendState.AlphaBlend;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            effect.World = transform;
            effect.Projection = Matrix.CreateOrthographicOffCenter(0, device.Viewport.Width, device.Viewport.Height, 0, 0, 1);
            foreach (EffectPass pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, drawVertices, 0, sampleCount * 9, drawIndices, 0, indexCount / 3);
            }
            if (front)
                for (int i = 0; i < sampleCount; i += 12)
                    Lighting.AddLight(new Vector2(lightSamples[i].X, lightSamples[i].Y),
                        Color.DeepPink.ToVector3() * (.22f * (1f - i / (float)sampleCount)));
        }

        internal static void Draw(Projectile projectile)
        {
            using var measurement = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailDraw);
            int sampleCount = BuildTrail(projectile);
            if (sampleCount < 2) return;
            GraphicsDevice device = Main.spriteBatch.GraphicsDevice;
            effect ??= new BasicEffect(device) { VertexColorEnabled = true };
            using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailFlush))
            {
                LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorTrailFlushes);
                Main.spriteBatch.End();
            }
            BlendState blend = device.BlendState;
            DepthStencilState depth = device.DepthStencilState;
            RasterizerState rasterizer = device.RasterizerState;
            try
            {
                using var submit = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailSubmit);
                device.BlendState = BlendState.AlphaBlend;
                device.DepthStencilState = DepthStencilState.None;
                device.RasterizerState = RasterizerState.CullNone;
                effect.World = Main.GameViewMatrix.TransformationMatrix;
                effect.Projection = Matrix.CreateOrthographicOffCenter(0, device.Viewport.Width, device.Viewport.Height, 0, 0, 1);
                foreach (EffectPass pass in effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertices, 0, sampleCount * 9,
                        indices, 0, (sampleCount - 1) * 8 * 2);
                }
                LocatorVisualDiagnostics.RecordTrail(sampleCount, effect.CurrentTechnique.Passes.Count);
            }
            finally
            {
                using var restore = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailRestore);
                device.BlendState = blend;
                device.DepthStencilState = depth;
                device.RasterizerState = rasterizer;
                Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                    DepthStencilState.None, Main.Rasterizer, null, Main.GameViewMatrix.TransformationMatrix);
            }
            using var lighting = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailLighting);
            int lightStride = Math.Max(1, 12 / LocatorPelletFastPath.TailDetailDivisor(projectile));
            for (int i = 0; i < sampleCount; i += lightStride)
                Lighting.AddLight(samples[i], Color.DeepPink.ToVector3() * (0.22f * (1f - i / (float)sampleCount)));
        }
    }
}
