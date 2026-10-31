using System;
using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Gores;
using SariaMod.Buffs;
using SariaMod.Diagnostics;
using SariaMod.Items.Sapphire;

namespace SariaMod.Netcode
{
    /// <summary>
    /// Frozen-NPC state and the authoritative healing-bubble hit protocol.
    /// Replaces the old FrozenGoreMarkingNetworking (252) + FrozenNPCTimerNetworking (253).
    /// Sub-type FreezeNPC: first-time freeze — marks NPC blue and starts timer.
    /// Sub-type SyncTimer: re-freeze timer reset only (no redundant mark).
    /// Healing-bubble request/relay keeps freeze application and one damage together.
    /// IceDomeNetworking (251 / RandomSize) stays separate.
    /// </summary>
    public static class FrozenNPCNetworking
    {
        public const byte PacketId = 252;

        private enum SubType : byte
        {
            FreezeNPC  = 0,   // mark + start timer
            SyncTimer  = 1,   // timer reset only (re-freeze)
            HealBubbleHitRequest = 2,
            HealBubbleHitRelay = 3,
            FrozenHitRequest = 4,
        }

        private static uint nextFrozenHit;
        private static int frozenHitDiagnostics;
        private static readonly uint[] lastFrozenHit = new uint[Main.maxPlayers];
        private static readonly Player[] frozenHitOwners = new Player[Main.maxPlayers];

        internal static void ResetFrozenHits(int player = -1)
        {
            if (player < 0)
            {
                nextFrozenHit = 0;
                frozenHitDiagnostics = 0;
                Array.Clear(lastFrozenHit, 0, lastFrozenHit.Length);
                Array.Clear(frozenHitOwners, 0, frozenHitOwners.Length);
            }
            else if (player < Main.maxPlayers)
            {
                lastFrozenHit[player] = 0; frozenHitOwners[player] = null;
                if (player == Main.myPlayer) nextFrozenHit = 0;
            }
        }

        internal static void SendFrozenHitRequest(NPC npc, Projectile projectile, int damage, float knockback, int direction, bool crit)
        {
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId); packet.Write((byte)SubType.FrozenHitRequest);
            packet.Write(npc.whoAmI); packet.Write(npc.type); packet.Write(npc.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime);
            packet.Write(projectile.identity); packet.Write(++nextFrozenHit);
            packet.Write(damage); packet.Write(knockback); packet.Write((sbyte)Math.Sign(direction)); packet.Write(crit);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        private static void LogFrozenHit(string result, int sender, uint sequence, NPC npc, Projectile source, int damage)
        {
            // Bounded diagnostics for comparing a real owner/server session.
            // No per-tick logging or file work on the frozen rendering path.
            if (frozenHitDiagnostics++ >= 48) return;
            NPC root = npc.realLife >= 0 && npc.realLife < Main.maxNPCs ? Main.npc[npc.realLife] : npc;
            SariaMod.Instance?.Logger.Info($"[FrozenHit] result={result} sender={sender} sequence={sequence} " +
                $"npc={npc.whoAmI} type={npc.type} lifetime={npc.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime} " +
                $"root={root?.whoAmI} life={npc.life} rootLife={root?.life} rawDamage={damage} " +
                $"source={source?.identity} sourceDamage={source?.damage} originalDamage={source?.originalDamage} " +
                $"sourceType={source?.ModProjectile?.GetType().Name}.");
        }

