using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using SariaMod.Diagnostics;
using SariaMod.Performance;

namespace SariaMod.Items.Strange
{
    public sealed partial class LocatorTrailRenderer
    {
        // Preserve pellet and triangle order while sharing one submission per
        // depth pass. Flush before signed short indices can overflow.
        internal sealed class DepthTrailBatch
        {
            private const int VertexLimit = 32760;
            private VertexPositionColor[] batchVertices = Array.Empty<VertexPositionColor>();
            private short[] batchIndices = Array.Empty<short>();
            private int vertexCount, indexCount;
            private Matrix transform;

            internal void Begin(Matrix transform)
            {
                this.transform = transform;
                vertexCount = indexCount = 0;
            }

            internal void Add(DepthTrailCache cache, bool front)
            {
                int used = front ? cache.FrontCount : cache.BackCount;
                if (used == 0) return;
                using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorFlightGeometry);
                int addedVertices = cache.SampleCount * 9;
                if (vertexCount + addedVertices > VertexLimit) Flush();
                if (batchVertices.Length < vertexCount + addedVertices)
                    Array.Resize(ref batchVertices, Math.Min(VertexLimit,
                        Math.Max(vertexCount + addedVertices, Math.Max(2048, batchVertices.Length * 2))));
                if (batchIndices.Length < indexCount + used)
                    Array.Resize(ref batchIndices, Math.Max(indexCount + used, Math.Max(8192, batchIndices.Length * 2)));
                Array.Copy(cache.Vertices, 0, batchVertices, vertexCount, addedVertices);
                short[] source = front ? cache.FrontIndices : cache.BackIndices;
                for (int i = 0; i < used; i++) batchIndices[indexCount + i] = (short)(source[i] + vertexCount);
                vertexCount += addedVertices;
                indexCount += used;
                LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorTrailVertices, addedVertices);
                LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorTrailPrimitives, used / 3);
                if (front)
                    using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailLighting))
                    for (int i = 0; i < cache.SampleCount; i += 12)
                        Lighting.AddLight(new Vector2(cache.Samples[i].X, cache.Samples[i].Y),
                            Color.DeepPink.ToVector3() * (.22f * (1f - i / (float)cache.SampleCount)));
            }

            internal void Flush()
            {
                if (indexCount == 0) return;
                using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorOrbitSubmit);
                LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorOrbitBatches);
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
                    device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, batchVertices, 0, vertexCount,
                        batchIndices, 0, indexCount / 3);
                }
                vertexCount = indexCount = 0;
            }
        }
    }
}
