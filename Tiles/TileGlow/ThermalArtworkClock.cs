using System;
using Terraria;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    // Presentation timestamps share the server's time domain. Gameplay ages
    // continue to use their existing local StartTick values independently.
    internal static class ThermalArtworkClock
    {
        private static bool synchronized;
        private static int serverOffset;
        private static bool hasApplicationTick;
        private static int applicationTick;

        internal static int Now => MapTick((int)Main.GameUpdateCount);

        private static int MapTick(int localTick) => Main.netMode == NetmodeID.MultiplayerClient && synchronized
            ? unchecked(localTick + serverOffset) : localTick;

        internal static int ApplicationTick(int localTick) => hasApplicationTick
            ? applicationTick : MapTick(localTick);

        internal static ApplicationScope UseApplicationTick(int serverStamp) => new(serverStamp);

        internal static void Synchronize(int serverTick)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient) return;
            int localTick = (int)Main.GameUpdateCount;
            // A packet gives a lower bound on current server time, not a new
            // age origin. Never rewind for a delayed snapshot or repeated batch.
            // Keep an established estimate unless the server has advanced beyond it.
            if (!synchronized || unchecked(serverTick - MapTick(localTick)) > 0)
                serverOffset = unchecked(serverTick - localTick);
            synchronized = true;
        }

        internal static void Reset()
        {
            synchronized = hasApplicationTick = false;
            serverOffset = applicationTick = 0;
        }

        internal readonly struct ApplicationScope : IDisposable
        {
            private readonly bool previousHasTick;
            private readonly int previousTick;

            internal ApplicationScope(int serverStamp)
            {
                previousHasTick = hasApplicationTick;
                previousTick = applicationTick;
                hasApplicationTick = true;
                applicationTick = serverStamp;
            }

            public void Dispose()
            {
                hasApplicationTick = previousHasTick;
                applicationTick = previousTick;
            }
        }
    }
}
