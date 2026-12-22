// =============================================================================
// PERMANENT PACKET ID REGISTRY - DO NOT DELETE OR MOVE THIS BLOCK FROM THE TOP.
// =============================================================================
// This registry exists because inserting SyncSariaLevelTo into an auto-numbered
// enum at ID 8 shifted RainOcarinaEffect, SetTime, and SyncTimeTransition onto
// different IDs. That broke the established packet contract.
//
// MANDATORY RULES FOR EVERY PERSON OR AI ADDING A PACKET:
// 1. Read this entire registry before choosing an ID.
// 2. Search the entire repository for SoundMessageType, PacketId, PacketID, and
//    raw packet.Write ID values. The free ranges below are not a substitute for
//    that search.
// 3. Choose a currently unused ID. Never reuse, renumber, reorder, or insert an
//    implicit enum value between existing entries.
// 4. Give the new packet an explicit numeric value.
// 5. Add the new ID and packet name to this registry in the same change.
// 6. Update its writer, reader, relay, NetworkProfiler name, and PacketSchema
//    together. A packet change is incomplete until all of them agree.
// 7. This warning and registry are permanent. They must not be deleted.
//
// CURRENT OCCUPIED IDS (verified 2026-10-30):
//   0  PlaySound
//   1  RemoveBuff
//   2  PlayFrozenHitEffect
//   3  SyncRainSoundState
//   4  StartRain
//   5  SyncBuff
//   6  SyncProjectileState
//   7  SyncSariaLevel
//   8  RainOcarinaEffect
//   9  SetTime
//  10  SyncTimeTransition
//  11  SyncSariaLevelTo
//  12  StartSandstorm
//  13  SandstormOcarinaEffect
//  14  SyncSandstormRepeat
//  15  SyncLinkCable
//  16  SyncSpawnDebug
//  17  SyncSariaCursor / SariaCursorNetworking (intentional same packet)
//  18  RequestRovaEmberSpawn / RovaEmberSpawnNetworking
//  19  RovaLifecycle / RovaLifecycleNetworking
//  20  SyncSariaProgression
//  21  FirePlayerDamageAttempt / FirePlayerDamageNetworking
//  22  DerpyRodSpawnRequest / DerpyRodNetworking
//  23  RETIRED: TestingStaffNPCSpawnRequest. Never reuse this ID.
//  24  PotionAccessorySlotUpdate / PotionAccessoryNetworking
//  25  FlashBarrierReflection / FlashBarrierReflectionNetworking (server to clients)
//  26  TestingStaffBarrierSpawnRequest / TestingStaffBarrierNetworking (client to server)
//  27  FireBlastKnockback / FireBlastKnockbackNetworking (client to server, then native NPC sync)
//  28  SariaRareCloudNetworking (0 server election, 1 elected client snapshot relayed by server)
//  29  TestSaria / TestSariaNetworking (0 spawn request, 1 spawn on attached client,
//      2 remove-all request, 3 remove-all broadcast)
// 200  SyncFogBreath
// 247  TileGlowNetworking (0 radius, 1 tile, 2 join snapshot request, 3 snapshot batch)
//      Applications are server-authored. Snapshot records are 28 bytes, including chill intensity.
//      Subtypes 4/5/6 request, begin and end an atomic thermal-section refresh (UInt16 sectionX/Y).
// 248  PlayerDebuffSyncNetworking
// 249  FireSoundSyncMessage
// 250  SariaSoundSyncMessage
// 251  IceDomeNetworking
// 252  FrozenNPCNetworking / FrozenGoreMarkingNetworking (intentional alias)
// 253  PsychicFieldNetworking (0 summon, 1 owner spawn grant, 2 session, 3 session request,
//      4 native identity bind, 5 dismiss, 6 failed spawn, 7 enemy mark summaries, 8 exact field retirement,
//      9 hit batch, 10 pellet grant, 11 pellet bind, 12 pellet finish, 13 spent pellet, 14 pellet retirement, 15 staff pellets,
//      16 staff field scene, 17 close staff fields)
// 254  HookshotSyncMessage
// 255  TileHeatNetworking
//      Subtype 5 restores current heat on join (32-byte records); all heat messages are server-authored.
//
// CURRENTLY UNASSIGNED RANGES: 30-199 and 201-246.
// Re-scan the whole repository before using any value from those ranges.
// =============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using Terraria.ID;
using SariaMod;
using SariaMod.Buffs;
using Terraria.ModLoader.IO;
using SariaMod.Gores;
using SariaMod.Items.Strange;
using SariaMod.Netcode.SariaSoundSync;
using SariaMod.TileGlow;
using SariaMod.Items.Ruby;
using SariaMod.Netcode;
using SariaMod.Netcode.HookshotNetworking;
using SariaMod.Netcode.FireSoundSync;
using SariaMod.Diagnostics;
using SariaMod.Items.Bands;
using MonoMod.RuntimeDetour.HookGen;

namespace SariaMod
{
    public class SariaMod : Mod
    {
        public static SariaMod Instance { get; private set; }
        // Number of header bytes GetPacket() writes before mod code writes anything.
        // Probed lazily on first outgoing packet so it runs when netID is valid.
        internal static int PacketHeaderSize = -1; // -1 = not yet probed

        private const int MaximumFrozenShatterSoundsPerWindow = 50;
        private const ulong FrozenShatterSoundWindowTicks = 60;
        private static readonly Queue<ulong> FrozenShatterSoundTicks = new Queue<ulong>();

