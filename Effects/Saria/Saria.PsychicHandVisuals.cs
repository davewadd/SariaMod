using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private float psychicHandOpacity;
        private int psychicHandAge;
        private bool psychicHandDetached;
        private float psychicHandScale = 1f;
        private Vector2 psychicHandReleaseCenter;
        private Vector2 psychicHandReleaseVelocity;
        private int psychicHandFlightAge;
        private const int PsychicHandGlideTicks = 12;
        private Vector2 psychicHandOffset;
        private Vector2 psychicHandPreviousCenter, psychicHandTrailMotion;

        internal void UpdatePsychicHandVisual()
        {
            if (Main.dedServ) return;
            bool casting = Transform == 0 && Projectile.ai[0] == 2
                && Projectile.frame >= 50 && Projectile.frame <= 56
                && !Sleep && !Cursed && Eating <= 0 && IsCharging <= 0 && ChannelState <= 0;
            bool wasDetached = psychicHandDetached;
            // Keep the outgoing motion at release, then ease it to rest in world
            // space without following Saria or extending the cast/fade timer.
            if (casting && SariaAttackMarkedSpot.TryGetMarkedSpotPosition(Projectile,
                Math.Min(Projectile.frame, 52), out Vector2 hand))
            {
                if (psychicHandOpacity <= 0f)
                {
                    psychicHandAge = 0;
                    psychicHandDetached = false;
                    wasDetached = false;
                    psychicHandFlightAge = 0;
                    psychicHandReleaseVelocity = Vector2.Zero;
                }
                if (!psychicHandDetached)
                {
                    float travel = Math.Min(24f, psychicHandAge * 2.4f);
                    hand += new Vector2((4f + travel) * Projectile.spriteDirection * Projectile.scale, 0f).RotatedBy(Projectile.rotation);
                    psychicHandScale = Projectile.scale;
                    Vector2 outgoing = new Vector2(2.4f * Projectile.spriteDirection * psychicHandScale, 0f).RotatedBy(Projectile.rotation);
                    Vector2 movement = hand - psychicHandPreviousCenter;
                    psychicHandReleaseVelocity = psychicHandAge > 0 && movement.LengthSquared() <= 64f * psychicHandScale * psychicHandScale
                        ? movement : outgoing;
                    psychicHandOffset = (hand - Projectile.Center - new Vector2(0f, Projectile.gfxOffY))
                        .RotatedBy(-Projectile.rotation) / Math.Max(0.001f, Projectile.scale);
                    psychicHandReleaseCenter = hand;
                    if (travel >= 24f) psychicHandDetached = true;
                }
                psychicHandOpacity = Math.Min(1f, psychicHandOpacity + 1f / 6f);
            }
            else
            {
                psychicHandDetached = true;
                psychicHandOpacity = Math.Max(0f, psychicHandOpacity - 1f / 12f);
            }
            if (psychicHandOpacity > 0f)
            {
                if (psychicHandDetached && wasDetached && psychicHandFlightAge < PsychicHandGlideTicks)
                {
                    float glide = 1f - PsychicVisuals.Smooth((psychicHandFlightAge + 0.5f) / PsychicHandGlideTicks);
                    psychicHandReleaseCenter += psychicHandReleaseVelocity * glide;
                    psychicHandFlightAge++;
                }
                Vector2 center = PsychicHandCenter;
                psychicHandTrailMotion = psychicHandAge == 0 ? Vector2.Zero
                    : PsychicVisuals.ShortTrailMotion(psychicHandTrailMotion, center - psychicHandPreviousCenter, psychicHandScale);
                psychicHandPreviousCenter = center;
                psychicHandAge++;
            }
        }

        internal Vector2 PsychicHandCenter => psychicHandDetached ? psychicHandReleaseCenter
            : Projectile.Center + new Vector2(0f, Projectile.gfxOffY)
                + (psychicHandOffset * Projectile.scale).RotatedBy(Projectile.rotation);

    }
}
