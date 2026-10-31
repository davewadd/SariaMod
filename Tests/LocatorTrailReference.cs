// Frozen pre-optimization geometry for exact trail parity and timing comparisons.
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Diagnostics;
using SariaMod.Performance;

namespace SariaMod.Items.Strange
{
    internal static class LocatorTrailReference
    {
        private const int MaxHistory = 101;
        private const int MaxSamples = MaxHistory * 12;
        private static readonly Vector2[] history = new Vector2[MaxHistory];
        private static readonly Vector2[] samples = new Vector2[MaxSamples];
        private static readonly Vector3[] depthSamples = new Vector3[MaxSamples];
        private static readonly Vector3[] depthHistory = new Vector3[MaxHistory];
        internal static readonly VertexPositionColor[] vertices = new VertexPositionColor[MaxSamples * 9];
        internal static readonly short[] indices = new short[(MaxSamples - 1) * 8 * 6];
        private static readonly float[] bandOffsets = { -24f, -14f, -6f, -2.4f, 0f, 2.4f, 6f, 14f, 24f };
        private static readonly float[] bandStrengths = { 0f, 0.07f, 0.22f, 0.48f, 0.7f, 0.48f, 0.22f, 0.07f, 0f };
        private static BasicEffect effect;
        internal static int BandCount => bandOffsets.Length;
        internal static float BandOffset(int band) => bandOffsets[band];
        internal static float BandStrength(int band) => bandStrengths[band];
        internal static Color BandColor(int band) => Color.Lerp(new Color(255, 125, 215, 0),
            new Color(145, 55, 215, 0), Math.Abs(bandOffsets[band]) / 24f);

        internal static int BuildTrail(Projectile projectile)
        {
            int historyCount = 1;
            history[0] = projectile.Center;
            foreach (Vector2 oldPosition in projectile.oldPos)
            {
                if (oldPosition == Vector2.Zero || historyCount == MaxHistory) break;
                Vector2 center = oldPosition + projectile.Size * 0.5f;
                float distance = Vector2.DistanceSquared(history[historyCount - 1], center);
                if (distance > 160f * 160f || Vector2.DistanceSquared(center, projectile.Center) > 5000f * 5000f) break;
                if (distance < 0.01f) continue;
                history[historyCount++] = center;
            }
            if (historyCount < 2) return 0;

            int sampleCount = 1;
            samples[0] = history[0];
            for (int i = 0; i < historyCount - 1; i++)
            {
                Vector2 a = history[Math.Max(0, i - 1)], b = history[i];
                Vector2 c = history[i + 1], d = history[Math.Min(historyCount - 1, i + 2)];
                int steps = Math.Clamp((int)MathF.Ceiling(Vector2.Distance(b, c) / 4f), 1, 12);
                for (int step = 1; step <= steps; step++)
                    samples[sampleCount++] = Vector2.CatmullRom(a, b, c, d, step / (float)steps);
            }

            int indexCount = 0;
            for (int i = 0; i < sampleCount; i++)
            {
                float progress = i / (float)(sampleCount - 1);
                float fade = MathF.Pow(1f - progress, 1.3f);
                float taper = MathHelper.Lerp(1f, 0.12f, progress) * projectile.scale;
                Vector2 tangent = (samples[Math.Min(sampleCount - 1, i + 1)] - samples[Math.Max(0, i - 1)])
                    .SafeNormalize(Vector2.UnitX);
                Vector2 normal = new Vector2(-tangent.Y, tangent.X);
                Vector2 center = samples[i] - Main.screenPosition + new Vector2(0f, projectile.gfxOffY);
                for (int band = 0; band < bandOffsets.Length; band++)
                {
                    Color color = BandColor(band);
                    color = projectile.GetAlpha(color * (bandStrengths[band] * fade));
                    vertices[i * 9 + band] = new VertexPositionColor(
                        new Vector3(center + normal * (bandOffsets[band] * taper), 0f), color);
                    if (i == 0 || band == 8) continue;
                    short a = (short)((i - 1) * 9 + band), b = (short)(i * 9 + band);
                    indices[indexCount++] = a; indices[indexCount++] = b; indices[indexCount++] = (short)(b + 1);
                    indices[indexCount++] = a; indices[indexCount++] = (short)(b + 1); indices[indexCount++] = (short)(a + 1);
                }
            }
            return sampleCount;
        }

        internal static int BuildDepthTrail(Projectile projectile, Vector3[] positions, int count, bool front, out int indexCount)
        {
            indexCount = 0;
            if (count == 0) return 0;
            int kept = 1;
            depthHistory[0] = new Vector3(projectile.Center, positions[0].Z);
            for (int i = 0; i < Math.Min(count, MaxHistory - 1); i++)
            {
                if (kept > 0 && Vector3.DistanceSquared(positions[i], depthHistory[kept - 1]) < .0001f) continue;
                depthHistory[kept++] = positions[i];
            }
            if (kept < 2) return 0;
            int sampleCount = 1;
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
            for (int i = 0; i < sampleCount; i++)
            {
                float progress = i / (float)(sampleCount - 1);
                float fade = MathF.Pow(1f - progress, 1.3f);
                float taper = MathHelper.Lerp(1f, .12f, progress) * projectile.scale;
                Vector3 difference = depthSamples[Math.Min(sampleCount - 1, i + 1)] - depthSamples[Math.Max(0, i - 1)];
                Vector2 tangent = new Vector2(difference.X, difference.Y).SafeNormalize(Vector2.UnitX);
                Vector2 normal = new(-tangent.Y, tangent.X);
                Vector2 center = new Vector2(depthSamples[i].X, depthSamples[i].Y) - Main.screenPosition
                    + new Vector2(0f, projectile.gfxOffY);
                bool include = i > 0 && ((depthSamples[i - 1].Z + depthSamples[i].Z >= 0f) == front);
                for (int band = 0; band < bandOffsets.Length; band++)
                {
                    Color color = projectile.GetAlpha(BandColor(band) * (bandStrengths[band] * fade));
                    vertices[i * 9 + band] = new VertexPositionColor(new Vector3(center + normal * (bandOffsets[band] * taper), 0f), color);
                    if (!include || band == 8) continue;
                    short a = (short)((i - 1) * 9 + band), b = (short)(i * 9 + band);
                    indices[indexCount++] = a; indices[indexCount++] = b; indices[indexCount++] = (short)(b + 1);
                    indices[indexCount++] = a; indices[indexCount++] = (short)(b + 1); indices[indexCount++] = (short)(a + 1);
                }
            }
            return sampleCount;
        }

    }
}