        private static void HandleFrozenHitRequest(BinaryReader reader, int sender)
        {
            int slot = reader.ReadInt32(), type = reader.ReadInt32();
            uint lifetime = reader.ReadUInt32();
            int identity = reader.ReadInt32(); uint sequence = reader.ReadUInt32();
            int damage = reader.ReadInt32(); float knockback = reader.ReadSingle();
            int direction = reader.ReadSByte(); bool crit = reader.ReadBoolean();
            if (Main.netMode != NetmodeID.Server || (uint)sender >= Main.maxPlayers || (uint)slot >= Main.maxNPCs
                || identity < 0 || damage <= 0 || !float.IsFinite(knockback) || knockback < 0 || knockback > 1000
                || direction < -1 || direction > 1 || lifetime == 0) return;
            Player player = Main.player[sender];
            if (player?.active != true || player.dead) return;
            if (!ReferenceEquals(frozenHitOwners[sender], player))
            { frozenHitOwners[sender] = player; lastFrozenHit[sender] = 0; }
            if (sequence == 0 || unchecked((int)(sequence - lastFrozenHit[sender])) <= 0) return;
            // Consume even a rejected request so replay cannot hit a later lifetime.
            lastFrozenHit[sender] = sequence;
            NPC npc = Main.npc[slot];
            if (npc?.active != true || npc.life <= 0 || npc.type != type || npc.dontTakeDamage || NpcFrozenController.IsCorpse(npc)
                || !npc.TryGetGlobalNPC(out FairyGlobalNPC fairy) || fairy.FrozenLifetime != lifetime) return;
            NPC root = npc.realLife >= 0 && npc.realLife < Main.maxNPCs && Main.npc[npc.realLife]?.active == true
                ? Main.npc[npc.realLife] : npc;
            Projectile projectile = null;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile candidate = Main.projectile[i];
                if (candidate?.active == true && candidate.owner == sender && candidate.identity == identity)
                { projectile = candidate; break; }
            }
            if (projectile == null || projectile.damage <= 0 || !SapphireColdStatus.FreezesOnDeath(projectile)
                || projectile.ModProjectile is HealBubble)
            {
                // The owner may already have predicted an indefinite freeze.
                // A rejected source must still receive the actual buff/pose state.
                NetMessage.SendData(MessageID.SyncNPC, sender, -1, null, slot);
                if (root != npc) NetMessage.SendData(MessageID.SyncNPC, sender, -1, null, root.whoAmI);
                LogFrozenHit("rejected-source", sender, sequence, npc, projectile, damage);
                return;
            }
            SapphireColdStatus.ApplyAuthoritativeHit(projectile, npc);
            npc.PlayerInteraction(sender);
            // Lethal freezing hits anywhere on a shared-health creature leave
            // the full body. Give observers that scoped gore context before
            // the native hit relay without freezing a surviving leader.
            FairyGlobalNPC rootFairy = root.GetGlobalNPC<FairyGlobalNPC>();
            fairy.FrozenDeathHit = true;
            if (root != npc) rootFairy.FrozenDeathHit = true;
            LogFrozenHit("accepted", sender, sequence, npc, projectile, damage);
            try
            {
                NetMessage.SendData(MessageID.SyncNPC, -1, sender, null, slot);
                if (root != npc) NetMessage.SendData(MessageID.SyncNPC, -1, sender, null, root.whoAmI);
                NpcFrozenHitContext.ApplyNetworkHit(projectile, npc, damage, knockback, direction, crit);
                LogFrozenHit("applied", sender, sequence, npc, projectile, damage);
                NetMessage.SendData(MessageID.DamageNPC, -1, sender, null, slot, damage, knockback, direction, crit ? 1 : 0);
            }
            finally
            {
                fairy.FrozenDeathHit = rootFairy.FrozenDeathHit = false;
                NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, slot);
                if (root != npc) NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, root.whoAmI);
            }
        }

        // ── Send ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Send a first-time hard-freeze request. The server applies the authoritative
        /// EnemyFrozen buff while the owner keeps a quiet local prediction.
        /// </summary>
        public static void SendFreezeNPC(int npcWhoAmI, int ownerPlayerIndex)
        {
            if (Main.netMode == NetmodeID.SinglePlayer) return;

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write((byte)SubType.FreezeNPC);
            packet.Write(npcWhoAmI);
            packet.Write((byte)ownerPlayerIndex);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                packet.Send();                  // client → server, server will relay
            else
                packet.Send(-1, ownerPlayerIndex); // server → all except owner
        }

        /// <summary>
        /// Refresh the short Sapphire chilled visual on the other clients.
        /// </summary>
        public static void SendSyncTimer(int npcWhoAmI, int timerValue)
        {
            if (Main.netMode == NetmodeID.SinglePlayer) return;
            if (npcWhoAmI < 0 || npcWhoAmI >= Main.npc.Length) return;

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write((byte)SubType.SyncTimer);
            packet.Write(npcWhoAmI);
            packet.Write(timerValue);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                packet.Send();
            else
                packet.Send(-1, -1);
        }

        internal static void SendHealBubbleHitRequest(int npcWhoAmI, int projectileIdentity, float knockback, int hitDirection)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || !float.IsFinite(knockback))
                return;

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write((byte)SubType.HealBubbleHitRequest);
            packet.Write(npcWhoAmI);
            packet.Write(projectileIdentity);
            packet.Write(Math.Clamp(knockback, 0f, 20f));
            packet.Write((sbyte)Math.Sign(hitDirection));
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        private static void SendHealBubbleHitRelay(int npcWhoAmI, int owner, int projectileIdentity,
            float knockback, int hitDirection, bool frozen)
        {
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write((byte)SubType.HealBubbleHitRelay);
            packet.Write(npcWhoAmI);
            packet.Write(projectileIdentity);
            packet.Write(knockback);
            packet.Write((sbyte)hitDirection);
            packet.Write((byte)owner);
            packet.Write(frozen);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send(-1, owner);
        }

        // ── Handle ───────────────────────────────────────────────────────────

        public static void HandlePacket(BinaryReader reader, int whoAmI)
        {
            SubType sub = (SubType)reader.ReadByte();

            switch (sub)
            {
                case SubType.FreezeNPC:  HandleFreezeNPC(reader, whoAmI);  break;
                case SubType.SyncTimer:  HandleSyncTimer(reader, whoAmI);  break;
                case SubType.HealBubbleHitRequest: HandleHealBubbleHitRequest(reader, whoAmI); break;
                case SubType.HealBubbleHitRelay: HandleHealBubbleHitRelay(reader); break;
                case SubType.FrozenHitRequest:
                    try { HandleFrozenHitRequest(reader, whoAmI); }
                    catch (Exception error) when (error is EndOfStreamException || error is ObjectDisposedException) { }
                    break;
            }
        }

        private static bool TryReadHealBubbleHit(BinaryReader reader, out int npcIndex,
            out int projectileIdentity, out float knockback, out int direction)
        {
            npcIndex = projectileIdentity = -1;
            knockback = 0f;
            direction = 0;
            try
            {
                npcIndex = reader.ReadInt32();
                projectileIdentity = reader.ReadInt32();
                knockback = reader.ReadSingle();
                direction = reader.ReadSByte();
                return npcIndex >= 0 && npcIndex < Main.maxNPCs && projectileIdentity >= 0
                    && float.IsFinite(knockback) && knockback >= 0f && knockback <= 20f
                    && direction >= -1 && direction <= 1;
            }
            catch (Exception error) when (error is IOException || error is ObjectDisposedException)
            {
                return false;
            }
        }

        private static Projectile FindHealBubble(int owner, int identity)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile != null && projectile.active && projectile.owner == owner
                    && projectile.identity == identity && projectile.ModProjectile is HealBubble)
                    return projectile;
            }
            return null;
        }

        private static bool ApplyHealBubbleFreeze(NPC npc, int owner, bool freeze)
        {
            int frozenBuffType = ModContent.BuffType<EnemyFrozen>();
            if (freeze)
            {
                npc.buffImmune[frozenBuffType] = false;
                npc.AddBuff(frozenBuffType, EnemyFrozen.MaximumBuffTime, true);
            }
            else
            {
                int slot = npc.FindBuffIndex(frozenBuffType);
                if (slot >= 0) npc.DelBuff(slot);
            }

            bool frozen = npc.HasBuff(frozenBuffType);
            if (frozen)
            {
                FrozenNPCVisualManager.MarkNPCAsFrozenLocal(npc.whoAmI);
                if (npc.TryGetGlobalNPC(out FairyGlobalNPC fairyNPC))
                    fairyNPC.SetFreezeInitiator(owner);
            }
            else
            {
                FrozenNPCVisualManager.MarkNPCAsChilledLocal(npc.whoAmI);
            }
            return frozen;
        }

        private static void HandleHealBubbleHitRequest(BinaryReader reader, int sender)
        {
            if (Main.netMode != NetmodeID.Server
                || !TryReadHealBubbleHit(reader, out int npcIndex, out int identity, out float knockback, out int direction)
                || sender < 0 || sender >= Main.maxPlayers)
                return;

            Player owner = Main.player[sender];
            if (owner == null || !owner.active || owner.dead)
                return;
            Projectile projectile = FindHealBubble(sender, identity);
            if (projectile?.ModProjectile is not HealBubble bubble || !bubble.TryConsumeOffensiveHit())
                return;

            NPC npc = Main.npc[npcIndex];
            if (npc == null) return;
            if (npc.boss || npc.life <= 0 || !npc.CanBeChasedBy(projectile)
                || npc.HasBuff(ModContent.BuffType<EnemyFrozen>()))
            {
                // Correct a prediction whose target changed before authority
                // received it. The projectile can never submit another hit.
                npc.netUpdate = true;
                return;
            }

            bool frozen = ApplyHealBubbleFreeze(npc, sender, true);
            npc.PlayerInteraction(sender);
            // Queue the relay before StrikeNPC can send a death/life snapshot.
            // Each observer applies the event before the authoritative snapshot.
            SendHealBubbleHitRelay(npcIndex, sender, identity, knockback, direction, frozen);
            HealBubbleDamageContext.ApplyNetworkHit(npc, knockback, direction, projectile);
            npc.netUpdate = true;
        }

        private static void HandleHealBubbleHitRelay(BinaryReader reader)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient
                || !TryReadHealBubbleHit(reader, out int npcIndex, out int identity, out float knockback, out int direction))
                return;

            int owner;
            bool frozen;
            try
            {
                owner = reader.ReadByte();
                frozen = reader.ReadBoolean();
            }
            catch (Exception error) when (error is IOException || error is ObjectDisposedException)
            {
                return;
            }
            if (owner < 0 || owner >= Main.maxPlayers || owner == Main.myPlayer)
                return;
            Projectile projectile = FindHealBubble(owner, identity);
            if (projectile?.ModProjectile is not HealBubble bubble || !bubble.TryConsumeOffensiveHit())
                return;
            NPC npc = Main.npc[npcIndex];
            if (npc == null || !npc.active || npc.life <= 0)
                return;

            ApplyHealBubbleFreeze(npc, owner, frozen);
            HealBubbleDamageContext.ApplyNetworkHit(npc, knockback, direction, projectile);
        }

        private static void HandleFreezeNPC(BinaryReader reader, int whoAmI)
        {
            int npcWhoAmI   = reader.ReadInt32();
            int ownerPlayer = reader.ReadByte();

            if (Main.netMode == NetmodeID.Server)
            {
                if (npcWhoAmI < 0 || npcWhoAmI >= Main.maxNPCs) return;
                if (whoAmI < 0 || whoAmI >= Main.maxPlayers || !Main.player[whoAmI].active) return;
                NPC npc = Main.npc[npcWhoAmI];
                if (!npc.active || NpcFrozenController.IsBossFamily(npc)) return;
                if (!npc.TryGetGlobalNPC(out FairyGlobalNPC fairyNPC)) return;

                // Keep the existing payload for compatibility, but derive authority
                // from the sender instead of trusting the claimed owner byte.
                ownerPlayer = whoAmI;
                int frozenBuffType = ModContent.BuffType<EnemyFrozen>();
                bool alreadyFrozen = npc.HasBuff(frozenBuffType);

                if (!alreadyFrozen)
                {
                    npc.buffImmune[frozenBuffType] = false;
                    npc.AddBuff(frozenBuffType, EnemyFrozen.MaximumBuffTime, true);
                }

                if (!npc.HasBuff(frozenBuffType))
                {
                    // Native AddBuff can reject a full debuff array. Send the
                    // authoritative chilled fallback to everyone, including the
                    // owner whose local hard-freeze prediction may have succeeded.
                    FrozenNPCVisualManager.MarkNPCAsChilledLocal(npcWhoAmI);
                    npc.netUpdate = true;
                    return;
                }

                FrozenNPCVisualManager.MarkNPCAsFrozenLocal(npcWhoAmI);
                if (!alreadyFrozen || fairyNPC.freezeInitiatorPlayer < 0)
                {
                    fairyNPC.SetFreezeInitiator(ownerPlayer);
                }
                // An accepted repeat also corrects the requesting player's pose.
                npc.netUpdate = true;
            }
            else
            {
                if ((uint)npcWhoAmI >= Main.maxNPCs || !Main.npc[npcWhoAmI].active
                    || NpcFrozenController.IsBossFamily(Main.npc[npcWhoAmI])) return;
                NPC npc = Main.npc[npcWhoAmI];
                int frozen = ModContent.BuffType<EnemyFrozen>();
                npc.buffImmune[frozen] = false;
                npc.AddBuff(frozen, EnemyFrozen.MaximumBuffTime, quiet: true);
                FrozenNPCVisualManager.MarkNPCAsFrozenLocal(npcWhoAmI);
            }
        }

        private static void HandleSyncTimer(BinaryReader reader, int whoAmI)
        {
            int npcWhoAmI  = reader.ReadInt32();
            int timerValue = reader.ReadInt32();

            if (npcWhoAmI < 0 || npcWhoAmI >= Main.npc.Length) return;

            if (Main.netMode == NetmodeID.Server)
            {
                if (whoAmI < 0 || whoAmI >= Main.maxPlayers || !Main.player[whoAmI].active) return;
                if (!Main.npc[npcWhoAmI].active) return;

                // Chilled now affects incoming damage, so the server must retain the
                // same timer that the attacking client and observing clients display.
                FrozenNPCVisualManager.SyncFrozenTimer(npcWhoAmI, 0);

                ModPacket packet = SariaMod.Instance.GetPacket();
                packet.Write(PacketId);
                packet.Write((byte)SubType.SyncTimer);
                packet.Write(npcWhoAmI);
                packet.Write(0);
                packet.Send(-1, whoAmI);
            }
            else
            {
                FrozenNPCVisualManager.SyncFrozenTimer(npcWhoAmI, timerValue);
            }
        }
    }

    // Keep old name as a thin alias so existing call sites outside this PR still compile.
    // Can be removed once all callers are updated.
    [System.Obsolete("Use FrozenNPCNetworking instead.")]
    public static class FrozenGoreMarkingNetworking
    {
        public const byte PacketId = FrozenNPCNetworking.PacketId;
        public static void SendMarkNPCFrozen(int npcWhoAmI) => FrozenNPCNetworking.SendFreezeNPC(npcWhoAmI, Main.myPlayer);
        public static void HandlePacket(BinaryReader reader, int whoAmI) => FrozenNPCNetworking.HandlePacket(reader, whoAmI);
    }
}

