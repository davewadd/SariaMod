using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    // Testing Staff options shown under the panel while Test Saria is selected
    // (TestingStaffUIPanel.Saria.cs). Local to this client, like
    // TestingStaffFieldOptions; not saved.
    internal static class TestingStaffSariaOptions
    {
        internal static bool Visible => TestingStaffUISystem.SelectedProjectileIndex == TestingStaffUISystem.TestSariaIndex;

        // All modes stay at the spot where she was placed.
        // Sentry: attacks enemies near her on her own.
        // Attack: attacks like a normal Saria, while her owner holds HealBall.
        // Stand: never attacks.
        // Follow: not pinned; follows you like a normal Saria, in a line behind you.
        internal static TestSariaMode Mode = TestSariaMode.Sentry;

        internal static void CycleMode()
            => Mode = Mode == TestSariaMode.Follow ? TestSariaMode.Sentry : Mode + 1;

        // Player chosen with the cycle button. -1, or a player who left, means you.
        private static int attachedPlayer = -1;

        // The player who spawns the next test Saria and is responsible for her.
        internal static int AttachedPlayer
        {
            get
            {
                if (Main.netMode == NetmodeID.MultiplayerClient && attachedPlayer >= 0
                    && attachedPlayer < Main.maxPlayers && Main.player[attachedPlayer].active)
                    return attachedPlayer;
                return Main.myPlayer;
            }
        }

        // Steps to the next or previous active player, wrapping around.
        internal static void CycleAttachedPlayer(int direction)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || direction == 0) return;
            int current = AttachedPlayer;
            for (int step = 1; step <= Main.maxPlayers; step++)
            {
                int index = ((current + step * System.Math.Sign(direction)) % Main.maxPlayers + Main.maxPlayers) % Main.maxPlayers;
                if (!Main.player[index].active) continue;
                attachedPlayer = index == Main.myPlayer ? -1 : index;
                return;
            }
        }
    }
}
