using System;
using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Diagnostics;
using SariaMod.NPCs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    internal static class SapphireBarrierHealing
    {
        internal const float AllyDetectionRange = 125f;
        internal const float HealingRadius = 140f;
        internal const float ProjectileCollisionRadius = 125f;
        internal const int WaterLifeDewDurationTicks = 7 * 60;
        internal const int HandOwnerLifeDewDurationTicks = 18 * 60;
        internal const int HandTeamLifeDewDurationTicks = 23 * 60;
        internal const int IceOwnerLifeDewDurationTicks = 60 * 60;
        internal const int IceTeamLifeDewDurationTicks = 70 * 60;
        internal const int IceSnowFrostburnDurationTicks = 3 * 60;

        internal static void ApplyIceBarrierSnowFrostburn(Player target)
        {
            if (target.ZoneSnow)
            {
                target.AddBuff(
                    ModContent.BuffType<Frostburn2>(),
                    IceSnowFrostburnDurationTicks);
                SariaDebug.LogSilent(
                    "IceBarrierSnow",
                    $"target={target.whoAmI}, duration={IceSnowFrostburnDurationTicks}");
            }
        }

        internal static int GetWaterPlayerHealAmount(Player target, int sariaLevel)
        {
            return GetTargetPercentHealAmount(target.statLifeMax2, sariaLevel + 3, 100);
        }

        internal static int GetHandOwnerPlayerHealAmount(Player target, int sariaLevel)
        {
            return GetTargetPercentHealAmount(target.statLifeMax2, sariaLevel + 4, 100);
        }

        internal static int GetHandTeamPlayerHealAmount(Player target, int sariaLevel)
        {
            return GetTargetPercentHealAmount(target.statLifeMax2, sariaLevel + 8, 100);
        }

        internal static int GetIceOwnerPlayerHealAmount(Player target, int sariaLevel)
        {
            return GetTargetPercentHealAmount(target.statLifeMax2, sariaLevel + 4, 300);
        }

        internal static int GetIceTeamPlayerHealAmount(Player target, int sariaLevel)
        {
            return GetTargetPercentHealAmount(target.statLifeMax2, sariaLevel + 7, 300);
        }

        internal static bool HealWaterFriendlyNPCs(Rectangle barrierHitbox, int sariaLevel, float buffRadius = 0f)
        {
            ApplyWaterPulseBuffs(barrierHitbox, sariaLevel, Math.Max(buffRadius, barrierHitbox.Width * 0.5f));
            return HealFriendlyNPCs(
                barrierHitbox,
                sariaLevel,
                WaterLifeDewDurationTicks,
                barrierHitbox.Width * 0.5f,
                npc => GetTargetPercentHealAmount(npc.lifeMax, sariaLevel + 4, 20),
                applyLifeDewOnHeal: false);
        }

        private static void ApplyWaterPulseBuffs(Rectangle barrierHitbox, int sariaLevel, float radius)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) return;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active || (!npc.townNPC && !npc.friendly) || npc.life <= 0 || npc.lifeMax <= 0
                    || npc.dontTakeDamage || npc.immortal
                    || !IntersectsBarrierCircle(barrierHitbox, npc.Hitbox, radius)
                    || !npc.GetGlobalNPC<VeilNPC>().TryReceiveWaterPulse()) continue;

                npc.AddBuff(ModContent.BuffType<Veil>(), 3 * 60 * 60);
                LifeDewBuff.ApplyToNPC(npc, sariaLevel, WaterLifeDewDurationTicks);
                npc.netUpdate = true;
            }
        }

        internal static bool HealHandFriendlyNPCs(Rectangle barrierHitbox, int sariaLevel)
        {
            return HealFriendlyNPCs(
                barrierHitbox,
                sariaLevel,
                HandOwnerLifeDewDurationTicks,
                barrierHitbox.Width * 0.5f,
                npc => GetTargetPercentHealAmount(npc.lifeMax, sariaLevel + 4, 20));
        }

        internal static bool HealIceFriendlyNPCs(Rectangle barrierHitbox, int sariaLevel)
        {
            return HealFriendlyNPCs(
                barrierHitbox,
                sariaLevel,
                IceOwnerLifeDewDurationTicks,
                HealingRadius,
                npc => GetTargetPercentHealAmount(npc.lifeMax, sariaLevel + 6, 20));
        }

        private static bool HealFriendlyNPCs(
            Rectangle barrierHitbox,
            int sariaLevel,
            int lifeDewDurationTicks,
            float healingRadius,
            Func<NPC, int> getHealAmount,
            bool applyLifeDewOnHeal = true)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                return false;
            }

            bool healedAnyNpc = false;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active
                    || (!npc.townNPC && !npc.friendly)
                    || npc.lifeMax <= 0
                    || npc.life <= 0
                    || npc.life >= npc.lifeMax
                    || npc.dontTakeDamage
                    || npc.immortal
                    || !IntersectsBarrierCircle(barrierHitbox, npc.Hitbox, healingRadius))
                {
                    continue;
                }

                int healAmount = getHealAmount(npc);
                if (npc.GetGlobalNPC<FairyGlobalNPC>().TryHealFromSapphireBarrier(npc, healAmount))
                {
                    if (applyLifeDewOnHeal)
                        LifeDewBuff.ApplyToNPC(npc, sariaLevel, lifeDewDurationTicks);
                    healedAnyNpc = true;
                }
            }

            return healedAnyNpc;
        }

        internal static bool IntersectsBarrierCircle(Rectangle barrierHitbox, Rectangle targetHitbox, float radius)
        {
            Vector2 barrierCenter = new Vector2(barrierHitbox.Center.X, barrierHitbox.Center.Y);
            float closestX = MathHelper.Clamp(barrierCenter.X, targetHitbox.Left, targetHitbox.Right);
            float closestY = MathHelper.Clamp(barrierCenter.Y, targetHitbox.Top, targetHitbox.Bottom);
            float distanceX = barrierCenter.X - closestX;
            float distanceY = barrierCenter.Y - closestY;
            return (distanceX * distanceX) + (distanceY * distanceY) <= radius * radius;
        }

        private static int GetTargetPercentHealAmount(int maxLife, int numerator, int denominator)
        {
            int amount = (int)((long)maxLife * numerator / denominator);
            return amount + 1;
        }
    }
}
