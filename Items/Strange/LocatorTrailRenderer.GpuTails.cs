using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // GPU tails (DEBUG aggressive mode). The same tail as WriteTrailVertices (same
    // samples, normals, width, taper, fade and alpha) sent as 2 vertices per sample,
    // the two outer edges, instead of 9 (one per colour band). Effects/LocatorTails.fx
    // rebuilds the 9-band colour profile per pixel from the position across the tail.
    // Falls back to the CPU tail when the compiled effect (Effects/LocatorTails.xnb,
    // built by Tools/Assets/BuildLocatorTails.ps1) is missing, or when another mod's
    // GetAlpha hook changes pellet colours (the shader cannot call it).
    public sealed partial class LocatorTrailRenderer
    {
        private const string TailEffectPath = "SariaMod/Effects/LocatorTails";
        private static Effect tailEffect;
        private static EffectParameter tailTransform;
        private static bool tailEffectChecked;

        // How many identical stacked tails this one stands for (PsychicPelletSwarm.Draw).
        internal static float TailStackWeight = 1f;

        private static VertexPositionColorTexture[] gpuVertices = Array.Empty<VertexPositionColorTexture>();
        private static short[] gpuIndices = Array.Empty<short>();
        private static int gpuVertexCount, gpuIndexCount;
        private static readonly short[] gpuIndexTemplate = CreateGpuIndices();

        // Two triangles per segment between samples i-1 and i (vertices 2i-2..2i+1).
        private static short[] CreateGpuIndices()
        {
            var result = new short[(MaxSamples - 1) * 6];
            int n = 0;
            for (int i = 1; i < MaxSamples; i++)
            {
                short a = (short)((i - 1) * 2), b = (short)(i * 2);
                result[n++] = a; result[n++] = b; result[n++] = (short)(b + 1);
                result[n++] = a; result[n++] = (short)(b + 1); result[n++] = (short)(a + 1);
            }
            return result;
        }

        // Recording 20261031-161859: loading the effect on the first volley's first
        // draw cost about 30 ms, and the buffers grew while volleys were on screen.
        // Both now happen when a world loads (on the main thread, as the load needs).
        public override void OnWorldLoad()
        {
            if (Main.dedServ) return;
            Main.QueueMainThreadAction(() =>
            {
                if (TailEffect == null) return;
                if (gpuVertices.Length < FlightVertexLimit) gpuVertices = new VertexPositionColorTexture[FlightVertexLimit];
                int indexLimit = (FlightVertexLimit / 2 - 1) * 6;
                if (gpuIndices.Length < indexLimit) gpuIndices = new short[indexLimit];
            });
        }

        // Loaded once, on the main thread (first flight draw or world load). The band colours are
        // the CPU tail's own band colours x band strengths, so both stay in step.
        private static Effect TailEffect
        {
            get
            {
                if (tailEffectChecked) return tailEffect;
                tailEffectChecked = true;
                try
                {
                    if (Main.dedServ || !ModContent.HasAsset(TailEffectPath)) return null;
                    Effect loaded = ModContent.Request<Effect>(TailEffectPath, AssetRequestMode.ImmediateLoad).Value;
                    var colors = new Vector4[5];
                    for (int k = 0; k < 5; k++)
                    {
                        // Bands 4..8: the centre band and the four bands on one side.
                        Color color = BandColor(4 + k);
                        float strength = BandStrength(4 + k);
                        colors[k] = new Vector4(color.R / 255f * strength, color.G / 255f * strength,
                            color.B / 255f * strength, 0f);
                    }
                    loaded.Parameters["BandColors"].SetValue(colors);
                    loaded.Parameters["BandEdges"].SetValue(new Vector4(BandOffset(5), BandOffset(6), BandOffset(7), BandOffset(8)));
                    tailTransform = loaded.Parameters["MatrixTransform"];
                    tailEffect = loaded;
                }
                catch (Exception exception)
                {
                    tailEffect = null;
                    global::SariaMod.SariaMod.Instance?.Logger.Warn("LocatorTails effect unavailable, CPU tails kept: " + exception.Message);
                }
                return tailEffect;
            }
        }

        // Writes the tail for the first count samples into the GPU tail buffer.
        // Returns false (nothing written) when the CPU tail must be used instead.
        private static bool TryWriteGpuTail(Projectile projectile, int count)
        {
            if (TailEffect == null) return false;
            TrailProfile profile = GetProfile(count);
            if (NeedsHookedAlpha(projectile, profile)) return false;

            int addedVertices = count * 2, addedIndices = (count - 1) * 6;
            if (gpuVertexCount + addedVertices > FlightVertexLimit) FlushFlightBatch();
            if (gpuVertices.Length < gpuVertexCount + addedVertices)
                Array.Resize(ref gpuVertices, Math.Min(FlightVertexLimit,
                    Math.Max(gpuVertexCount + addedVertices, Math.Max(2048, gpuVertices.Length * 2))));
            if (gpuIndices.Length < gpuIndexCount + addedIndices)
                Array.Resize(ref gpuIndices, Math.Max(gpuIndexCount + addedIndices, Math.Max(6144, gpuIndices.Length * 2)));

            // Same alpha as VertexAlpha's unhooked path: colours scaled by opacity.
            float opacity = projectile.alpha == 0 ? 1f : (255 - projectile.alpha) / 255f;
            float halfWidth = BandOffset(8) * projectile.scale;
            Vector2 shift = new Vector2(-Main.screenPosition.X, projectile.gfxOffY - Main.screenPosition.Y);
            int v = gpuVertexCount;
            float stackWeight = TailStackWeight;
            for (int i = 0; i < count; i++)
            {
                Vector2 tangent = (samples[Math.Min(count - 1, i + 1)] - samples[Math.Max(0, i - 1)])
                    .SafeNormalize(Vector2.UnitX);
                Vector2 edge = new Vector2(-tangent.Y, tangent.X) * (profile.Tapers[i] * halfWidth);
                Vector2 center = samples[i] + shift;
                float layer = profile.Fades[i] * opacity;
                if (stackWeight > 1f) layer = 1f - MathF.Pow(1f - Math.Min(layer, 1f), stackWeight);
                int strength = (int)(layer * 255f + .5f);
                var color = new Color(strength, 0, 0, 0);
                gpuVertices[v++] = new VertexPositionColorTexture(new Vector3(center - edge, 0f), color, new Vector2(-1f, 0f));
                gpuVertices[v++] = new VertexPositionColorTexture(new Vector3(center + edge, 0f), color, new Vector2(1f, 0f));
            }
            short offset = (short)gpuVertexCount;
            for (int i = 0; i < addedIndices; i++)
                gpuIndices[gpuIndexCount + i] = (short)(gpuIndexTemplate[i] + offset);
            gpuVertexCount += addedVertices;
            gpuIndexCount += addedIndices;
            return true;
        }

        // Called from FlushFlightBatch after the CPU tails, before the heads.
        private static void DrawGpuTails(GraphicsDevice device, Matrix projection)
        {
            if (gpuIndexCount == 0 || tailEffect == null) return;
            tailTransform.SetValue(flightTransform * projection);
            foreach (EffectPass pass in tailEffect.CurrentTechnique.Passes)
            {
                pass.Apply();
                device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, gpuVertices, 0,
                    gpuVertexCount, gpuIndices, 0, gpuIndexCount / 3);
            }
        }
    }
}