        /// <summary>How many times the sandstorm should auto-restart after ending. Server-authoritative; synced to all clients.</summary>
        public static int SandstormRepeatCount = 0;
        public override void Load()
        {
            Instance = this;
            Diagnostics.SariaDebug.Initialize();

            var sendMethod = typeof(ModPacket).GetMethod(
                "Send",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                new[] { typeof(int), typeof(int) },
                null);
            if (sendMethod != null)
                HookEndpointManager.Add(sendMethod, (Action<SendDelegate, ModPacket, int, int>)OnModPacketSend);
        }
        // Mods unload on a loading thread, where textures and effects may not be freed:
        // whatever does so here or in another Unload queues it for the game's own thread.
        public override void Unload()
        {
            Items.Bands.HookshotPlayer.StopAllHookshotChainSounds();
            Diagnostics.SariaDebug.Shutdown();
            WardensArmorShader.Unload();
            SariaSilhouetteMaskBuilder.ClearCache();
            SariaPowerDownPatternShader.Unload();
            RovaVisualAssets.Unload();
            RovaLavaCoreVisual.Unload();
            FrozenShatterSoundTicks.Clear();
            // Set the static instance back to null when the mod is unloaded.
            // This is good practice to prevent memory leaks and issues on reload.
            Instance = null;
        }

        private delegate void SendDelegate(ModPacket self, int toClient, int ignoreClient);
        private static void OnModPacketSend(SendDelegate orig, ModPacket self, int toClient, int ignoreClient)
        {
            if (!NetworkProfilerUISystem.PacketInspectorEnabled)
            {
                orig(self, toClient, ignoreClient);
                return;
            }

            // Read the packet bytes before Send() seals the stream.
            // Layout: [ushort len][byte msgID=250 (mod packet)][short netID][... payload ...]
            // The payload starts with the first byte the mod code wrote (our packet ID).
            try
            {
                var stream = (System.IO.MemoryStream)self.BaseStream;
                long pos = stream.Position;
                stream.Seek(0, System.IO.SeekOrigin.Begin);
                byte[] raw = stream.ToArray();
                stream.Seek(pos, System.IO.SeekOrigin.Begin);

                // Lazy-probe the header size using a fresh throwaway packet.
                // This runs the first time any mod packet is sent, when netID is live.
                if (PacketHeaderSize < 0)
                {
                    try { PacketHeaderSize = (int)Instance.GetPacket(0).BaseStream.Position; }
                    catch { PacketHeaderSize = 4; } // fallback: ushort(0)+byte(250)+byte(netID)
                }

                // raw[0..PacketHeaderSize-1] = tModLoader header (ushort len + byte 250 + byte/short netID)
                // raw[PacketHeaderSize]       = first mod-written byte = our packet type ID
                // raw[PacketHeaderSize+1..N]  = rest of payload fields
                if (raw.Length > PacketHeaderSize)
                {
                    byte firstByte = raw[PacketHeaderSize];
                    string name = GetPacketName(firstByte);

                    LastSentPacketRecord.Begin(name);
                    LastSentPacketRecord.AddField("packetType", $"{firstByte} ({name})", 1);
                    int payloadStart = PacketHeaderSize + 1;
                    using var br = new System.IO.BinaryReader(
                        new System.IO.MemoryStream(raw, payloadStart, raw.Length - payloadStart, writable: false),
                        System.Text.Encoding.UTF8, leaveOpen: false);
                    Diagnostics.PacketSchema.Replay(firstByte, br);
                }
            }
            catch { /* never break Send() */ }

            orig(self, toClient, ignoreClient);
        }
        public enum SoundMessageType : byte
        {
            PlaySound = 0,
            RemoveBuff = 1,
            PlayFrozenHitEffect = 2,
            SyncRainSoundState = 3,
            StartRain = 4,
            SyncBuff = 5,
            SyncProjectileState = 6,
            SyncSariaLevel = 7,
            RainOcarinaEffect = 8,
            SetTime = 9,
            SyncTimeTransition = 10,
            SyncSariaLevelTo = 11,
            StartSandstorm = 12,
            SandstormOcarinaEffect = 13,
            SyncSandstormRepeat = 14,
            SyncLinkCable = 15,
            SyncSpawnDebug = 16,
            SyncSariaCursor = 17,
            RequestRovaEmberSpawn = 18,
            RovaLifecycle = 19,
            SyncSariaProgression = 20,
            PotionAccessorySlotUpdate = 24,
            SyncFogBreath = 200,
        }
        public override void HandlePacket(BinaryReader reader, int whoAmI)
        {
            // --- Network profiler: measure bytes actually consumed by this packet
            //     using a position delta rather than BaseStream.Length, which may
            //     reflect the full receive buffer and inflate readings. ---
            long _profilerStart = reader.BaseStream.Position;
            byte firstByte = reader.ReadByte();
            try
            {
                DispatchPacket(
                    reader,
                    firstByte,
                    whoAmI,
                    NetworkProfilerUISystem.PacketInspectorEnabled);
            }
            finally
            {
                int consumed = (int)(reader.BaseStream.Position - _profilerStart);
                NetworkProfiler.RecordReceive(firstByte, consumed);
            }
        }

