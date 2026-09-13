using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Performance
{
    /// <summary>
    /// Bounds only vanilla Dust and Gore creation during large same-update death
    /// waves. Damage, death callbacks, loot code, special NPC behavior, and
    /// SariaMod's own post-vanilla hit effects remain synchronous. Suppression
    /// uses Terraria's normal full-pool sentinel behavior, so large death waves
    /// can consume a different cosmetic RNG sequence than unrestricted effects.
    /// </summary>
    public sealed class MassDeathVisualBudgetSystem : ModSystem
    {
        private const int UnbudgetedLethalEffectsPerUpdate = 4;
        private const int DustPerBudgetedDeath = 12;
        private const int GorePerBudgetedDeath = 6;
        private const int BudgetedDustPerUpdate = 192;
        private const int BudgetedGorePerUpdate = 96;

        private static ulong budgetTick = ulong.MaxValue;
        private static int eligibleLethalEffectsThisUpdate;
        private static int budgetedDustThisUpdate;
        private static int budgetedGoreThisUpdate;

        private static ulong goreCapacityCheckTick = ulong.MaxValue;
        private static int activeGoreWithReservations;
        private static ulong deathDustCapacityRefreshTick = ulong.MaxValue;

        [System.ThreadStatic]
        private static bool insideLethalVanillaHitEffect;

        [System.ThreadStatic]
        private static bool limitCurrentDeath;

        [System.ThreadStatic]
        private static int currentDeathDustGranted;

        [System.ThreadStatic]
        private static int currentDeathDustSuppressed;

        [System.ThreadStatic]
        private static int currentDeathGoreGranted;

        [System.ThreadStatic]
        private static int currentDeathGoreSuppressed;

        public override void Load()
        {
            ResetState();
            On.Terraria.NPC.VanillaHitEffect_Inner += HookVanillaHitEffectInner;
            On.Terraria.Dust.NewDust += HookNewDust;
            On.Terraria.Gore.NewGore_IEntitySource_Vector2_Vector2_int_float += HookNewGore;
        }

        public override void Unload()
        {
            On.Terraria.NPC.VanillaHitEffect_Inner -= HookVanillaHitEffectInner;
            On.Terraria.Dust.NewDust -= HookNewDust;
            On.Terraria.Gore.NewGore_IEntitySource_Vector2_Vector2_int_float -= HookNewGore;
            ResetState();
        }

        public override void OnWorldLoad()
        {
            ResetState();
        }

        public override void OnWorldUnload()
        {
            ResetState();
        }

        private static void ResetState()
        {
            budgetTick = ulong.MaxValue;
            eligibleLethalEffectsThisUpdate = 0;
            budgetedDustThisUpdate = 0;
            budgetedGoreThisUpdate = 0;
            goreCapacityCheckTick = ulong.MaxValue;
            activeGoreWithReservations = 0;
            deathDustCapacityRefreshTick = ulong.MaxValue;
            insideLethalVanillaHitEffect = false;
            limitCurrentDeath = false;
            currentDeathDustGranted = 0;
            currentDeathDustSuppressed = 0;
            currentDeathGoreGranted = 0;
            currentDeathGoreSuppressed = 0;
        }

        private static void EnsureCurrentBudgetTick()
        {
            ulong currentTick = Main.GameUpdateCount;
            if (budgetTick == currentTick)
                return;

            budgetTick = currentTick;
            eligibleLethalEffectsThisUpdate = 0;
            budgetedDustThisUpdate = 0;
            budgetedGoreThisUpdate = 0;
        }

        private void HookVanillaHitEffectInner(
            On.Terraria.NPC.orig_VanillaHitEffect_Inner orig,
            NPC npc,
            int hitDirection,
            double damage)
        {
            if (Main.dedServ
                || npc == null
                || npc.life > 0)
            {
                orig(npc, hitDirection, damage);
                return;
            }

            EnsureCurrentBudgetTick();
            bool eligibleForMassDeathBudget = !npc.friendly
                && !npc.townNPC
                && !IsBossOrBossPart(npc);
            if (eligibleForMassDeathBudget)
                eligibleLethalEffectsThisUpdate++;

            bool previousInside = insideLethalVanillaHitEffect;
            bool previousLimit = limitCurrentDeath;
            int previousDustGranted = currentDeathDustGranted;
            int previousDustSuppressed = currentDeathDustSuppressed;
            int previousGoreGranted = currentDeathGoreGranted;
            int previousGoreSuppressed = currentDeathGoreSuppressed;

            insideLethalVanillaHitEffect = true;
            limitCurrentDeath = eligibleForMassDeathBudget
                && eligibleLethalEffectsThisUpdate > UnbudgetedLethalEffectsPerUpdate;
            if (limitCurrentDeath && deathDustCapacityRefreshTick != Main.GameUpdateCount)
            {
                deathDustCapacityRefreshTick = Main.GameUpdateCount;
                global::SariaMod.VisualDustLimiter.RefreshCapacityCount();
            }
            currentDeathDustGranted = 0;
            currentDeathDustSuppressed = 0;
            currentDeathGoreGranted = 0;
            currentDeathGoreSuppressed = 0;

            long timingStart = PerformanceProfiler.BeginTiming(PerformanceCategory.VanillaDeathEffects);
            try
            {
                orig(npc, hitDirection, damage);
            }
            finally
            {
                PerformanceProfiler.EndTiming(PerformanceCategory.VanillaDeathEffects, timingStart);
                PerformanceProfiler.IncrementCounter(PerformanceCounter.LethalVanillaHitEffects);
                PerformanceProfiler.IncrementCounter(
                    PerformanceCounter.DeathDustGranted,
                    currentDeathDustGranted);
                PerformanceProfiler.IncrementCounter(
                    PerformanceCounter.DeathDustSuppressed,
                    currentDeathDustSuppressed);
                PerformanceProfiler.IncrementCounter(
                    PerformanceCounter.DeathGoreGranted,
                    currentDeathGoreGranted);
                PerformanceProfiler.IncrementCounter(
                    PerformanceCounter.DeathGoreSuppressed,
                    currentDeathGoreSuppressed);

                insideLethalVanillaHitEffect = previousInside;
                limitCurrentDeath = previousLimit;
                currentDeathDustGranted = previousDustGranted;
                currentDeathDustSuppressed = previousDustSuppressed;
                currentDeathGoreGranted = previousGoreGranted;
                currentDeathGoreSuppressed = previousGoreSuppressed;
            }
        }

        private int HookNewDust(
            On.Terraria.Dust.orig_NewDust orig,
            Vector2 position,
            int width,
            int height,
            int type,
            float speedX,
            float speedY,
            int alpha,
            Color newColor,
            float scale)
        {
            if (!ShouldObserveCurrentCreation())
            {
                return orig(
                    position,
                    width,
                    height,
                    type,
                    speedX,
                    speedY,
                    alpha,
                    newColor,
                    scale);
            }

            if (!limitCurrentDeath)
            {
                int unrestrictedDustIndex = orig(
                    position,
                    width,
                    height,
                    type,
                    speedX,
                    speedY,
                    alpha,
                    newColor,
                    scale);
                if ((uint)unrestrictedDustIndex < (uint)Main.maxDust)
                    currentDeathDustGranted++;
                return unrestrictedDustIndex;
            }

            bool usesLimitedSlot = limitCurrentDeath;
            if ((usesLimitedSlot
                    && (currentDeathDustGranted >= DustPerBudgetedDeath
                        || budgetedDustThisUpdate >= BudgetedDustPerUpdate))
                || !global::SariaMod.VisualDustLimiter.TryReserveHalfCapacitySlot())
            {
                currentDeathDustSuppressed++;
                return Main.maxDust;
            }

            if (usesLimitedSlot)
            {
                currentDeathDustGranted++;
                budgetedDustThisUpdate++;
            }

            int dustIndex = orig(
                position,
                width,
                height,
                type,
                speedX,
                speedY,
                alpha,
                newColor,
                scale);

            if ((uint)dustIndex < (uint)Main.maxDust)
            {
                if (!usesLimitedSlot)
                    currentDeathDustGranted++;
                return dustIndex;
            }

            if (usesLimitedSlot)
            {
                currentDeathDustGranted--;
                budgetedDustThisUpdate--;
            }

            return dustIndex;
        }

        private int HookNewGore(
            On.Terraria.Gore.orig_NewGore_IEntitySource_Vector2_Vector2_int_float orig,
            IEntitySource source,
            Vector2 position,
            Vector2 velocity,
            int type,
            float scale)
        {
            if (!ShouldObserveCurrentCreation())
                return orig(source, position, velocity, type, scale);

            if (!limitCurrentDeath)
            {
                int unrestrictedGoreIndex = orig(source, position, velocity, type, scale);
                if ((uint)unrestrictedGoreIndex < (uint)Main.maxGore)
                    currentDeathGoreGranted++;
                return unrestrictedGoreIndex;
            }

            bool usesLimitedSlot = limitCurrentDeath;
            if ((usesLimitedSlot
                    && (currentDeathGoreGranted >= GorePerBudgetedDeath
                        || budgetedGoreThisUpdate >= BudgetedGorePerUpdate))
                || !TryReserveHalfGoreCapacitySlot())
            {
                currentDeathGoreSuppressed++;
                return Main.maxGore;
            }

            if (usesLimitedSlot)
            {
                currentDeathGoreGranted++;
                budgetedGoreThisUpdate++;
            }

            int goreIndex = orig(source, position, velocity, type, scale);
            if ((uint)goreIndex < (uint)Main.maxGore)
            {
                if (!usesLimitedSlot)
                    currentDeathGoreGranted++;
                return goreIndex;
            }

            if (usesLimitedSlot)
            {
                currentDeathGoreGranted--;
                budgetedGoreThisUpdate--;
            }

            return goreIndex;
        }

        private static bool ShouldObserveCurrentCreation()
        {
            return insideLethalVanillaHitEffect
                && !Main.dedServ;
        }

        private static bool IsBossOrBossPart(NPC npc)
        {
            if (npc.boss
                || ((uint)npc.type < (uint)NPCID.Sets.ShouldBeCountedAsBoss.Length
                    && NPCID.Sets.ShouldBeCountedAsBoss[npc.type]))
                return true;

            int rootIndex = npc.realLife;
            if (rootIndex < 0 || rootIndex >= Main.maxNPCs)
                return false;

            NPC root = Main.npc[rootIndex];
            return root != null
                && (root.boss
                    || ((uint)root.type < (uint)NPCID.Sets.ShouldBeCountedAsBoss.Length
                        && NPCID.Sets.ShouldBeCountedAsBoss[root.type]));
        }

        private static bool TryReserveHalfGoreCapacitySlot()
        {
            ulong currentTick = Main.GameUpdateCount;
            if (goreCapacityCheckTick != currentTick)
            {
                goreCapacityCheckTick = currentTick;
                activeGoreWithReservations = 0;
                int halfGoreLimit = Main.maxGore / 2;

                for (int index = 0; index < Main.maxGore; index++)
                {
                    Gore gore = Main.gore[index];
                    if (gore == null || !gore.active)
                        continue;

                    activeGoreWithReservations++;
                    if (activeGoreWithReservations >= halfGoreLimit)
                        break;
                }
            }

            int limit = Main.maxGore / 2;
            if (activeGoreWithReservations + 1 > limit)
                return false;

            activeGoreWithReservations++;
            return true;
        }
    }
}
