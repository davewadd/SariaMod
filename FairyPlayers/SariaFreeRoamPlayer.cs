using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod
{
    /// <summary>
    /// The player's side of Saria's free roam: how long it has been quiet around them, and what her cursed form does to them.
    /// </summary>
    public class SariaFreeRoamPlayer : ModPlayer
    {
        // Three minutes without a fight, the last of them more or less in one place.
        internal const int QuietTicks = 60 * 60 * 3, SettledTicks = 60 * 60;
        // An enemy that takes less than this share of their life with a hit is a weak one.
        private const float WeakShare = 0.1f;
        private const float WatchedRange = 60f * 16f, SettledRange = 40f * 16f, StrollLeash = 45f * 16f;

        private uint foughtAt, settledAt;
        private Vector2 settledSpot;
        private int upsideDownTicks;

        internal static SariaFreeRoamPlayer Of(Player player) => player.GetModPlayer<SariaFreeRoamPlayer>();

        internal bool IsUpsideDown => upsideDownTicks > 0;

        public override void OnEnterWorld(Player player) => Fought();

        /// <summary>The quiet time starts over.</summary>
        internal void Fought() => foughtAt = Main.GameUpdateCount;

        public override void PostHurt(bool pvp, bool quiet, double damage, int hitDirection, bool crit, int cooldownCounter) => Fought();
        public override void OnHitNPC(Item item, NPC target, int damage, float knockback, bool crit) => FoughtWith(target);
        public override void OnHitNPCWithProj(Projectile projectile, NPC target, int damage, float knockback, bool crit) => FoughtWith(target);

        private void FoughtWith(NPC target)
        {
            if (!target.friendly && target.damage > 0) Fought();
        }

        /// <summary>Nothing has happened for a long time and nothing dangerous is near, so Saria may go for a walk.</summary>
        /// <param name="already">She is on one. Then only a fight, a real enemy or her owner leaving ends it.</param>
        internal bool IsQuiet(Vector2 saria, bool already)
        {
            uint now = Main.GameUpdateCount;
            if (Vector2.DistanceSquared(Player.Center, settledSpot) > SettledRange * SettledRange) { settledSpot = Player.Center; settledAt = now; }
            if (Player.dead || Player.sleeping.isSleeping || Main.bloodMoon || Main.eclipse || Main.invasionType != 0 && Main.invasionSize > 0) return false;
            if (Vector2.DistanceSquared(Player.Center, saria) > StrollLeash * StrollLeash) return false;
            if (already ? now - foughtAt < 60 : now - foughtAt < QuietTicks || now - settledAt < SettledTicks) return false;
            return !HasStrongEnemyNear(Player.Center) && !HasStrongEnemyNear(saria);
        }

        private bool HasStrongEnemyNear(Vector2 place)
        {
            foreach (NPC npc in Main.npc)
                if (npc.active && !npc.friendly && npc.damage > 0 && (npc.boss || Saria.ShareOfLife(Player, npc.damage) >= WeakShare)
                    && Vector2.DistanceSquared(npc.Center, place) < WatchedRange * WatchedRange) return true;
            return false;
        }

        // --- Her cursed form ---

        /// <summary>One of her whips hit them. It always costs the same, whatever armor they wear.</summary>
        internal void TakeWhip(Projectile whip, int amount)
        {
            // Damage reduction still comes after this, so it is made up for here. Shields and beetles take their part later still.
            int damage = (int)Math.Ceiling(amount / Math.Max(0.1f, 1f - Player.endurance)), side = Math.Sign(Player.Center.X - whip.Center.X);
            PlayerDeathReason reason = PlayerDeathReason.ByProjectile(whip.owner, whip.whoAmI);
            int missing = amount - (int)Player.Hurt(reason, damage, side);
            if (missing <= 0 || missing >= amount || Player.dead) return;
            Player.statLife -= missing;
            if (Player.statLife <= 0) Player.KillMe(reason, missing, side);
            else if (Main.netMode == NetmodeID.MultiplayerClient) NetMessage.SendData(MessageID.PlayerLifeMana, number: Player.whoAmI);
        }

        public override bool PreHurt(bool pvp, bool quiet, ref int damage, ref int hitDirection, ref bool crit, ref bool customDamage,
            ref bool playSound, ref bool genGore, ref PlayerDeathReason damageSource, ref int cooldownCounter)
        {
            // On every game, so all of them show the same number.
            if (IsFromWhip(damageSource)) customDamage = true;
            return true;
        }

        private static bool IsFromWhip(PlayerDeathReason reason) => reason?.SourceProjectileType == ModContent.ProjectileType<SariaCurseWhip>();

        // Every game hears of a death and what caused it. The one that runs Saria gives her the credit.
        public override void Kill(double damage, int hitDirection, bool pvp, PlayerDeathReason damageSource)
        {
            upsideDownTicks = 0;
            if (Main.netMode == NetmodeID.Server || damageSource.SourcePlayerIndex != Main.myPlayer || !IsFromWhip(damageSource)) return;
            if (Main.LocalPlayer.Fairy().TryGetOwnedSaria(out Saria saria, out _)) saria.RefillByKilledPlayer();
        }

        internal void TurnUpsideDown(int ticks)
        {
            if (IsUpsideDown || Player.mount.Active || Player.pulley || Player.tongued || Player.grappling[0] >= 0) return;
            upsideDownTicks = ticks;
            Turn(-1f);
        }

        private void Turn(float gravity)
        {
            Player.gravDir = gravity;
            Player.fallStart = (int)(Player.position.Y / 16f);
            Player.jump = 0;
            SoundEngine.PlaySound(SoundID.Item8, Player.Center);
        }

        // The game turns everyone right side up again right after this, unless they can control their gravity.
        public override void PostUpdateRunSpeeds()
        {
            if (!IsUpsideDown || Main.myPlayer != Player.whoAmI) return;
            Player.gravControl = true;
            Player.releaseUp = false;
            Player.gravDir = -1f;
        }

        // Counted here, because on a rope or a hook the game leaves out the step above.
        public override void PostUpdate()
        {
            if (!IsUpsideDown || Main.myPlayer != Player.whoAmI) return;
            if (--upsideDownTicks > 0 && !Player.mount.Active) return;
            upsideDownTicks = 0;
            Turn(1f);
        }
    }
}
