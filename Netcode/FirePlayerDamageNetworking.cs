using System;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Items.Ruby;
using SariaMod.TileGlow;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    public static class FirePlayerDamageNetworking
    {
        public const byte PacketId = 21;

        public static bool SendRovaBeamDamageAttempt(
            Player target,
            Projectile sourceProjectile,
            int damage,
            int hitDirection,
            Vector2 beamImpulse)
        {
            if (sourceProjectile == null)
                return false;

            PlayerDeathReason reason = PlayerDeathReason.ByProjectile(
                sourceProjectile.owner,
                sourceProjectile.whoAmI);
            return SendDamageAttempt(
                FirePlayerDamageKind.RovaBeam,
                target,
                damage,
                hitDirection,
                beamImpulse,
                sourceProjectile.owner,
                RovaProjectileLink.GetHandle(sourceProjectile),
                reason);
        }

        public static bool SendHeatedTileDamageAttempt(Player target, int damage)
        {
            if (target == null)
                return false;

            PlayerDeathReason reason = PlayerDeathReason.ByCustomReason(
                target.name + " was scorched by Rova's fire.");
            return SendDamageAttempt(
                FirePlayerDamageKind.HeatedTile,
                target,
                damage,
                0,
                Vector2.Zero,
                -1,
                -1,
                reason);
        }

        public static void HandlePacket(BinaryReader reader, int whoAmI)
        {
            // This packet is server-to-victim only. A client cannot submit or
            // relay a damage attempt through the server.
            if (Main.netMode != NetmodeID.MultiplayerClient)
                return;

            if (!TryReadHeader(reader, out FirePlayerDamageAttemptHeader header)
                || !FirePlayerDamagePacketPolicy.IsValid(
                    header,
                    Main.maxPlayers,
                    Main.maxProjectiles)
                || !FirePlayerDamagePacketPolicy.IsExactRecipient(
                    header.TargetPlayer,
                    Main.myPlayer,
                    Main.maxPlayers))
            {
                return;
            }

            Player target = Main.player[header.TargetPlayer];
            if (target == null || !target.active || target.dead)
                return;

            PlayerDeathReason reason;
            try
            {
                reason = PlayerDeathReason.FromReader(reader);
            }
            catch
            {
                // A malformed or truncated packet must never damage a player.
                return;
            }

            if (header.Kind == FirePlayerDamageKind.RovaBeam)
            {
                Projectile localBeam = RovaProjectileLink.Find<RovaBeam>(
                    header.SourceOwner,
                    header.SourceProjectileHandle);
                if (localBeam != null)
                {
                    reason = PlayerDeathReason.ByProjectile(
                        header.SourceOwner,
                        localBeam.whoAmI);
                }
                else
                {
                    // Keep the serialized projectile type/death text, but do
                    // not let a server slot number resolve to an unrelated
                    // local projectile if this replica disappeared in transit.
                    reason.SourceProjectileIndex = -1;
                }
            }
            else
            {
                // The server's exact hot-tile collision also proves direct
                // Burning2 contact. Refresh it here so a late joiner receives
                // the same direct-contact burn even if the residual heat began
                // before that client received a tile-heat snapshot.
                TileHeatManager.RefreshPlayerTileBurn(
                    target,
                    PlayerTileHeatBurnRules.DirectBurnDurationTicks);
            }

            // The owning client performs Hurt so owner-only dodges, accessory
            // hooks, death, and Terraria's vanilla PlayerHurtV2 sync all follow
            // the same path they use in single player.
            target.Hurt(
                reason,
                header.Damage,
                header.HitDirection,
                false,
                false,
                false,
                -1);

            if (header.Kind == FirePlayerDamageKind.RovaBeam)
            {
                // Single-player Rova applies this after Hurt even when Hurt was
                // blocked by immunity or a dodge. Preserve that exact ordering.
                target.velocity += new Vector2(header.ImpulseX, header.ImpulseY);
                target.immune = true;
                target.immuneNoBlink = true;
                target.immuneTime = Math.Max(target.immuneTime, 30);
            }
        }

        private static bool SendDamageAttempt(
            FirePlayerDamageKind kind,
            Player target,
            int damage,
            int hitDirection,
            Vector2 impulse,
            int sourceOwner,
            int sourceProjectileHandle,
            PlayerDeathReason reason)
        {
            if (Main.netMode != NetmodeID.Server
                || target == null
                || !target.active
                || target.dead)
            {
                return false;
            }

            // Terraria's vanilla PlayerHurtV2 payload stores raw damage in an
            // Int16. Keep the owner, server, and observers on one value even
            // when another mod grants an unusually large maximum life total.
            damage = Math.Min(damage, short.MaxValue);

            FirePlayerDamageAttemptHeader header =
                new FirePlayerDamageAttemptHeader(
                    kind,
                    target.whoAmI,
                    damage,
                    hitDirection,
                    impulse.X,
                    impulse.Y,
                    sourceOwner,
                    sourceProjectileHandle);
            if (!FirePlayerDamagePacketPolicy.IsValid(
                header,
                Main.maxPlayers,
                Main.maxProjectiles))
                return false;

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write((byte)header.Kind);
            packet.Write((byte)header.TargetPlayer);
            packet.Write(header.Damage);
            packet.Write((sbyte)header.HitDirection);
            packet.Write(header.ImpulseX);
            packet.Write(header.ImpulseY);
            packet.Write(header.SourceOwner);
            packet.Write(header.SourceProjectileHandle);
            reason.WriteSelfTo(packet);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send(header.TargetPlayer);
            return true;
        }

        private static bool TryReadHeader(
            BinaryReader reader,
            out FirePlayerDamageAttemptHeader header)
        {
            header = default;
            try
            {
                header = new FirePlayerDamageAttemptHeader(
                    (FirePlayerDamageKind)reader.ReadByte(),
                    reader.ReadByte(),
                    reader.ReadInt32(),
                    reader.ReadSByte(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadInt32(),
                    reader.ReadInt32());
                return true;
            }
            catch (Exception exception) when (
                exception is EndOfStreamException
                || exception is IOException
                || exception is ObjectDisposedException)
            {
                return false;
            }
        }
    }
}
