using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Diagnostics;
using SariaMod.Items;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    internal static class SariaRareCloudNetworking
    {
        internal const byte PacketId = 28;
        internal const byte AuthorityMessage = 0;
        internal const byte SnapshotMessage = 1;
        private static readonly bool[] ConnectedPlayers = new bool[256];
        private static readonly Dictionary<uint, SariaRareCloud> ExistingClouds = new();
        private static readonly HashSet<uint> IncomingClouds = new();
        private static int authorityPlayer = -1;
        private static uint epoch;
        private static uint sequence;
        private static uint nextCloudId;
        private static int serverPollTicks = 60;
        private static ulong lastPublishTick;
        private static ulong lastReceiveTick;
        private static bool published;
        private static bool received;
        private static bool dirty;
        private static SariaRareCloudSnapshot latestSnapshot;
        private static SariaRareCloudSnapshot pendingSnapshot;

        internal static bool CanCreateRareClouds => Main.netMode != NetmodeID.MultiplayerClient
            || authorityPlayer == Main.myPlayer;

        internal static void Reset()
        {
            authorityPlayer = -1;
            epoch = sequence = nextCloudId = 0;
            serverPollTicks = 60;
            lastPublishTick = lastReceiveTick = 0;
            published = received = dirty = false;
            latestSnapshot = pendingSnapshot = null;
            Array.Clear(ConnectedPlayers, 0, ConnectedPlayers.Length);
            ExistingClouds.Clear();
            IncomingClouds.Clear();
            if (Main.cloud != null)
            {
                foreach (Cloud cloud in Main.cloud)
                    if (cloud is SariaRareCloud shared) shared.Id = shared.Epoch = 0;
            }
        }

        internal static void MarkSpawned(Cloud cloud)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient && CanCreateRareClouds)
            {
                if (cloud is SariaRareCloud shared) shared.Id = shared.Epoch = 0;
                dirty = true;
            }
        }

        internal static void OnCloudsReset()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || Main.gameMenu) return;
            if (CanCreateRareClouds) dirty = true;
            else pendingSnapshot = latestSnapshot;
        }

        internal static void Update()
        {
            if (Main.netMode == NetmodeID.Server)
            {
                UpdateAuthority();
                return;
            }

            if (Main.netMode != NetmodeID.MultiplayerClient || Main.gameMenu || Main.dedServ) return;
            if (pendingSnapshot != null && SariaCloudSystem.TryInstallCustomCloudAssets())
            {
                ApplySnapshot(pendingSnapshot);
                pendingSnapshot = null;
            }

            if (!CanCreateRareClouds || epoch == 0 || !Main.LocalPlayer.active) return;
            ulong elapsed = Main.GameUpdateCount - lastPublishTick;
            if (published && elapsed < SariaRareCloudProtocol.MinimumPublishIntervalTicks) return;
            if (published && !dirty && elapsed < SariaRareCloudProtocol.SnapshotIntervalTicks) return;
            PublishSnapshot();
        }

        private static void UpdateAuthority()
        {
            if (++serverPollTicks < 60) return;
            serverPollTicks = 0;
            int selected = -1;
            bool joined = false;
            for (int i = 0; i < Main.maxPlayers; i++)
            {
                bool active = Main.player[i] != null && Main.player[i].active;
                joined |= active && !ConnectedPlayers[i];
                ConnectedPlayers[i] = active;
                if (active && selected < 0) selected = i;
            }

            if (selected != authorityPlayer)
            {
                authorityPlayer = selected;
                if (++epoch == 0) epoch = 1;
                sequence = 0;
                received = false;
                latestSnapshot = null;
                SendAuthority();
            }
            else if (joined)
            {
                // Ask the existing writer for a fresh view for every new connection.
                SendAuthority();
            }
        }

        private static void SendAuthority(int ignoreClient = -1)
        {
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write(AuthorityMessage);
            packet.Write((short)authorityPlayer);
            packet.Write(epoch);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send(-1, ignoreClient);
        }

        internal static void HandlePacket(BinaryReader reader, int sender)
        {
            if (reader.BaseStream.Length - reader.BaseStream.Position < 1) return;
            byte message = reader.ReadByte();
            if (message == AuthorityMessage)
            {
                if (Main.netMode != NetmodeID.MultiplayerClient
                    || reader.BaseStream.Length - reader.BaseStream.Position < 6) return;
                int owner = reader.ReadInt16();
                uint incomingEpoch = reader.ReadUInt32();
                if (owner < -1 || owner >= Main.maxPlayers || incomingEpoch == 0) return;
                if (incomingEpoch != epoch)
                {
                    if (!SariaRareCloudProtocol.IsNewer(incomingEpoch, epoch)) return;
                    epoch = incomingEpoch;
                    sequence = nextCloudId = 0;
                    published = false;
                    latestSnapshot = pendingSnapshot = null;
                }
                else if (authorityPlayer != owner) return;
                authorityPlayer = owner;
                if (CanCreateRareClouds) dirty = true;
                return;
            }

            if (message != SnapshotMessage) return;
            if (Main.netMode == NetmodeID.Server)
            {
                if (sender != authorityPlayer || sender < 0 || sender >= Main.maxPlayers
                    || !Main.player[sender].active) return;
                // Coalesced spawn updates are at most once per second. Allow
                // network timing variation without accepting a packet flood.
                if (received && Main.GameUpdateCount - lastReceiveTick < 30) return;
            }
            else if (Main.netMode != NetmodeID.MultiplayerClient || CanCreateRareClouds) return;

            if (!SariaRareCloudProtocol.TryReadSnapshot(reader, CloudID.Rare_Bird, CloudID.Count + 1,
                    out SariaRareCloudSnapshot snapshot)
                || snapshot.Epoch != epoch || !SariaRareCloudProtocol.IsNewer(snapshot.Sequence, sequence)) return;
            sequence = snapshot.Sequence;
            latestSnapshot = snapshot;
            if (Main.netMode == NetmodeID.Server)
            {
                received = true;
                lastReceiveTick = Main.GameUpdateCount;
                // Send the authority first so even a joining client which missed
                // the election can accept this snapshot in the same ordered stream.
                SendAuthority(sender);
                SendSnapshot(snapshot, sender);
            }
            else pendingSnapshot = snapshot;
        }

        private static void PublishSnapshot()
        {
            var clouds = new List<SariaRareCloudState>();
            for (int i = 0; i < Main.cloud.Length; i++)
            {
                Cloud cloud = Main.cloud[i];
                if (cloud == null || !cloud.active || !SariaCloudSystem.IsRareCloudType(cloud.type)) continue;
                SariaRareCloud shared = cloud as SariaRareCloud;
                if (shared == null)
                {
                    shared = SariaRareCloud.Copy(cloud);
                    Main.cloud[i] = shared;
                }
                if (shared.Epoch != epoch || shared.Id == 0)
                {
                    shared.Epoch = epoch;
                    if (++nextCloudId == 0) ++nextCloudId;
                    shared.Id = nextCloudId;
                }
                clouds.Add(new SariaRareCloudState(shared.Id, (byte)shared.type,
                    shared.position.X, shared.position.Y, shared.scale, shared.rotation,
                    shared.rSpeed, shared.sSpeed, shared.Alpha, (byte)shared.spriteDir, shared.kill));
            }

            if (++sequence == 0) sequence = 1;
            var snapshot = new SariaRareCloudSnapshot(epoch, sequence, Main.screenPosition.X,
                (ushort)Math.Clamp(Main.screenWidth, 1, 16384), clouds.ToArray());
            SendSnapshot(snapshot);
            dirty = false;
            published = true;
            lastPublishTick = Main.GameUpdateCount;
        }

        private static void SendSnapshot(SariaRareCloudSnapshot snapshot, int ignoreClient = -1)
        {
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write(SnapshotMessage);
            SariaRareCloudProtocol.WriteSnapshot(packet, snapshot);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send(-1, ignoreClient);
        }

        private static void ApplySnapshot(SariaRareCloudSnapshot snapshot)
        {
            ExistingClouds.Clear();
            IncomingClouds.Clear();
            foreach (SariaRareCloudState state in snapshot.Clouds) IncomingClouds.Add(state.Id);
            for (int i = 0; i < Main.cloud.Length; i++)
            {
                Cloud cloud = Main.cloud[i];
                if (cloud == null || !cloud.active || !SariaCloudSystem.IsRareCloudType(cloud.type)) continue;
                if (cloud is SariaRareCloud shared && shared.Epoch == snapshot.Epoch
                    && IncomingClouds.Contains(shared.Id) && !ExistingClouds.ContainsKey(shared.Id))
                    ExistingClouds.Add(shared.Id, shared);
                else cloud.active = false;
            }

            foreach (SariaRareCloudState state in snapshot.Clouds)
            {
                if (!ExistingClouds.TryGetValue(state.Id, out SariaRareCloud cloud))
                {
                    int slot = FindReplacementSlot();
                    if (slot < 0) break;
                    cloud = new SariaRareCloud { Id = state.Id, Epoch = snapshot.Epoch };
                    Main.cloud[slot] = cloud;
                }
                cloud.active = true;
                cloud.type = state.Type;
                cloud.position = new Vector2(SariaRareCloudProtocol.MapCloudX(state.X, state.Scale,
                    snapshot.CameraX, snapshot.ScreenWidth, Main.screenPosition.X, Main.screenWidth), state.Y);
                cloud.scale = state.Scale;
                cloud.rotation = state.Rotation;
                cloud.rSpeed = state.RotationSpeed;
                cloud.sSpeed = state.ScaleSpeed;
                cloud.Alpha = state.Alpha;
                cloud.spriteDir = (SpriteEffects)state.SpriteDirection;
                cloud.kill = state.Kill;
                cloud.width = (int)(TextureAssets.Cloud[cloud.type].Width() * cloud.scale);
                cloud.height = (int)(TextureAssets.Cloud[cloud.type].Height() * cloud.scale);
            }
            ExistingClouds.Clear();
            IncomingClouds.Clear();
        }

        private static int FindReplacementSlot()
        {
            for (int i = 0; i < Main.cloud.Length; i++)
                if (Main.cloud[i] == null || !Main.cloud[i].active) return i;
            for (int i = 0; i < Main.cloud.Length; i++)
                if (!SariaCloudSystem.IsRareCloudType(Main.cloud[i].type)) return i;
            return -1;
        }
    }

    // Vanilla sorts Main.cloud using MemberwiseClone, which preserves this id.
    internal sealed class SariaRareCloud : Cloud
    {
        internal uint Id;
        internal uint Epoch;

        internal static SariaRareCloud Copy(Cloud cloud) => new SariaRareCloud
        {
            active = cloud.active, Alpha = cloud.Alpha, height = cloud.height,
            kill = cloud.kill, position = cloud.position, rotation = cloud.rotation,
            rSpeed = cloud.rSpeed, scale = cloud.scale, spriteDir = cloud.spriteDir,
            sSpeed = cloud.sSpeed, type = cloud.type, width = cloud.width
        };
    }
}
