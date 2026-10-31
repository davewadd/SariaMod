using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.GameContent.Shaders;
using Terraria.Graphics;
using Terraria.Graphics.Effects;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterSummonPulseRipples : ModSystem
    {
        internal static readonly int Lifetime = (int)Math.Ceiling(
            (WaterSummonPulseVisuals.NormalScale * 1.2f - 0.1f) / 0.05f);
        private struct Pulse
        {
            internal Vector2 Center;
            internal int Age;
        }

        private static readonly List<Pulse> pulses = new();
        private static readonly object pulseLock = new();
        private static Pulse[] drawPulses = new Pulse[8];
        private const int RingSegments = 256;
        private static readonly VertexPositionColor[] ringVertices = new VertexPositionColor[RingSegments * 18];
        private static WaterShaderData waterShader;
        private static BasicEffect rippleEffect;
        private static Func<WaterShaderData, Vector2> readDrawOffset;

        public override void Load()
        {
            if (Main.dedServ) return;
            var shader = Expression.Parameter(typeof(WaterShaderData), "shader");
            FieldInfo offset = typeof(WaterShaderData).GetField("_lastDistortionDrawOffset",
                BindingFlags.NonPublic | BindingFlags.Instance);
            readDrawOffset = Expression.Lambda<Func<WaterShaderData, Vector2>>(
                Expression.Field(shader, offset), shader).Compile();
        }

        public override void Unload()
        {
            ClearPulses();
            Main.QueueMainThreadAction(() =>
            {
                if (waterShader != null) waterShader.OnWaveDraw -= DrawWaves;
                waterShader = null;
                rippleEffect?.Dispose();
                rippleEffect = null;
                readDrawOffset = null;
            });
        }

        public override void OnWorldUnload() => ClearPulses();

        private static void ClearPulses()
        {
            int count;
            lock (pulseLock)
            {
                count = pulses.Count;
                pulses.Clear();
            }
            WaterSummonDiagnostics.RecordPulseRippleReset(count);
        }

        private static int CopyDrawPulses()
        {
            lock (pulseLock)
            {
                if (drawPulses.Length < pulses.Count)
                    Array.Resize(ref drawPulses, Math.Max(pulses.Count, drawPulses.Length * 2));
                pulses.CopyTo(drawPulses);
                return pulses.Count;
            }
        }

        internal static void Start(Projectile projectile)
        {
            if (Main.dedServ) return;
            lock (pulseLock)
                pulses.Add(new Pulse { Center = projectile.Center });
            WaterSummonDiagnostics.RecordPulseRipple(projectile, Lifetime);
        }

        internal static void PrepareGraphics()
            => rippleEffect ??= new BasicEffect(Main.instance.GraphicsDevice) { VertexColorEnabled = true };

        public override void PostUpdateEverything()
        {
            if (Main.dedServ) return;
            WaterShaderData current = Filters.Scene["WaterDistortion"]?.GetShader() as WaterShaderData;
            if (!ReferenceEquals(current, waterShader))
            {
                if (waterShader != null) waterShader.OnWaveDraw -= DrawWaves;
                waterShader = current;
                if (waterShader != null) waterShader.OnWaveDraw += DrawWaves;
            }
            lock (pulseLock)
            {
                for (int i = pulses.Count - 1; i >= 0; i--)
                {
                    Pulse pulse = pulses[i];
                    if (++pulse.Age >= Lifetime) pulses.RemoveAt(i);
                    else pulses[i] = pulse;
                }
            }
        }

        internal static Vector2 RadiiAtAge(int age)
        {
            float Travel(float damping) => WaterSummonPulseVisuals.NormalSpeed
                * (1f - MathF.Pow(damping, age)) / (1f - damping);
            // BubbleDust2 uses native dust's extra horizontal drag before no-gravity damping.
            Vector2 distance = new Vector2(Travel(WaterSummonPulseVisuals.DustDamping * 0.99f),
                Travel(WaterSummonPulseVisuals.DustDamping));
            float size = Math.Max(0f, WaterSummonPulseVisuals.NormalScale * 1.2f - age * 0.05f);
            return distance + new Vector2(size * MathF.Sqrt(32f));
        }

        private static float OpacityAtAge(int age)
            => MathHelper.Clamp(age / 3f, 0f, 1f)
                * MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((Lifetime - age) / 20f, 0f, 1f));

        internal static void AppendMasks(List<Vector4> masks)
        {
            lock (pulseLock)
            {
                foreach (Pulse pulse in pulses)
                {
                    float opacity = OpacityAtAge(pulse.Age);
                    if (opacity <= 0f) continue;
                    // On the first attack the water body forms behind the bubbles. Allow the
                    // native wave to remain visible at that moving front while the body catches up.
                    float radius = Math.Min(WaterSummonPulseVisuals.NormalRadius, RadiiAtAge(pulse.Age).Y + 16f);
                    masks.Add(new Vector4(pulse.Center, radius, opacity));
                }
            }
        }

        private static void DrawWaves(TileBatch batch)
        {
            if (readDrawOffset == null) return;
            int count = CopyDrawPulses();
            if (count == 0) return;
            PrepareGraphics();
            // The native processor shifts its previous buffer after this callback. Use its
            // current buffer origin so camera movement cannot pull the wave off the dust ring.
            Vector2 origin = -readDrawOffset(waterShader) / 0.25f
                + (Main.drawToScreen ? Vector2.Zero : new Vector2(Main.offScreenRange));
            // Flush earlier emitters before drawing one continuous, feathered strip.
            // Overlapping circular stamps imprint their individual outlines in the wave buffer.
            batch.End();
            GraphicsDevice device = Main.instance.GraphicsDevice;
            BlendState blend = device.BlendState;
            DepthStencilState depth = device.DepthStencilState;
            RasterizerState rasterizer = device.RasterizerState;
            try
            {
                device.BlendState = BlendState.AlphaBlend;
                device.DepthStencilState = DepthStencilState.None;
                device.RasterizerState = RasterizerState.CullNone;
                rippleEffect.Projection = Matrix.CreateOrthographicOffCenter(0, device.Viewport.Width, device.Viewport.Height, 0, 0, 1);
                for (int i = 0; i < count; i++)
                {
                    Pulse pulse = drawPulses[i];
                    DrawRing(device, pulse.Center - origin, RadiiAtAge(pulse.Age), OpacityAtAge(pulse.Age));
                }
            }
            finally
            {
                device.BlendState = blend;
                device.DepthStencilState = depth;
                device.RasterizerState = rasterizer;
                batch.Begin();
            }
        }

        private static void DrawRing(GraphicsDevice device, Vector2 center, Vector2 radii, float opacity)
        {
            float radius = Math.Max(radii.X, radii.Y);
            if (opacity <= 0f || radius <= 0f) return;
            int segments = Math.Clamp((int)Math.Ceiling(MathHelper.TwoPi * radius / 8f), 24, RingSegments);
            float strength = 0.45f * opacity;
            Color impulse = new Color(0.5f, 0.5f + strength * 0.5f, 0f, 1f) * strength;
            int vertex = 0;
            for (int i = 0; i < segments; i++)
            {
                Vector2 a = (MathHelper.TwoPi * i / segments).ToRotationVector2();
                Vector2 b = (MathHelper.TwoPi * (i + 1) / segments).ToRotationVector2();
                Vector2 normalA = (a / radii).SafeNormalize(a), normalB = (b / radii).SafeNormalize(b);
                for (int band = 0; band < 3; band++)
                {
                    float inner = -6f + band * 4f, outer = inner + 4f;
                    Color innerColor = band == 0 ? Color.Transparent : impulse;
                    Color outerColor = band == 2 ? Color.Transparent : impulse;
                    var innerA = new VertexPositionColor(new Vector3((center + a * radii + normalA * inner) * .25f, 0), innerColor);
                    var innerB = new VertexPositionColor(new Vector3((center + b * radii + normalB * inner) * .25f, 0), innerColor);
                    var outerA = new VertexPositionColor(new Vector3((center + a * radii + normalA * outer) * .25f, 0), outerColor);
                    var outerB = new VertexPositionColor(new Vector3((center + b * radii + normalB * outer) * .25f, 0), outerColor);
                    ringVertices[vertex++] = innerA; ringVertices[vertex++] = outerA; ringVertices[vertex++] = outerB;
                    ringVertices[vertex++] = innerA; ringVertices[vertex++] = outerB; ringVertices[vertex++] = innerB;
                }
            }
            foreach (EffectPass pass in rippleEffect.CurrentTechnique.Passes)
            {
                pass.Apply();
                device.DrawUserPrimitives(PrimitiveType.TriangleList, ringVertices, 0, vertex / 3);
            }
        }
    }
}