        private void DispatchPacket(
            BinaryReader rawReader,
            byte firstByte,
            int whoAmI,
            bool capturePacketFields)
        {
            // Wrap the raw stream in a RecordingBinaryReader so every Read* call
            // automatically populates LastPacketRecord for the inspector UI.
            RecordingBinaryReader reader = new RecordingBinaryReader(
                rawReader.BaseStream,
                GetPacketName(firstByte),
                capturePacketFields);
            if (firstByte == SariaRareCloudNetworking.PacketId)
            {
                SariaRareCloudNetworking.HandlePacket(reader, whoAmI);
                return;
            }
            if (firstByte == SariaCursorNetworking.PacketId)
            {
                SariaCursorNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == RovaEmberSpawnNetworking.PacketId)
            {
                RovaEmberSpawnNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == RovaLifecycleNetworking.PacketId)
            {
                RovaLifecycleNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == FirePlayerDamageNetworking.PacketId)
            {
                FirePlayerDamageNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == DerpyRodNetworking.PacketId)
            {
                DerpyRodNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == PotionAccessoryNetworking.PacketId)
            {
                PotionAccessoryNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == FlashBarrierReflectionNetworking.PacketId)
            {
                FlashBarrierReflectionNetworking.HandlePacket(reader);
                return;
            }

            if (firstByte == TestingStaffBarrierNetworking.PacketId)
            {
                TestingStaffBarrierNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == FireBlastKnockbackNetworking.PacketId)
            {
                FireBlastKnockbackNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == TestSariaNetworking.PacketId)
            {
                TestSariaNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == SariaSoundSyncMessage.PacketId)
            {
                // If the server receives a sound event from a client, rebroadcast to all OTHER clients (not the sender).
                if (Main.netMode == NetmodeID.Server)
                {
                    byte owner = reader.ReadByte();
                    short identity = reader.ReadInt16();
                    byte soundId = reader.ReadByte();

                    ModPacket packet = GetPacket();
                    packet.Write(SariaSoundSyncMessage.PacketId);
                    packet.Write(owner);
                    packet.Write(identity);
                    packet.Write(soundId);
                    NetworkProfiler.RecordSend(SariaSoundSyncMessage.PacketId, packet);
                    packet.Send(-1, whoAmI); // exclude the sender — they already played the sound locally

                    // On host-and-play the server IS a client too, but only play if the server is not the owner.
                    // The owner already played the sound on their own machine before sending.
                    if (!Main.dedServ && owner != Main.myPlayer)
                    {
                        SariaSoundSyncMessage.PlaySound(owner, identity, (SariaSoundId)soundId);
                    }
                    return;
                }

                SariaSoundSyncMessage.Receive(reader);
                return;
            }

            if (firstByte == Netcode.PlayerDebuffSyncNetworking.PacketId)
            {
                Netcode.PlayerDebuffSyncNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == Netcode.IceDomeNetworking.PacketId)
            {
                Netcode.IceDomeNetworking.HandlePacket(reader);
                return;
            }

            if (firstByte == Netcode.FrozenNPCNetworking.PacketId)
            {
                Netcode.FrozenNPCNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == TileGlowNetworking.PacketId)
            {
                TileGlowNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == TileHeatNetworking.PacketId)
            {
                TileHeatNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == HookshotSyncMessage.PacketId)
            {
                HookshotSyncMessage.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == Netcode.PsychicFieldNetworking.PacketId)
            {
                Netcode.PsychicFieldNetworking.HandlePacket(reader, whoAmI);
                return;
            }

            if (firstByte == FireSoundSyncMessage.PacketId)
            {
                if (Main.netMode == NetmodeID.Server)
                {
                    byte owner = reader.ReadByte();
                    short identity = reader.ReadInt16();
                    byte soundId = reader.ReadByte();

                    ModPacket packet = GetPacket();
                    packet.Write(FireSoundSyncMessage.PacketId);
                    packet.Write(owner);
                    packet.Write(identity);
                    packet.Write(soundId);
                    NetworkProfiler.RecordSend(FireSoundSyncMessage.PacketId, packet);
                    packet.Send(-1, whoAmI); // exclude the sender — they already played the sound locally

                    if (!Main.dedServ && owner != Main.myPlayer)
                    {
                        FireSoundSyncMessage.PlaySound(owner, identity, (FireSoundId)soundId);
                    }
                    return;
                }

                FireSoundSyncMessage.Receive(reader);
                return;
            }

            SoundMessageType type = (SoundMessageType)firstByte;
            
            if (type == SoundMessageType.PlaySound)
            {
                int npcWhoAmI = reader.ReadInt32();
                int soundIndex = reader.ReadInt32();
                NPC npc = Main.npc[npcWhoAmI];
                PlaySound(npc.Center, soundIndex);
            }
            else if (type == SoundMessageType.SyncTimeTransition)
            {
                // Handle Ocarina of Time visual effect sync
                float startHour = reader.ReadSingle();
                float targetHour = reader.ReadSingle();
                byte sourcePlayer = reader.ReadByte(); // Who started the time transition
                
                if (Main.netMode == NetmodeID.Server)
                {
                    // Server received request - broadcast to all clients
                    ModPacket packet = Instance.GetPacket();
                    packet.Write((byte)SoundMessageType.SyncTimeTransition);
                    packet.Write(startHour);
                    packet.Write(targetHour);
                    packet.Write(sourcePlayer);
                    NetworkProfiler.RecordSend((byte)SoundMessageType.SyncTimeTransition, packet);
                    packet.Send(-1, whoAmI); // Send to all except the sender (they already spawned it)
                }
                else if (Main.netMode == NetmodeID.MultiplayerClient)
                {
                    // Client received broadcast - spawn the effect projectile on the local player
                    Player localPlayer = Main.player[Main.myPlayer];
                    if (localPlayer.active && !localPlayer.dead)
                    {
                        // Check if we don't already have the effect active
                        bool hasEffect = false;
                        for (int i = 0; i < Main.maxProjectiles; i++)
                        {
                            if (Main.projectile[i].active && 
                                Main.projectile[i].type == ModContent.ProjectileType<Items.zPearls.OcarinaOfTimeNote>() &&
                                Main.projectile[i].owner == Main.myPlayer)
                            {
                                hasEffect = true;
                                break;
                            }
                        }
                        
                        if (!hasEffect)
                        {
                            // Spawn the effect projectile with time data in ai[]
                            int projIndex = Projectile.NewProjectile(
                                localPlayer.GetSource_FromThis(),
                                localPlayer.Center,
                                Vector2.Zero,
                                ModContent.ProjectileType<Items.zPearls.OcarinaOfTimeNote>(),
                                0,
                                0f,
                                Main.myPlayer,
                                startHour,  // ai[0] = startHour
                                targetHour  // ai[1] = targetHour
                            );
                            
                            // Store source player ID in localAI[1] so we can set their animation
                            if (projIndex >= 0 && projIndex < Main.maxProjectiles)
                            {
                                Main.projectile[projIndex].localAI[0] = 1f; // 1 = received from network
                                Main.projectile[projIndex].localAI[1] = sourcePlayer; // Source player who used ocarina
                            }
                        }
                    }
                }
            }
            else if (type == SoundMessageType.RemoveBuff) // Handle the new buff removal message
            {
                int npcWhoAmI = reader.ReadInt32();
                int npcType = reader.ReadInt32();
                uint lifetime = reader.ReadUInt32();
                if (Main.netMode == NetmodeID.Server)
                {
                    if (npcWhoAmI < 0 || npcWhoAmI >= Main.maxNPCs || !Main.npc[npcWhoAmI].active)
                        return;

                    // On the server, apply the removal.
                    NPC npc = Main.npc[npcWhoAmI];
                    if (npc.type != npcType || lifetime == 0
                        || npc.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime != lifetime) return;
                    int buffIndex = npc.FindBuffIndex(ModContent.BuffType<EnemyFrozen>());
                    if (buffIndex != -1)
                    {
                        npc.DelBuff(buffIndex);
                        npc.netUpdate = true; // Sync the buff removal to all clients.
                        PlayFrozenHitEffect(npc.whoAmI);
                    }
                }
            }
            else if (type == SoundMessageType.PlayFrozenHitEffect)
            {
                int npcWhoAmI = reader.ReadInt32();
                PlayFrozenHitEffect(npcWhoAmI);
            }
            else if (type == SoundMessageType.SyncRainSoundState)
            {
                bool newRainState = reader.ReadBoolean();
                // This ensures the packet is handled on the correct side.
                // In this case, the packet is sent from the server/host to clients.
                if (Main.netMode == NetmodeID.MultiplayerClient)
                {
                    // Find the local player's ModPlayer instance.
                    FairyPlayerMiscEffects modPlayer = Main.player[Main.myPlayer].GetModPlayer<FairyPlayerMiscEffects>();
                    // Call the method in your ModPlayer to update the rain state.
                    modPlayer.ReceiveRainSoundState(newRainState);
                }
                if (Main.netMode != NetmodeID.MultiplayerClient && Main.netMode == NetmodeID.SinglePlayer)
                    {
                        // Find the local player's ModPlayer instance.
                        FairyPlayerMiscEffects modPlayer = Main.player[Main.myPlayer].GetModPlayer<FairyPlayerMiscEffects>();
                        // Call the method in your ModPlayer to update the rain state.
                        modPlayer.ReceiveRainSoundState(newRainState);
                    }
            }
            else if (type == SoundMessageType.StartRain)
            {
                // First byte after message type indicates if this is a request (0) or response (1)
                bool isResponse = reader.ReadBoolean();
                
                if (!isResponse && Main.netMode == NetmodeID.Server)
                {
                    // Server received a REQUEST from a client to toggle rain
                    bool wasRaining = Main.raining;
                    if (Main.raining)
                    {
                        Main.StopRain();
                    }
                    else
                    {
                        Main.StartRain();
                    }
                    
                    // Sync the world data (rain state) to all clients using Terraria's built-in system
                    NetMessage.SendData(MessageID.WorldData);

                    // Broadcast the RESPONSE to all clients for the text message
                    ModPacket responsePacket = Instance.GetPacket();
                    responsePacket.Write((byte)SoundMessageType.StartRain);
                    responsePacket.Write(true); // This is a response
                    responsePacket.Write(wasRaining); // Send what the state WAS (so client knows what changed)
                    NetworkProfiler.RecordSend((byte)SoundMessageType.StartRain, responsePacket);
                    responsePacket.Send(-1, -1);
                }
                else if (isResponse && Main.netMode == NetmodeID.MultiplayerClient)
                {
                    // Client received a RESPONSE - display the appropriate message
                    bool wasRaining = reader.ReadBoolean();
                    if (wasRaining)
                    {
                        Main.NewText("The storm passes for now.", 50, 100, 150);
                    }
                    else
                    {
                        Main.NewText("Another Storm! You played the Ocarina again didn't you?", 50, 100, 150);
                    }
                }
            }
            else if (type == SoundMessageType.RainOcarinaEffect)
            {
                // Handle Rain Ocarina visual effect sync
                if (Main.netMode == NetmodeID.Server)
                {
                    // Server received request - broadcast to all clients
                    ModPacket packet = Instance.GetPacket();
                    packet.Write((byte)SoundMessageType.RainOcarinaEffect);
                    NetworkProfiler.RecordSend((byte)SoundMessageType.RainOcarinaEffect, packet);
                    packet.Send(-1, whoAmI); // Send to all except the sender (they already spawned it)
                }
                else if (Main.netMode == NetmodeID.MultiplayerClient)
                {
                    // Client received broadcast - spawn the effect on the local player
                    Player localPlayer = Main.player[Main.myPlayer];
                    if (localPlayer.active && !localPlayer.dead)
                    {
                        // Check if we don't already have the effect active
                        bool hasEffect = false;
                        for (int i = 0; i < Main.maxProjectiles; i++)
                        {
                            if (Main.projectile[i].active && 
                                Main.projectile[i].type == ModContent.ProjectileType<Items.zPearls.RainOcarinaNote>() &&
                                Main.projectile[i].owner == Main.myPlayer)
                            {
                                hasEffect = true;
                                break;
                            }
                        }
                        
                        if (!hasEffect)
                        {
                            Projectile.NewProjectile(
                                localPlayer.GetSource_FromThis(),
                                localPlayer.Center,
                                Vector2.Zero,
                                ModContent.ProjectileType<Items.zPearls.RainOcarinaNote>(),
                                0,
                                0f,
                                Main.myPlayer
                            );
                        }
                    }
                }
            }
            else if (type == SoundMessageType.StartSandstorm)
            {
                // First byte after message type indicates if this is a request (0) or response (1)
                bool isResponse = reader.ReadBoolean();

                if (!isResponse && Main.netMode == NetmodeID.Server)
                {
                    // Server received a REQUEST from a client to toggle sandstorm
                    bool wasSandstorming = Terraria.GameContent.Events.Sandstorm.Happening;
                    if (wasSandstorming)
                    {
                        Terraria.GameContent.Events.Sandstorm.StopSandstorm();
                    }
                    else
                    {
                        Terraria.GameContent.Events.Sandstorm.StartSandstorm();
                    }

                    // Sync the world data (sandstorm state) to all clients using Terraria's built-in system
                    NetMessage.SendData(MessageID.WorldData);

                    // Broadcast the RESPONSE to all clients for the text message
                    ModPacket responsePacket = Instance.GetPacket();
                    responsePacket.Write((byte)SoundMessageType.StartSandstorm);
                    responsePacket.Write(true); // This is a response
                    responsePacket.Write(wasSandstorming); // Send what the state WAS (so client knows what changed)
                    NetworkProfiler.RecordSend((byte)SoundMessageType.StartSandstorm, responsePacket);
                    responsePacket.Send(-1, -1);
                }
                else if (isResponse && Main.netMode == NetmodeID.MultiplayerClient)
                {
                    // Client received a RESPONSE - display the appropriate message
                    bool wasSandstorming = reader.ReadBoolean();
                    if (wasSandstorming)
                    {
                        Main.NewText("The sands settle...", 200, 170, 100);
                    }
                    else
                    {
                        Main.NewText("The deserts air begins to stir...", 200, 170, 100);
                    }
                }
            }
            else if (type == SoundMessageType.SandstormOcarinaEffect)
            {
                // Handle Oasis Ocarina visual effect sync
                if (Main.netMode == NetmodeID.Server)
                {
                    // Server received request - broadcast to all clients
                    ModPacket packet = Instance.GetPacket();
                    packet.Write((byte)SoundMessageType.SandstormOcarinaEffect);
                    NetworkProfiler.RecordSend((byte)SoundMessageType.SandstormOcarinaEffect, packet);
                    packet.Send(-1, whoAmI); // Send to all except the sender (they already spawned it)
                }
                else if (Main.netMode == NetmodeID.MultiplayerClient)
                {
                    // Client received broadcast - spawn the effect on the local player
                    Player localPlayer = Main.player[Main.myPlayer];
                    if (localPlayer.active && !localPlayer.dead)
                    {
                        // Check if we don't already have the effect active
                        bool hasEffect = false;
                        for (int i = 0; i < Main.maxProjectiles; i++)
                        {
                            if (Main.projectile[i].active &&
                                Main.projectile[i].type == ModContent.ProjectileType<Items.zPearls.SandstormOcarinaNote>() &&
                                Main.projectile[i].owner == Main.myPlayer)
                            {
                                hasEffect = true;
                                break;
                            }
                        }

                        if (!hasEffect)
                        {
                            Projectile.NewProjectile(
                                localPlayer.GetSource_FromThis(),
                                localPlayer.Center,
                                Vector2.Zero,
                                ModContent.ProjectileType<Items.zPearls.SandstormOcarinaNote>(),
                                0,
                                0f,
                                Main.myPlayer
                            );
                        }
                    }
                }
            }
            else if (type == SoundMessageType.SyncSandstormRepeat)
            {
                int newCount = reader.ReadInt32();
                SandstormRepeatCount = newCount;

                if (Main.netMode == NetmodeID.Server)
                {
                    // Broadcast the updated count to all clients
                    ModPacket broadcast = Instance.GetPacket();
                    broadcast.Write((byte)SoundMessageType.SyncSandstormRepeat);
                    broadcast.Write(newCount);
                    broadcast.Send(-1, whoAmI);
                }
            }
            else if (type == SoundMessageType.SyncLinkCable)
            {
                // LinkCable state sync. The SERVER is the machine that runs NPC.SpawnNPC in
                // multiplayer, so the split spawn system (SariaSpawnSystem/ApplyRegionGate)
                // reads FairyPlayer.LinkCable on the server — without this packet the flag
                // only ever flipped on the toggling client and split spawning silently never
                // engaged on dedicated servers. Other clients receive it too so any
                // LinkCable-conditional presentation stays consistent everywhere.
                int playerIndex = reader.ReadInt32("playerIndex");
                bool linkCable = reader.ReadBoolean("linkCable");

                if (playerIndex >= 0 && playerIndex < Main.player.Length)
                {
                    FairyPlayer fp = Main.player[playerIndex].GetModPlayer<FairyPlayer>();
                    fp.LinkCable = linkCable;
                    if (!linkCable)
                        fp.LinkCableTarget = Vector2.Zero;

                    if (Main.netMode == NetmodeID.Server)
                    {
                        // Relay to all other clients (sender already applied it locally).
                        ModPacket relay = Instance.GetPacket();
                        relay.Write((byte)SoundMessageType.SyncLinkCable);
                        relay.Write(playerIndex);
                        relay.Write(linkCable);
                        NetworkProfiler.RecordSend((byte)SoundMessageType.SyncLinkCable, relay);
                        relay.Send(-1, whoAmI);
                    }
                }
            }
            else if (type == SoundMessageType.SyncSpawnDebug)
            {
                // Server → client: the split-spawn accounting lives where NPC.SpawnNPC
                // actually runs (the SERVER in multiplayer), so every cap/fed/slot static
                // the debug panel reads was stale or zero on clients — the panel showed
                // locally-recomputed numbers that never matched what the server's gate
                // was really doing (the "5 where it should have been 6" report). The
                // server pushes its authoritative values to the owner's client on the
                // same ~1s cadence as the split log line; the panel prefers these while
                // they are fresh (see SariaSpawnSystem.ServerDebugFresh).
                SariaSpawnSystem.LastPlayerCap            = reader.ReadInt32("playerCap");
                SariaSpawnSystem.LastSariaCap             = reader.ReadInt32("sariaCap");
                SariaSpawnSystem.LastPlayerFedMaxSpawns   = reader.ReadInt32("playerFed");
                SariaSpawnSystem.LastSariaFedMaxSpawns    = reader.ReadInt32("sariaFed");
                SariaSpawnSystem.LastPlayerRegionSlots    = reader.ReadSingle("playerSlots");
                SariaSpawnSystem.LastSariaRegionSlots     = reader.ReadSingle("sariaSlots");
                SariaSpawnSystem.LastGlobalSlotCount      = reader.ReadSingle("globalSlots");
                SariaSpawnSystem.LastRegionsMerged        = reader.ReadBoolean("merged");
                SariaSpawnSystem.LastServerDebugSyncTime  = Main.GameUpdateCount;
            }
            else if (type == SoundMessageType.SyncBuff)
            {
                int playerIndex = reader.ReadInt32();
                int buffType = reader.ReadInt32();
                int buffTime = reader.ReadInt32();
                // Ensure the buff is only added on the client that received the packet
                if (Main.netMode == NetmodeID.MultiplayerClient)
                {
                    // Apply the buff to the correct player
                    if (Main.player[playerIndex].active)
                    {
                        // The 'quiet' flag prevents the buff from trying to resend a network packet
                        // which would cause an infinite loop.
                        Main.player[playerIndex].AddBuff(buffType, buffTime, quiet: true);
                    }
                }
            }
            else if (type == SariaMod.SoundMessageType.SyncProjectileState)
            {
                int projWhoAmI = reader.ReadInt32();
                int frame = reader.ReadInt32();
                int direction = reader.ReadInt32();
                int frameCounter = reader.ReadInt32(); // ADD THIS LINE
                if (Main.netMode == NetmodeID.MultiplayerClient && projWhoAmI >= 0 && projWhoAmI < Main.maxProjectiles)
                {
                    Projectile projectile = Main.projectile[projWhoAmI];
                    if (projectile.active && projectile.type == ModContent.ProjectileType<Saria>())
                    {
                        projectile.frame = frame;
                        projectile.spriteDirection = direction;
                        projectile.frameCounter = frameCounter; // ADD THIS LINE
                    }
                }
            }
            else if (type == SoundMessageType.SyncSariaLevel)
            {
                // Legacy packet ID 7. Consume its old fixed layout but never
                // apply or relay unauthenticated peer state.
                reader.ReadInt32("legacyPlayerIndex");
                reader.ReadInt32("legacySariaLevel");
                reader.ReadInt32("legacySariaXp");
            }
            else if (type == SoundMessageType.SyncSariaLevelTo)
            {
                // Legacy packet ID 11. The old global-joiner routing was
                // race-prone, so this packet is intentionally ignored.
                reader.ReadInt32("legacySenderIndex");
                reader.ReadInt32("legacySariaLevel");
                reader.ReadInt32("legacySariaXp");
            }
            else if (type == SoundMessageType.SyncSariaProgression)
            {
                int playerIndex = reader.ReadByte("playerIndex");
                int sariaLevel = reader.ReadByte("sariaLevel");
                int sariaXp = reader.ReadInt32("sariaXp");
                int tmPointsUsed = reader.ReadByte("tmPointsUsed");
                byte upgrades = reader.ReadByte("sariaUpgrades");
                int storedPower = reader.ReadInt32("storedPower");
                bool upgrade4 = (upgrades & 1) != 0, upgrade7 = (upgrades & 2) != 0, upgrade9 = (upgrades & 4) != 0;
                bool upgrade5 = (upgrades & 8) != 0, upgrade6 = (upgrades & 16) != 0;

                if (Main.netMode == NetmodeID.Server)
                {
                    // A client may only author the progression belonging to
                    // its authenticated Terraria connection.
                    bool senderIsActive = whoAmI >= 0
                        && whoAmI < Main.maxPlayers
                        && Main.player[whoAmI].active;
                    bool claimAuthorized =
                        SariaProgressionProtocol.IsClientClaimAuthorized(
                            playerIndex,
                            whoAmI,
                            Main.maxPlayers,
                            senderIsActive);
#if DEBUG
                    if (!claimAuthorized)
                    {
                        Diagnostics.SariaDebug.LogSilent(
                            "SariaProgressionNet",
                            $"Rejected progression: claimedPlayer={playerIndex}, sender={whoAmI}, active={senderIsActive}");
                    }
#endif
                    if (!claimAuthorized)
                        return;

                    SariaProgressionSnapshot snapshot =
                        SariaProgressionProtocol.Sanitize(
                            playerIndex,
                            sariaLevel,
                            sariaXp,
                            tmPointsUsed,
                            upgrade4, upgrade7, upgrade9, upgrade5, upgrade6, storedPower);
                    FairyPlayer ownerState = Main.player[whoAmI].Fairy();
                    ownerState.ApplySariaProgressionSnapshot(
                        snapshot.Level,
                        snapshot.Xp,
                        snapshot.TMPointsUsed,
                        snapshot.Upgrade4, snapshot.Upgrade7, snapshot.Upgrade9, snapshot.Upgrade5, snapshot.Upgrade6, snapshot.StoredPower);
#if DEBUG
                    Diagnostics.SariaDebug.LogSilent(
                        "SariaProgressionNet",
                        $"Accepted progression: player={snapshot.PlayerIndex}, level={snapshot.Level}, sender={whoAmI}");
#endif
                    ownerState.SendSariaProgression(-1, whoAmI);
                }
                else if (Main.netMode == NetmodeID.MultiplayerClient
                    && playerIndex >= 0
                    && playerIndex < Main.maxPlayers
                    && playerIndex != Main.myPlayer)
                {
                    SariaProgressionSnapshot snapshot =
                        SariaProgressionProtocol.Sanitize(
                            playerIndex,
                            sariaLevel,
                            sariaXp,
                            tmPointsUsed,
                            upgrade4, upgrade7, upgrade9, upgrade5, upgrade6, storedPower);
                    Main.player[playerIndex].Fairy().ApplySariaProgressionSnapshot(
                        snapshot.Level,
                        snapshot.Xp,
                        snapshot.TMPointsUsed,
                        snapshot.Upgrade4, snapshot.Upgrade7, snapshot.Upgrade9, snapshot.Upgrade5, snapshot.Upgrade6, snapshot.StoredPower);
#if DEBUG
                    Diagnostics.SariaDebug.LogSilent(
                        "SariaProgressionNet",
                        $"Received progression: player={snapshot.PlayerIndex}, level={snapshot.Level}");
#endif
                }
            }
            else if (type == SoundMessageType.SetTime)
            {
                // Ocarina of Time - Set world time
                float targetHour = reader.ReadSingle();

                if (Main.netMode == NetmodeID.Server)
                {
                    // Server: Set the time and sync to all clients
                    SetGameTimeFromHour(targetHour);

                    // Sync world data to all clients
                    NetMessage.SendData(MessageID.WorldData);
                }
            }
            else if (type == SoundMessageType.SyncFogBreath)
            {
                int playerIndex = reader.ReadByte();
                bool showFog = reader.ReadBoolean();

                if (playerIndex >= 0 && playerIndex < Main.maxPlayers && Main.player[playerIndex].active)
                {
                    Main.player[playerIndex].GetModPlayer<FairyPlayer>().ShowFogBreath = showFog;
                }

                // Server forwards to all other clients
                if (Main.netMode == NetmodeID.Server)
                {
                    ModPacket packet = GetPacket();
                    packet.Write((byte)SoundMessageType.SyncFogBreath);
                    packet.Write((byte)playerIndex);
                    packet.Write(showFog);
                    NetworkProfiler.RecordSend((byte)SoundMessageType.SyncFogBreath, packet);
                    packet.Send(-1, whoAmI);
                }
            }
            // SyncTimeTransition is handled earlier in this enum dispatch chain.
        }
        public static SariaMod GetInstance()
        {
            return ModContent.GetInstance<SariaMod>();
        }
        // Generic helper method to play any sound based on its index.
        public static void PlaySound(Vector2 position, int soundIndex)
        {
            using var entityTiming = Performance.PerformanceEntityDiagnostics.Measure(Performance.PerformanceCategory.SariaSound);
            string soundPath;
            if (soundIndex == 6)
            {
                soundPath = "SariaMod/Sounds/Death6";
            }
            else if (soundIndex == 7)
            {
                soundPath = "SariaMod/Sounds/BeatMe";
            }
            else 
            {
                soundPath = "SariaMod/Sounds/Die" + soundIndex;
            }
            SoundEngine.PlaySound(new SoundStyle(soundPath), position);
        }
        public static void PlayFrozenHitEffect(int npcWhoAmI)
        {
            if (npcWhoAmI < 0 || npcWhoAmI >= Main.maxNPCs)
                return;

            if (Main.netMode == NetmodeID.Server)
            {
                ModPacket packet = Instance.GetPacket();
                packet.Write((byte)SoundMessageType.PlayFrozenHitEffect);
                packet.Write(npcWhoAmI);
                NetworkProfiler.RecordSend((byte)SoundMessageType.PlayFrozenHitEffect, packet);
                packet.Send(-1, -1); // Send to all clients
                return;
            }

            NPC npc = Main.npc[npcWhoAmI];
            if (!npc.active)
                return;

            int backGoreType = ModContent.GoreType<IceGore2>();
            Diagnostics.IceGoreTrace.RecordSource(
                "SariaMod.PlayFrozenHitEffect.IceGore2",
                npc.Center,
                $"npc={npcWhoAmI}");
            for (int goreIndex = 0; goreIndex < 3; goreIndex++)
            {
                Gore gore = Gore.NewGorePerfect(
                    npc.GetSource_FromThis(),
                    npc.position,
                    new Vector2(Main.rand.Next(-6, 7), Main.rand.Next(-6, 7)),
                    backGoreType,
                    BurningBodyFlameVisuals.GetNPCIceGoreScale(npc, false, goreIndex));
                gore.light = 0.5f;
            }

            if (TryReserveFrozenShatterSound())
                SoundEngine.PlaySound(SoundID.Item27, npc.Center);
        }

