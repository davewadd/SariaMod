using System;
using Microsoft.Xna.Framework;
using SariaMod.Netcode.SariaSoundSync;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        // Terraria's Shield of Cthulhu starts at 14.5 pixels/update and uses a
        // 15-update double-tap window. Only its input feel and speed are reused.
        private const float WaterDashSpeed = 14.5f;
        private const int WaterDashTapWindow = 15;
        private const int WaterDashStartupTicks = 12;
        private const int WaterDashPullbackTicks = 4;
        private const int WaterDashBrakeTicks = 14;
        private const int WaterDashDriftTicks = 20;
        private const float WaterDashDriftSpeed = 1.2f;
        private const byte WaterDashThrust = 8, WaterDashBrake = 16, WaterDashLaunch = 32;
        private int waterDashDirection;
        private int waterDashTapDirection;
        private int waterDashTapTimer;
        private int waterDashCooldown;
        private byte waterDashPreviousInput;
        private bool waterDashBraking;
        private byte waterDashVisual;
        private ushort waterDashSequence;
        private bool waterDashBubbleBurstPending;
        private int waterDashBubbleTimer;
        private int waterDashAge;
        private int waterDashBrakeRemaining;
        private Vector2 waterDashBrakeVelocity;
        private Vector2 waterDashRequestedVelocity;
        private bool waterDashLaunching;
        private bool waterDashLaunchUpReleased;
        private int waterJumpHeldTicks;
        private bool waterJumpExitPending;
        private const int WaterJumpLeapHoldTicks = 6;

        private bool CanWaterDash => _linkCableManual && Transform == 1 && IsSubmergedToShoulders();
        private static Vector2 WaterDashVector(int direction) => direction switch
        {
            1 => -Vector2.UnitX, 2 => Vector2.UnitX, 3 => -Vector2.UnitY, 4 => Vector2.UnitY, _ => Vector2.Zero
        };
        private static byte WaterDashInput(Vector2 input) => (byte)(
            (input.X < 0 ? 1 : input.X > 0 ? 2 : 0) | (input.Y < 0 ? 4 : input.Y > 0 ? 8 : 0));
        private static bool WaterDashHeld(byte input, int direction) => direction > 0 && (input & (1 << (direction - 1))) != 0;

        private void ResetWaterDash()
        {
            StopWaterDash(false);
            waterDashVisual = 0;
            waterDashTapDirection = waterDashTapTimer = waterDashCooldown = 0;
            waterDashPreviousInput = 0;
            waterDashBubbleBurstPending = false;
            waterDashLaunching = false;
            waterDashAge = waterDashBrakeRemaining = 0;
            waterJumpHeldTicks = 0;
            waterJumpExitPending = false;
        }

        private void StopWaterDash(bool brake)
        {
            if (waterDashDirection != 0 || (waterDashVisual & 56) != 0)
                Projectile.netUpdate = true;
            waterDashDirection = 0;
            waterDashBraking = brake;
            if (brake)
            {
                waterDashBrakeVelocity = Projectile.velocity;
                waterDashBrakeRemaining = WaterDashBrakeTicks + WaterDashDriftTicks;
                SetWaterDashVisual(WaterDashBrake, true);
            }
            else waterDashVisual &= 7;
        }

        private void SetWaterDashVisual(byte phase, bool burst)
        {
            waterDashVisual = (byte)((waterDashVisual & 7) | phase);
            if (burst)
            {
                waterDashSequence++;
                waterDashBubbleBurstPending = true;
                waterDashBubbleTimer = 0;
            }
            Projectile.netUpdate = true;
        }

        private void PrepareWaterDashLaunch(ref Vector2 input, ref bool upHeld, bool freshJump)
        {
            if (!waterDashLaunching) return;
            bool landed = Projectile.velocity.Y >= 0f && SariaLinkCableMotion.IsGrounded(
                Projectile.position, Projectile.width, input.Y > 0f, Projectile.spriteDirection, Projectile.velocity.X);
            if (freshJump || landed || Transform != 1 || (waterDashLaunchUpReleased && upHeld))
            {
                waterDashLaunching = false;
                SetWaterDashVisual(0, false);
                return;
            }
            if (!upHeld) waterDashLaunchUpReleased = true;
            // The Up held for the dash must not cancel its new ballistic arc.
            if (input.Y < 0f) input.Y = 0f;
            upHeld = false;
        }

        private Vector2? PrepareWaterDash(Vector2 input, bool freshJump)
        {
            if (waterDashLaunching) return null;
            byte held = WaterDashInput(input);
            byte pressed = (byte)(held & ~waterDashPreviousInput);
            waterDashPreviousInput = held;
            if (waterDashTapTimer > 0) waterDashTapTimer--;
            if (waterDashCooldown > 0) waterDashCooldown--;
            if (!CanWaterDash || freshJump)
            {
                if (freshJump && (waterDashDirection != 0 || waterDashBraking))
                    Projectile.velocity = Vector2.Zero;
                if (waterDashDirection != 0) StopWaterDash(!freshJump);
                if (freshJump && waterDashBraking)
                {
                    waterDashBraking = false;
                    SetWaterDashVisual(0, false);
                }
                waterDashTapDirection = waterDashTapTimer = 0;
            }
            else
            {
                for (int direction = 1; direction <= 4; direction++)
                {
                    if (!WaterDashHeld(pressed, direction)) continue;
                    if (waterDashTapDirection == direction && waterDashTapTimer > 0 && waterDashCooldown == 0)
                    {
                        waterDashDirection = direction;
                        waterDashVisual = (byte)direction;
                        SetWaterDashVisual(WaterDashThrust, true);
                        waterDashAge = 0;
                        waterDashBraking = false;
                        waterDashTapDirection = waterDashTapTimer = 0;
                        waterDashCooldown = 20;
                        Projectile.netUpdate = true;
                        PlaySyncedSariaSound(SariaSoundId.WaterDash, discreteEvent: true);
                        break;
                    }
                    waterDashTapDirection = direction;
                    waterDashTapTimer = WaterDashTapWindow;
                }
                if (waterDashDirection != 0 && !WaterDashHeld(held, waterDashDirection))
                    StopWaterDash(true);
            }
            if (waterDashDirection != 0)
            {
                _linkCableGravity = false;
                _linkCableJumpHoldRemaining = 0;
                // Start immediately with a tiny push back, then ease through
                // zero into thrust. Every part still uses the normal probes.
                int age = waterDashAge++;
                float speed = age < WaterDashPullbackTicks ? -2f : MathHelper.SmoothStep(0f, WaterDashSpeed,
                    Math.Clamp((age - WaterDashPullbackTicks + 1f) / (WaterDashStartupTicks - WaterDashPullbackTicks), 0f, 1f));
                waterDashRequestedVelocity = WaterDashVector(waterDashDirection) * speed;
                return waterDashRequestedVelocity;
            }
            if (!waterDashBraking) return null;
            int elapsed = WaterDashBrakeTicks + WaterDashDriftTicks - --waterDashBrakeRemaining;
            float remaining = Math.Max(0, WaterDashBrakeTicks - elapsed) / (float)WaterDashBrakeTicks;
            Vector2 driftVelocity = waterDashBrakeVelocity * (WaterDashDriftSpeed / WaterDashSpeed);
            // Shed the dash speed first, then let the remaining current carry
            // her forward into rest without a pause or backward recoil.
            Vector2 velocity = Vector2.Lerp(driftVelocity, waterDashBrakeVelocity, remaining * remaining);
            if (elapsed > WaterDashBrakeTicks)
            {
                float drift = (elapsed - WaterDashBrakeTicks) / (float)WaterDashDriftTicks;
                velocity = driftVelocity * (1f - MathHelper.SmoothStep(0f, 1f, drift));
            }
            if (waterDashBrakeRemaining == 0)
            {
                waterDashBraking = false;
                SetWaterDashVisual(0, false);
                velocity = Vector2.Zero;
            }
            waterDashRequestedVelocity = velocity;
            return velocity;
        }

        private void FinishWaterDash(Vector2 previousPosition, bool jumpHeld)
        {
            waterJumpHeldTicks = jumpHeld ? Math.Min(waterJumpHeldTicks + 1, WaterJumpLeapHoldTicks) : 0;
            if (!jumpHeld || !_linkCableGravity || Transform != 1 || Projectile.velocity.Y >= 0f)
                waterJumpExitPending = false;
            bool leftWater = Projectile.position != previousPosition
                && IsWater(SwimmingShoulderPoint(previousPosition)) && !IsSubmergedToShoulders();
            if (leftWater && (_linkCableGravity || waterDashDirection != 0))
                PlaySyncedSariaSound(SariaSoundId.WaterLeap, discreteEvent: true);
            if (leftWater && Transform == 1 && _linkCableGravity && jumpHeld
                && !waterDashLaunching && Projectile.velocity.Y < 0f)
                waterJumpExitPending = true;
            // A jump starting exactly on the surface crosses it in its first
            // update. Wait for an actual hold before granting the extra leap.
            if (waterJumpExitPending && waterJumpHeldTicks >= WaterJumpLeapHoldTicks && !waterDashLaunching)
            {
                waterJumpExitPending = false;
                StartWaterExitLaunch(3);
            }
            if (waterDashLaunching)
            {
                if (IsSwimmingDepth(Projectile.position) && Projectile.velocity.Y >= 0f)
                {
                    waterDashLaunching = false;
                    SetWaterDashVisual(0, false);
                }
                return;
            }
            if (waterDashBraking && Projectile.velocity == Vector2.Zero && waterDashRequestedVelocity != Vector2.Zero)
            {
                waterDashBraking = false;
                SetWaterDashVisual(0, false);
            }
            if (waterDashDirection == 0) return;
            Vector2 direction = WaterDashVector(waterDashDirection);
            bool thrusting = Vector2.Dot(waterDashRequestedVelocity, direction) > 0f;
            // Test the actual traversed liquid boundary, including the curved
            // sides and underside of a water summon field. A removed field or
            // a solid obstruction cannot count as an exit.
            if (thrusting && Vector2.Dot(Projectile.velocity, direction) > 0.1f
                && Vector2.Dot(Projectile.position - previousPosition, direction) > 0.1f
                && leftWater)
            {
                StartWaterExitLaunch(waterDashDirection);
            }
            else if ((_waterSurfaceHeld && waterDashRequestedVelocity.Y != 0f) || (thrusting
                && Vector2.Dot(Projectile.velocity, direction) < Vector2.Dot(waterDashRequestedVelocity, direction) - 0.1f))
                StopWaterDash(false);
            else if (!CanWaterDash)
                StopWaterDash(true);
        }

        private void StartWaterExitLaunch(int direction)
        {
            waterDashDirection = 0;
            waterDashLaunching = true;
            waterDashLaunchUpReleased = false;
            _waterSurfaceHeld = false;
            _linkCableGravity = true;
            _linkCableJumpHoldRemaining = 0;
            Projectile.velocity = WaterDashVector(direction) * 18f;
            waterDashVisual = (byte)direction;
            SetWaterDashVisual(WaterDashLaunch, true);
        }
    }
}
