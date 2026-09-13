using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    /// <summary>
    /// Requests that the owning client create a server-authorized Rova Ember.
    /// This keeps the projectile in that player's identity namespace, matching
    /// Terraria's owner-authoritative projectile synchronization contract.
    /// </summary>
    internal static class RovaEmberSpawnNetworking
    {
        public const byte PacketId = 18;

        private const int MaximumDamage =
            SariaCombatExtensions.MaximumNetworkSariaDamageScale / 4;
        private const float MaximumVelocity = 64f;
        private const float WorldBoundsMargin = 2048f;
        private static readonly ulong[] NextEventIdByOwner =
            new ulong[Main.maxPlayers];
        private static readonly RovaEmberEventDeduplicator EventDeduplicator =
            new RovaEmberEventDeduplicator(Main.maxPlayers);

        internal static void Reset()
        {
            System.Array.Clear(
                NextEventIdByOwner,
                0,
                NextEventIdByOwner.Length);
            EventDeduplicator.Clear();
        }

        internal static bool SendSpawnRequest(
            int owner,
            RovaEmberSourceKind sourceKind,
            Vector2 position,
            Vector2 velocity,
            int damage)
        {
            if (Main.netMode != NetmodeID.Server
                || !IsValidRequest(owner, sourceKind, position, velocity, damage)
                || !Main.player[owner].active)
            {
                return false;
            }

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            RovaEmberSpawnPacketCodec.Write(
                packet,
                new RovaEmberSpawnMessage(
                    owner,
                    NextEventId(owner),
                    (byte)sourceKind,
                    position.X,
                    position.Y,
                    velocity.X,
                    velocity.Y,
                    damage));
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send(owner);
            return true;
        }

        internal static bool TrySpawnLocally(
            int owner,
            RovaEmberSourceKind sourceKind,
            Vector2 position,
            Vector2 velocity,
            int damage)
        {
            if (Main.netMode == NetmodeID.Server
                || owner != Main.myPlayer
                || !IsValidRequest(owner, sourceKind, position, velocity, damage)
                || !Main.player[owner].active)
            {
                return false;
            }

            string sourceContext = sourceKind == RovaEmberSourceKind.CenterOverheat
                ? "SariaRovaCenterOverheat"
                : "SariaTileHeat";
            int projectileIndex = RovaEmber.SpawnWithSourceMetadata(
                new EntitySource_Misc(sourceContext),
                position,
                velocity,
                damage,
                owner,
                sourceKind);

            return projectileIndex >= 0
                && projectileIndex < Main.maxProjectiles
                && Main.projectile[projectileIndex].active
                && Main.projectile[projectileIndex].ModProjectile is RovaEmber;
        }

        internal static void HandlePacket(BinaryReader reader, int whoAmI)
        {
            // This is a one-way server event. Reject a client-forged packet
            // before touching its payload, including malformed/truncated data.
            if (Main.netMode != NetmodeID.MultiplayerClient
                || !RovaEmberSpawnPacketCodec.TryRead(
                    reader,
                    out RovaEmberSpawnMessage message))
            {
                return;
            }

            int owner = message.Owner;
            RovaEmberSourceKind sourceKind =
                (RovaEmberSourceKind)message.SourceKind;
            Vector2 position = new Vector2(
                message.PositionX,
                message.PositionY);
            Vector2 velocity = new Vector2(
                message.VelocityX,
                message.VelocityY);

            // Clients have no direct connection to each other, so a packet
            // received in client mode came through the authoritative server.
            if (!RovaEmberSpawnPacketPolicy.IsExactRecipient(
                    owner,
                    Main.myPlayer,
                    Main.maxPlayers)
                || !RovaEmberSpawnPacketPolicy.IsValid(
                    message,
                    Main.maxPlayers,
                    MaximumDamage,
                    MaximumVelocity,
                    -WorldBoundsMargin,
                    Main.maxTilesX * 16f + WorldBoundsMargin,
                    -WorldBoundsMargin,
                    Main.maxTilesY * 16f + WorldBoundsMargin)
                || !EventDeduplicator.TryAccept(owner, message.EventId))
            {
                return;
            }

            if (!TrySpawnLocally(
                owner,
                sourceKind,
                position,
                velocity,
                message.Damage))
            {
                EventDeduplicator.ReleaseAfterFailedSpawn(
                    owner,
                    message.EventId);
            }
        }

        private static ulong NextEventId(int owner)
        {
            ulong next = NextEventIdByOwner[owner] + 1;
            if (next == 0)
                next = 1;

            NextEventIdByOwner[owner] = next;
            return next;
        }

        private static bool IsValidRequest(
            int owner,
            RovaEmberSourceKind sourceKind,
            Vector2 position,
            Vector2 velocity,
            int damage)
        {
            return RovaEmber.IsRequestedSourceKind(sourceKind)
                && RovaEmberSpawnPacketPolicy.IsValid(
                    new RovaEmberSpawnMessage(
                        owner,
                        1,
                        (byte)sourceKind,
                        position.X,
                        position.Y,
                        velocity.X,
                        velocity.Y,
                        damage),
                    Main.maxPlayers,
                    MaximumDamage,
                    MaximumVelocity,
                    -WorldBoundsMargin,
                    Main.maxTilesX * 16f + WorldBoundsMargin,
                    -WorldBoundsMargin,
                    Main.maxTilesY * 16f + WorldBoundsMargin);
        }
    }

    public sealed class RovaEmberSpawnNetworkSystem : ModSystem
    {
        public override void OnWorldLoad()
        {
            RovaEmberSpawnNetworking.Reset();
        }

        public override void OnWorldUnload()
        {
            RovaEmberSpawnNetworking.Reset();
        }
    }
}
