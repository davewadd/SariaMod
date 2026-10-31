using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    public sealed class IceFrostSyncPlayer : ModPlayer
    {
        private int lastSnapshotTick = int.MinValue;
        private int lastSectionSnapshotTick = int.MinValue;
        private bool requestPending;

        public override void Initialize()
        {
            lastSnapshotTick = int.MinValue;
            lastSectionSnapshotTick = int.MinValue;
            requestPending = false;
        }

        public override void OnEnterWorld(Player player)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient && player.whoAmI == Main.myPlayer)
                requestPending = true;
        }

        public override void PostUpdate()
        {
            // Engine packet49 invokes OnEnterWorld before Spawn sends packet12.
            // Wait for the first player update so the server activates us first.
            if (!requestPending || Main.netMode != NetmodeID.MultiplayerClient
                || Player.whoAmI != Main.myPlayer || !Player.active) return;
            requestPending = false;
            // This request restores both frost and heat through the server.
            TileGlowNetworking.RequestSnapshot();
        }

        // Per connection, so reconnecting in a reused player slot can sync again.
        // Normal clients request once; repeated requests cannot flood the server.
        internal bool TryBeginSnapshot()
        {
            int tick = (int)Main.GameUpdateCount;
            if (lastSnapshotTick != int.MinValue && (long)tick - lastSnapshotTick >= 0
                && (long)tick - lastSnapshotTick < 300) return false;
            lastSnapshotTick = tick;
            return true;
        }

        internal bool TryBeginSectionSnapshot()
        {
            int tick = (int)Main.GameUpdateCount;
            if (lastSectionSnapshotTick != int.MinValue && (long)tick - lastSectionSnapshotTick >= 0
                && (long)tick - lastSectionSnapshotTick < 15) return false;
            lastSectionSnapshotTick = tick;
            return true;
        }
    }
}
