using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    internal static class FireBlastKnockbackNetworking
    {
        internal const byte PacketId = 27;
        private static readonly ConditionalWeakTable<ModProjectile, HashSet<int>> AppliedHits = new();

        internal static void Send(Projectile source, NPC target, Vector2 nativeImpulse)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || Main.myPlayer != source.owner) return;
            ModPacket packet = ModContent.GetInstance<SariaMod>().GetPacket();
            packet.Write(PacketId);
            packet.Write((byte)source.owner);
            packet.Write(source.identity);
            packet.Write((short)target.whoAmI);
            packet.Write(target.type);
            packet.Write(nativeImpulse.X);
            packet.Write(nativeImpulse.Y);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        internal static void HandlePacket(BinaryReader reader, int sender)
        {
            int owner = reader.ReadByte();
            int identity = reader.ReadInt32();
            int npcIndex = reader.ReadInt16();
            int npcType = reader.ReadInt32();
            Vector2 nativeImpulse = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            if (Main.netMode != NetmodeID.Server || sender != owner || owner >= Main.maxPlayers
                || !Main.player[owner].active || npcIndex < 0 || npcIndex >= Main.maxNPCs) return;
            NPC target = Main.npc[npcIndex];
            if (target.type != npcType) return;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile source = Main.projectile[i];
                if (!source.active || source.owner != owner || source.identity != identity) continue;
                TryApply(source, target, nativeImpulse);
                return;
            }
        }

        internal static bool TryApply(Projectile source, NPC target, Vector2 nativeImpulse)
        {
            if (!source.active || !target.active || target.friendly || target.immortal || target.knockBackResist <= 0f
                || !float.IsFinite(nativeImpulse.X) || !float.IsFinite(nativeImpulse.Y)
                || nativeImpulse.LengthSquared() > 128f * 128f) return false;
            Vector2 direction;
            if (source.ModProjectile is RovaBeamImpactPulse)
                direction = source.rotation.ToRotationVector2();
            else if (source.ModProjectile is Explosion or Explosion2 or Explosion3)
                direction = source.ModProjectile is Explosion3 && source.ai[0] == Explosion3.BeamImpactEruptionMarker
                    ? source.ai[1].ToRotationVector2() : (target.Center - source.Center).SafeNormalize(-Vector2.UnitY);
            else return false;
            // Allow ordinary network motion since the owner's collision, while
            // rejecting corrections unrelated to this projectile's hit volume.
            Rectangle contactArea = target.Hitbox;
            contactArea.Inflate(96, 96);
            if (source.ModProjectile.Colliding(source.Hitbox, contactArea) != true) return false;
            HashSet<int> hits = AppliedHits.GetOrCreateValue(source.ModProjectile);
            if (!hits.Add(target.whoAmI)) return false;
            // Terraria's strike packet precedes this correction. Redirect only
            // that native impulse; do not deal damage or apply knockback twice.
            target.velocity += direction * nativeImpulse.Length() - nativeImpulse;
            target.netUpdate = true;
            return true;
        }
    }
}
