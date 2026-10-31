using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterSummonFieldOverlap : ModSystem
    {
        internal const int PixelSize = 8;
        private const int Padding = 32;
        private static readonly Dictionary<Projectile, Mask> masks = new();
        private static readonly List<Projectile> expired = new();

        private sealed class Mask : IDisposable
        {
            internal readonly ModProjectile Owner;
            internal readonly int Size;
            internal readonly float[] Coverage;
            internal readonly float[] Scratch;
            internal readonly Color[] Pixels;
            internal Vector2 Origin;
            internal ulong Tick = ulong.MaxValue;
            internal Texture2D Texture;
            internal bool HadOverlap;

            internal Mask(Projectile source, int size)
            {
                Owner = source.ModProjectile;
                Size = size;
                Coverage = new float[size * size];
                Scratch = new float[size * size];
                Pixels = new Color[size * size];
            }

            public void Dispose() => Texture?.Dispose();
        }

        internal static Texture2D GetMask(GraphicsDevice device, Projectile source, float radius, ulong tick, out Vector4 uv)
        {
            // Reserve the grown field's area so formation does not resize the texture every frame.
            float extent = Math.Max(radius, source.ai[1] * WaterBall.HitboxRadius) + Padding;
            int size = (int)Math.Ceiling(extent * 2f / PixelSize) + 2;
            Vector2 origin = new Vector2(MathF.Floor((source.Center.X - extent) / PixelSize),
                MathF.Floor((source.Center.Y - extent) / PixelSize)) * PixelSize;
            if (!masks.TryGetValue(source, out Mask mask) || mask.Owner != source.ModProjectile || mask.Size != size)
            {
                mask?.Dispose();
                masks[source] = mask = new Mask(source, size);
            }
            if (mask.Tick != tick || mask.Origin != origin)
            {
                Array.Clear(mask.Coverage, 0, mask.Coverage.Length);
                WaterBallLiquidSystem.FillVisualOverlap(source, origin, size, mask.Coverage);
                // Three small separable filters merge neighboring cells without visible tile seams.
                for (int pass = 0; pass < 3; pass++)
                {
                    Blur(mask.Coverage, mask.Scratch, size, true);
                    Blur(mask.Scratch, mask.Coverage, size, false);
                }
                bool sameOrigin = mask.Tick != ulong.MaxValue && mask.Origin == origin;
                float blend = sameOrigin ? 1f - MathF.Pow(0.75f, Math.Min(60f, tick - mask.Tick)) : 1f;
                bool visible = false;
                for (int i = 0; i < mask.Pixels.Length; i++)
                {
                    float previous = mask.Pixels[i].R / 255f;
                    float amount = MathHelper.Lerp(previous, mask.Coverage[i], blend);
                    // Avoid a permanent one-byte rim after a liquid cell disappears.
                    if (Math.Abs(amount - mask.Coverage[i]) < 1f / 255f) amount = mask.Coverage[i];
                    byte value = (byte)Math.Clamp((int)Math.Round(amount * 255f), 0, 255);
                    mask.Pixels[i] = new Color(value, value, value, (byte)255);
                    visible |= value != 0;
                }
                if (visible || mask.Texture != null)
                {
                    mask.Texture ??= new Texture2D(device, size, size, false, SurfaceFormat.Color);
                    mask.Texture.SetData(mask.Pixels);
                }
                if (visible != mask.HadOverlap)
                    WaterSummonDiagnostics.RecordLiquidOverlap(source, visible, size);
                mask.HadOverlap = visible;
                mask.Origin = origin;
                mask.Tick = tick;
            }
            float span = size * PixelSize;
            Vector2 minimum = source.Center - new Vector2(radius);
            uv = new Vector4((minimum.X - origin.X) / span, (minimum.Y - origin.Y) / span,
                radius * 2f / span, radius * 2f / span);
            return mask.Texture;
        }

        private static void Blur(float[] input, float[] output, int size, bool horizontal)
        {
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = y * size + x;
                int before = horizontal ? y * size + Math.Max(0, x - 1) : Math.Max(0, y - 1) * size + x;
                int after = horizontal ? y * size + Math.Min(size - 1, x + 1) : Math.Min(size - 1, y + 1) * size + x;
                output[i] = (input[before] + input[i] * 2f + input[after]) * 0.25f;
            }
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ) return;
            expired.Clear();
            foreach (var pair in masks)
                if (!pair.Key.active || pair.Key.ModProjectile != pair.Value.Owner
                    || !ReferenceEquals(Main.projectile[pair.Key.whoAmI], pair.Key)
                    || Main.GameUpdateCount > pair.Value.Tick + 120) expired.Add(pair.Key);
            foreach (Projectile source in expired)
            {
                Mask mask = masks[source];
                masks.Remove(source);
                Main.QueueMainThreadAction(mask.Dispose);
            }
        }

        private static void Clear()
        {
            foreach (Mask mask in masks.Values) Main.QueueMainThreadAction(mask.Dispose);
            masks.Clear();
            expired.Clear();
        }

        public override void OnWorldUnload() => Clear();
        public override void Unload() => Clear();
    }
}
