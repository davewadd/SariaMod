using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SariaMod.Items.Strange
{
    public sealed partial class LocatorTrailRenderer
    {
        // Both Saria depth passes use the same curve. Only the segment indices differ.
        internal sealed class DepthTrailCache
        {
            internal VertexPositionColor[] Vertices = Array.Empty<VertexPositionColor>();
            internal short[] FrontIndices = Array.Empty<short>(), BackIndices = Array.Empty<short>();
            internal Vector3[] Samples = Array.Empty<Vector3>();
            internal int SampleCount, FrontCount, BackCount;
            private int revision = -1, count, alpha, type;
            private ulong tick = ulong.MaxValue;
            private Vector2 center, screenPosition;
            private float scale, gfxOffY;

            internal void Prepare(Projectile projectile, Vector3[] positions, int count, int revision)
            {
                if (this.revision == revision && this.count == count && tick == Main.GameUpdateCount
                    && center == projectile.Center && screenPosition == Main.screenPosition
                    && scale == projectile.scale && gfxOffY == projectile.gfxOffY
                    && alpha == projectile.alpha && type == projectile.type) return;
                this.revision = revision; this.count = count; tick = Main.GameUpdateCount;
                center = projectile.Center; screenPosition = Main.screenPosition;
                scale = projectile.scale; gfxOffY = projectile.gfxOffY;
                alpha = projectile.alpha; type = projectile.type;
                SampleCount = BuildDepthTrailCore(projectile, positions, count, false, false, out _);
                FrontCount = BackCount = 0;
                if (SampleCount < 2) return;
                if (Samples.Length < SampleCount)
                {
                    int capacity = Math.Min(MaxSamples, Math.Max(64, Samples.Length * 2));
                    capacity = Math.Max(capacity, SampleCount);
                    Array.Resize(ref Samples, capacity);
                    Array.Resize(ref Vertices, capacity * 9);
                    Array.Resize(ref FrontIndices, (capacity - 1) * 48);
                    Array.Resize(ref BackIndices, (capacity - 1) * 48);
                }
                Array.Copy(vertices, Vertices, SampleCount * 9);
                Array.Copy(depthSamples, Samples, SampleCount);
                for (int i = 1; i < SampleCount; i++)
                {
                    bool front = Samples[i - 1].Z + Samples[i].Z >= 0f;
                    Array.Copy(fullIndices, (i - 1) * 48, front ? FrontIndices : BackIndices,
                        front ? FrontCount : BackCount, 48);
                    if (front) FrontCount += 48; else BackCount += 48;
                }
            }
        }
    }
}
