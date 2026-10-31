using Microsoft.Xna.Framework;

namespace SariaMod.Items.Ruby
{
    internal sealed class RovaCoreRibbonMotion
    {
        internal const int EchoDelayTicks = 12;
        internal const int FadeInTicks = 90;
        internal const int FadeOutTicks = 90;
        internal const int HoldTicks = 30;
        internal const float MinimumSpeed = 0.024f;
        internal const float MaximumSpeed = 0.028f;
        private readonly float[] recentAngles = new float[EchoDelayTicks];
        private int nextAngle;
        private int samples;
        private bool currentIsBright;
        private bool incomingIsBright;
        private int transitionAge = -1;
        private int holdTimer;
        private float angularSpeed = MinimumSpeed;
        internal float Rotation { get; private set; }
        internal float EchoRotation { get; private set; }
        internal float Pulse { get; private set; }
        internal float BrightOpacity { get; private set; }
        internal float DarkOpacity { get; private set; } = 1f;
        internal float BrightScale { get; private set; } = 1f;
        internal float DarkScale { get; private set; } = 1f;

        internal void Update(int age, int chargeTimer, bool charging, bool forming,
            bool resting, int cooldown, int precharge)
        {
            bool active = forming ? chargeTimer >= RovaCoreLayerAnimation.RingSettleTicks - 30
                : charging || !resting || precharge > 0;

            if (transitionAge < 0)
            {
                if (holdTimer > 0)
                    holdTimer--;
                else if (active || currentIsBright)
                {
                    incomingIsBright = !currentIsBright;
                    transitionAge = 0;
                }
            }

            if (transitionAge >= 0)
            {
                float fadeIn = Smooth(transitionAge / (float)FadeInTicks);
                float fadeOut = Smooth((transitionAge - FadeInTicks) / (float)FadeOutTicks);
                float exitScale = 1f + RovaCoreLayerAnimation.OuterRingExitGrowth * fadeOut;
                BrightOpacity = incomingIsBright ? fadeIn : 1f - fadeOut;
                DarkOpacity = incomingIsBright ? 1f - fadeOut : fadeIn;
                BrightScale = incomingIsBright ? 1f : exitScale;
                DarkScale = incomingIsBright ? exitScale : 1f;
                Pulse = incomingIsBright ? fadeIn : 1f - fadeIn;
                if (transitionAge++ >= FadeInTicks + FadeOutTicks)
                {
                    currentIsBright = incomingIsBright;
                    transitionAge = -1;
                    holdTimer = HoldTicks;
                }
            }

            // Keep a firm speed floor and ease between speeds without resetting either angle.
            angularSpeed = MathHelper.Lerp(angularSpeed, MathHelper.Lerp(MinimumSpeed, MaximumSpeed, Pulse), 0.06f);
            Rotation += angularSpeed;
            EchoRotation = samples >= EchoDelayTicks ? recentAngles[nextAngle] : 0f;
            recentAngles[nextAngle] = Rotation;
            nextAngle = (nextAngle + 1) % EchoDelayTicks;
            samples++;
        }

        private static float Smooth(float value)
        {
            value = MathHelper.Clamp(value, 0f, 1f);
            return value * value * (3f - 2f * value);
        }
    }
}
