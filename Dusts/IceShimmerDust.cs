using Microsoft.Xna.Framework;
using System;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Dusts
{
    /// <summary>
    /// A stationary, four-frame ice glint that grows into view and fades when
    /// its animation reaches the loop boundary.
    /// </summary>
    public class IceShimmerDust : ModDust
    {
        private const int FrameWidth = 18;
        private const int FrameHeight = 20;
        private const int FrameCount = 4;
        private const int FrameDuration = 3;
        private const int GrowthTicks = 6;
        // Keep the same animation phases, but let the final shimmer linger a
        // few extra frames after the loop boundary.
        private const int FadeOutTicks = 12;
        private const int AnimationCycleTicks = FrameCount * FrameDuration;
        private const float GrowthScale = 1.2f;
        private const float FadeOutScale = 0.78f;

        public override void OnSpawn(Dust dust)
        {
            dust.noGravity = true;
            dust.noLight = true;
            dust.frame = new Rectangle(0, 0, FrameWidth, FrameHeight);
            float baseScale = Math.Max(0.1f, dust.scale);
            // A negative fadeIn value is a local marker for the optional
            // edge shimmer layer. IceBurst sets it after spawning so the
            // marker is independent of NewDustPerfect's initialization order.
            dust.fadeIn = baseScale;
            // This custom dust uses alpha as its local age counter. GetAlpha
            // converts the age into the actual rendered opacity.
            dust.alpha = 0;
        }

        public override bool Update(Dust dust)
        {
            bool shouldDrift = dust.fadeIn < 0f;
            if (shouldDrift)
            {
                dust.position += dust.velocity;
                dust.velocity *= 0.98f;
            }
            else
            {
                dust.velocity = Vector2.Zero;
            }

            int age = dust.alpha;
            dust.alpha = age + 1;
            int frameIndex = (age / FrameDuration) % FrameCount;
            dust.frame = new Rectangle(
                0,
                frameIndex * FrameHeight,
                FrameWidth,
                FrameHeight);

            float baseScale = Math.Abs(dust.fadeIn);
            float scaleFactor;
            float opacity;

            if (age < GrowthTicks)
            {
                float progress = age / (float)Math.Max(1, GrowthTicks - 1);
                scaleFactor = MathHelper.Lerp(1f, GrowthScale, progress);
                opacity = progress;
            }
            else if (age < AnimationCycleTicks)
            {
                scaleFactor = GrowthScale;
                opacity = 1f;
            }
            else
            {
                float progress = MathHelper.Clamp(
                    (age - AnimationCycleTicks) / (float)FadeOutTicks,
                    0f,
                    1f);
                scaleFactor = MathHelper.Lerp(GrowthScale, FadeOutScale, progress);
                opacity = 1f - progress;

                if (age >= AnimationCycleTicks + FadeOutTicks)
                {
                    dust.active = false;
                    return false;
                }
            }

            dust.scale = baseScale * scaleFactor;
            float light = 0.14f * opacity;
            Lighting.AddLight(dust.position, light * 0.65f, light * 0.85f, light * 1.2f);
            return false;
        }

        public override Color? GetAlpha(Dust dust, Color lightColor)
        {
            int age = dust.alpha;
            float opacity;
            if (age < GrowthTicks)
            {
                opacity = age / (float)Math.Max(1, GrowthTicks - 1);
            }
            else if (age < AnimationCycleTicks)
            {
                opacity = 1f;
            }
            else
            {
                opacity = 1f - MathHelper.Clamp(
                    (age - AnimationCycleTicks) / (float)FadeOutTicks,
                    0f,
                    1f);
            }

            return new Color(190, 230, 255, 255) * opacity;
        }
    }
}
