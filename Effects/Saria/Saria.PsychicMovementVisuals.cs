using Microsoft.Xna.Framework;
using System;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Netcode.SariaSoundSync;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private const float PsychicFootWaveInset = 9f;
        private const float PsychicFlatWaveLowering = 6f;
        private const uint PsychicSupportWaveFrames = 4;

        private bool wasFallingForPsychicWave;
        private bool wasGroundedForPsychicWave;
        private bool wasHoveringForPsychicWave;
        private uint psychicAnimationFrameStep;
        private uint psychicSupportWaveFrameStep;
        private bool psychicSupportWaveActive;
        private float psychicFeetOpacity = 1f;
        private float psychicFeetRestTint;
        // Blend toward the support rings only while resting above them.
        internal static Color ResolvePsychicFeetColor(Projectile projectile, Color color)
        {
            if (projectile.ModProjectile is not Saria saria) return color;
            if (saria.psychicFeetRestTint <= 0f) return color * saria.psychicFeetOpacity;
            Color tint = Color.Lerp(Color.HotPink, Color.LightPink, 0.35f);
            Color resting = color.MultiplyRGB(Color.Lerp(Color.White, tint, saria.psychicFeetRestTint));
            resting.A = color.A;
            return resting * saria.psychicFeetOpacity;
        }

        private void UpdatePsychicFeetOpacity(bool supportRings)
        {
            bool resting = supportRings && Projectile.velocity.LengthSquared() < 0.01f
                && !(EatingAwareFrame >= 36 && EatingAwareFrame < 40);
            float target = swimmingVisualActive ? 0f : resting ? 0.18f : 1f;
            // Roughly half a second to settle, faster recovery when moving.
            psychicFeetOpacity = MathHelper.Lerp(psychicFeetOpacity, target,
                target > psychicFeetOpacity ? 0.16f : 0.09f);
            if (Math.Abs(psychicFeetOpacity - target) < 0.001f) psychicFeetOpacity = target;
            psychicFeetRestTint = resting ? (1f - psychicFeetOpacity) / 0.82f : 0f;
        }

        private void UpdatePsychicMovementWaves()
        {
            // Read the actual mirrored foot node at the final manual position,
            // using the same contact query as jump reset and head suppression.
            bool groundedNow = _linkCableManual
                ? SariaLinkCableMotion.IsGrounded(Projectile.position, Projectile.width,
                    _linkCableLastInput.Y > 0f, Projectile.spriteDirection, Projectile.velocity.X)
                : _dbgGroundTouching || Collision.SolidCollision(
                    new Vector2(Projectile.position.X, Projectile.position.Y + Projectile.height),
                    Projectile.width, 3, true);
            UpdateSwimmingVisuals(groundedNow);
            UpdateWaterDashVisuals();
            bool fallingNow = IsUsingFallingAnimation();
            bool hoveringNow = !groundedNow
                && Projectile.frame >= 40
                && Projectile.frame < 43;
            bool walkingNow = Projectile.frame >= 36 && Projectile.frame < 40;
            bool idleNow = Projectile.frame <= SariaIdleAnimator.IdleFrameMax
                && !Sleep && !IsPlayerAsleep && Eating <= 0 && ChannelState <= 0;
            bool sneezingNow = Sneezing && !Sleep && !IsPlayerAsleep;
            bool eatingNow = Eating > 0 && !Sleep && !IsPlayerAsleep;
            bool chargingAtRest = ChannelState > 0 && Eating <= 0 && !Sleep && !IsPlayerAsleep
                && Projectile.frame >= 4 && Projectile.frame < 12
                && Math.Abs(Projectile.velocity.X) <= 0.25f
                && Math.Abs(Projectile.velocity.Y) < 1f;
            bool waveSpawned = false;

            // A jump is a distinct event even when an air jump keeps the same
            // flight frames. Emit at the final movement position, once per jump.
            if (_linkCableJumpEffectPending && Main.myPlayer == Projectile.owner)
            {
                _linkCableJumpEffectPending = false;
                SpawnPsychicFootWave(playSound: false);
                PlaySyncedSariaSound(SariaSoundId.Fly, discreteEvent: true);
                waveSpawned = true;
            }

            if (hoveringNow && !swimmingVisualActive && !wasHoveringForPsychicWave
                && !_linkCableJumpFlightEffectPending && !waveSpawned)
            {
                SpawnPsychicFootWave(playSound: false);
                waveSpawned = true;
            }

            if (groundedNow && !wasGroundedForPsychicWave && wasFallingForPsychicWave)
            {
                SpawnPsychicFootWave(playSound: true);
                waveSpawned = true;
            }

            // Count actual advances from the existing animation timer, so the
            // pulse stays in phase with idle/walking and continues through a
            // sneeze, eating, or stationary charge. Ordinary idle takes about
            // one second for four frames; the other stances use the same clock.
            if (!groundedNow && !swimmingVisualActive
                && (idleNow || walkingNow || sneezingNow || eatingNow || chargingAtRest))
            {
                if (!waveSpawned && (!psychicSupportWaveActive
                    || unchecked(psychicAnimationFrameStep - psychicSupportWaveFrameStep) >= PsychicSupportWaveFrames))
                {
                    SpawnPsychicFootWave(playSound: false, flat: true);
                    waveSpawned = true;
                }
                if (waveSpawned)
                    psychicSupportWaveFrameStep = psychicAnimationFrameStep;
                psychicSupportWaveActive = true;
            }
            else
                psychicSupportWaveActive = false;

            UpdatePsychicFeetOpacity(psychicSupportWaveActive);

            wasGroundedForPsychicWave = groundedNow;
            wasFallingForPsychicWave = fallingNow;
            wasHoveringForPsychicWave = hoveringNow;
            if (hoveringNow || groundedNow)
                _linkCableJumpFlightEffectPending = false;
        }

        private bool IsUsingFallingAnimation()
        {
            float horizontalSpeed = Math.Abs(Projectile.velocity.X);
            return (Projectile.velocity.Y > 4f && horizontalSpeed > 0.25f)
                || (Projectile.velocity.Y > 1f && horizontalSpeed < 0.25f);
        }

        private void SpawnPsychicFootWave(bool playSound, bool flat = false)
        {
            if (Main.myPlayer != Projectile.owner)
            {
                return;
            }

            Vector2 footPosition = new Vector2(
                Projectile.Center.X + (flat ? 4f * Projectile.spriteDirection * Projectile.scale : 0f),
                Projectile.position.Y + Projectile.height - PsychicFootWaveInset
                    + (flat ? PsychicFlatWaveLowering : 0f));
            int effectFlags = PsychicJumpPlatformProjectile.DrawAroundProjectileFlag;
            if (flat)
                effectFlags |= PsychicJumpPlatformProjectile.FlatSupportFlag;
            if (playSound)
            {
                effectFlags |= PsychicJumpPlatformProjectile.PlaySoundFlag;
            }

            PsychicJumpPlatformProjectile.SpawnPair(
                Projectile.GetSource_FromThis(),
                footPosition,
                Projectile.owner,
                1f,
                effectFlags);
        }
    }
}
