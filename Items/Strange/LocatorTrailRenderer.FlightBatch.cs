using System;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Diagnostics;
using SariaMod.Items.Ruby;
using SariaMod.Performance;
using Terraria;

namespace SariaMod.Items.Strange
{
    public sealed partial class LocatorTrailRenderer
    {
        private const int FlightVertexLimit = 65532;
        private static VertexPositionColor[] flightVertices = Array.Empty<VertexPositionColor>();
        private static short[] flightIndices = Array.Empty<short>();
        private static int flightVertexCount, flightIndexCount;
        private static SpriteBatch flightSpriteBatch;
        private static Matrix flightTransform;
        private static bool captureFlightHead, endHookLoaded;
        private static SpriteBatch checkedHeadBatch;
        private static Matrix checkedHeadTransform;
        private static ulong flightBatchEpoch, checkedHeadEpoch;
        private static readonly MethodInfo spriteBatchEnd = typeof(SpriteBatch).GetMethod("End");
        private static readonly Action<Action<SpriteBatch>, SpriteBatch> finishFlightBatch = FinishFlightBatch;

        private static class FlightBatchState
        {
            private static Func<SpriteBatch, T> Getter<T>(string name)
            {
                try
                {
                    var batch = Expression.Parameter(typeof(SpriteBatch));
                    return Expression.Lambda<Func<SpriteBatch, T>>(Expression.Field(batch, name), batch).Compile();
                }
                catch (ArgumentException) { return null; }
            }
            internal static readonly Func<SpriteBatch, int> QueuedSprites = Getter<int>("numSprites");
            internal static readonly Func<SpriteBatch, bool> Begun = Getter<bool>("beginCalled");
            internal static readonly Func<SpriteBatch, SpriteSortMode> Sort = Getter<SpriteSortMode>("sortMode");
            internal static readonly Func<SpriteBatch, BlendState> Blend = Getter<BlendState>("blendState");
            internal static readonly Func<SpriteBatch, Effect> Effect = Getter<Effect>("customEffect");
            internal static readonly Func<SpriteBatch, Matrix> Transform = Getter<Matrix>("transformMatrix");
            internal static bool Ready => QueuedSprites != null && Begun != null && Sort != null
                && Blend != null && Effect != null && Transform != null;
        }

        public override void Load()
        {
            if (Main.dedServ || !FlightBatchState.Ready) return;
            HookEndpointManager.Add(spriteBatchEnd, finishFlightBatch);
            endHookLoaded = true;
        }

        private static void UnloadFlightBatch()
        {
            if (endHookLoaded) HookEndpointManager.Remove(spriteBatchEnd, finishFlightBatch);
            endHookLoaded = captureFlightHead = false;
            flightSpriteBatch = null;
            checkedHeadBatch = null;
            flightBatchEpoch = checkedHeadEpoch = 0;
            flightVertexCount = flightIndexCount = headQuadCount = 0;
            flightVertices = Array.Empty<VertexPositionColor>();
            flightIndices = Array.Empty<short>();
            headVertices = Array.Empty<VertexPositionColorTexture>();
            headIndices = Array.Empty<short>();
            BasicEffect oldHeadEffect = headEffect;
            headEffect = null;
            if (oldHeadEffect != null) Main.QueueMainThreadAction(() => oldHeadEffect.Dispose());
        }

        private static void FinishFlightBatch(Action<SpriteBatch> original, SpriteBatch batch)
        {
            flightBatchEpoch++;
            if (ReferenceEquals(batch, flightSpriteBatch)) FlushFlightBatch();
            original(batch);
        }

