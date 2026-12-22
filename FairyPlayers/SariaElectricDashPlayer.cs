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
        internal const float DashSpeed = 14.5f;
        internal const int StartupTicks = 10;
        // How long a crash holds the player. Meant to hurt: it is what makes the form bad underground.
        internal const int CrashTicks = 90;
        internal const float StrongKnockback = 11f;
        // Letting go keeps a little speed. The opposite key keeps none.
        private const float LeavingSpeed = 5f;
        private const int CrashImmunityTicks = 3;
        private const int ImmunityCooldownTicks = 120;
        private const int SyncInterval = 6;
        // Exactly 0 counts as standing on the ground and would refresh wings and jumps. This is too little to move anything.
        private const float AirborneSpeed = 0.00005f;

        private enum Phase : byte { None, Dashing, Crashed }

        private readonly SariaElectricDashInput input = new SariaElectricDashInput();
        private Phase phase;
        private DashDirection direction;
        private int age;
        private bool hitTiles;
        private Vector2 velocityLeft;
        private Vector2 velocityBeforeHurt;
        private SariaElectroBall ball;

        internal bool IsDashing => phase == Phase.Dashing;
        internal bool IsHeldByCrash => phase == Phase.Crashed;
        private bool IsOwner => Main.myPlayer == Player.whoAmI;

        public override void SetControls()
        {
            if (!IsOwner) return;
            TriggersSet keys = PlayerInput.Triggers.Current;
            // The raw keys: the game hides both when left and right are held together.
            bool canRead = Main.hasFocus && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !Main.blockInput
                && !Main.mapFullscreen && !UI.SariaSentryUISystem.BlocksKeyboard && !Performance.TrainingDimensionOverlay.BlocksKeyboard;
            Steer(canRead && keys.Left, canRead && keys.Right, canRead && keys.Up, canRead && keys.Down,
                canRead && SariaElectricDashKeybind.Dash?.JustPressed == true);
            if (phase == Phase.None) return;

            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlJump = false;
            Player.controlHook = Player.controlMount = false;
            // Down lets the player through platforms.
            Player.controlDown = IsDashing && direction == DashDirection.Down;
        }

        internal void Steer(bool left, bool right, bool up, bool down, bool keyPressed)
        {
            input.Update(left, right, up, down);
            if (phase == Phase.None)
            {
                bool wanted = keyPressed || FairyConfig.Instance?.ElectricDashDoubleTap == true && input.DoubleTapped != DashDirection.None;
                if (wanted && input.Newest != DashDirection.None && CanDash(out Saria saria)) Begin(saria);
                return;
            }
            if (!IsDashing || input.Newest == direction) return;
            if (input.Newest == DashDirection.None) End(SariaElectricDashInput.VectorOf(direction) * LeavingSpeed);
            else if (SariaElectricDashInput.AreOpposite(input.Newest, direction)) End(Vector2.Zero);
            else
            {
                direction = input.Newest;
                ball?.SetDirection(direction);
                SyncPlayer();
            }
        }

        private bool CanDash(out Saria saria)
        {
            saria = null;
            return CanMoveFreely && Player.Fairy().TryGetOwnedSaria(out saria, out _) && saria.CanElectricDash(Player);
        }

        private bool CanMoveFreely => !Player.dead && !Player.CCed && !Player.mount.Active && !Player.pulley && !Player.tongued
            && Player.grappling[0] == -1 && !HookshotHelper.HasActiveHookshotProjectile(Player);

        private void Begin(Saria saria)
        {
            phase = Phase.Dashing;
            direction = input.Newest;
            age = 0;
            hitTiles = false;
            velocityLeft = Player.velocity;
            TryBecomeImmune(StartupTicks);
            saria.BeginElectricDash();
            ball = SariaElectroBall.Launch(Player, saria.Projectile, direction);
            SyncPlayer();
        }

        private void End(Vector2 leavingVelocity)
        {
            phase = Phase.None;
            Player.velocity = leavingVelocity;
            ball?.Dismiss();
            ball = null;
            SyncPlayer();
        }

        private void Crash()
        {
            phase = Phase.Crashed;
            age = 0;
            Player.velocity = Vector2.Zero;
            TryBecomeImmune(CrashImmunityTicks);
            ball?.Burst();
            SyncPlayer();
        }

        // The start and a crash share one cooldown. The dash itself has none.
        private void TryBecomeImmune(int ticks)
        {
            int cooldown = ModContent.BuffType<ElectricDashDeBuff>();
            if (Player.HasBuff(cooldown)) return;
            Player.AddBuff(cooldown, ImmunityCooldownTicks);
            Player.immune = true;
            Player.immuneNoBlink = true;
            Player.immuneTime = Math.Max(Player.immuneTime, ticks);
            for (int i = 0; i < Player.hurtCooldowns.Length; i++) Player.hurtCooldowns[i] = Math.Max(Player.hurtCooldowns[i], ticks);
        }

        public override void PostUpdateMiscEffects()
        {
            // The game's own dashes stay out of it.
            if (phase != Phase.None) Player.dashDelay = 2;
            // Holding down only slips through platforms slowly. The game uses this when a grapple pulls straight down.
            if (IsDashing && direction == DashDirection.Down) Player.GoingDownWithGrapple = true;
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
            if (phase == Phase.None) return;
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

            float speed = DashSpeed * MathHelper.SmoothStep(0f, 1f, Math.Min(1f, (age + 1f) / StartupTicks));
            Vector2 heading = SariaElectricDashInput.VectorOf(direction);
            Player.velocity = heading * speed;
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
            hitTiles = Vector2.Dot(free, heading) < speed - 0.5f;
        }

        public override void PostUpdate()
        {
            if (phase == Phase.None) return;
            Player.fallStart = Player.fallStart2 = (int)(Player.position.Y / 16f);
            age++;
            if (!IsOwner) return;

            // The player has moved up to the tiles by now.
            if (IsDashing && hitTiles) Crash();
            else if (IsHeldByCrash && age >= CrashTicks) End(Vector2.Zero);
            else if (age % SyncInterval == 0) SyncPlayer();
            velocityLeft = Player.velocity;
        }

        public override void UpdateDead()
        {
            if (IsOwner && phase != Phase.None) End(Vector2.Zero);
        }

        // On every machine but the owner's, where the ball says what the player does.
        internal void Mirror(DashDirection carried, bool crashed)
        {
            if (IsOwner) return;
            Phase now = crashed ? Phase.Crashed : Phase.Dashing;
            if (phase != now) age = 0;
            phase = now;
            direction = carried;
        }

        internal void StopMirroring()
        {
            if (!IsOwner) phase = Phase.None;
        }

        // The game mostly sends this when the keys change, and the dash holds them back.
        private void SyncPlayer()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) NetMessage.SendData(MessageID.PlayerControls, number: Player.whoAmI);
        }
    }
}
