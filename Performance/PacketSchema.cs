using System;
using System.Collections.Generic;
using System.IO;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SariaMod.Items.Bands;
using SariaMod.Netcode;
using SariaMod.Netcode.FireSoundSync;
using SariaMod.Netcode.SariaSoundSync;
using SariaMod.Netcode.HookshotNetworking;
using SariaMod.TileGlow;
using PacketType = SariaMod.SariaMod.SoundMessageType;

namespace SariaMod.Diagnostics
{
    /// <summary>
    /// Describes how to read the fields of every outgoing mod packet so the
    /// sent-packet inspector can show per-field byte breakdowns automatically.
    ///
    /// This is the ONE place that knows each packet's field layout.
    /// When you add a new packet, add a schema entry here — nowhere else.
    ///
    /// "Replay" simply reads the already-written bytes back in the same order
    /// they were written, recording each field into LastSentPacketRecord.
    /// </summary>
    public static class PacketSchema
    {
        // A field descriptor: a name and a reader delegate.
        private delegate object FieldReader(BinaryReader r);
        private readonly struct FieldDef
        {
            public readonly string  Name;
            public readonly int     Bytes;
            public readonly FieldReader Read;
            public FieldDef(string name, int bytes, FieldReader read)
            { Name = name; Bytes = bytes; Read = read; }
        }

        // A schema is an ordered list of fields that mirrors the Write() calls.
        private static readonly Dictionary<byte, Func<BinaryReader, bool>> _schemas = new();

