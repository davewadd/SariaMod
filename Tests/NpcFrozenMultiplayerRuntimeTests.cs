using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class NpcBodySpriteRuntimeTests
{
    private static void FrozenMultiplayerCoverage(ThermalFixture fixture, NpcFrozenController controller, CorpseFixture corpses)
    {
        int oldMode = GameMain.netMode;
        FieldInfo globals = typeof(NPC).GetField("globalNPCs", All);
        FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All);
        object oldClock = clock.GetValue(null);
        MethodInfo dome = typeof(IceDomeNetworking).GetMethod("SendPacket", All);
        Action<int, int, int> noDome = (_, _, _) => { };
        var failures = new List<string>();
        void Result(bool pass, string label)
        {
            Console.WriteLine((pass ? "PASS: " : "BASELINE FAILURE: ") + label);
            if (!pass) failures.Add(label);
        }
        void Reset()
        {
            controller.OnWorldLoad();
            foreach (NPC npc in GameMain.npc) npc.active = false;
        }
        NPC Spawn(int slot, Vector2 position, int type, int style)
        {
            NPC attached = fixture.Spawn(slot);
            var npc = new NPC { whoAmI = slot, active = true, life = 1000, lifeMax = 1000,
                type = type, netID = type, aiStyle = style, width = 32, height = 32,
                scale = 1, realLife = -1, position = position, frame = new Rectangle(0, 3, 40, 1),
                direction = 1, spriteDirection = -1, noGravity = true, noTileCollide = true };
            globals.SetValue(npc, globals.GetValue(attached)); GameMain.npc[slot] = npc;
            return npc;
        }
        NPC[] Chain(Vector2[] positions)
        {
            NPC[] nodes = positions.Select((p, i) => Spawn(90 + i, p,
                i == 0 ? NPCID.WyvernHead : NPCID.WyvernBody, 6)).ToArray();
            for (int i = 1; i < nodes.Length; i++)
            { nodes[i].ai[1] = nodes[i - 1].whoAmI; nodes[i - 1].ai[0] = nodes[i].whoAmI; }
            return nodes;
        }
        object State(NPC npc) => ((Array)typeof(NpcFrozenController).GetField("states", All).GetValue(null)).GetValue(npc.whoAmI);
        object Motion(NPC npc) => State(npc).GetType().GetField("Motion", All).GetValue(State(npc));
        void Tick(NPC[] nodes)
        {
            clock.SetValue(null, (uint)(GameMain.GameUpdateCount + 1));
            controller.PreUpdateNPCs();
            foreach (NPC npc in nodes) if (npc.active) Terraria.ModLoader.NPCLoader.NPCAI(npc);
            controller.PostUpdateNPCs();
        }
        try
        {
            HookEndpointManager.Add(dome, noDome);
            GameMain.netMode = NetmodeID.SinglePlayer;
            foreach (bool anchored in new[] { false, true })
            {
                Reset(); GameMain.netMode = NetmodeID.SinglePlayer;
                NPC authority = Spawn(90, new Vector2(2300, 2100), NPCID.Antlion, 19);
                authority.noGravity = authority.noTileCollide = anchored;
                authority.AddBuff(fixture.Frozen, 900, true);
                byte[] packet = EncodeThermalSnapshot(authority);
                Reset(); GameMain.netMode = NetmodeID.MultiplayerClient;
                NPC client = Spawn(90, authority.position, NPCID.Antlion, 19);
                client.noGravity = client.noTileCollide = !anchored;
                ApplyThermalSnapshot(client, packet);
                Vector2 anchor = client.position;
                Tick(new[] { client });
                Result(client.position == anchor + (anchored ? Vector2.Zero : new Vector2(0, 10)),
                    "late-joining client receives authoritative terrain anchoring despite different native movement flags, anchored=" + anchored);
            }
            GameMain.netMode = NetmodeID.SinglePlayer;
            Reset();
            NPC[] source = Chain(new[] { new Vector2(2300, 2100), new Vector2(2260, 2115), new Vector2(2225, 2140) });
            source[0].AddBuff(fixture.Frozen, 900, true);
            Tick(source);
            Vector2[] positions = source.Select(n => n.position).ToArray();
            Vector2[] offsets = source.Select(n => n.position - source[0].position).ToArray();
            object sourceMotion = Motion(source[0]);
            sourceMotion.GetType().GetField("Age", All).SetValue(sourceMotion, (uint)120);
            sourceMotion.GetType().GetField("Velocity", All).SetValue(sourceMotion, -2.75f);
            byte[][] packets = source.Select(EncodeThermalSnapshot).ToArray();

            foreach (bool predictingOwner in new[] { true, false })
            {
                Reset(); GameMain.netMode = NetmodeID.MultiplayerClient;
                NPC[] client = Chain(new[] { positions[0] + new Vector2(20, 5), positions[1] + new Vector2(70, 30), positions[2] + new Vector2(80, 70) });
                if (predictingOwner) { client[0].AddBuff(fixture.Frozen, 900, true); Tick(client); }
                // Real SyncNPC writes position/velocity and adds a separate smoothing
                // offset before invoking extra AI. Deliver children before the head.
                for (int i = client.Length - 1; i >= 0; i--)
                {
                    client[i].netOffset = new Vector2(12 * (i + 1), -8 * i);
                    client[i].position = positions[i];
                    ApplyThermalSnapshot(client[i], packets[i]);
                }
                controller.PreUpdateNPCs();
                object motion = Motion(client[0]);
                Result((uint)motion.GetType().GetField("Age", All).GetValue(motion) == 120
                    && (float)motion.GetType().GetField("Velocity", All).GetValue(motion) == -2.75f,
                    $"authority restores living fall/float velocity and phase, predictingOwner={predictingOwner}");
                Result(client.All(n => n.netOffset == Vector2.Zero),
                    $"frozen body has no independent native smoothing seams, predictingOwner={predictingOwner}");
                Tick(client);
                float drift = Enumerable.Range(1, 2).Max(i => Vector2.Distance(client[i].position - client[0].position, offsets[i]));
                Result(drift < .001f, $"authority replaces locally predicted rigid offsets, predictingOwner={predictingOwner}, drift={drift:F4}");
            }

            Reset(); GameMain.netMode = NetmodeID.Server;
            NPC falling = Spawn(90, new Vector2(2300, 2100), NPCID.GreekSkeleton, 3);
            falling.AddBuff(fixture.Frozen, 900, true);
            var sentPositions = new List<Vector2>();
            FrozenSend record = (type, _, _, _, slot, _, _, _, _, _, _) =>
            { if (type == MessageID.SyncNPC && slot == falling.whoAmI) sentPositions.Add(falling.position); };
            MethodInfo send = typeof(NetMessage).GetMethod("SendData", All);
            // Install beneath the controller's send hook, as the native transport.
            controller.Unload(); HookEndpointManager.Add(send, record); controller.Load();
            try
            {
                foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.Server, NetmodeID.MultiplayerClient })
                foreach (int style in new[] { 14, 2, 3 })
                {
                    Reset(); GameMain.netMode = mode;
                    NPC subject = Spawn(91, new Vector2(2300, 2100), NPCID.Harpy, style);
                    subject.AddBuff(fixture.Frozen, 900, true);
                    Vector2 oldAnchor = subject.position;
                    for (int tick = 0; tick < 12; tick++)
                    {
                        clock.SetValue(null, (uint)(GameMain.GameUpdateCount + 1));
                        controller.PreUpdateNPCs();
                        // Any movement hook around native AI can write a stale
                        // location, including a stationary mode or custom enemy.
                        subject.position = oldAnchor;
                        Terraria.ModLoader.NPCLoader.NPCAI(subject);
                        subject.position = oldAnchor;
                        controller.PostUpdateNPCs();
                        Result(subject.position.Y == oldAnchor.Y + (tick + 1) * 10f,
                            $"shared freeze owns accumulated fall despite external position resets, mode={mode}, style={style}, tick={tick}");
                    }
                }
                Reset(); GameMain.netMode = NetmodeID.Server;
                falling = Spawn(90, new Vector2(2300, 2100), NPCID.GreekSkeleton, 3);
                falling.AddBuff(fixture.Frozen, 900, true);
                sentPositions.Clear();
                controller.PreUpdateNPCs();
                Terraria.ModLoader.NPCLoader.NPCAI(falling);
                NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, falling.whoAmI);
                Result(sentPositions.Count == 0, "native per-NPC send waits for final frozen movement");
                controller.PostUpdateNPCs();
                Result(sentPositions.Count == 1 && sentPositions[0] == falling.position && falling.position.Y > 2100,
                    "one completed frozen motion snapshot goes to every client");
                falling.netSpam = 999;
                sentPositions.Clear();
                falling.DelBuff(falling.FindBuffIndex(fixture.Frozen));
                controller.PreUpdateNPCs(); controller.PostUpdateNPCs();
                Result(sentPositions.Count == 1 && !NpcFrozenController.HasFrozenEffect(falling),
                    "thaw correction bypasses native movement throttle");
                sentPositions.Clear(); falling.AddBuff(fixture.Frozen, 900, true);
                Tick(new[] { falling });
                Result(sentPositions.Count == 1 && NpcFrozenController.HasFrozenEffect(falling),
                    "refreeze correction bypasses native movement throttle");

                GameMain.netMode = NetmodeID.SinglePlayer; Reset();
                NPC[] originals = Chain(new[] { new Vector2(2300, 2100), new Vector2(2258, 2100), new Vector2(2216, 2100) });
                originals[0].AddBuff(fixture.Frozen, 900, true); Tick(originals);
                NPC[] body = corpses.Kill(originals[0], controller, originals);
                bool oldSolid = GameMain.tileSolid[TileID.Dirt];
                GameMain.tileSolid[TileID.Dirt] = true;
                Tile ledge = GameMain.tile[144, 134]; ledge.HasTile = true; ledge.TileType = TileID.Dirt;
                try
                {
                    for (int i = 0; i < 4; i++) Tick(body);
                    byte[][] whole = body.Select(EncodeThermalSnapshot).ToArray();
                    Vector2[] beforeSplit = body.Select(n => n.position).ToArray();
                    int[] slots = body.Select(n => n.whoAmI).ToArray();
                    var splits = new Dictionary<int, byte[]>();
                    FrozenSend splitRecorder = (type, _, ignore, _, slot, _, _, _, _, _, _) =>
                    {
                        if (type != MessageID.SyncNPC || !GameMain.npc[slot].active) return;
                        Check(ignore == -1, "split snapshot includes the breaking player");
                        splits[slot] = EncodeThermalSnapshot(GameMain.npc[slot]);
                    };
                    HookEndpointManager.Add(send, splitRecorder);
                    try
                    {
                        GameMain.netMode = NetmodeID.Server;
                        foreach (NPC part in body) part.netSpam = 999;
                        controller.PreUpdateNPCs();
                        corpses.Kill(body[1], controller);
                        controller.PostUpdateNPCs();
                    }
                    finally { HookEndpointManager.Remove(send, splitRecorder); }
                    Result(splits.Count == 2, "broken components sync immediately despite native NPC throttle");
                    for (int i = 0; i < 5; i++) Tick(body);
                    Vector2[] serverPositions = body.Select(n => n.position).ToArray();
                    Result(serverPositions[0] == beforeSplit[0] && serverPositions[2].Y > beforeSplit[2].Y + 49,
                        "server leaves supported section on ledge and drops detached section");

                    Reset(); GameMain.netMode = NetmodeID.MultiplayerClient;
                    NPC[] remote = slots.Select((slot, i) => Spawn(slot, beforeSplit[i], NPCID.BlueSlime, -1)).ToArray();
                    for (int i = 0; i < remote.Length; i++) ApplyThermalSnapshot(remote[i], whole[i]);
                    remote[1].active = false;
                    foreach (int index in new[] { 2, 0 })
                    {
                        remote[index].netOffset = new Vector2(0, 35 * (index + 1));
                        ApplyThermalSnapshot(remote[index], splits[slots[index]]);
                    }
                    for (int i = 0; i < 5; i++) Tick(remote);
                    Result(remote[0].position == serverPositions[0] && remote[2].position == serverPositions[2]
                        && remote[0].netOffset == Vector2.Zero && remote[2].netOffset == Vector2.Zero,
                        "observer and breaking owner reconstruct the same independent falling sections");
                    Vector2 detached = remote[2].position;
                    remote[2].position = beforeSplit[2]; // Native header precedes extra AI.
                    ApplyThermalSnapshot(remote[2], whole[2]);
                    Result(remote[2].position == detached,
                        "late connected-body packet cannot move a separated falling component back");
                }
                finally { ledge.HasTile = false; GameMain.tileSolid[TileID.Dirt] = oldSolid; }
            }
            finally { controller.Unload(); HookEndpointManager.Remove(send, record); controller.Load(); }
            if (failures.Count > 0) throw new Exception("Frozen multiplayer regressions: " + string.Join("; ", failures));
        }
        finally
        {
            controller.OnWorldLoad(); GameMain.netMode = oldMode; clock.SetValue(null, oldClock);
            HookEndpointManager.Remove(dome, noDome);
        }
    }
}
