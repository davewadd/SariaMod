using System;
using Terraria;

namespace SariaMod
{
    internal static class VisualDustLimiter
    {
        // Cold visuals share a tighter budget than the general visual pool. This
        // keeps Chilled, Frostburn2, and ice-barrier bursts bounded even when many
        // NPCs or projectiles update on the same tick.
        // The cold budget is derived from the local client's configured dust pool.
        // This keeps lower-particle clients lighter without synchronizing a setting
        // or a reservation count over the network.
        private const int ColdDustPoolDivisor = 64;
        // IceBurst's opening frame emits 32 stationary shimmers, 12 drifting
        // shimmers, four radial ring dusts, and five center accents. Reserve
        // enough for two complete opening frames, while keeping this budget
        // separate from chilled WaterBall and ambient cold effects.
        private const int IceBurstDustBudgetPerFrame = 2 * 53;
        // A chilled WaterBall can produce one Snow2/Cold particle, three ball
        // shimmers, and two tile shimmers on its busiest update. Three balls
        // therefore retain their complete normal visual allowance.
        private const int ChilledWaterBallDustBudgetPerFrame = 3 * 6;
        private static ulong lastCapacityCheckTick = ulong.MaxValue;
        private static int activeDustCountWithReservations;
        private static ulong lastColdDustBudgetTick = ulong.MaxValue;
        private static int coldDustReservations;
        private static ulong lastIceBurstDustBudgetTick = ulong.MaxValue;
        private static int iceBurstDustReservations;
        private static ulong lastChilledWaterBallDustBudgetTick = ulong.MaxValue;
        private static int chilledWaterBallDustReservations;

        /// <summary>
        /// Forces the next reservation to recount the live pool. Use this when an
        /// unrestricted burst may have spawned dust after this update's earlier
        /// shared reservations were initialized.
        /// </summary>
        public static void RefreshCapacityCount()
        {
            lastCapacityCheckTick = ulong.MaxValue;
            activeDustCountWithReservations = 0;
        }

        /// <summary>
        /// Reserves one visual dust slot while keeping all participating effects below
        /// half of Terraria's dust pool. Reservations are shared for the current update.
        /// </summary>
        public static bool TryReserveHalfCapacitySlot()
        {
            return TryReserveHalfCapacitySlots(1);
        }

        /// <summary>
        /// Atomically reserves several dust slots for an effect that must spawn as a group.
        /// </summary>
        public static bool TryReserveHalfCapacitySlots(int slots)
        {
            if (slots <= 0)
            {
                return true;
            }

            if (Main.dedServ)
            {
                return false;
            }

            int halfDustLimit = Main.maxDust / 2;
            ulong currentTick = Main.GameUpdateCount;
            if (lastCapacityCheckTick != currentTick)
            {
                lastCapacityCheckTick = currentTick;
                activeDustCountWithReservations = 0;

                for (int i = 0; i < Main.maxDust; i++)
                {
                    if (!Main.dust[i].active)
                    {
                        continue;
                    }

                    activeDustCountWithReservations++;
                    if (activeDustCountWithReservations >= halfDustLimit)
                    {
                        break;
                    }
                }
            }

            if (activeDustCountWithReservations + slots > halfDustLimit)
            {
                return false;
            }

            activeDustCountWithReservations += slots;
            return true;
        }

        // Cues the player reads, such as the Psychic charge stages (Ztarget2),
        // must not vanish because decorative effects filled the shared half of
        // the pool (the user, 2026-11-01: a charge showed no dust at all in big
        // fights with 2600 to 3800 live dust). They take a small per-tick budget
        // of their own instead; Terraria's own pool still bounds them. The
        // charge's busiest tick needs 54.
        private const int CueDustBudgetPerFrame = 64;
        private static ulong lastCueDustBudgetTick = ulong.MaxValue;
        private static int cueDustReservations;

        internal static bool TryReserveCueDustSlot()
        {
            if (Main.dedServ) return false;
            ulong currentTick = Main.GameUpdateCount;
            if (lastCueDustBudgetTick != currentTick)
            {
                lastCueDustBudgetTick = currentTick;
                cueDustReservations = 0;
            }
            if (cueDustReservations >= CueDustBudgetPerFrame) return false;
            cueDustReservations++;
            // Decorative effects later this tick see the slot as taken.
            if (lastCapacityCheckTick == currentTick) activeDustCountWithReservations++;
            return true;
        }

        internal static bool TryReserveColdDustSlot()
        {
            return TryReserveColdDustSlots(1);
        }

        internal static bool TryReserveColdDustSlots(int slots)
        {
            if (slots <= 0)
            {
                return true;
            }

            if (Main.dedServ)
            {
                return false;
            }

            ulong currentTick = Main.GameUpdateCount;
            if (lastColdDustBudgetTick != currentTick)
            {
                lastColdDustBudgetTick = currentTick;
                coldDustReservations = 0;
            }

            int maximumColdDustReservations = Math.Max(1, Main.maxDust / ColdDustPoolDivisor);
            if (coldDustReservations + slots > maximumColdDustReservations)
            {
                return false;
            }

            if (!TryReserveHalfCapacitySlots(slots))
            {
                return false;
            }

            coldDustReservations += slots;
            return true;
        }

        internal static bool TryReserveIceBurstDustSlot()
        {
            return TryReserveIceBurstDustSlots(1);
        }

        internal static bool TryReserveIceBurstDustSlots(int slots)
        {
            return TryReserveBudgetedColdDustSlots(
                slots,
                IceBurstDustBudgetPerFrame,
                ref lastIceBurstDustBudgetTick,
                ref iceBurstDustReservations);
        }

        internal static bool TryReserveChilledWaterBallDustSlot()
        {
            return TryReserveChilledWaterBallDustSlots(1);
        }

        internal static bool TryReserveChilledWaterBallDustSlots(int slots)
        {
            return TryReserveBudgetedColdDustSlots(
                slots,
                ChilledWaterBallDustBudgetPerFrame,
                ref lastChilledWaterBallDustBudgetTick,
                ref chilledWaterBallDustReservations);
        }

        private static bool TryReserveBudgetedColdDustSlots(
            int slots,
            int budget,
            ref ulong lastBudgetTick,
            ref int reservations)
        {
            if (slots <= 0)
                return true;

            if (Main.dedServ)
                return false;

            ulong currentTick = Main.GameUpdateCount;
            if (lastBudgetTick != currentTick)
            {
                lastBudgetTick = currentTick;
                reservations = 0;
            }

            if (reservations + slots > budget
                || !TryReserveHalfCapacitySlots(slots))
            {
                return false;
            }

            reservations += slots;
            return true;
        }
    }
}
