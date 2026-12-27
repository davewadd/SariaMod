using System;
using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Items.Bands;
using SariaMod.Items.Strange;
using SariaMod.Items.Topaz;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod
{
    /// <summary>
    /// The dash of Saria's electric form. She wraps the player and herself in a ball of
    /// electricity and they shoot off in one of four directions for as long as it is held.
    /// The owner decides everything here. SariaElectroBall carries the direction to the
    /// other machines, which then move the player the same way.
    /// </summary>
    public sealed class SariaElectricDashPlayer : ModPlayer
    {
        // One screen of 1920 pixels a second. Tuned by feel to be like the Crystal Heart in Hollow Knight.
        internal const float DashSpeed = 32f;
        // It starts with a burst for as long as the player is immune, then slows down to the speed above.
        internal const float BurstSpeed = 44f;
        internal const int StartupTicks = 10;
        private const int BurstFadeTicks = 6;
        // Without the keys it glides on and loses this part of its speed every tick, until it is slow enough to let go.
        private const float GlideBrake = 0.18f;
        private const float LeavingSpeed = 5f;
        // From the moment the player is free again, however it ended.
        internal const int CooldownTicks = 120;
        // How long a crash holds the player. Meant to hurt: it is what makes the form bad underground.
        internal const int CrashTicks = 90;
        internal const float StrongKnockback = 11f;
        private const int CrashImmunityTicks = 3;
        private const int ImmunityCooldownTicks = 120;
        private const int SyncInterval = 6;
        // The collision and the climbing of single blocks only look one tile ahead.
        private const float LongestStep = 14f;
        // Exactly 0 counts as standing on the ground and would refresh wings and jumps. This is too little to move anything.
        private const float AirborneSpeed = 0.00005f;
        // The game's frames of a grappled player.
        private const int HangingLegs = 5;
        private const int ArmUp = 2;
        private const int ArmForward = 3;
        private const int ArmDown = 4;

        private readonly SariaElectricDashInput input = new SariaElectricDashInput();
        private DashPhase phase;
        private DashDirection direction;
        private int age;
        private float speed;
        private bool hitTiles;
        private Vector2 tickStart;
        private Vector2 velocityLeft;
        private Vector2 velocityBeforeHurt;
        private SariaElectroBall ball;

        internal bool IsDashing => phase is DashPhase.Dashing or DashPhase.Gliding;
        internal bool IsHeldByCrash => phase == DashPhase.Crashed;
        internal float Speed => speed;
        private Vector2 Heading => SariaElectricDashInput.VectorOf(direction);
        private bool IsOwner => Main.myPlayer == Player.whoAmI;

        public override void SetControls()
        {
            if (!IsOwner) return;
            TriggersSet keys = PlayerInput.Triggers.Current;
            // The raw keys: the game hides both when left and right are held together.
            bool canRead = Main.hasFocus && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !Main.blockInput
                && !Main.mapFullscreen && !UI.SariaSentryUISystem.BlocksKeyboard && !Performance.TrainingDimensionOverlay.BlocksKeyboard;
            Steer(canRead && keys.Left, canRead && keys.Right, canRead && keys.Up, canRead && keys.Down,
                canRead && SariaElectricDashKeybind.Dash?.JustPressed == true, SariaElectricDashKeybind.UsesDoubleTap);
            if (phase == DashPhase.None) return;

            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlJump = false;
            Player.controlHook = Player.controlMount = false;
            // Down lets the player through platforms.
            Player.controlDown = IsDashing && direction == DashDirection.Down;
        }

        internal void Steer(bool left, bool right, bool up, bool down, bool keyPressed, bool usesDoubleTap)
        {
            input.Update(left, right, up, down);
            if (phase == DashPhase.None)
            {
                bool wanted = keyPressed || usesDoubleTap && input.DoubleTapped != DashDirection.None;
                if (wanted && input.Newest != DashDirection.None && CanDash(out Saria saria)) Begin(saria);
                return;
            }
            if (phase != DashPhase.Dashing || input.Newest == direction) return;
            // Neither stops it at once. It never turns around.
            if (input.Newest == DashDirection.None || SariaElectricDashInput.AreOpposite(input.Newest, direction)) Change(direction, DashPhase.Gliding);
            else Change(input.Newest, DashPhase.Dashing);
        }

        private void Change(DashDirection newDirection, DashPhase newPhase)
        {
            direction = newDirection;
            phase = newPhase;
            ball?.Follow(direction, phase);
            SyncPlayer();
        }

        private bool CanDash(out Saria saria)
        {
            saria = null;
            return CanMoveFreely && !Player.HasBuff(ModContent.BuffType<ElectricDashDeBuff>()) && Player.Fairy().TryGetOwnedSaria(out saria, out _) && saria.CanElectricDash(Player);
        }

        private bool CanMoveFreely => !Player.dead && !Player.CCed && !Player.mount.Active && !Player.pulley && !Player.tongued
            && Player.grappling[0] == -1 && !HookshotHelper.HasActiveHookshotProjectile(Player);

        private void Begin(Saria saria)
        {
            phase = DashPhase.Dashing;
            direction = input.Newest;
            age = 0;
            hitTiles = false;
            velocityLeft = Player.velocity;
            BecomeImmune(StartupTicks);
            saria.BeginElectricDash();
            ball = SariaElectroBall.Launch(Player, saria.Projectile, direction);
            SyncPlayer();
        }

        private void End(Vector2 leavingVelocity)
        {
            phase = DashPhase.None;
            Player.velocity = leavingVelocity;
            Player.AddBuff(ModContent.BuffType<ElectricDashDeBuff>(), CooldownTicks);
            ball?.Dismiss();
            ball = null;
            SyncPlayer();
        }

        // The crash is the lightning that hits the player from behind. If tiles keep it away, there is none.
        private void Crash()
        {
            Player.velocity = Vector2.Zero;
            if (!SariaCrashLightning.TryFindStart(Player.Center, Heading, out _))
            {
                End(Vector2.Zero);
                return;
            }
            // It shares a cooldown with the immunity at the start.
            if (age >= ImmunityCooldownTicks) BecomeImmune(CrashImmunityTicks);
            age = 0;
            Change(direction, DashPhase.Crashed);
        }

        private void BecomeImmune(int ticks)
        {
            Player.immune = true;
            Player.immuneNoBlink = true;
            Player.immuneTime = Math.Max(Player.immuneTime, ticks);
            for (int i = 0; i < Player.hurtCooldowns.Length; i++) Player.hurtCooldowns[i] = Math.Max(Player.hurtCooldowns[i], ticks);
        }

        public override void PostUpdateMiscEffects()
        {
            // The game's own dashes stay out of it.
            if (phase != DashPhase.None) Player.dashDelay = 2;
            // Holding down only slips through platforms slowly. The game uses this when a grapple pulls straight down.
            if (IsDashing && direction == DashDirection.Down) Player.GoingDownWithGrapple = true;
        }

        // The game's own afterimages of a dashing player.
        public override void FrameEffects()
        {
            if (IsDashing) Player.armorEffectDrawShadow = true;
        }

        public override bool PreHurt(bool pvp, bool quiet, ref int damage, ref int hitDirection, ref bool crit, ref bool customDamage,
            ref bool playSound, ref bool genGore, ref PlayerDeathReason damageSource, ref int cooldownCounter)
        {
            velocityBeforeHurt = Player.velocity;
            return true;
        }

        public override void PostHurt(bool pvp, bool quiet, double damage, int hitDirection, bool crit, int cooldownCounter)
        {
            if (IsOwner && IsDashing && Player.velocity != velocityBeforeHurt && Player.velocity.Length() >= StrongKnockback) End(Player.velocity);
        }

        public override void PreUpdateMovement()
        {
            if (phase == DashPhase.None) return;
            if (IsOwner && IsDashing)
            {
                // Anything else that pushes the player. Weaker pushes are overwritten below.
                bool isPushed = Math.Min(Player.velocity.Length(), Vector2.Distance(Player.velocity, velocityLeft)) >= StrongKnockback;
                bool canContinue = CanMoveFreely && ball?.IsCarrying(Player) == true;
                if (isPushed || !canContinue)
                {
                    End(isPushed ? Player.velocity : Vector2.Zero);
                    return;
                }
            }
            if (IsHeldByCrash)
            {
                Player.velocity = new Vector2(0f, AirborneSpeed * Player.gravDir);
                return;
            }

            speed = phase == DashPhase.Gliding ? Math.Max(LeavingSpeed, speed * (1f - GlideBrake)) : SpeedAt(age);
            tickStart = Player.position;
            int steps = (int)MathF.Ceiling(speed / LongestStep);
            PrepareStep(speed / steps);
            for (int i = 1; i < steps && !hitTiles; i++)
            {
                MakeStep();
                PrepareStep(speed / steps);
            }
        }

        private static float SpeedAt(int age)
            => MathHelper.SmoothStep(BurstSpeed, DashSpeed, MathHelper.Clamp((age - StartupTicks + 1f) / BurstFadeTicks, 0f, 1f));

        private void PrepareStep(float length)
        {
            Vector2 heading = Heading;
            Player.velocity = heading * length;
            if (heading.X != 0f)
            {
                Player.velocity.Y = AirborneSpeed * Player.gravDir;
                Player.direction = Math.Sign(heading.X);
                // Single blocks and slopes are climbed like on foot. StepUp does not see a step of less than a pixel.
                float overStep = (Player.position.Y + Player.height) % 16f;
                if (overStep < 1f && Player.gravDir == 1f) Player.position.Y -= overStep;
                Collision.StepUp(ref Player.position, ref Player.velocity, Player.width, Player.height, ref Player.stepSpeed, ref Player.gfxOffY, (int)Player.gravDir);
            }
            Vector2 free = Collision.TileCollision(Player.position, Player.velocity, Player.width, Player.height,
                direction == DashDirection.Down, direction == DashDirection.Down, (int)Player.gravDir);
            hitTiles = Vector2.Dot(free, heading) < length - 0.5f;
        }

        // Like the last step, which the game makes itself after PreUpdateMovement.
        private void MakeStep()
        {
            bool isDown = direction == DashDirection.Down;
            if (Player.honeyWet && !Player.ignoreWater) Player.HoneyCollision(isDown, isDown);
            else if (Player.wet && !Player.merman && !Player.ignoreWater && !Player.trident) Player.WaterCollision(isDown, isDown);
            else Player.DryCollision(isDown, isDown);
            Player.SlopingCollision(isDown, isDown);
        }

        // How the game shows a player on a grapple, but with the front arm straight along the dash.
        // This comes after the game has chosen its frames, which already fit in the air.
        private void PoseLikeGrappled()
        {
            if (Player.velocity.Y == 0f && Player.legs != ArmorIDs.Legs.DjinnsCurse) Player.legFrame.Y = Player.legFrame.Height * HangingLegs;
            // An item in use moves the arm, on a grapple too.
            if (Player.itemAnimation > 0) return;

            Vector2 heading = Heading;
            if (heading.X != 0f) Player.direction = Math.Sign(heading.X);
            int body = heading.X != 0f ? ArmForward : heading.Y * Player.gravDir < 0f ? ArmUp : ArmDown;
            Player.bodyFrame.Y = Player.bodyFrame.Height * body;
            // The game mirrors this angle itself when gravity is reversed.
            Player.SetCompositeArmFront(true, Player.CompositeArmStretchAmount.Full, heading.ToRotation() * Player.gravDir - MathHelper.PiOver2);
        }

        public override void PostUpdate()
        {
            if (phase == DashPhase.None) return;
            if (IsDashing) PoseLikeGrappled();
            Player.fallStart = Player.fallStart2 = (int)(Player.position.Y / 16f);
            age++;
            if (!IsOwner) return;

            // The player has moved up to the tiles by now. Slopes in a ceiling or floor can stop them without a hit.
            bool isStuck = Math.Abs(Vector2.Dot(Player.position - tickStart, Heading)) < 1f;
            if (IsDashing && (hitTiles || isStuck)) Crash();
            else if (phase == DashPhase.Gliding && speed <= LeavingSpeed) End(Heading * LeavingSpeed);
            else if (IsHeldByCrash && age >= CrashTicks) End(Vector2.Zero);
            else if (age % SyncInterval == 0) SyncPlayer();
            velocityLeft = Player.velocity;
        }

        public override void UpdateDead()
        {
            if (IsOwner && phase != DashPhase.None) End(Vector2.Zero);
        }

        // On every machine but the owner's, where the ball says what the player does.
        internal void Mirror(DashDirection carriedDirection, DashPhase carriedPhase)
        {
            if (IsOwner) return;
            if (phase == DashPhase.None || phase != carriedPhase && carriedPhase == DashPhase.Crashed) age = 0;
            phase = carriedPhase;
            direction = carriedDirection;
        }

        internal void StopMirroring()
        {
            if (!IsOwner) phase = DashPhase.None;
        }

        // The game mostly sends this when the keys change, and the dash holds them back.
        private void SyncPlayer()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) NetMessage.SendData(MessageID.PlayerControls, number: Player.whoAmI);
        }
    }
}
