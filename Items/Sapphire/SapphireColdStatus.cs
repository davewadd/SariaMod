using SariaMod.Buffs;
using SariaMod.Gores;
using SariaMod.Items.Amber;
using SariaMod.Items.Strange;
using SariaMod.Netcode;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    internal static partial class SapphireColdStatus
    {
        internal const int ColdWaveHardFreezeMinimumTimeLeft = 200;

        public static bool IsIceAttack(Projectile projectile)
        {
            bool isIceAttack = projectile.ModProjectile is Bubble
                or Bubble2
                or ColdWaveCenter
                or ColdWaveHitBox
                or IceBurst
                or IceImbuedWaterBall
                or IceBarrier
                or HealBubble
                or ReturnBallDusk
                || projectile.ModProjectile is WaterBarrier pulse && pulse.FreezesEnemies
                || projectile.ModProjectile is Saria saria && saria.Transform == 1;

            // TestItemRecipes.cs can add temporary test sources here. Because this is
            // an optional partial method, deleting that file also deletes the behavior.
            IncludeTestIceAttacks(projectile, ref isIceAttack);
            return isIceAttack;
        }

        static partial void IncludeTestIceAttacks(Projectile projectile, ref bool isIceAttack);

        public static bool PreservesHardFreeze(Projectile projectile)
        {
            return IsIceAttack(projectile) || projectile.ModProjectile is WaterBarrier or WaterBarrier3;
        }

        internal static bool PreservesFrozenRemains(Projectile projectile)
            => PreservesHardFreeze(projectile) || InflictsHardFreeze(projectile);

        internal static bool CanStartHardFreeze(Projectile projectile, NPC target)
        {
            return !NpcFrozenController.IsBossFamily(target) && InflictsHardFreeze(projectile);
        }

        internal static bool FreezesOnDeath(Projectile projectile)
        {
            // These contact attacks chill survivors but leave a solid frozen
            // body on a lethal hit, using the same authoritative death path.
            return projectile?.ModProjectile is IceImbuedWaterBall
                || projectile?.ModProjectile is Saria saria && saria.Transform == 1
                || InflictsHardFreeze(projectile);
        }

        internal static bool InflictsHardFreeze(Projectile projectile)
        {
            if (projectile == null) return false;
            bool startsHardFreeze = projectile.ModProjectile is IceBarrier
                or HealBubble
                || projectile.ModProjectile is WaterBarrier pulse && pulse.FreezesEnemies
                || projectile.ModProjectile is ColdWaveHitBox
                    && projectile.timeLeft >= ColdWaveHardFreezeMinimumTimeLeft
                || projectile.ModProjectile is IceBurst && HasIceBurstFreezeUpgrade(projectile);
            IncludeTestHardFreezeAttacks(projectile, ref startsHardFreeze);
            return startsHardFreeze;
        }

        internal static void ApplyAuthoritativeHit(Projectile projectile, NPC target)
        {
            if (CanStartHardFreeze(projectile, target))
            {
                int frozen = ModContent.BuffType<EnemyFrozen>();
                target.buffImmune[frozen] = false;
                target.AddBuff(frozen, EnemyFrozen.MaximumBuffTime, quiet: true);
                if (target.HasBuff(frozen))
                {
                    target.GetGlobalNPC<FairyGlobalNPC>().SetFreezeInitiator(projectile.owner);
                    FrozenNPCVisualManager.MarkNPCAsFrozenLocal(target.whoAmI);
                    return;
                }
            }
            FrozenNPCVisualManager.MarkNPCAsChilledLocal(target.whoAmI);
        }

        private static bool HasIceBurstFreezeUpgrade(Projectile projectile)
        {
            if (projectile.owner < 0 || projectile.owner >= Main.maxPlayers)
                return false;

            Player owner = Main.player[projectile.owner];
            // Water upgrade 1 is the existing saved upgrade slot 7. Only the
            // owner runs hit application, then requests the usual server freeze.
            return owner != null && owner.active
                && owner.TryGetModPlayer(out FairyPlayer fairyPlayer) && fairyPlayer.SariaUpgrade7;
        }

        static partial void IncludeTestHardFreezeAttacks(Projectile projectile, ref bool startsHardFreeze);

        public static void ApplyFromProjectileHit(Projectile projectile, NPC target)
        {
            if (!IsIceAttack(projectile) || projectile.damage <= 0 || Main.netMode == NetmodeID.Server)
                return;

            bool isLocalOwner = Main.netMode == NetmodeID.SinglePlayer || projectile.owner == Main.myPlayer;
            if (!isLocalOwner)
                return;

            int frozenBuffType = ModContent.BuffType<EnemyFrozen>();
            if (target.HasBuff(frozenBuffType))
            {
                FrozenNPCVisualManager.MarkNPCAsFrozenLocal(target.whoAmI);
                return;
            }

            if (CanStartHardFreeze(projectile, target))
            {
                StartHardFreeze(projectile, target, frozenBuffType);
                return;
            }

            FrozenNPCVisualManager.MarkNPCAsChilledLocal(target.whoAmI);
            FrozenNPCNetworking.SendSyncTimer(target.whoAmI, 0);
        }

        private static void StartHardFreeze(Projectile projectile, NPC target, int frozenBuffType)
        {
            target.buffImmune[frozenBuffType] = false;
            bool quietLocalPrediction = Main.netMode == NetmodeID.MultiplayerClient;
            target.AddBuff(frozenBuffType, EnemyFrozen.MaximumBuffTime, quietLocalPrediction);
            if (target.HasBuff(frozenBuffType))
            {
                if (target.TryGetGlobalNPC(out FairyGlobalNPC fairyNPC))
                    fairyNPC.SetFreezeInitiator(projectile.owner);
                FrozenNPCVisualManager.MarkNPCAsFrozenLocal(target.whoAmI);
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/HardIce"), target.Center);
            }
            else
            {
                // A full debuff array can reject the immobilizing buff. The hit
                // still chills, but must not claim that the body is frozen.
                FrozenNPCVisualManager.MarkNPCAsChilledLocal(target.whoAmI);
            }
            // Quiet client prediction may differ from the server's buff slots.
            // Keep the request so authority can still accept the hard freeze.
            // Multiplayer utility bubbles send their freeze and exact one-point
            // hit together, before the ordinary projectile kill notification.
            if (projectile.ModProjectile is not HealBubble || Main.netMode != NetmodeID.MultiplayerClient)
                FrozenNPCNetworking.SendFreezeNPC(target.whoAmI, projectile.owner);
        }
    }
}