        static PacketSchema()
        {
            // --- helpers ---
            static byte   RB(BinaryReader r) => r.ReadByte();
            static bool   RBool(BinaryReader r) => r.ReadBoolean();
            static short  RS(BinaryReader r) => r.ReadInt16();
            static int    RI(BinaryReader r) => r.ReadInt32();
            static float  RF(BinaryReader r) => r.ReadSingle();

            _schemas[SariaRareCloudNetworking.PacketId] = SariaRareCloudPacketDiagnostics.Replay;

            // Register a flat (non-dispatched) packet by listing field names and sizes.
            void Flat(byte id, params (string name, int bytes, FieldReader read)[] fields)
            {
                _schemas[id] = (r) =>
                {
                    foreach (var (name, bytes, read) in fields)
                    {
                        try
                        {
                            object val = read(r);
                            LastSentPacketRecord.AddField(name, val?.ToString() ?? "null", bytes);
                        }
                        catch { return false; }
                    }
                    return true;
                };
            }

            // ----------------------------------------------------------------
            // 253 = PsychicField, versioned field authority messages.
            // ----------------------------------------------------------------
            _schemas[PsychicFieldNetworking.PacketId] = PsychicFieldPacketDiagnostics.Replay;

            // ----------------------------------------------------------------
            // SoundMessageType packets. Enum members are used as keys so the
            // schema cannot silently drift when a packet is added.
            // ----------------------------------------------------------------
            // 0 = PlaySound: npcWhoAmI(4), soundIndex(4)
            Flat((byte)PacketType.PlaySound, ("npcWhoAmI",  4, r => RI(r)),
                     ("soundIndex", 4, r => RI(r)));

            // 1 = RemoveBuff: target slot, type and lifetime.
            Flat((byte)PacketType.RemoveBuff, ("npcWhoAmI", 4, r => RI(r)),
                ("npcType", 4, r => RI(r)), ("lifetime", 4, r => r.ReadUInt32().ToString()));

            // 2 = PlayFrozenHitEffect: npcWhoAmI(4)
            Flat((byte)PacketType.PlayFrozenHitEffect, ("npcWhoAmI", 4, r => RI(r)));

            // 3 = SyncRainSoundState: rainState(1)
            Flat((byte)PacketType.SyncRainSoundState, ("rainState", 1, r => RBool(r)));

            // 4 = StartRain: isResponse(1) [+ wasRaining(1) if response — handled via sub-dispatch below]
            _schemas[(byte)PacketType.StartRain] = (r) =>
            {
                try
                {
                    bool isResponse = r.ReadBoolean();
                    LastSentPacketRecord.AddField("isResponse", isResponse.ToString(), 1);
                    if (isResponse)
                    {
                        bool wasRaining = r.ReadBoolean();
                        LastSentPacketRecord.AddField("wasRaining", wasRaining.ToString(), 1);
                    }
                    return true;
                }
                catch { return false; }
            };

            // 5 = SyncBuff: playerIndex(4), buffType(4), buffTime(4)
            Flat((byte)PacketType.SyncBuff, ("playerIndex", 4, r => RI(r)),
                     ("buffType",    4, r => RI(r)),
                     ("buffTime",    4, r => RI(r)));

            // 6 = SyncProjectileState: projWhoAmI(4), frame(4), spriteDir(4), frameCounter(4)
            Flat((byte)PacketType.SyncProjectileState, ("projWhoAmI",   4, r => RI(r)),
                     ("frame",        4, r => RI(r)),
                     ("spriteDir",    4, r => RI(r)),
                     ("frameCounter", 4, r => RI(r)));

            // 7 = SyncSariaLevel: playerIndex(4), sariaLevel(4), sariaXp(4)
            Flat((byte)PacketType.SyncSariaLevel, ("playerIndex", 4, r => RI(r)),
                     ("sariaLevel",  4, r => RI(r)),
                     ("sariaXp",     4, r => RI(r)));

            // 8 = RainOcarinaEffect: no payload
            _schemas[(byte)PacketType.RainOcarinaEffect] = (_) => true;

            // 9 = SetTime: targetHour(4)
            Flat((byte)PacketType.SetTime, ("targetHour", 4, r => RF(r)));

            // 10 = SyncTimeTransition: startHour(4), targetHour(4), sourcePlayer(1)
            Flat((byte)PacketType.SyncTimeTransition,
                 ("startHour",    4, r => RF(r)),
                 ("targetHour",   4, r => RF(r)),
                 ("sourcePlayer", 1, r => RB(r)));

            // 11 = SyncSariaLevelTo: senderIndex(4), sariaLevel(4), sariaXp(4)
            Flat((byte)PacketType.SyncSariaLevelTo,
                 ("senderIndex", 4, r => RI(r)),
                 ("sariaLevel",  4, r => RI(r)),
                 ("sariaXp",     4, r => RI(r)));

            // 12 = StartSandstorm: isResponse(1) [+ wasSandstorming(1) if response]
            _schemas[(byte)PacketType.StartSandstorm] = (r) =>
            {
                try
                {
                    bool isResponse = r.ReadBoolean();
                    LastSentPacketRecord.AddField("isResponse", isResponse.ToString(), 1);
                    if (isResponse)
                    {
                        bool wasSandstorming = r.ReadBoolean();
                        LastSentPacketRecord.AddField("wasSandstorming", wasSandstorming.ToString(), 1);
                    }
                    return true;
                }
                catch { return false; }
            };

            // 13 = SandstormOcarinaEffect: no payload
            _schemas[(byte)PacketType.SandstormOcarinaEffect] = (_) => true;

            Flat(FireBlastKnockbackNetworking.PacketId,
                 ("owner", 1, r => RB(r)),
                 ("projectileIdentity", 4, r => RI(r)),
                 ("npcIndex", 2, r => r.ReadInt16().ToString()),
                 ("npcType", 4, r => RI(r)),
                 ("nativeImpulseX", 4, r => RF(r)),
                 ("nativeImpulseY", 4, r => RF(r)));

            // 17 = SyncSariaCursor: owner(1), positionX(4), positionY(4)
            Flat(SariaCursorNetworking.PacketId,
                 ("owner",     1, r => RB(r)),
                 ("positionX", 4, r => RF(r)),
                 ("positionY", 4, r => RF(r)));

            // 18 = RequestRovaEmberSpawn: owner(1), eventId(8),
            // sourceKind(1), positionX/Y(8), velocityX/Y(8), damage(4)
            Flat(RovaEmberSpawnNetworking.PacketId,
                 ("owner",      1, r => RB(r)),
                 ("eventId",    8, r => r.ReadUInt64().ToString()),
                 ("sourceKind", 1, r => RB(r)),
                 ("positionX",  4, r => RF(r)),
                 ("positionY",  4, r => RF(r)),
                 ("velocityX",  4, r => RF(r)),
                 ("velocityY",  4, r => RF(r)),
                 ("damage",     4, r => RI(r)));

            // 19 = RovaLifecycle: subtype-specific exact generation keys.
            _schemas[RovaLifecycleNetworking.PacketId] = (r) =>
            {
                try
                {
                    byte subType = r.ReadByte();
                    LastSentPacketRecord.AddField("subType", subType.ToString(), 1);

                    void CenterKey()
                    {
                        LastSentPacketRecord.AddField("owner", r.ReadByte().ToString(), 1);
                        LastSentPacketRecord.AddField("centerIdentity", r.ReadInt32().ToString(), 4);
                        LastSentPacketRecord.AddField("centerEpoch", r.ReadInt32().ToString(), 4);
                    }

                    void BeamKey()
                    {
                        CenterKey();
                        LastSentPacketRecord.AddField("shotSequence", r.ReadInt32().ToString(), 4);
                        LastSentPacketRecord.AddField("beamIdentity", r.ReadInt32().ToString(), 4);
                    }

                    switch ((RovaLifecycleMessageKind)subType)
                    {
                        case RovaLifecycleMessageKind.CenterAdmissionRequest:
                            LastSentPacketRecord.AddField("owner", r.ReadByte().ToString(), 1);
                            LastSentPacketRecord.AddField("admissionNonce", r.ReadUInt64().ToString(), 8);
                            LastSentPacketRecord.AddField("centerIdentity", r.ReadInt32().ToString(), 4);
                            LastSentPacketRecord.AddField("sariaIdentity", r.ReadInt32().ToString(), 4);
                            LastSentPacketRecord.AddField("positionX", r.ReadSingle().ToString(), 4);
                            LastSentPacketRecord.AddField("positionY", r.ReadSingle().ToString(), 4);
                            LastSentPacketRecord.AddField("persistenceUpgrade", r.ReadBoolean().ToString(), 1);
                            LastSentPacketRecord.AddField("damageScale", r.ReadInt32().ToString(), 4);
                            break;

                        case RovaLifecycleMessageKind.BeamAdmissionRequest:
                            BeamKey();
                            LastSentPacketRecord.AddField("admissionNonce", r.ReadUInt64().ToString(), 8);
                            break;

                        case RovaLifecycleMessageKind.CenterUnsummonRequest:
                            CenterKey();
                            break;

                        case RovaLifecycleMessageKind.RetireCenter:
                            LastSentPacketRecord.AddField("lifecycleRevision", r.ReadUInt64().ToString(), 8);
                            CenterKey();
                            LastSentPacketRecord.AddField("admissionNonce", r.ReadUInt64().ToString(), 8);
                            LastSentPacketRecord.AddField("reason", r.ReadByte().ToString(), 1);
                            LastSentPacketRecord.AddField("spawnEruption", r.ReadBoolean().ToString(), 1);
                            break;

                        case RovaLifecycleMessageKind.RetireBeam:
                            LastSentPacketRecord.AddField("lifecycleRevision", r.ReadUInt64().ToString(), 8);
                            BeamKey();
                            LastSentPacketRecord.AddField("admissionNonce", r.ReadUInt64().ToString(), 8);
                            LastSentPacketRecord.AddField("reason", r.ReadByte().ToString(), 1);
                            break;

                        case RovaLifecycleMessageKind.ManifestRequest:
                            LastSentPacketRecord.AddField("owner", r.ReadByte().ToString(), 1);
                            break;

                        case RovaLifecycleMessageKind.Manifest:
                            LastSentPacketRecord.AddField("owner", r.ReadByte().ToString(), 1);
                            LastSentPacketRecord.AddField("lifecycleRevision", r.ReadUInt64().ToString(), 8);
                            LastSentPacketRecord.AddField("centerPresent", r.ReadBoolean().ToString(), 1);
                            LastSentPacketRecord.AddField("centerIdentity", r.ReadInt32().ToString(), 4);
                            LastSentPacketRecord.AddField("centerEpoch", r.ReadInt32().ToString(), 4);
                            LastSentPacketRecord.AddField("shotSequence", r.ReadInt32().ToString(), 4);
                            LastSentPacketRecord.AddField("activeBeamIdentity", r.ReadInt32().ToString(), 4);
                            LastSentPacketRecord.AddField("beamPresent", r.ReadBoolean().ToString(), 1);
                            break;

                        default:
                            return false;
                    }

                    return true;
                }
                catch
                {
                    return false;
                }
            };

            // 20 = SyncSariaProgression: authenticated owner snapshot.
            Flat((byte)PacketType.SyncSariaProgression,
                 ("playerIndex",   1, r => RB(r)),
                 ("sariaLevel",    1, r => RB(r)),
                 ("sariaXp",       4, r => RI(r)),
                 ("tmPointsUsed",  1, r => RB(r)),
                 ("sariaUpgrades", 1, r => RB(r)),
                 ("storedPower",   4, r => RI(r)));

            // 21 = FirePlayerDamageAttempt: server-validated hit routed only
            // to the affected player, followed by a serialized death reason.
            _schemas[FirePlayerDamageNetworking.PacketId] = (r) =>
            {
                try
                {
                    RecordFields(r,
                        ("sourceKind", 1, r => RB(r)),
                        ("targetPlayer", 1, r => RB(r)),
                        ("damage", 4, r => RI(r)),
                        ("hitDirection", 1, r => r.ReadSByte()),
                        ("impulseX", 4, r => RF(r)),
                        ("impulseY", 4, r => RF(r)),
                        ("sourceOwner", 4, r => RI(r)),
                        ("sourceProjectileHandle", 4, r => RI(r)));

                    long reasonStart = r.BaseStream.Position;
                    PlayerDeathReason reason = PlayerDeathReason.FromReader(r);
                    int reasonBytes = (int)(r.BaseStream.Position - reasonStart);
                    LastSentPacketRecord.AddField(
                        "deathReason",
                        reason.ToString(),
                        reasonBytes);
                    return true;
                }
                catch
                {
                    return false;
                }
            };

            // 22 = DerpyRodSpawnRequest: npcIndex(1), aiMode(1), condition(1),
            // durationSeconds(2), healthPercent(1), positionX/Y(8), spawnCount(2)
            Flat(DerpyRodNetworking.PacketId,
                 ("npcIndex",       1, r => RB(r)),
                 ("aiMode",         1, r => RB(r)),
                 ("condition",      1, r => RB(r)),
                 ("durationSeconds", 2, r => RS(r)),
                 ("healthPercent",   1, r => RB(r)),
                 ("positionX",      4, r => RF(r)),
                 ("positionY",      4, r => RF(r)),
                 ("spawnCount",     2, r => RS(r)));

            // 24 = PotionAccessorySlotUpdate:
            // updateType(1), playerIndex(1), container(1), containerIndex(1),
            // tier(1), slot(1), hasItem(1), followed by optional ItemIO data.
            Flat(PotionAccessoryNetworking.PacketId,
                 ("updateType",     1, r => RB(r)),
                 ("playerIndex",    1, r => RB(r)),
                 ("container",      1, r => RB(r)),
                 ("containerIndex", 1, r => RB(r)),
                 ("tier",           1, r => RB(r)),
                 ("slot",            1, r => RB(r)),
                 ("hasItem",        1, r => RBool(r)));

            Flat(FlashBarrierReflectionNetworking.PacketId,
                 ("previousOwner", 1, r => RB(r)),
                 ("previousIdentity", 4, r => RI(r)),
                 ("projectileType", 4, r => RI(r)),
                 ("owner", 1, r => RB(r)),
                 ("identity", 4, r => RI(r)));

            Flat(TestingStaffBarrierNetworking.PacketId,
                 ("mode", 1, r => RB(r)),
                 ("positionX", 4, r => RF(r)),
                 ("positionY", 4, r => RF(r)),
                 ("velocityX", 4, r => RF(r)),
                 ("velocityY", 4, r => RF(r)),
                 ("damage", 4, r => RI(r)),
                   ("knockback", 4, r => RF(r)),
                   ("spawnCount", 2, r => r.ReadUInt16()));

            // 29 = TestSaria: message(1); spawn request adds target(1), mode(1), x(4), y(4);
            // spawn adds mode(1), x(4), y(4); remove-all messages carry nothing else.
            _schemas[TestSariaNetworking.PacketId] = (r) =>
            {
                try
                {
                    byte message = r.ReadByte();
                    LastSentPacketRecord.AddField("message", message.ToString(), 1);
                    if (message == TestSariaNetworking.SpawnRequestMessage)
                        LastSentPacketRecord.AddField("target", r.ReadByte().ToString(), 1);
                    if (message == TestSariaNetworking.SpawnRequestMessage || message == TestSariaNetworking.SpawnMessage)
                    {
                        LastSentPacketRecord.AddField("mode", r.ReadByte().ToString(), 1);
                        LastSentPacketRecord.AddField("positionX", r.ReadSingle().ToString(), 4);
                        LastSentPacketRecord.AddField("positionY", r.ReadSingle().ToString(), 4);
                    }
                    return true;
                }
                catch { return false; }
            };

            // 200 = SyncFogBreath: playerIndex(1), showFog(1)
            Flat((byte)PacketType.SyncFogBreath,
                 ("playerIndex", 1, r => RB(r)),
                 ("showFog",     1, r => RBool(r)));

            // ----------------------------------------------------------------
            // 248 = PlayerDebuffSync — subtype dispatch
            // ----------------------------------------------------------------
            _schemas[PlayerDebuffSyncNetworking.PacketId] = (r) =>
            {
                try
                {
                    byte sub = r.ReadByte();
                    LastSentPacketRecord.AddField("subType", sub.ToString(), 1);
                    // Both subtypes: playerIndex(1), isFrozen(1)
                    byte playerIndex = r.ReadByte();
                    bool isFrozen    = r.ReadBoolean();
                    LastSentPacketRecord.AddField("playerIndex", playerIndex.ToString(), 1);
                    LastSentPacketRecord.AddField("isFrozen",    isFrozen.ToString(),    1);
                    return true;
                }
                catch { return false; }
            };

            // ----------------------------------------------------------------
            // 249 = FireSoundSync: owner(1), identity(2), soundId(1)
            // ----------------------------------------------------------------
            Flat(FireSoundSyncMessage.PacketId,
                 ("owner",    1, r => RB(r)),
                 ("identity", 2, r => RS(r)),
                 ("soundId",  1, r => RB(r)));

            // ----------------------------------------------------------------
            // 250 = SariaSoundSync: owner(1), identity(2), soundId(1)
            // ----------------------------------------------------------------
            Flat(SariaSoundSyncMessage.PacketId,
                 ("owner",    1, r => RB(r)),
                 ("identity", 2, r => RS(r)),
                 ("soundId",  1, r => RB(r)));

            // ----------------------------------------------------------------
            // 251 = IceDome: npcWhoAmI(4), randomSize(4), excludePlayer(1)
            // ----------------------------------------------------------------
            Flat(IceDomeNetworking.PacketId,
                 ("npcWhoAmI",     4, r => RI(r)),
                 ("randomSize",    4, r => RI(r)),
                 ("excludePlayer", 1, r => RB(r)));

            // ----------------------------------------------------------------
            // 252 = FrozenNPC — subtype dispatch
            // ----------------------------------------------------------------
            _schemas[FrozenNPCNetworking.PacketId] = (r) =>
            {
                try
                {
                    byte sub = r.ReadByte();
                    LastSentPacketRecord.AddField("subType", sub.ToString(), 1);
                    if (sub == 0) // FreezeNPC
                    {
                        int npcWhoAmI     = r.ReadInt32();
                        byte ownerPlayer  = r.ReadByte();
                        LastSentPacketRecord.AddField("npcWhoAmI",   npcWhoAmI.ToString(),    4);
                        LastSentPacketRecord.AddField("ownerPlayer", ownerPlayer.ToString(),  1);
                    }
                    else if (sub == 1) // SyncTimer
                    {
                        int npcWhoAmI  = r.ReadInt32();
                        int timerValue = r.ReadInt32();
                        LastSentPacketRecord.AddField("npcWhoAmI",  npcWhoAmI.ToString(),  4);
                        LastSentPacketRecord.AddField("timerValue", timerValue.ToString(), 4);
                    }
                    else if (sub == 2 || sub == 3) // HealBubbleHitRequest / Relay
                    {
                        RecordFields(r, ("npcWhoAmI", 4, r => RI(r)),
                                        ("projectileIdentity", 4, r => RI(r)),
                                        ("knockback", 4, r => RF(r)),
                                        ("hitDirection", 1, r => r.ReadSByte()));
                        if (sub == 3)
                            RecordFields(r, ("ownerPlayer", 1, r => RB(r)),
                                            ("frozen", 1, r => RBool(r)));
                    }
                    else if (sub == 4) // Freezing hit, one authoritative native strike.
                    {
                        RecordFields(r, ("npcWhoAmI", 4, r => RI(r)), ("npcType", 4, r => RI(r)),
                            ("npcLifetime", 4, r => r.ReadUInt32()), ("projectileIdentity", 4, r => RI(r)),
                            ("sequence", 4, r => r.ReadUInt32()), ("rawDamage", 4, r => RI(r)),
                            ("knockback", 4, r => RF(r)), ("hitDirection", 1, r => r.ReadSByte()),
                            ("critical", 1, r => RBool(r)));
                    }
                    return true;
                }
                catch { return false; }
            };

            // ----------------------------------------------------------------
            // 254 = HookshotSync — subtype dispatch
            // ----------------------------------------------------------------
            _schemas[HookshotSyncMessage.PacketId] = (r) =>
            {
                try
                {
                    byte sub = r.ReadByte();
                    LastSentPacketRecord.AddField("subType", ((HookshotPacketType)sub).ToString(), 1);
                    switch ((HookshotPacketType)sub)
                    {
                        case HookshotPacketType.ArmSync:
                            // playerId(1), rotation(4), hasHook(1), isHolding(1), direction(1)
                            RecordFields(r,("playerId",  1, r => RB(r)),
                                           ("rotation",  4, r => RF(r)),
                                           ("hasHook",   1, r => RBool(r)),
                                           ("isHolding", 1, r => RBool(r)),
                                           ("direction", 1, r => RB(r)));
                            break;
                        case HookshotPacketType.PlaySound:
                            // soundType(1), posX(4), posY(4)
                            RecordFields(r,("soundType", 1, r => RB(r)),
                                           ("posX",      4, r => RF(r)),
                                           ("posY",      4, r => RF(r)));
                            break;
                        case HookshotPacketType.FreezeEnemy:
                        case HookshotPacketType.FreezeEnd:
                            // npcIndex(4)
                            RecordFields(r,("npcIndex", 4, r => RI(r)));
                            break;
                        case HookshotPacketType.KnockbackEnemy:
                            // npcIndex(4), knockX(4), knockY(4), damage(4), direction(4)
                            RecordFields(r,("npcIndex",  4, r => RI(r)),
                                           ("knockX",    4, r => RF(r)),
                                           ("knockY",    4, r => RF(r)),
                                           ("damage",    4, r => RI(r)),
                                           ("direction", 4, r => RI(r)));
                            break;
                        case HookshotPacketType.LaunchEnemy:
                            // npcIndex(4), velX(4), velY(4)
                            RecordFields(r,("npcIndex", 4, r => RI(r)),
                                           ("velX",     4, r => RF(r)),
                                           ("velY",     4, r => RF(r)));
                            break;
                        case HookshotPacketType.ChipDamage:
                            // npcIndex(4), damage(4)
                            RecordFields(r,("npcIndex", 4, r => RI(r)),
                                           ("damage",   4, r => RI(r)));
                            break;
                        case HookshotPacketType.TileImpact:
                            // hookX(4), hookY(4), dustX(4), dustY(4)
                            RecordFields(r,("hookX", 4, r => RF(r)),
                                           ("hookY", 4, r => RF(r)),
                                           ("dustX", 4, r => RF(r)),
                                           ("dustY", 4, r => RF(r)));
                            break;
                        case HookshotPacketType.PlayerPullPosition:
                            // pullX(4), pullY(4), playerId(1)
                            RecordFields(r,("pullX",    4, r => RF(r)),
                                           ("pullY",    4, r => RF(r)),
                                           ("playerId", 1, r => RB(r)));
                            break;
                        case HookshotPacketType.HookAttach:
                            // hookX(4), hookY(4), playerX(4), playerY(4), playerId(1)
                            RecordFields(r,("hookX",    4, r => RF(r)),
                                           ("hookY",    4, r => RF(r)),
                                           ("playerX",  4, r => RF(r)),
                                           ("playerY",  4, r => RF(r)),
                                           ("playerId", 1, r => RB(r)));
                            break;
                        case HookshotPacketType.HookRetract:
                            // hookX(4), hookY(4), ownerId(1)
                            RecordFields(r,("hookX",   4, r => RF(r)),
                                           ("hookY",   4, r => RF(r)),
                                           ("ownerId", 1, r => RB(r)));
                            break;
                        case HookshotPacketType.PlayerPullComplete:
                            // posX(4), posY(4), velX(4), velY(4), playerId(1)
                            RecordFields(r,("posX",     4, r => RF(r)),
                                           ("posY",     4, r => RF(r)),
                                           ("velX",     4, r => RF(r)),
                                           ("velY",     4, r => RF(r)),
                                           ("playerId", 1, r => RB(r)));
                            break;
                        case HookshotPacketType.LoopSoundSync:
                            // playerId(1), isPlaying(1), posX(4), posY(4)
                            RecordFields(r,("playerId",  1, r => RB(r)),
                                           ("isPlaying", 1, r => RBool(r)),
                                           ("posX",      4, r => RF(r)),
                                           ("posY",      4, r => RF(r)));
                            break;
                        case HookshotPacketType.FreezeStart:
                            // playerIndex(4), npcIndex(4), playerX(4), playerY(4), npcX(4), npcY(4)
                            RecordFields(r,("playerIndex", 4, r => RI(r)),
                                           ("npcIndex",   4, r => RI(r)),
                                           ("playerX",    4, r => RF(r)),
                                           ("playerY",    4, r => RF(r)),
                                           ("npcX",       4, r => RF(r)),
                                           ("npcY",       4, r => RF(r)));
                            break;
                        case HookshotPacketType.DealDamageToNPC:
                            // npcIndex(4), damage(4), knockback(4), hitDir(4)
                            RecordFields(r,("npcIndex",  4, r => RI(r)),
                                           ("damage",    4, r => RI(r)),
                                           ("knockback", 4, r => RF(r)),
                                           ("hitDir",    4, r => RI(r)));
                            break;
                        case HookshotPacketType.NPCKilled:
                            // npcIndex(4), killerIndex(4)
                            RecordFields(r,("npcIndex",   4, r => RI(r)),
                                           ("killerIndex",4, r => RI(r)));
                            break;
                    }
                    return true;
                }
                catch { return false; }
            };

            // ----------------------------------------------------------------
            // TileGlow uses ID 247. Stable artwork stamps follow legacy fields.
            // ----------------------------------------------------------------
            _schemas[TileGlowNetworking.PacketId] = (r) =>
            {
                try
                {
                    byte sub = r.ReadByte();
                    LastSentPacketRecord.AddField("subType", sub.ToString(), 1);
                    if (sub == 0)
                        RecordFields(r, ("centerX", 4, r => RF(r)), ("centerY", 4, r => RF(r)),
                            ("radius", 4, r => RF(r)), ("duration", 4, r => RI(r)),
                            ("artworkStamp", 4, r => RI(r)));
                    else if (sub == 1)
                        RecordFields(r, ("tileX", 4, r => RI(r)), ("tileY", 4, r => RI(r)),
                            ("distance", 4, r => RF(r)), ("radius", 4, r => RF(r)), ("duration", 4, r => RI(r)),
                            ("artworkStamp", 4, r => RI(r)));
                    else if (sub == TileGlowNetworking.SubType_SnapshotBatch)
                    {
                        int count = r.ReadUInt16();
                        LastSentPacketRecord.AddField("entryCount", count.ToString(), 2);
                        if (count > TileGlowNetworking.SnapshotBatchSize) return false;
                        for (int i = 0; i < count; i++)
                            RecordFields(r, ($"[{i}].tileX", 2, r => r.ReadUInt16()),
                                ($"[{i}].tileY", 2, r => r.ReadUInt16()), ($"[{i}].wallType", 2, r => r.ReadUInt16()),
                                ($"[{i}].age", 4, r => RI(r)), ($"[{i}].duration", 4, r => RI(r)),
                                ($"[{i}].distance", 4, r => RF(r)), ($"[{i}].radius", 4, r => RF(r)),
                                ($"[{i}].pressureAge", 2, r => RS(r)),
                                ($"[{i}].intensity", 4, r => RF(r)), ($"[{i}].artworkStamp", 4, r => RI(r)));
                    }
                    else if (sub == ThermalSectionSync.Request || sub == ThermalSectionSync.Begin || sub == ThermalSectionSync.End)
                        RecordFields(r, ("sectionX", 2, r => r.ReadUInt16()), ("sectionY", 2, r => r.ReadUInt16()));
                    else if (sub != TileGlowNetworking.SubType_SnapshotRequest) return false;
                    return true;
                }
                catch { return false; }
            };

            _schemas[TileHeatNetworking.PacketId] = (r) =>
            {
                try
                {
                    byte sub = r.ReadByte();
                    LastSentPacketRecord.AddField("subType", sub.ToString(), 1);

                    if (sub == 0)
                    {
                        RecordFields(r,
                            ("centerX", 4, r => RF(r)),
                            ("centerY", 4, r => RF(r)),
                            ("radius", 4, r => RF(r)),
                            ("duration", 4, r => RI(r)),
                            ("owner", 4, r => RI(r)),
                            ("damage", 4, r => RI(r)),
                            ("artworkStamp", 4, r => RI(r)));
                    }
                    else if (sub == 1)
                    {
                        RecordFields(r,
                            ("x", 4, r => RI(r)),
                            ("y", 4, r => RI(r)),
                            ("distFromCenter", 4, r => RF(r)),
                            ("maxRadius", 4, r => RF(r)),
                            ("duration", 4, r => RI(r)),
                            ("artworkStamp", 4, r => RI(r)));
                    }
                    else if (sub == 2)
                    {
                        RecordFields(r,
                            ("tileX", 4, r => RI(r)),
                            ("tileY", 4, r => RI(r)),
                            ("duration", 4, r => RI(r)),
                            ("owner", 4, r => RI(r)),
                            ("damage", 4, r => RI(r)),
                            ("artworkStamp", 4, r => RI(r)));
                    }
                    else if (sub == 3)
                    {
                        RecordFields(r,
                            ("startX", 4, r => RF(r)),
                            ("startY", 4, r => RF(r)),
                            ("endX", 4, r => RF(r)),
                            ("endY", 4, r => RF(r)),
                            ("duration", 4, r => RI(r)),
                            ("owner", 4, r => RI(r)),
                            ("damage", 4, r => RI(r)),
                            ("artworkStamp", 4, r => RI(r)));
                    }
                    else if (sub == TileHeatNetworking.SubType_TerrainArtworkIdentity)
                    {
                        RecordFields(r, ("expectedFlushStamp", 4, r => RI(r)));
                        int count = r.ReadUInt16();
                        LastSentPacketRecord.AddField("entryCount", count.ToString(), 2);
                        if (count > TileHeatNetworking.TerrainArtworkIdentityBatchSize) return false;
                        for (int i = 0; i < count; i++)
                            RecordFields(r, ($"[{i}].x", 2, r => r.ReadUInt16()), ($"[{i}].y", 2, r => r.ReadUInt16()),
                                ($"[{i}].artworkStamp", 4, r => RI(r)));
                    }
                    else if (sub == ThermalArtworkSync.SubType)
                    {
                        byte kind = r.ReadByte();
                        LastSentPacketRecord.AddField("artworkKind", kind.ToString(), 1);
                        RecordFields(r, ("revision", 8, r => r.ReadUInt64()), ("serverTick", 4, r => RI(r)));
                        if (kind == ThermalArtworkSync.Begin)
                            RecordFields(r, ("heatCount", 2, r => r.ReadUInt16()), ("frostCount", 2, r => r.ReadUInt16()));
                        else if (kind != ThermalArtworkSync.End)
                        {
                            if (kind > ThermalArtworkSync.DeltaCold) return false;
                            int count = r.ReadUInt16();
                            LastSentPacketRecord.AddField("entryCount", count.ToString(), 2);
                            if (count > ThermalArtworkSync.BatchSize) return false;
                            bool heat = kind == ThermalArtworkSync.HeatBatch || kind == ThermalArtworkSync.DeltaHeat;
                            for (int i = 0; i < count; i++)
                            {
                                RecordFields(r, ($"[{i}].x", 2, r => r.ReadUInt16()), ($"[{i}].y", 2, r => r.ReadUInt16()));
                                if (heat)
                                    RecordFields(r, ($"[{i}].stamp", 4, r => RI(r)), ($"[{i}].strength", 4, r => RF(r)),
                                        ($"[{i}].newestStamp", 4, r => RI(r)), ($"[{i}].newestStrength", 4, r => RF(r)));
                                else
                                    RecordFields(r, ($"[{i}].wall", 1, r => r.ReadBoolean()), ($"[{i}].stamp", 4, r => RI(r)),
                                        ($"[{i}].expiry", 4, r => RI(r)), ($"[{i}].suppression", 4, r => RF(r)));
                            }
                        }
                    }
                    else if (sub == TileHeatNetworking.SubType_SnapshotBatch)
                    {
                        int count = r.ReadUInt16();
                        LastSentPacketRecord.AddField("entryCount", count.ToString(), 2);
                        if (count > TileHeatNetworking.SnapshotBatchSize) return false;
                        for (int i = 0; i < count; i++)
                            RecordFields(r, ($"[{i}].tileX", 2, r => r.ReadUInt16()),
                                ($"[{i}].tileY", 2, r => r.ReadUInt16()), ($"[{i}].age", 4, r => RI(r)),
                                ($"[{i}].duration", 4, r => RI(r)), ($"[{i}].distance", 4, r => RF(r)),
                                ($"[{i}].radius", 4, r => RF(r)), ($"[{i}].intensity", 4, r => RF(r)),
                                ($"[{i}].owner", 4, r => RI(r)), ($"[{i}].damage", 4, r => RI(r)),
                                ($"[{i}].artworkStamp", 4, r => RI(r)));
                    }
                    else if (sub == 4)
                    {
                        RecordFields(r,
                            ("duration", 4, r => RI(r)),
                            ("owner", 4, r => RI(r)),
                            ("damage", 4, r => RI(r)));
                        ushort tileCount = r.ReadUInt16();
                        LastSentPacketRecord.AddField("tileCount", tileCount.ToString(), 2);
                        for (int i = 0; i < tileCount && i < TileHeatManager.MaxBeamPlatformBatchTiles; i++)
                        {
                            RecordFields(r,
                                ($"tile{i}X", 4, r => RI(r)),
                                ($"tile{i}Y", 4, r => RI(r)));
                        }
                        RecordFields(r, ("artworkStamp", 4, r => RI(r)));
                    }

                    return true;
                }
                catch { return false; }
            };
        }

        // Helper used inside the hookshot schema lambda
        private static void RecordFields(BinaryReader r,
            params (string name, int bytes, FieldReader read)[] fields)
        {
            foreach (var (name, bytes, read) in fields)
            {
                object val = read(r);
                LastSentPacketRecord.AddField(name, val?.ToString() ?? "null", bytes);
            }
        }

        /// <summary>
        /// Called from the <c>ModPacket.Send</c> hook.
        /// Reads the raw payload bytes back and records each field into
        /// <see cref="LastSentPacketRecord"/>. The record was already <c>Begin</c>-ed
        /// with the packet name before this is called.
        /// </summary>
        public static void Replay(byte firstByte, BinaryReader reader)
        {
            if (_schemas.TryGetValue(firstByte, out var schema))
                schema(reader);
            // If no schema is registered, the record still shows the packet name
            // and total bytes — just no per-field breakdown.
        }
    }
}