        internal static bool TryReserveFrozenShatterSound()
        {
            ulong currentTick = Main.GameUpdateCount;
            while (FrozenShatterSoundTicks.Count > 0)
            {
                ulong oldestTick = FrozenShatterSoundTicks.Peek();
                bool isInsideWindow = currentTick >= oldestTick
                    && currentTick - oldestTick < FrozenShatterSoundWindowTicks;
                if (isInsideWindow)
                    break;

                FrozenShatterSoundTicks.Dequeue();
            }

            if (FrozenShatterSoundTicks.Count >= MaximumFrozenShatterSoundsPerWindow)
                return false;

            FrozenShatterSoundTicks.Enqueue(currentTick);
            return true;
        }
        
        /// <summary>
        /// Helper method to convert hour (0-24) to Terraria game time format.
        /// Used by Ocarina of Time for time manipulation.
        /// </summary>
        public static void SetGameTimeFromHour(float hour)
        {
            // Clamp hour to 0-24
            hour = Math.Clamp(hour, 0f, 24f);
            if (hour >= 24f) hour = 0f;
            
            // Convert hour to Terraria time
            // Terraria: dayTime=true from 4:30 AM (0 ticks) to 7:30 PM (54000 ticks)
            // Terraria: dayTime=false from 7:30 PM (0 ticks) to 4:30 AM (32400 ticks)
            if (hour >= 4.5f && hour < 19.5f)
            {
                // Daytime (4:30 AM to 7:30 PM)
                Main.dayTime = true;
                Main.time = (hour - 4.5f) / 15.0 * 54000.0;
            }
            else
            {
                // Nighttime (7:30 PM to 4:30 AM)
                Main.dayTime = false;
                float nightHour = hour >= 19.5f ? hour - 19.5f : hour + 4.5f;
                Main.time = nightHour / 9.0 * 32400.0;
            }
        }
                    /// <summary>
                    /// Returns a human-readable name for a packet ID byte.
                    /// </summary>
                    private static string GetPacketName(byte id)
                    {
                        if (id == SariaSoundSyncMessage.PacketId)               return "SariaSoundSync";
                        if (id == Netcode.PlayerDebuffSyncNetworking.PacketId)  return "PlayerDebuffSync";
                        if (id == Netcode.IceDomeNetworking.PacketId)           return "IceDome";
                        if (id == Netcode.FrozenNPCNetworking.PacketId)         return "FrozenNPC";
                        if (id == TileGlowNetworking.PacketId)                  return "TileGlow";
                        if (id == TileHeatNetworking.PacketId)                  return "TileHeat";
                        if (id == HookshotSyncMessage.PacketId)                 return "HookshotSync";
                        if (id == Netcode.PsychicFieldNetworking.PacketId)      return "PsychicField";
                        if (id == SariaCursorNetworking.PacketId)              return "SyncSariaCursor";
                        if (id == RovaEmberSpawnNetworking.PacketId)           return "RequestRovaEmberSpawn";
                        if (id == RovaLifecycleNetworking.PacketId)            return "RovaLifecycle";
                        if (id == FirePlayerDamageNetworking.PacketId)         return "FirePlayerDamageAttempt";
                        if (id == DerpyRodNetworking.PacketId)                 return "DerpyRodSpawnRequest";
                        if (id == PotionAccessoryNetworking.PacketId)          return "PotionAccessorySlotUpdate";
                        if (id == FlashBarrierReflectionNetworking.PacketId)    return "FlashBarrierReflection";
                        if (id == TestingStaffBarrierNetworking.PacketId)       return "TestingStaffBarrierSpawnRequest";
                        if (id == FireBlastKnockbackNetworking.PacketId)         return "FireBlastKnockback";
                        if (id == TestSariaNetworking.PacketId)                  return "TestSaria";
                        if (id == SariaRareCloudNetworking.PacketId)             return "RareCloudSync";
                        if (id == FireSoundSyncMessage.PacketId)                return "FireSoundSync";

                        if (Enum.IsDefined(typeof(SoundMessageType), id))
                            return ((SoundMessageType)id).ToString();

                        return $"Unknown(0x{id:X2})";
                    }

                }
            }
