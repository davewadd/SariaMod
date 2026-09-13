using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Buffs
{
    internal static class LifeDewBuff
    {
        internal const int PulseIntervalTicks = 3 * 60;
        internal const int MaximumDurationTicks = 3 * 60 * 60;
        private const int MaximumPriority = 6;

        internal static void ApplyToPlayer(Player player, int priority, int durationTicks)
        {
            ApplyToBuffCollection(
                priority,
                durationTicks,
                player.buffType,
                player.buffTime,
                (type, time) => player.AddBuff(type, time),
                player.DelBuff);
        }

        internal static void ApplyToNPC(NPC npc, int priority, int durationTicks)
        {
            ApplyToBuffCollection(
                priority,
                durationTicks,
                npc.buffType,
                npc.buffTime,
                (type, time) => npc.AddBuff(type, time),
                npc.DelBuff);
        }

        internal static int GetPulseHealAmount(int maxLife, int priority)
        {
            int clampedPriority = Math.Clamp(priority, 0, MaximumPriority);
            int rateUnits = 4
                + (2 * Math.Min(clampedPriority, 3))
                + Math.Max(clampedPriority - 3, 0);
            return (int)((long)maxLife * rateUnits / 400) + 1;
        }

        internal static void UpdatePlayer(Player player, ref int buffIndex, int priority)
        {
            if (Main.GameUpdateCount % PulseIntervalTicks == 0)
            {
                player.Heal(GetPulseHealAmount(player.statLifeMax2, priority));
            }
        }

        internal static void UpdateNPC(NPC npc, ref int buffIndex, int priority)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient
                || npc.buffTime[buffIndex] <= 0
                || Main.GameUpdateCount % PulseIntervalTicks != 0
                || npc.life <= 0
                || npc.life >= npc.lifeMax)
            {
                return;
            }

            int healing = Math.Min(GetPulseHealAmount(npc.lifeMax, priority), npc.lifeMax - npc.life);
            npc.life += healing;
            npc.HealEffect(healing, broadcast: true);
            npc.netUpdate = true;
        }

        internal static int GetPriorityFromBuffType(int buffType)
        {
            if (buffType == ModContent.BuffType<LifeDew>())
            {
                return 0;
            }
            if (buffType == ModContent.BuffType<LifeDewPriority1>())
            {
                return 1;
            }
            if (buffType == ModContent.BuffType<LifeDewPriority2>())
            {
                return 2;
            }
            if (buffType == ModContent.BuffType<LifeDewPriority3>())
            {
                return 3;
            }
            if (buffType == ModContent.BuffType<LifeDewPriority4>())
            {
                return 4;
            }
            if (buffType == ModContent.BuffType<LifeDewPriority5>())
            {
                return 5;
            }
            if (buffType == ModContent.BuffType<LifeDewPriority6>())
            {
                return 6;
            }

            return -1;
        }

        private static void ApplyToBuffCollection(
            int priority,
            int durationTicks,
            int[] buffTypes,
            int[] buffTimes,
            Action<int, int> addBuff,
            Action<int> deleteBuff)
        {
            if (durationTicks <= 0)
            {
                return;
            }

            int incomingPriority = Math.Clamp(priority, 0, MaximumPriority);
            int incomingBuffType = GetBuffType(incomingPriority);
            int existingBuffIndex = -1;
            int existingPriority = -1;

            for (int i = 0; i < buffTypes.Length; i++)
            {
                int candidatePriority = GetPriorityFromBuffType(buffTypes[i]);
                if (candidatePriority >= 0)
                {
                    existingBuffIndex = i;
                    existingPriority = candidatePriority;
                    break;
                }
            }

            if (existingBuffIndex >= 0 && existingPriority > incomingPriority)
            {
                return;
            }

            int newDuration = durationTicks;
            if (existingBuffIndex >= 0 && existingPriority == incomingPriority)
            {
                newDuration = Math.Min(
                    MaximumDurationTicks,
                    buffTimes[existingBuffIndex] + durationTicks);
            }

            if (existingBuffIndex >= 0)
            {
                deleteBuff(existingBuffIndex);
            }

            addBuff(incomingBuffType, Math.Min(MaximumDurationTicks, newDuration));
        }

        private static int GetBuffType(int priority)
        {
            return priority switch
            {
                0 => ModContent.BuffType<LifeDew>(),
                1 => ModContent.BuffType<LifeDewPriority1>(),
                2 => ModContent.BuffType<LifeDewPriority2>(),
                3 => ModContent.BuffType<LifeDewPriority3>(),
                4 => ModContent.BuffType<LifeDewPriority4>(),
                5 => ModContent.BuffType<LifeDewPriority5>(),
                _ => ModContent.BuffType<LifeDewPriority6>()
            };
        }
    }

    public abstract class LifeDewBase : ModBuff
    {
        protected abstract int Priority { get; }

        public override string Texture => "SariaMod/Buffs/LifeDew";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("LifeDew");
            Description.SetDefault("Restores health over time");
            Main.debuff[Type] = false;
            Main.pvpBuff[Type] = true;
            Main.buffNoSave[Type] = true;
            Main.buffNoTimeDisplay[Type] = false;
        }

        public override void Update(Player player, ref int buffIndex)
        {
            LifeDewBuff.UpdatePlayer(player, ref buffIndex, Priority);
        }

        public override void Update(NPC npc, ref int buffIndex)
        {
            LifeDewBuff.UpdateNPC(npc, ref buffIndex, Priority);
        }
    }

    public class LifeDew : LifeDewBase
    {
        protected override int Priority => 0;
    }

    public sealed class LifeDewPriority1 : LifeDewBase
    {
        protected override int Priority => 1;
    }

    public sealed class LifeDewPriority2 : LifeDewBase
    {
        protected override int Priority => 2;
    }

    public sealed class LifeDewPriority3 : LifeDewBase
    {
        protected override int Priority => 3;
    }

    public sealed class LifeDewPriority4 : LifeDewBase
    {
        protected override int Priority => 4;
    }

    public sealed class LifeDewPriority5 : LifeDewBase
    {
        protected override int Priority => 5;
    }

    public sealed class LifeDewPriority6 : LifeDewBase
    {
        protected override int Priority => 6;
    }

    public sealed class LifeDewGlobalBuff : GlobalBuff
    {
        public override void ModifyBuffTip(int type, ref string tip, ref int rare)
        {
            int priority = LifeDewBuff.GetPriorityFromBuffType(type);
            if (priority >= 0)
            {
                tip += $"\nPower of {priority}";
            }
        }

        public override bool PreDraw(
            SpriteBatch spriteBatch,
            int type,
            int buffIndex,
            ref BuffDrawParams drawParams)
        {
            int priority = LifeDewBuff.GetPriorityFromBuffType(type);
            if (priority >= 0)
            {
                const float textScale = 0.65f;
                string priorityText = priority.ToString();
                Vector2 textSize = FontAssets.MouseText.Value.MeasureString(priorityText) * textScale;
                Vector2 textPosition = drawParams.Position + new Vector2(31f, 31f) - textSize;
                Utils.DrawBorderString(spriteBatch, priorityText, textPosition, Color.White, textScale);
            }

            return true;
        }
    }
}
