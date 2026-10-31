using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Diagnostics;

namespace SariaMod.Netcode
{
    public static class FlashBarrierReflectionNetworking
    {
        public const byte PacketId = 25;

        internal static void Publish(Projectile projectile, int previousOwner, int previousIdentity)
        {
            if (Main.netMode != NetmodeID.Server) return;
            // Identity belongs to an owner. Reusing the hostile owner's number
            // could overwrite an unrelated minion or shot belonging to Saria.
            int identity = 0;
            for (; identity < Main.maxProjectiles; identity++)
            {
                bool used = false;
                foreach (Projectile other in Main.projectile)
                    if (other.active && !ReferenceEquals(other, projectile)
                        && other.owner == projectile.owner && other.identity == identity)
                    { used = true; break; }
                if (!used) break;
            }
            int owner = projectile.owner;
            projectile.owner = previousOwner;
            Reassign(projectile, owner, identity);
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write((byte)previousOwner);
            packet.Write(previousIdentity);
            packet.Write(projectile.type);
            packet.Write((byte)projectile.owner);
            packet.Write(projectile.identity);
            NetworkProfiler.RecordSend(PacketId, packet);
            // First re-key the existing hostile projectile on each client.
            // The immediately following native snapshot fills its full state.
            packet.Send();
            NetMessage.SendData(MessageID.SyncProjectile, -1, -1, null, projectile.whoAmI);
        }

        internal static void Reassign(Projectile projectile, int owner, int identity)
        {
            if (projectile.projUUID >= 0 && projectile.projUUID < Main.maxProjectiles)
            {
                Main.projectileIdentity[projectile.owner, projectile.projUUID] = -1;
                projectile.projUUID = identity;
                Main.projectileIdentity[owner, identity] = projectile.whoAmI;
            }
            projectile.owner = owner;
            projectile.identity = identity;
            PsychicPelletSources.Reassign(projectile);
        }

        public static void HandlePacket(BinaryReader reader)
        {
            int previousOwner = reader.ReadByte();
            int previousIdentity = reader.ReadInt32();
            int type = reader.ReadInt32();
            int owner = reader.ReadByte();
            int identity = reader.ReadInt32();
            // Clients never author hostile-projectile reflection or damage.
            if (Main.netMode != NetmodeID.MultiplayerClient || owner >= Main.maxPlayers
                || identity < 0 || identity >= Main.maxProjectiles || previousIdentity < 0) return;
            foreach (Projectile projectile in Main.projectile)
                if (projectile.active && projectile.type == type
                    && projectile.owner == previousOwner && projectile.identity == previousIdentity)
                {
                    Reassign(projectile, owner, identity);
                    return;
                }
        }
    }
}
