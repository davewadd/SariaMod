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
        private static ulong lastCapacityCheckTick = ulong.MaxValue;
        private static int activeDustCountWithReservations;
        private static ulong lastColdDustBudgetTick = ulong.MaxValue;
        private static int coldDustReservations;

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
    }
}
