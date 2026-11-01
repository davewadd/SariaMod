using Microsoft.Xna.Framework;

namespace SariaMod.Items.Ruby
{
    internal static class RovaCoreLayerAnimation
    {
        // Draw at native size, twice the scale of the initial in-game version.
        internal const float SpriteScale = 1f;
        internal const int RingSettleTicks = 150;
        internal const int RingFadeTicks = 60;
        internal const int OuterRingCycleTicks = 150;
        internal const int OuterRingFadeInTicks = 75;
        internal const int OuterRingFadeOutTicks = 75;
        internal const float OuterRingExitGrowth = 0.12f;
        // While the beam fires or cools, the back ring sends its copies out
        // twice as often and they spread farther before fading.
        internal const float ActiveOuterRingExitGrowth = 0.34f;
        internal const float ActiveOuterRingClockRate = 2f;
        internal const int StarBurstStartTicks = RovaCenter.ChargeFire2StartTicks;
        internal const int StarSettleTicks = RovaCenter.ChargeStartupTicks - 12;

        internal readonly struct LayerPose
        {
            internal readonly float Rotation;
            internal readonly float Scale;
            internal readonly float Opacity;

            internal LayerPose(float rotation, float scale, float opacity)
            {
                Rotation = rotation;
                Scale = scale;
                Opacity = opacity;
            }
        }

        internal readonly struct OuterRingTransition
        {
            internal readonly LayerPose Outgoing;
            internal readonly LayerPose Incoming;

            internal OuterRingTransition(LayerPose outgoing, LayerPose incoming)
            {
                Outgoing = outgoing;
                Incoming = incoming;
            }
        }

        internal static LayerPose GetOuterRingBackdrop(LayerPose pose)
            => new LayerPose(pose.Rotation - MathHelper.PiOver4, pose.Scale * 1.3f, pose.Opacity * 0.14f);

        internal static OuterRingTransition GetOuterRingTransition(int age, LayerPose pose)
            => GetGrowingOuterRingTransition(age, pose, OuterRingExitGrowth);

        internal static OuterRingTransition GetGrowingOuterRingTransition(int age, LayerPose pose, float exitGrowth)
        {
            // Keep the first large inward formation intact, then repeat independently of beam charges.
            if (age < RingSettleTicks)
                return new OuterRingTransition(pose, new LayerPose(pose.Rotation, pose.Scale, 0f));

            int elapsed = age - RingSettleTicks;
            int generation = elapsed / OuterRingCycleTicks;
            int phase = elapsed % OuterRingCycleTicks;
            float rotation = pose.Rotation + generation * MathHelper.PiOver4;
            float fadeIn = SmoothStep(MathHelper.Clamp(phase / (float)OuterRingFadeInTicks, 0f, 1f));
            float fadeOut = SmoothStep(MathHelper.Clamp(
                (phase - OuterRingFadeInTicks) / (float)OuterRingFadeOutTicks, 0f, 1f));

            // The replacement is fully present before the old ring begins its small outward exit.
            return new OuterRingTransition(
                new LayerPose(rotation, pose.Scale * (1f + exitGrowth * fadeOut), pose.Opacity * (1f - fadeOut)),
                new LayerPose(rotation + MathHelper.PiOver4, pose.Scale, pose.Opacity * fadeIn));
        }

        internal static LayerPose GetPose(int layer, int age, int chargeTimer, bool charging, bool initialFormation)
        {
            // Radians per tick: each inner layer turns a little faster.
            float rotation = age * (layer >= 3 ? 0.030f + (layer - 3) * 0.006f : 0.006f + layer * 0.004f);
            float scale = 1f;
            float opacity = 1f;

            // The body forms once. Layer 4 repeats its inward entrance for every beam.
            if (charging && layer < 4 && (initialFormation || layer == 3))
            {
                float progress = MathHelper.Clamp(chargeTimer / (float)RingSettleTicks, 0f, 1f);
                float remaining = 1f - progress;
                float inward = remaining * remaining * remaining;
                scale = 1f + 3.2f * inward;
                opacity = MathHelper.Lerp(0.12f, 1f, SmoothStep(progress));
                rotation -= 2.4f * inward;
            }
            else if (charging && layer == 4)
            {
                float progress = MathHelper.Clamp(
                    (chargeTimer - StarBurstStartTicks) / (float)(StarSettleTicks - StarBurstStartTicks),
                    0f,
                    1f);
                float remaining = 1f - progress;
                // Burst slightly past the resting size, then settle before the beam fires.
                scale = progress < 0.65f
                    ? 1.12f * SmoothStep(progress / 0.65f)
                    : MathHelper.Lerp(1.12f, 1f, SmoothStep((progress - 0.65f) / 0.35f));
                opacity = chargeTimer > StarBurstStartTicks ? 1f : 0f;
                // Integrate the extra spin into the angle, so slowing down never snaps backward.
                rotation -= 3.6f * remaining * remaining * remaining;
            }

            if (layer < 2)
                scale *= 1f + 0.025f * (float)System.Math.Sin(age * 0.035f + layer * 1.4f);

            return new LayerPose(rotation, SpriteScale * scale, opacity);
        }

        private static float SmoothStep(float value)
            => value * value * (3f - 2f * value);

        internal static LayerPose ApplyBeamFade(int layer, LayerPose pose, float progress, float beamAlpha, float ringProgress)
        {
            float fade = SmoothStep(MathHelper.Clamp(progress, 0f, 1f));
            if (layer == 3)
                return new LayerPose(pose.Rotation, pose.Scale,
                    pose.Opacity * (1f - SmoothStep(MathHelper.Clamp(ringProgress, 0f, 1f))));
            if (layer == 4)
                return new LayerPose(pose.Rotation, pose.Scale * (1f + 0.8f * fade),
                    pose.Opacity * MathHelper.Clamp(beamAlpha, 0f, 1f));
            return pose;
        }
    }
}
