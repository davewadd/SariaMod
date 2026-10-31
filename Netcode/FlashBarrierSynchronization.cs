using System;
using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items
{
    public partial class FlashBarrier
    {
        private bool networkInitialized;
        private bool networkDirty;
        private bool receivedLifecycle;
        private float authorityState;
        private int networkPhase = -2;
        private int networkPhaseAge;
        private int rechargeTicks;
        private uint phaseRevision = 1;

        private void AdvanceNetworkClock()
        {
            if (networkPhaseAge < 60000) networkPhaseAge++;
            if (Main.netMode == NetmodeID.MultiplayerClient && rechargeTicks > 0) rechargeTicks--;
        }

        private void TrackNetworkPhase()
        {
            int phase = Math.Sign(Projectile.ai[0]);
            if (phase != networkPhase)
            {
                bool initialCore = networkPhase == -2 && phase == 0;
                networkPhase = phase;
                networkPhaseAge = 0;
                if (Main.netMode != NetmodeID.MultiplayerClient && !initialCore) phaseRevision++;
                networkDirty = true;
            }
            authorityState = Projectile.ai[0];
            networkInitialized = true;
        }

        private void SendLifecycle(BinaryWriter writer)
        {
            writer.Write(phaseRevision);
            writer.Write(Projectile.ai[0]);
            writer.Write(networkPhaseAge);
            writer.Write(rechargeTicks);
        }

        private bool ReceiveLifecycle(BinaryReader reader)
        {
            uint revision = reader.ReadUInt32();
            float state = reader.ReadSingle();
            int age = reader.ReadInt32();
            int cooldown = reader.ReadInt32();
            // The Testing Staff preview retains its independent lifetime.
            if (Projectile.ai[1] < 0f) return Main.netMode != NetmodeID.Server;
            if (Main.netMode == NetmodeID.Server)
            {
                // Player-owned projectile spawn/position packets still use the
                // native channel. Only the server authors protection and hits.
                if (networkInitialized) Projectile.ai[0] = authorityState;
                else if (Projectile.ai[1] >= 0f) Projectile.ai[0] = 0f;
                return false;
            }
            uint delta = unchecked(revision - phaseRevision);
            bool newer = !receivedLifecycle || (delta > 0 && delta < 0x80000000u);
            if (!float.IsFinite(state) || state < -1f || state > ExpandedTicks
                || age < 0 || age > 60000 || cooldown < 0 || cooldown > 1800
                || (!newer && delta != 0))
            {
                Projectile.ai[0] = authorityState;
                return false;
            }
            int phase = Math.Sign(state);
            networkPhaseAge = newer && (receivedLifecycle || phase != networkPhase) ? age : Math.Max(networkPhaseAge, age);
            if (!newer && age < networkPhaseAge)
                state = phase > 0 ? Math.Min(state, authorityState) : authorityState;
            phaseRevision = revision;
            networkPhase = phase;
            authorityState = Projectile.ai[0] = state;
            rechargeTicks = newer ? cooldown : Math.Min(rechargeTicks, cooldown);
            receivedLifecycle = networkInitialized = true;
            return true;
        }

        internal void FlushNetworkState()
        {
            if (Main.netMode != NetmodeID.Server || !Projectile.active) return;
            if (!networkDirty && !(Projectile.ai[1] >= 0f && networkPhaseAge % 30 == 0
                && (networkPhase != 0 || networkPhaseAge <= SetupVisualTicks))) return;
            networkDirty = false;
            // Native Projectile.Update only sends for Main.myPlayer. A shield
            // keeps its real owner, so publish the completed server state here.
            NetMessage.SendData(MessageID.SyncProjectile, -1, -1, null, Projectile.whoAmI);
        }
    }
}

namespace SariaMod.Netcode
{
    public sealed class FlashBarrierSynchronization : ModSystem
    {
        public override void PostUpdateProjectiles()
        {
            if (Main.netMode != NetmodeID.Server) return;
            foreach (Projectile projectile in Main.projectile)
                if (projectile.active && projectile.ModProjectile is Items.FlashBarrier barrier)
                    barrier.FlushNetworkState();
        }
    }
}
