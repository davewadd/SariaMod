using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Items.zPearls;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// What her owner told her: to follow (Off), to roam around here, or to stand guard on this spot.
    /// With the owner she keeps them company on foot. Players cannot choose that one, her cursed form hunts the same way.
    /// </summary>
    internal enum SariaRoamOrder : byte { Off, WithOwner, OnHerOwn, Guard }

    /// <summary>What she really does, after her condition had its say.</summary>
    internal enum SariaRoamStyle : byte { WithOwner, Nearby, Guard, Hunt }

    // Free roam: Saria moves like a player. Her mind (SariaRoamMind) decides where to go, a planner finds a way her
    // body can take, and her hands press the same keys the Link Cable gives to the player. Everything after the
    // keys is the existing Link Cable movement. Only the owner's game thinks, everyone else sees the result
    // through the same channel as Link Cable movement.
    public partial class Saria
    {
        private SariaRoamOrder roamOrder;
        private SariaRoamMind roamMind;
        private RoamButtons roamKeys;
        private float roamSpeed;
        private int roamInTilesTicks;

        // Where she was told to stay, or was left behind.
        private Vector2 roamHome;
        // Nobody told her to: after a long quiet time she looks around by herself.
        private bool strolls;

        // She does not spin around for a step or two, she takes them backward.
        private const uint RoamTurnTicks = 30;
        private uint roamTurnedAt;

        internal SariaRoamOrder RoamOrder => roamOrder;
        internal bool Strolls => strolls;

        internal SariaRoamNature RoamNature => condition switch
        {
            SariaCondition.CursedForm => SariaRoamNature.CursedForm, SariaCondition.Wounded => SariaRoamNature.Wounded, _ => SariaRoamNature.Healthy,
        };

        internal SariaRoamStyle RoamStyle => InCursedForm ? SariaRoamStyle.Hunt : roamOrder switch
        {
            SariaRoamOrder.WithOwner => SariaRoamStyle.WithOwner, SariaRoamOrder.Guard => SariaRoamStyle.Guard, _ => SariaRoamStyle.Nearby,
        };

        /// <summary>The place she stays around. On a stroll that is wherever her owner is.</summary>
        internal Vector2 RoamHome => strolls && roamOrder == SariaRoamOrder.Off && !IsWounded ? Main.player[Projectile.owner].Center : roamHome;

        /// <summary>She is somewhere on her own business, her owner may be far away.</summary>
        internal bool StaysApart => FreeRoaming && RoamStyle is SariaRoamStyle.Nearby or SariaRoamStyle.Guard;

        /// <summary>On guard, or left behind wounded, she does not wait for the Heal Ball to defend herself.</summary>
        internal bool AttacksOnHerOwn => FreeRoaming && !InCursedForm && (roamOrder == SariaRoamOrder.Guard || IsWounded);

        /// <summary>What counts as near is measured from her, not from her owner.</summary>
        private bool RangesFromHerself => _linkCableFollow || StaysApart;
        private bool AimsFromHerself => RangesFromHerself || IsPinnedTestSaria;

        // What her mind may know about her and her owner.
        internal bool AvoidsWaterInRoam => Transform == 2;
        internal bool IsBotheredByRain => SariaZoneRain && SariaRoamTaste.MindsRain(Transform);
        internal bool IsCastingAttack => Projectile.ai[0] == 1f || Projectile.ai[0] == 2f;
        internal bool IsAsleep => Sleep || IsPlayerAsleep;
        internal bool OwnerSleeps => Main.player[Projectile.owner].sleeping.isSleeping;
        internal bool SeesTreat => Eating <= 0 && Main.player[Projectile.owner].HeldItem?.ModItem is FrozenYogurt or SariasConfect;

        internal void ShowNotice()
        {
            if (Main.dedServ) return;
            Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position + new Vector2(0f, -24f), Vector2.Zero,
                ModContent.ProjectileType<Notice>(), 0, 0f, Projectile.owner, Projectile.owner, Projectile.whoAmI);
        }

        /// <summary>She moves on her own right now. The Link Cable and the ball of the electric dash take over while they are used.</summary>
        internal bool FreeRoaming => InCursedForm || !IsTestSaria && (roamOrder != SariaRoamOrder.Off || strolls || IsWounded) && !_linkCableManual && !_linkCableFollow;

        /// <summary>Pressed keys move her, her owner's through the Link Cable or her own.</summary>
        private bool MovesByKeys => _linkCableManual || FreeRoaming;

        /// <summary>The older way of following along a planned route. Free roam finds its own way.</summary>
        private bool FollowsByRoute => !FreeRoaming && (Cursed || RelaxedFollowing);

        internal void SetRoamOrder(SariaRoamOrder order)
        {
            if (Main.myPlayer != Projectile.owner || IsTestSaria || InCursedForm) return;
            // Told again on another spot, that spot is meant.
            if (order is SariaRoamOrder.OnHerOwn or SariaRoamOrder.Guard) roamHome = Projectile.Center;
            if (order == roamOrder && !strolls) return;
            Player owner = Main.player[Projectile.owner];
            if (order == SariaRoamOrder.Off)
            {
                // Called back she stays, however quiet it has been.
                SariaFreeRoamPlayer.Of(owner).Fought();
            }
            else
            {
                owner.Fairy().LinkCableTarget = Vector2.Zero;
                _linkCableFollow = _linkCableManual = false;
                SetRelaxedFollow(false);
            }
            bool roamed = FreeRoaming;
            roamOrder = order;
            strolls = false;
            if (roamed != FreeRoaming) BeginOrEndRoam();
            Projectile.netUpdate = true;
        }

        private void BeginOrEndRoam()
        {
            ResetLinkCableJump();
            roamKeys = default;
            roamInTilesTicks = 0;
            if (FreeRoaming) ResetFollowTrail();
            else
            {
                roamMind?.Rest();
                IdleAnimator.Gaze(null, -1, false);
            }
            Follow = FollowsByRoute;
        }

        /// <summary>Quiet for a long time, she goes for a walk around her owner. Anything serious brings her back to their side.</summary>
        private void UpdateStroll(Player owner, FairyPlayer controls, bool isOwnerAuthority)
        {
            if (!isOwnerAuthority || Main.GameUpdateCount % 20 != 0 || IsTestSaria) return;
            bool may = roamOrder == SariaRoamOrder.Off && condition == SariaCondition.Healthy && !Cursed && !controls.LinkCable && !IsSummonWeakened
                && !IsTrainingObservation && SariaFreeRoamPlayer.Of(owner).IsQuiet(Projectile.Center, strolls);
            if (may == strolls) return;
            strolls = may;
            BeginOrEndRoam();
            Projectile.netUpdate = true;
        }

        // Nothing holds her cursed form back. Looking cursed during a blood moon is no reason to stand still either.
        private bool IsRoamStateBlocked() => !InCursedForm && (Sleep || IsPlayerAsleep || Eating > 0 || Sneezing || SariaTalking || IsLinkCableChargeMovementBlocked());

        private bool IsKeyMovementBlocked() => FreeRoaming ? IsRoamStateBlocked() : IsLinkCableMovementStateBlocked();

        private RoamBody ReadRoamBody()
        {
            Rectangle body = GetDetectorBodyRect(Vector2.Zero, Projectile.width, Projectile.spriteDirection);
            Vector2 position = Projectile.position;
            bool grounded = Projectile.velocity.Y >= 0f
                && (SariaLinkCableMotion.HasRestingJumpSupport(position, Projectile.width, Projectile.spriteDirection, false)
                    || Projectile.velocity.Y == 0f && SariaLinkCableMotion.IsGrounded(position, Projectile.width, false, Projectile.spriteDirection));
            return new RoamBody(position.X + body.X + body.Width * 0.5f, position.Y + body.Bottom, Projectile.velocity, grounded,
                _waterSurfaceHeld && IsAtSwimmingSurface(position), Math.Min(grounded ? 3 : 3 - _linkCableJumpsUsed, RoamNature.Jumps), _linkCableJumpWasHeld);
        }

        private RoamLegs ReadRoamLegs(Player owner, FairyPlayer controls)
        {
            var run = controls.GetLinkCableRunStats();
            Rectangle body = GetDetectorBodyRect(Projectile.position, Projectile.width, Projectile.spriteDirection);
            SariaLinkCableMotion.GetJumpPhysics(owner, body, out float jumpSpeed, out int holdTicks, out float gravity, out float fallSpeed);
            if (_waterSurfaceHeld || IsSwimmingDepth(Projectile.position))
            {
                // Her plans want the numbers for dry land, a jump out of water is worked out from them.
                jumpSpeed -= 1f;
                holdTicks /= 2;
                gravity *= 2f;
                fallSpeed *= 2f;
            }
            return new RoamLegs(Math.Max(1f, run.Speed), run.AccessorySpeed, Math.Max(0.02f, run.Acceleration), Math.Max(0.02f, run.Slowdown),
                jumpSpeed, holdTicks, Math.Max(0.02f, gravity), fallSpeed);
        }

        /// <summary>Decides the keys for this tick. Runs before her other states are settled, so wanting to move can wake or free her.</summary>
        private void UpdateFreeRoam(Player owner, Player followed, FairyPlayer controls, bool isOwnerAuthority, bool paused, bool enemyInAim, Vector2 enemyAim)
        {
            if (!isOwnerAuthority || !FreeRoaming) return;
            roamKeys = default;
            controls.KeepRunStatsForSaria();
            roamMind ??= new SariaRoamMind();
            if (InCursedForm) followed = NearestPrey(owner);
            if (paused || UpdateRoamTeleport(followed)) { roamMind.Rest(); return; }

            using var timing = Performance.PerformanceProfiler.Measure(Performance.PerformanceCategory.SariaFollowRoute);
            RoamBody body = ReadRoamBody();
            RoamLegs legs = ReadRoamLegs(owner, controls);
            roamKeys = roamMind.Update(this, owner, followed, body, legs, enemyInAim, enemyAim, out roamSpeed);
            if (roamKeys.Any || roamMind.WantsToMove)
            {
                // The same as taking over with the Link Cable: she gets up properly and drops what she was idling with.
                if (Sleep) RequestLinkCableWake();
                else if (!IsPlayerAsleep) MoveTimer = 0;
                if (Sneezing && !Sleep && Eating <= 0 && !BloodSneeze) IdleAnimator.Interrupt(this);
            }
            if (IsRoamStateBlocked()) roamKeys = default;
            if (IdleAnimator.Gaze(roamMind.Gaze, roamMind.GazesAtNpc, roamMind.Observes)) Projectile.netUpdate = true;
        }

        // Her owner first. Once they are down she turns to whoever is closest.
        private Player NearestPrey(Player owner)
        {
            if (owner.active && !owner.dead) return owner;
            Player nearest = owner;
            float least = float.MaxValue;
            foreach (Player player in Main.player)
            {
                float distance = player.active && !player.dead ? Vector2.DistanceSquared(player.Center, Projectile.Center) : float.MaxValue;
                if (distance >= least) continue;
                least = distance;
                nearest = player;
            }
            return nearest;
        }

        private bool HoldsRoamFacing(int direction)
        {
            if (!FreeRoaming || Projectile.spriteDirection == direction) return false;
            if (Main.GameUpdateCount - roamTurnedAt < RoamTurnTicks) return true;
            roamTurnedAt = Main.GameUpdateCount;
            return false;
        }

        private void ApplyFreeRoamMovement(Player owner, FairyPlayer controls, bool isOwnerAuthority)
        {
            if (!isOwnerAuthority) return;
            if (!_waterSurfaceHeld) _linkCableGravity = !roamKeys.Flying;
            float inputY = roamKeys.Down ? 1f : 0f;
            if (roamKeys.Flying) inputY = roamKeys.FlyY;
            Vector2 input = CanMove > 0 ? new Vector2(roamKeys.X, inputY) : Vector2.Zero;
            bool jump = roamKeys.Jump && CanMove > 0;
            // Up is a key of its own there: it is what lets go of the surface of water.
            bool up = roamKeys.Flying && input.Y < 0f;
            ApplyControlledMovement(owner, controls, true, input, jump, jump, up, roamSpeed);
            if (roamKeys.X == 0 && roamMind?.Facing is int facing && facing != 0 && !IsRoamStateBlocked() && !HoldsRoamFacing(facing)) TrySetSariaDirection(facing);
        }

        /// <summary>
        /// The two cases a walk cannot solve: she is inside tiles, where normal following let her float,
        /// or her owner is too far away. Both use her existing teleports.
        /// </summary>
        private bool UpdateRoamTeleport(Player followed)
        {
            if (_inWallTeleportTimer > 0) { UpdateTeleportWindUp(); return true; }
            if (CanMove > 0 && !StaysApart && !followed.dead && Vector2.DistanceSquared(Projectile.Center, followed.Center) > IdleTeleportThreshold * IdleTeleportThreshold)
            {
                TeleportToOwnerInRoam(followed);
                return true;
            }
            Rectangle body = GetDetectorBodyRect(Projectile.position, Projectile.width, Projectile.spriteDirection);
            bool inTiles = SariaRoamTiles.IsInsideBlocks(body.Left + 3, body.Top + 3, body.Right - 3, body.Bottom - 5);
            roamInTilesTicks = inTiles ? roamInTilesTicks + 1 : 0;
            if (roamInTilesTicks < 8) return false;
            roamInTilesTicks = 0;
            Point open = SariaPathfinder.NudgeTowardTarget(new Point((int)(Projectile.Center.X / 16f) - 1, (int)(SariaNavRef.Y / 16f) - 1),
                FollowPathFootprintWidth, FollowPathFootprintHeight, StaysApart ? RoamHome : followed.Center);
            Vector2 target = StaysApart ? RoamHome : SariaRoamMind.PlaceBeside(followed);
            if (open.X != int.MinValue) target = new Vector2(open.X + 1f, open.Y + 1.5f) * 16f;
            StartTeleportWindUp(target, InWallTeleportDuration);
            return true;
        }

        internal void TeleportToOwnerInRoam(Player followed) => TeleportInRoam(SariaRoamMind.PlaceBeside(followed));

        /// <summary>No way leads home. Wounded she settles where she is, otherwise she uses her teleport.</summary>
        internal void ReturnHomeInRoam()
        {
            if (IsWounded) roamHome = Projectile.Center;
            else TeleportInRoam(RoamHome);
        }

        private void TeleportInRoam(Vector2 target)
        {
            _idleTeleportTarget = target;
            _idleTeleportTimer = IdleTeleportDuration;
            StartTeleportWindUp(target, IdleTeleportDuration);
        }

        // One byte: two bits for the order, two for her condition, one for a stroll.
        private void WriteRoamState(BinaryWriter writer) => writer.Write((byte)((int)roamOrder | (int)condition << 2 | (strolls ? 16 : 0)));

        private void ReadRoamState(BinaryReader reader)
        {
            byte state = reader.ReadByte();
            roamOrder = (SariaRoamOrder)(state & 3);
            condition = (SariaCondition)Math.Min(state >> 2 & 3, (int)SariaCondition.CursedForm);
            strolls = (state & 16) != 0;
        }
    }
}
