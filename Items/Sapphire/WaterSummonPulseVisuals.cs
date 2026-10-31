using System;
using Microsoft.Xna.Framework;

namespace SariaMod.Items.Sapphire
{
    internal static class WaterSummonPulseVisuals
    {
        internal const float NormalSpeed = 23f;
        internal const float CloudSpeed = 44f;
        internal const float NormalScale = 3.1f;
        internal const float CloudScale = 5.1f;
        internal const float DustDamping = 0.92f;
        internal const int GrowthTicks = 64;
        internal static readonly float NormalRadius = GetMaximumRadius(NormalSpeed, NormalScale);
        internal static readonly float SmallChargeRadius = GetMaximumRadius(7f, 2.7f);

        internal static float FieldVisualRadius(float radius) => radius + Math.Min(2f, radius * 0.05f);

        internal static float FieldSurfaceRadius(float radius, float angle, ulong tick)
        {
            // Match the field shader's undisturbed surface for the charging preview.
            float time = (float)(tick / 60.0);
            float waveCount = Math.Max(4f, MathF.Floor(MathHelper.TwoPi * radius / 72f));
            float offset = MathF.Sin(angle * waveCount - time * 2.7f) * 1.6f
                + MathF.Sin(angle * (waveCount + 7f) + time * 3.9f) * 0.8f;
            offset *= MathHelper.Clamp(radius / 40f, 0f, 1f);
            return Math.Max(0f, radius - Math.Min(5f, radius * 0.12f) + offset);
        }

        private static float GetMaximumRadius(float speed, float scale)
        {
            // Native no-gravity dust moves before damping and loses 0.05 scale per tick.
            // Include the largest spawn variation and the rotated eight-pixel sprite.
            float distance = 0f, extent = 0f;
            for (float size = scale * 1.2f; size >= 0.1f; size -= 0.05f)
            {
                distance += speed;
                speed *= DustDamping;
                extent = Math.Max(extent, distance + (size - 0.05f) * (float)Math.Sqrt(32f));
            }
            // Reserve room for the animated edge's inward displacement and feather.
            return (float)Math.Ceiling((extent + 10f) / 4f) * 4f;
        }

        internal static float GrowthProgress(int age)
        {
            age = Math.Clamp(age, 0, GrowthTicks);
            return (1f - (float)Math.Pow(DustDamping, age))
                / (1f - (float)Math.Pow(DustDamping, GrowthTicks));
        }
    }
}