        internal static bool TryDrawFlightPellet(LocatorPellet pellet, LocatorShimmerVisuals visuals)
        {
            SpriteBatch batch = Main.spriteBatch;
            if (!CanBatchFlight(batch) || visuals.DrawCore || visuals.DrawRings) return false;
            using var drawing = LocatorVisualDiagnostics.BeginDraw();
            using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailDraw))
            {
                // The tail is written straight into the batch buffer instead
                // of being built aside and copied in.
                int count = visuals.HasVisibleTail ? SampleFlightTrail(pellet.Projectile) : 0;
                PrepareFlightBatch(batch);
                if (count >= 2)
                {
                    int addedVertices = count * 9, addedIndices = (count - 1) * 48;
                    bool gpuTail;
                    // DEBUG aggressive mode: 2 vertices per sample, colours rebuilt on
                    // the GPU (LocatorTrailRenderer.GpuTails.cs); otherwise the CPU tail.
                    using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailBuild))
                    {
                        gpuTail = TryWriteGpuTail(pellet.Projectile, count);
                        if (!gpuTail)
                        {
                            ReserveFlightGeometry(addedVertices, addedIndices);
                            WriteTrailVertices(pellet.Projectile, count, flightVertices, flightVertexCount);
                        }
                    }
                    if (!gpuTail)
                    using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorFlightGeometry))
                    {
                        int index = 0;
                        if (System.Numerics.Vector.IsHardwareAccelerated)
                        {
                            int stride = System.Numerics.Vector<short>.Count;
                            var offset = new System.Numerics.Vector<short>((short)flightVertexCount);
                            for (; index <= addedIndices - stride; index += stride)
                                (new System.Numerics.Vector<short>(fullIndices, index) + offset)
                                    .CopyTo(flightIndices, flightIndexCount + index);
                        }
                        for (; index < addedIndices; index++)
                            flightIndices[flightIndexCount + index] = (short)(fullIndices[index] + flightVertexCount);
                        flightVertexCount += addedVertices;
                        flightIndexCount += addedIndices;
                    }
                    LocatorVisualDiagnostics.RecordTrail(count, 1);
                    // Coarser tails keep the same light spacing along the path.
                    int lightStride = Math.Max(1, 12 / LocatorPelletFastPath.TailDetailDivisor(pellet.Projectile));
                    if (!pellet.SkipDrawLights)
                    using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailLighting))
                    for (int i = 0; i < count; i += lightStride)
                        LocatorPelletLights.Add(samples[i], Color.DeepPink.ToVector3() * (.22f * (1f - i / (float)count)));
                }
            }
            bool previous = captureFlightHead;
            SpriteBatch previousHeadBatch = checkedHeadBatch;
            Matrix previousHeadTransform = checkedHeadTransform;
            ulong previousHeadEpoch = checkedHeadEpoch;
            captureFlightHead = true;
            checkedHeadBatch = null;
            try { pellet.DrawFlightHead(); }
            finally
            {
                captureFlightHead = previous;
                checkedHeadBatch = previousHeadBatch;
                checkedHeadTransform = previousHeadTransform;
                checkedHeadEpoch = previousHeadEpoch;
            }
            return true;
        }

        private static int SampleFlightTrail(Projectile projectile)
        {
            using var build = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailBuild);
            return SampleTrail(projectile);
        }

        private static bool CanBatchFlight(SpriteBatch batch) => endHookLoaded && batch != null
                && FlightBatchState.Begun(batch)
                && FlightBatchState.Sort(batch) == SpriteSortMode.Deferred
                && FlightBatchState.Blend(batch) == BlendState.AlphaBlend
                && FlightBatchState.Effect(batch) == null
                && FlightBatchState.Transform(batch) == Main.GameViewMatrix.TransformationMatrix;

        private static void PrepareFlightBatch(SpriteBatch batch)
        {
            if (!ReferenceEquals(flightSpriteBatch, batch) || (flightIndexCount == 0 && headQuadCount == 0 && gpuIndexCount == 0))
            {
                FlushFlightBatch();
                flightSpriteBatch = batch;
                flightTransform = FlightBatchState.Transform(batch);
            }
            if (FlightBatchState.QueuedSprites(batch) == 0) return;
            var previous = new RovaCoreLayerWarp.BatchState(batch);
            // End first submits earlier pellet geometry, then intervening sprites.
            // The next pellet is appended after both, preserving their exact order.
            using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailFlush)) batch.End();
            using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailRestore)) previous.Restore(batch);
            LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorTrailFlushes);
        }

        private static void ReserveFlightGeometry(int addedVertices, int addedIndices)
        {
            if (flightVertexCount + addedVertices > FlightVertexLimit) FlushFlightBatch();
            if (flightVertices.Length < flightVertexCount + addedVertices)
                Array.Resize(ref flightVertices, Math.Min(FlightVertexLimit,
                    Math.Max(flightVertexCount + addedVertices, Math.Max(4096, flightVertices.Length * 2))));
            if (flightIndices.Length < flightIndexCount + addedIndices)
                Array.Resize(ref flightIndices, Math.Max(flightIndexCount + addedIndices,
                    Math.Max(16384, flightIndices.Length * 2)));
        }

        internal static bool TryDrawFlightHeadLine(Vector2 position, Color color, float rotation, Vector2 scale)
        {
            if (!BeginFlightHeadPrimitive()) return false;
            ReserveFlightGeometry(4, 6);
            float sin = (float)Math.Sin(rotation), cos = (float)Math.Cos(rotation);
            for (int corner = 0; corner < 4; corner++)
            {
                float x = ((corner & 1) - .5f) * scale.X;
                float y = ((corner >> 1) - .5f) * scale.Y;
                flightVertices[flightVertexCount + corner] = new VertexPositionColor(new Vector3(
                    -sin * y + cos * x + position.X, cos * y + sin * x + position.Y, 0f), color);
            }
            flightIndices[flightIndexCount++] = (short)flightVertexCount;
            flightIndices[flightIndexCount++] = (short)(flightVertexCount + 1);
            flightIndices[flightIndexCount++] = (short)(flightVertexCount + 2);
            flightIndices[flightIndexCount++] = (short)(flightVertexCount + 3);
            flightIndices[flightIndexCount++] = (short)(flightVertexCount + 2);
            flightIndices[flightIndexCount++] = (short)(flightVertexCount + 1);
            flightVertexCount += 4;
            return true;
        }

        // Aggressive mode heads (LocatorPelletHeadAtlas): one textured quad per
        // head piece, queued in the flight batch and drawn right after the tails
        // of the same batch (so a head is never covered by another pellet's tail).
        private const int HeadQuadLimit = 16383;
        private static VertexPositionColorTexture[] headVertices = Array.Empty<VertexPositionColorTexture>();
        private static short[] headIndices = Array.Empty<short>();
        private static int headQuadCount;
        private static BasicEffect headEffect;

        internal static bool TryQueueFlightHeadSprite(Rectangle source, Vector2 position, Color color, float rotation, float scale)
        {
            Texture2D atlas = LocatorPelletHeadAtlas.Texture;
            if (atlas == null || !BeginFlightHeadPrimitive()) return false;
            if (headQuadCount == HeadQuadLimit) FlushFlightBatch();
            if (headVertices.Length < (headQuadCount + 1) * 4)
            {
                int quads = Math.Min(HeadQuadLimit, Math.Max(1024, headVertices.Length / 2));
                Array.Resize(ref headVertices, quads * 4);
                headIndices = new short[quads * 6];
                for (int quad = 0; quad < quads; quad++)
                {
                    int vertex = quad * 4, index = quad * 6;
                    headIndices[index] = (short)vertex; headIndices[index + 1] = (short)(vertex + 1);
                    headIndices[index + 2] = (short)(vertex + 2); headIndices[index + 3] = (short)(vertex + 3);
                    headIndices[index + 4] = (short)(vertex + 2); headIndices[index + 5] = (short)(vertex + 1);
                }
            }
            float sin = (float)Math.Sin(rotation), cos = (float)Math.Cos(rotation);
            float inverseWidth = 1f / atlas.Width, inverseHeight = 1f / atlas.Height;
            int first = headQuadCount * 4;
            for (int corner = 0; corner < 4; corner++)
            {
                int u = corner & 1, v = corner >> 1;
                float x = (u * source.Width - LocatorPelletHeadAtlas.Origin.X) * scale;
                float y = (v * source.Height - LocatorPelletHeadAtlas.Origin.Y) * scale;
                headVertices[first + corner] = new VertexPositionColorTexture(
                    new Vector3(cos * x - sin * y + position.X, sin * x + cos * y + position.Y, 0f), color,
                    new Vector2((source.X + u * source.Width) * inverseWidth, (source.Y + v * source.Height) * inverseHeight));
            }
            headQuadCount++;
            return true;
        }

        private static bool BeginFlightHeadPrimitive()
        {
            if (!captureFlightHead) return false;
            SpriteBatch batch = Main.spriteBatch;
            if (batch == null || !ReferenceEquals(batch, checkedHeadBatch) || checkedHeadEpoch != flightBatchEpoch)
            {
                if (!CanBatchFlight(batch))
                {
                    FlushFlightBatch();
                    checkedHeadBatch = null;
                    return false;
                }
                checkedHeadBatch = batch;
                checkedHeadEpoch = flightBatchEpoch;
                checkedHeadTransform = FlightBatchState.Transform(batch);
            }
            else if (checkedHeadTransform != Main.GameViewMatrix.TransformationMatrix)
            {
                FlushFlightBatch();
                checkedHeadBatch = null;
                return false;
            }
            PrepareFlightBatch(batch);
            return true;
        }

        private static void FlushFlightBatch()
        {
            if (flightIndexCount == 0 && headQuadCount == 0 && gpuIndexCount == 0) return;
            using var submission = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailSubmit);
            LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorFlightBatches);
            GraphicsDevice device = flightSpriteBatch.GraphicsDevice;
            BlendState blend = device.BlendState;
            DepthStencilState depth = device.DepthStencilState;
            RasterizerState rasterizer = device.RasterizerState;
            try
            {
                effect ??= new BasicEffect(device) { VertexColorEnabled = true };
                device.BlendState = BlendState.AlphaBlend;
                device.DepthStencilState = DepthStencilState.None;
                device.RasterizerState = RasterizerState.CullNone;
                effect.World = flightTransform;
                effect.Projection = Matrix.CreateOrthographicOffCenter(0, device.Viewport.Width, device.Viewport.Height, 0, 0, 1);
                if (flightIndexCount > 0)
                    foreach (EffectPass pass in effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, flightVertices, 0,
                            flightVertexCount, flightIndices, 0, flightIndexCount / 3);
                    }
                DrawGpuTails(device, effect.Projection);
                Texture2D atlas = headQuadCount > 0 ? LocatorPelletHeadAtlas.Texture : null;
                if (atlas != null)
                {
                    SamplerState sampler = device.SamplerStates[0];
                    Texture texture = device.Textures[0];
                    try
                    {
                        headEffect ??= new BasicEffect(device) { VertexColorEnabled = true, TextureEnabled = true };
                        headEffect.Texture = atlas;
                        headEffect.World = flightTransform;
                        headEffect.Projection = effect.Projection;
                        foreach (EffectPass pass in headEffect.CurrentTechnique.Passes)
                        {
                            pass.Apply();
                            device.SamplerStates[0] = SamplerState.LinearClamp;
                            device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, headVertices, 0,
                                headQuadCount * 4, headIndices, 0, headQuadCount * 2);
                        }
                    }
                    finally
                    {
                        device.SamplerStates[0] = sampler;
                        device.Textures[0] = texture;
                    }
                }
            }
            finally
            {
                device.BlendState = blend;
                device.DepthStencilState = depth;
                device.RasterizerState = rasterizer;
                flightVertexCount = flightIndexCount = headQuadCount = 0;
                gpuVertexCount = gpuIndexCount = 0;
            }
        }
    }
}
