using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private bool _linkCableManual;
        private Vector2 _linkCableLastInput;
        private Vector2 _linkCableLastVelocity;
        private bool _linkCableChargeMovementReady;
        private bool _linkCableWakeRequested;
        private bool OwnerDrivenMovement => Follow || _linkCableFollow || _linkCableManual || FreeRoaming;

        private void UpdateLinkCableManualControl(FairyPlayer owner, bool isOwnerAuthority)
        {
            // Link Cable control belongs to the owner's real Saria, never a test Saria.
            if (!isOwnerAuthority || IsTestSaria)
                return;

            UpdateLinkCableWakeSequence();

            if (_linkCableManual && owner.LinkCable && owner.Player.active && !owner.Player.dead
                && owner.Player.HeldItem.type != ModContent.ItemType<HealBall>())
            {
                // Hand manual control back to the existing marker/hold behavior
                // at her navigation reference, without keeping flight momentum.
                owner.LinkCableTarget = SariaNavRef;
                Projectile.velocity = Vector2.Zero;
            }

            bool active = !IsTrainingObservation && !Cursed && owner.Player.active && !owner.Player.dead && owner.LinkCableControlActive;
            bool takingOver = active && owner.LinkCableMovementInputActive;
            bool manual = active && (takingOver || owner.LinkCableTarget == Vector2.Zero);
            bool changed = manual != _linkCableManual;
            if (takingOver)
            {
                if (Sleep || IsPlayerAsleep)
                    RequestLinkCableWake();
                else
                    MoveTimer = 0;
                if (Sneezing && !Sleep && !IsPlayerAsleep && Eating <= 0)
                    IdleAnimator.Interrupt(this);
            }
            if (manual && (changed || takingOver))
            {
                // Drop the entire order, including any recovery teleport it
                // scheduled. Releasing movement must never revive that route.
                owner.LinkCableTarget = Vector2.Zero;
                _linkCableFollow = false;
                _followMarkedPosition = Vector2.Zero;
                _followMarkedNumber = -1;
                _followPath.Clear();
                _followPathIndex = 0;
                _followPathTimer = 0;
                _followPathLastGoal = Vector2.Zero;
                _followTrailDots.Clear();
                _followTrailDistAccum = 0f;
                _followTrailNextNumber = 1;
                _pathTeleportTimer = 0;
                _pathTeleportTarget = Vector2.Zero;
                _idleTeleportTimer = 0;
                _idleTeleportTarget = Vector2.Zero;
                _inWallTeleportTimer = 0;
                _inWallEscapeTarget = Vector2.Zero;
                _inWallStuckTimer = 0;
                _cursedSeparated = false;
                _followSight = false;
                _wallPausedLeft = false;
                _wallPausedRight = false;
                if (changed)
                    Projectile.netUpdate = true;
            }

            _linkCableManual = manual;
            if (changed)
            {
                ResetLinkCableWaterSurface();
                ResetWaterDash();
            }
            if (manual && changed && CanMove > 0 && !IsLinkCableMovementStateBlocked())
            {
                Vector2 before = Projectile.position;
                Projectile.position = RecoverLinkCableWallOverlap(before, Projectile.width, Projectile.spriteDirection);
            }
            if (!manual && !FreeRoaming)
            {
                ResetLinkCableJump();
                _linkCableChargeMovementReady = false;
            }
            if (changed)
            {
                Projectile.netUpdate = true;
            }
        }

        private void UpdateLinkCableFollowTarget(FairyPlayer controls, bool authority)
        {
            // LinkCable follow: active when cable is on, Saria is not cursed, and a marker is placed.
            // Owner-only computation; synced to all clients via SendExtraAI so they enter the correct movement branch.
            if (Main.myPlayer == Projectile.owner)
            {
                bool prevLinkCableFollow = _linkCableFollow;
                _linkCableFollow = !IsTrainingObservation && !IsTestSaria && !_linkCableManual && controls.LinkCable && !Cursed && !IsWounded
                    && controls.LinkCableTarget != Vector2.Zero;
                if (_linkCableFollow != prevLinkCableFollow)
                    Projectile.netUpdate = true;
                if (_linkCableFollow)
                {
                    // Inject the cable marker directly as the marked position.
                    Vector2 prevMarked = _followMarkedPosition;
                    _followMarkedPosition = controls.LinkCableTarget;
                    _followMarkedNumber   = int.MaxValue - 1; // distinct sentinel; not a trail dot
                    if (Vector2.DistanceSquared(prevMarked, _followMarkedPosition) > (8f * 8f))
                        Projectile.netUpdate = true;
                }
                else if (!Follow && _followMarkedPosition != Vector2.Zero && _followMarkedNumber == int.MaxValue - 1)
                {
                    // Cable was just turned off — clear the injected marker.
                    _followMarkedPosition = Vector2.Zero;
                    _followMarkedNumber   = -1;
                    Projectile.netUpdate  = true;
                }
            }
        }

        private void ApplyLinkCableManualMovement(Player owner, FairyPlayer controls, bool isOwnerAuthority)
        {
            if (SubWorlds.TrainingDimensionTravel.InTraining && SubWorlds.TrainingDimensionSession.FreezeMovement && isOwnerAuthority)
            {
                Projectile.velocity = Vector2.Zero;
                return;
            }
            if (IsWounded && !_waterSurfaceHeld && !IsSwimmingDepth(Projectile.position))
            {
                // Badly wounded she can only walk, whoever steers her. Only out of water she still gets by herself.
                if (isOwnerAuthority) _linkCableGravity = true;
                ApplyControlledMovement(owner, controls, isOwnerAuthority, new Vector2(controls.LinkCableMovementInput.X, Math.Max(0f, controls.LinkCableMovementInput.Y)),
                    false, false, false, Math.Max(1f, controls.GetLinkCableRunStats().Speed * SariaRoamNature.Wounded.Speed));
                return;
            }
            ApplyControlledMovement(owner, controls, isOwnerAuthority, controls.LinkCableMovementInput,
                controls.LinkCableJumpHeld, controls.LinkCableJumpPressed, controls.LinkCableUpHeld);
        }

        private void ApplyControlledMovement(Player owner, FairyPlayer controls, bool isOwnerAuthority,
            Vector2 input, bool jumpHeld, bool jumpPressed, bool upHeld, float followSpeed = 0f)
        {
            if (!isOwnerAuthority)
                return;

            Vector2 rawInput = input;
            bool rawUp = upHeld;
            // In free roam a blocked state only lets go of the keys, so she still lands from a jump.
            bool movementBlocked = !FreeRoaming && (CanMove <= 0 || IsLinkCableMovementStateBlocked());
            if (movementBlocked)
            {
                ResetWaterDash();
                waterDashPreviousInput = WaterDashInput(rawInput);
                CanMove = 0;
                Projectile.velocity = Vector2.Zero;
                _linkCableJumpHoldRemaining = 0;
            }
            else
            {
                if (_linkCableManual)
                    PrepareWaterDashLaunch(ref input, ref upHeld, jumpPressed && !_linkCableJumpWasHeld);
                if (_linkCableManual)
                    PrepareWaterShoreExit(ref input, ref upHeld);
                if (MovesByKeys)
                    PrepareLinkCableWaterSurface(ref input, jumpPressed && !_linkCableJumpWasHeld, ref upHeld);
                Vector2? waterDashVelocity = _linkCableManual
                    ? PrepareWaterDash(input, jumpPressed && !_linkCableJumpWasHeld) : null;
                var run = controls.GetLinkCableRunStats();
                float runSpeed = followSpeed > 0f ? followSpeed : run.Speed;
                float accessorySpeed = followSpeed > 0f ? followSpeed : run.AccessorySpeed;
                // Both directions held: keep the first one at the edge of her walking animation.
                bool opposingKeyWalk = _linkCableManual && followSpeed <= 0f && controls.OpposingKeyWalking;
                if (opposingKeyWalk)
                {
                    runSpeed = Math.Min(runSpeed, FairyPlayer.OpposingKeyWalkSpeed);
                    accessorySpeed = Math.Min(accessorySpeed, FairyPlayer.OpposingKeyWalkSpeed);
                }
                Projectile.velocity.X = SariaLinkCableMotion.RunVelocity(
                    Projectile.velocity.X, (int)input.X, runSpeed,
                    accessorySpeed, run.Acceleration, run.Slowdown,
                    owner.wingsLogic > 0);
                if (opposingKeyWalk)
                    Projectile.velocity.X = Math.Clamp(Projectile.velocity.X,
                        -FairyPlayer.OpposingKeyWalkSpeed, FairyPlayer.OpposingKeyWalkSpeed);
                UpdateControlledVerticalMovement(owner, controls, input, jumpHeld, jumpPressed, upHeld);
                if (waterDashVelocity.HasValue) Projectile.velocity = waterDashVelocity.Value;
                if (input.X != 0f)
                    ApplyLinkCableInputFacing((int)input.X);
                if (followSpeed > 0f && !_linkCableGravity)
                {
                    float flightSpeed = Math.Max(4.5f, followSpeed);
                    Projectile.velocity.Y = Math.Clamp(Projectile.velocity.Y, -flightSpeed, flightSpeed);
                }

                Vector2 previousPosition = Projectile.position;
                Vector2 position = previousPosition;
                Vector2 velocity = Projectile.velocity;
                if (_linkCableManual) LimitWaterShoreExit(ref velocity);
                bool waterStop = MovesByKeys && LimitLinkCableWaterSurface(position, ref velocity, out _waterSurfaceCandidateY, rawInput.Y > 0f);
                SariaLinkCableMotion.MoveWithCollision(ref position, ref velocity,
                    Projectile.width, input.Y > 0f, Projectile.spriteDirection);
                if (MovesByKeys && (!waterStop || Math.Abs(position.Y - _waterSurfaceCandidateY) > 0.1f))
                    waterStop = CatchWaterSurfaceAfterCollision(previousPosition, ref position, ref velocity, rawInput.Y > 0f);
                if (Projectile.velocity.Y < 0f && velocity.Y >= 0f)
                    _linkCableJumpHoldRemaining = 0;
                Projectile.position = position;
                Projectile.velocity = velocity;
                if (MovesByKeys) FinishLinkCableWaterSurface(waterStop);
                if (_linkCableManual) FinishWaterDash(previousPosition, jumpHeld);
            }

            _waterSurfaceDownHeld = rawInput.Y > 0f;
            _waterSurfaceUpHeld = rawUp;
            _waterShorePreviousInput = (int)rawInput.X;

            // Keep the existing owner -> server -> observer projectile channel.
            // Transitions/stops send immediately; sustained motion uses the same
            // two-tick cadence as the existing Link Cable path movement.
            if (input != _linkCableLastInput
                || jumpHeld != _linkCableJumpWasHeld
                || (Projectile.velocity == Vector2.Zero && _linkCableLastVelocity != Vector2.Zero)
                || (Projectile.velocity != Vector2.Zero && Main.GameUpdateCount % 2 == 0))
                Projectile.netUpdate = true;
            _linkCableLastInput = input;
            _linkCableLastVelocity = Projectile.velocity;
            _linkCableJumpWasHeld = jumpHeld;
        }

        private bool IsLinkCableMovementStateBlocked() =>
            Cursed || Sleep || IsPlayerAsleep || Eating > 0 || Sneezing
            || IsLinkCableChargeMovementBlocked();

        private void RequestLinkCableWake()
        {
            if (_linkCableWakeRequested)
                return;
            _linkCableWakeRequested = true;
            // Keep Sleep true until the normal frame-36 completion clears it.
            // Lowering MoveTimer releases the existing frames 22-25 sleep loop,
            // including its frame-26 notice, without skipping the wake animation.
            Sleep = true;
            IsPlayerAsleep = false;
            SleepHeal = 0;
            MoveTimer = 1;
            Projectile.velocity = Vector2.Zero;
            IdleAnimator.Deactivate();
            Projectile.netUpdate = true;
        }

        private void UpdateLinkCableWakeSequence()
        {
            if (!_linkCableWakeRequested)
                return;
            if (Sleep)
            {
                // A released key or item switch must not put the animation back
                // into its sleep loop before the normal completion frame.
                MoveTimer = 1;
                IsPlayerAsleep = false;
            }
            else
            {
                _linkCableWakeRequested = false;
                MoveTimer = 0;
                Projectile.netUpdate = true;
            }
        }

        private bool IsLinkCableChargeMovementBlocked()
        {
            if (ChannelState <= 0 || IsCharging <= 0)
                _linkCableChargeMovementReady = false;
            else if (Projectile.frame > 8)
                _linkCableChargeMovementReady = true;

            // Preserve the initial charge pause, but do not replay it whenever
            // braking/reversing returns the existing animation to idle frame 8.
            // This is owner-local movement state, not an animation or net change.
            return ChannelState > 0 && !_linkCableChargeMovementReady;
        }

        private void ApplyLinkCableInputFacing(int direction)
        {
            // This is also called by the late AI facing override. Recheck the
            // current state so a newly started protected animation cannot turn.
            if (CanMove <= 0 || IsKeyMovementBlocked())
                return;
            direction = direction < 0 ? -1 : 1;
            // Brake first. A brief opposite tap must not leave her walking
            // backward after release; turn as horizontal motion actually reverses.
            if (Projectile.velocity.X * direction < -0.05f) return;
            if (HoldsRoamFacing(direction)) return;
            AttackFacingLockTimer = 0;
            UniversalDirectionFlipCooldownTimer = 0;
            if (Projectile.spriteDirection != direction)
            {
                Projectile.spriteDirection = direction;
                directionToSync = direction;
                Projectile.netUpdate = true;
            }
        }
    }

    internal static partial class SariaLinkCableMotion
    {
        internal static bool HasStepDownSupport(Vector2 spritePosition, int spriteWidth, int direction)
        {
            Rectangle body = Saria.GetDetectorBodyRect(Vector2.Zero, spriteWidth, direction);
            bool previousUp = Collision.up;
            bool previousDown = Collision.down;
            bool previousStair = Collision.stair;
            bool previousStairFall = Collision.stairFall;
            bool previousSloping = Collision.sloping;
            try
            {
                // A one-tile step needs only Down while hovering. Reserve the
                // jump that starts gravity for an actual drop below that step.
                float fall = GetPassageClearance(spritePosition + body.TopLeft(),
                    16.1f, body.Width, body.Height, false);
                return fall >= -0.1f && fall < 16.09f;
            }
            finally
            {
                Collision.up = previousUp;
                Collision.down = previousDown;
                Collision.stair = previousStair;
                Collision.stairFall = previousStairFall;
                Collision.sloping = previousSloping;
            }
        }

        private static Vector2 CollideWithBodyTiles(Vector2 position, Vector2 velocity,
            int width, int height, bool fallThrough)
        {
            // Retain native one-way surfaces, including standable furniture
            // sprites. Terraria ignores them from the sides/below and respects
            // Down, without treating decorative furniture as a solid wall.
            return Collision.TileCollision(position, velocity,
                width, height, fallThrough, fallThrough);
        }

        // Terraria.Player.HorizontalMovement's ordinary running branch, including
        // reversal braking and the slower accessory-speed acceleration stage.
        // Saria can reach the owner's running speed in free flight as well.
        internal static float RunVelocity(float velocity, int input, float runSpeed,
            float accessorySpeed, float acceleration, float slowdown, bool wings)
        {
            if (input == 0)
                return SlowDown(velocity, slowdown);

            float along = velocity * input;
            if (along < runSpeed)
            {
                if (along < -slowdown)
                    along += slowdown;
                along += acceleration;
            }
            else if (along < accessorySpeed)
            {
                along += acceleration * 0.2f;
                if (wings)
                    along += acceleration * 0.2f;
            }
            else
            {
                along = SlowDown(along, slowdown);
            }
            return along * input;
        }

        internal static float FlightVelocity(float velocity, int input, float upwardSpeed,
            float downwardSpeed, float acceleration, float slowdown)
        {
            if (input == 0)
                return SlowDown(velocity, slowdown);
            float along = velocity * input;
            if (along < -slowdown)
                along += slowdown;
            along += acceleration;
            return Math.Min(along, input > 0 ? downwardSpeed : upwardSpeed) * input;
        }

        private static float SlowDown(float velocity, float slowdown)
        {
            return velocity > slowdown ? velocity - slowdown
                : velocity < -slowdown ? velocity + slowdown : 0f;
        }

        internal static bool IsGrounded(Vector2 spritePosition, int spriteWidth, bool fallThrough,
            int spriteDirection = 1, float velocityX = 0f)
        {
            return Saria.HasLinkCableFootContact(spritePosition, spriteWidth, spriteDirection, fallThrough, velocityX);
        }

        internal static float MoveWithCollision(ref Vector2 spritePosition, ref Vector2 velocity,
            int spriteWidth, bool fallThrough, int spriteDirection = 0)
        {
            // Resolve the same body fit shown by her existing probes. Keep the
            // larger pathfinding footprint exclusively for route planning.
            Rectangle body = Saria.GetDetectorBodyRect(Vector2.Zero, spriteWidth, spriteDirection);
            int width = body.Width;
            int height = body.Height;
            Vector2 offset = body.TopLeft();
            Vector2 position = spritePosition + offset;
            float stepOffset = 0f;
            int steps = Math.Max(1, (int)Math.Ceiling(velocity.Length() / 16f));
            for (int i = 0; i < steps; i++)
            {
                Vector2 previousPosition = position;
                // Native player collision also subdivides speeds above 16 px.
                // Preserve partial horizontal motion at slope/ledge transitions,
                // as Player.DryCollision does. A fully blocked axis stays zero
                // for remaining substeps, so fast motion cannot cross a wall.
                Vector2 step = velocity / steps;
                if (!fallThrough && step.Y >= 0f)
                {
                    // A fraction of a pixel below the surface makes native
                    // TileCollision see the next floor tile as a side wall.
                    // Resolve only this contact tolerance before StepUp, using
                    // the same 0.1 px allowance as native step clearance.
                    const float contactTolerance = 0.1f;
                    Vector2 contactPosition = position - new Vector2(0f, contactTolerance);
                    Vector2 contact = CollideWithBodyTiles(contactPosition,
                        new Vector2(0f, contactTolerance), width, height, false);
                    if (contact.Y >= 0f && contact.Y < contactTolerance)
                        position.Y = contactPosition.Y + contact.Y;
                }
                if (!fallThrough && step.Y >= 0f && step.X != 0f)
                {
                    int stepDirection = Math.Sign(step.X);
                    int leadingTileX = (int)((position.X + step.X + width * 0.5f
                        + (width * 0.5f + 1f) * stepDirection) / 16f);
                    int feetTileY = (int)((position.Y + height - 1f) / 16f);
                    if (WorldGen.InWorld(leadingTileX, feetTileY))
                    {
                        // Player.Update and DryCollision run this before tile
                        // collision. With no gravity, level flight is Y == 0.
                        // The native routine checks ledge height and headroom.
                        float stepSpeed = 0f;
                        float graphicsOffset = 0f;
                        Collision.StepUp(ref position, ref step, width, height,
                            ref stepSpeed, ref graphicsOffset);
                        stepOffset += graphicsOffset;
                    }
                }
                Vector2 allowed = CollideWithBodyTiles(position, step, width, height, fallThrough);
                position += allowed;
                if (allowed.X != step.X) velocity.X = allowed.X * steps;
                if (allowed.Y != step.Y) velocity.Y = 0f;
                Vector4 slope = Collision.SlopeCollision(position, allowed, width, height,
                    0f, fallThrough);
                position = new Vector2(slope.X, slope.Y);
                if (slope.Z != allowed.X) velocity.X = slope.Z * steps;
                if (slope.W != allowed.Y) velocity.Y = slope.W * steps;
                // The conditional head node stays separate from the body fit.
                // A zero direction allows body-only collision comparisons.
                if (spriteDirection != 0)
                {
                    Vector2 constrained = LimitHeadMovement(previousPosition - offset,
                        position - offset, step, spriteWidth, spriteDirection, fallThrough);
                    Vector2 target = position - offset;
                    if (constrained.X != target.X) velocity.X = 0f;
                    if ((constrained.Y - target.Y) * step.Y < 0f) velocity.Y = 0f;
                    position = constrained + offset;
                }
            }

            Vector2 bounded = new Vector2(
                Math.Clamp(position.X, 16f, Math.Max(16f, (Main.maxTilesX - 1) * 16f - width)),
                Math.Clamp(position.Y, 16f, Math.Max(16f, (Main.maxTilesY - 1) * 16f - height)));
            if (bounded.X != position.X) velocity.X = 0f;
            if (bounded.Y != position.Y) velocity.Y = 0f;
            spritePosition = bounded - offset;
            return stepOffset;
        }
    }
}
