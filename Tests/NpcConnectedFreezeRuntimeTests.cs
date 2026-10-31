using System;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class NpcBodySpriteRuntimeTests
{
    private static void ConnectedFreezeCoverage(ThermalFixture fixture, NpcFrozenController controller, CorpseFixture corpses)
    {
        var failures = new System.Collections.Generic.List<string>();
        FieldInfo globals = typeof(NPC).GetField("globalNPCs", All);
        FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All);
        object oldClock = clock.GetValue(null);
        double oldTime = GameMain.time;
        int oldMode = GameMain.netMode;
        Dust oldDust = GameMain.dust[GameMain.maxDust];
        bool oldSolid = GameMain.tileSolid[TileID.Dirt];
        GameMain.tileSolid[TileID.Dirt] = true;
        // Native liquid entry/exit effects dereference the returned dust sentinel
        // even on a dedicated server. Supply its normal constructor, not wet mocks.
        GameMain.dust[GameMain.maxDust] = new Dust();
        void Result(bool pass, string label)
        { Console.WriteLine((pass ? "PASS: " : "BASELINE FAILURE: ") + label); if (!pass) failures.Add(label); }
        void Reset()
        {
            controller.OnWorldLoad();
            foreach (NPC npc in GameMain.npc) npc.active = false;
        }
        NPC Spawn(int slot, int type = NPCID.WyvernBody, int style = 6)
        {
            NPC attached = fixture.Spawn(slot);
            NPC npc = new NPC { whoAmI = slot, active = true, type = type, aiStyle = style,
                life = 1000, lifeMax = 1000, width = 32, height = 32, target = 0,
                direction = 1, spriteDirection = 1, noGravity = true, noTileCollide = true,
                timeLeft = 750, frame = new Rectangle(0, 0, 76, 1), position = new Vector2(2400, 2200),
                realLife = -1, scale = 1f };
            globals.SetValue(npc, globals.GetValue(attached)); GameMain.npc[slot] = npc;
            return npc;
        }
        NPC[] Chain(bool reverse)
        {
            Reset();
            NPC[] chain = new NPC[8];
            for (int i = 0; i < chain.Length; i++)
            {
                chain[i] = Spawn(reverse ? 37 - i : 30 + i,
                    i == 0 ? NPCID.WyvernHead : i == 7 ? NPCID.WyvernTail : i % 3 == 1 ? NPCID.WyvernLegs : NPCID.WyvernBody);
                chain[i].position -= new Vector2(42 * i, 0);
                chain[i].ai[3] = chain[i].realLife = chain[0].whoAmI;
                if (i > 0) { chain[i].ai[1] = chain[i - 1].whoAmI; chain[i - 1].ai[0] = chain[i].whoAmI; }
            }
            chain[0].velocity = new Vector2(10, -1);
            return chain;
        }
        void Tick(NPC[] npcs)
        {
            clock.SetValue(null, (uint)(GameMain.GameUpdateCount + 1)); GameMain.time++;
            controller.PreUpdateNPCs();
            foreach (NPC npc in npcs.OrderBy(n => n.whoAmI)) if (npc.active) npc.UpdateNPC(npc.whoAmI);
            controller.PostUpdateNPCs();
        }
        float Gap(NPC[] chain) => Enumerable.Range(1, chain.Length - 1)
            .Max(i => Math.Abs(Vector2.Distance(chain[i].Center, chain[i - 1].Center) - 42f));
        try
        {
            foreach (bool reverse in new[] { false, true })
            {
                NPC[] chain = Chain(reverse);
                chain[2].AddBuff(fixture.Frozen, 900, quiet: true);
                chain[5].AddBuff(fixture.Frozen, 900, quiet: true);
                float worst = 0;
                for (int tick = 0; tick < 90; tick++) { Tick(chain); worst = Math.Max(worst, Gap(chain)); }
                Result(worst < .02f, $"eight-part mixed chain, reverse={reverse}, worst link error={worst:F4}");
                chain[0].AddBuff(fixture.Frozen, 900, quiet: true);
                for (int tick = 0; tick < 20; tick++) Tick(chain);
                Result(Gap(chain) < .02f, $"whole freeze after mixed movement, reverse={reverse}, link error={Gap(chain):F4}");
            }

            NPC[] turning = Chain(false);
            turning[1].AddBuff(fixture.Frozen, 900, quiet: true);
            Vector2 pivot = turning[1].Center;
            foreach (Vector2 direction in new[] { Vector2.UnitY, -Vector2.UnitX, -Vector2.UnitY })
            {
                controller.PreUpdateNPCs();
                turning[0].Center = pivot + direction * 42;
                controller.PostUpdateNPCs();
                float expectedAngle = (float)Math.Atan2(direction.Y, direction.X) + 1.57f;
                Result(Math.Abs(MathHelper.WrapAngle(turning[1].rotation - expectedAngle)) < .0001f,
                    "live follower changes orientation at constant native spacing: " + direction);
            }

            NPC[] remains = Chain(false);
            // A sloped solid ledge would stop different independent pieces at
            // different heights. A rigid remnant must keep every saved offset.
            for (int i = 0; i < remains.Length; i++) remains[i].position.Y += i * 12;
            for (int x = 125; x < 160; x++)
            { Tile tile = GameMain.tile[x, 149]; tile.HasTile = true; tile.TileType = TileID.Dirt; }
            Result(Collision.TileCollision(new Vector2(2200, 2348), new Vector2(0, 10), 32, 32).Y < 10,
                "native solid terrain fixture actually blocks downward movement");
            Vector2[] offsets = remains.Select(n => n.position - remains[1].position).ToArray();
            remains[0].AddBuff(fixture.Frozen, 900, true);
            remains = corpses.Kill(remains[0], controller, remains);
            Check(remains.Length == 8, "complete native death supplies head and seven connected replica segments");
            corpses.Kill(remains[0], controller);
            for (int tick = 0; tick < 50; tick++) Tick(remains);
            float separation = Enumerable.Range(1, 7).Max(i => Vector2.Distance(remains[i].position - remains[1].position, offsets[i]));
            Result(separation < .02f, $"headless body keeps death shape on solid terrain, offset error={separation:F4}");

            byte[][] oldPackets = remains.Skip(1).Select(EncodeThermalSnapshot).ToArray();
            Vector2 upperPosition = remains[1].position;
            Tick(remains);
            byte[] newerPacket = EncodeThermalSnapshot(remains[1]);
            remains[7].DelBuff(remains[7].FindBuffIndex(fixture.Frozen));
            Tick(remains);
            Result(!remains[7].active && remains.Skip(1).Take(6).All(n => n.active),
                "removing the lowest remnant kills only that member");
            separation = Enumerable.Range(1, 6).Max(i => Vector2.Distance(remains[i].position - remains[1].position, offsets[i]));
            Result(separation < .02f, "surviving remnants retain their shape after lower member removal");
            byte[][] reducedPackets = remains.Skip(1).Take(6).Select(EncodeThermalSnapshot).ToArray();

            Reset();
            GameMain.netMode = NetmodeID.MultiplayerClient;
            NPC[] clients = Enumerable.Range(1, 7).Select(i => Spawn(30 + i,
                i == 7 ? NPCID.WyvernTail : i % 3 == 1 ? NPCID.WyvernLegs : NPCID.WyvernBody)).ToArray();
            void ClientTick() { controller.PreUpdateNPCs(); controller.PostUpdateNPCs(); }
            object Group()
            {
                Array allStates = (Array)typeof(NpcFrozenController).GetField("states", All).GetValue(null);
                object state = allStates.GetValue(clients[0].whoAmI);
                return state.GetType().GetField("Group", All).GetValue(state);
            }
            uint Age()
            {
                object group = Group(), motion = group.GetType().GetField("Motion", All).GetValue(group);
                return (uint)motion.GetType().GetField("Age", All).GetValue(motion);
            }
            ApplyThermalSnapshot(clients[0], oldPackets[0]);
            uint snapshotAge = Age();
            for (int tick = 0; tick < 5; tick++) ClientTick();
            Result(clients[0].position == upperPosition && Age() == snapshotAge,
                "upper remnant received first waits for the missing lower collision shape");
            for (int i = clients.Length - 1; i > 0; i--) ApplyThermalSnapshot(clients[i], oldPackets[i]);
            for (int tick = 0; tick < 20; tick++) ClientTick();
            Result(clients[0].position == upperPosition && Age() == snapshotAge + 20,
                "late lower collider attaches without a rewind and complete client body predicts against terrain");
            ApplyThermalSnapshot(clients[0], oldPackets[0]);
            Result(Age() == snapshotAge + 20, "same-age packet cannot rewind predicted remnant motion");
            ApplyThermalSnapshot(clients[0], newerPacket);
            Result(Age() == snapshotAge + 1, "new authoritative snapshot corrects a client whose prediction is ahead");
            ApplyThermalSnapshot(clients[1], oldPackets[1]);
            Result(Age() == snapshotAge + 1, "older member packet cannot rewind a newer authoritative group");
            clients[6].active = false;
            ClientTick();
            Result(Age() == snapshotAge + 1, "missing member pauses incomplete prediction until authoritative count reduction");
            ApplyThermalSnapshot(clients[0], reducedPackets[0]);
            ClientTick();
            Result(Age() == snapshotAge + 2, "new split group waits for the rest of its authoritative members");
            for (int i = 1; i < 6; i++) ApplyThermalSnapshot(clients[i], reducedPackets[i]);
            ApplyThermalSnapshot(clients[0], oldPackets[0]);
            ClientTick();
            Result(Age() == snapshotAge + 3, "newer reduced member count resumes the surviving group");
            NPC replacement = Spawn(clients[6].whoAmI, NPCID.WyvernHead);
            Vector2 replacementPosition = replacement.position;
            ClientTick();
            Result(!NpcFrozenController.HasFrozenEffect(replacement) && replacement.position == replacementPosition,
                "reused remnant slot cannot join or move with the old group");
            GameMain.netMode = NetmodeID.SinglePlayer;
            for (int x = 125; x < 160; x++) { Tile tile = GameMain.tile[x, 149]; tile.HasTile = false; }

            const int surfaceRow = 135;
            for (int x = 110; x < 180; x++)
                for (int y = surfaceRow; y < 230; y++) { Tile tile = GameMain.tile[x, y]; tile.LiquidAmount = 255; tile.LiquidType = LiquidID.Water; }
            foreach (var fishCase in new[] { (false, 16), (false, 80), (true, 32) })
            {
                bool noGravity = fishCase.Item1;
                Reset();
                NPC fish = Spawn(50, NPCID.Goldfish, 16);
                fish.noGravity = noGravity; fish.noTileCollide = false; fish.wet = true;
                fish.height = fishCase.Item2;
                fish.position = new Vector2(2350, 2400); fish.AddBuff(fixture.Frozen, 1800, quiet: true);
                float initialY = fish.position.Y, largestStep = 0, minY = float.MaxValue, maxY = float.MinValue;
                for (int tick = 0; tick < 900; tick++)
                {
                    float before = fish.position.Y; Tick(new[] { fish });
                    Check(fish.HasBuff(fixture.Frozen) && NpcFrozenController.HasFrozenEffect(fish),
                        "liquid observation remains frozen, tick " + tick);
                    if (tick >= 600)
                    {
                        float step = Math.Abs(fish.position.Y - before);
                        if (step > largestStep && step > .1f)
                        {
                            Array allStates = (Array)typeof(NpcFrozenController).GetField("states", All).GetValue(null);
                            object state = allStates.GetValue(fish.whoAmI);
                            object motion = state?.GetType().GetField("Motion", All).GetValue(state);
                            Console.WriteLine($"Float diagnostic: tick={tick}, noGravity={noGravity}, height={fish.height}, before={before:R}, after={fish.position.Y:R}, step={step:R}, velocity={fish.velocity}, netOffset={fish.netOffset}, tickStart={state?.GetType().GetField("TickStart", All).GetValue(state)}, motionV={motion?.GetType().GetField("Velocity", All).GetValue(motion)}, age={motion?.GetType().GetField("Age", All).GetValue(motion)}, buff={fish.HasBuff(fixture.Frozen)}.");
                        }
                        largestStep = Math.Max(largestStep, step); minY = Math.Min(minY, fish.position.Y); maxY = Math.Max(maxY, fish.position.Y);
                    }
                }
                Result(fish.position.Y < surfaceRow * 16 && initialY - fish.position.Y > 200,
                    $"native frozen fish reaches surface, noGravity={noGravity}, height={fish.height}, y={fish.position.Y:F3}, rise={initialY - fish.position.Y:F3}");
                Result(largestStep < .5f && maxY - minY < 5f,
                    $"stable native surface float, noGravity={noGravity}, maxStep={largestStep:F3}, bobRange={maxY-minY:F3}");
            }

            foreach (bool headless in new[] { false, true })
            {
                NPC[] floating = Chain(false);
                for (int i = 0; i < floating.Length; i++) floating[i].position.Y = 2400 + i * 12;
                floating[0].AddBuff(fixture.Frozen, 1800, quiet: true);
                controller.PreUpdateNPCs(); // Native spacing alignment before the pose is held.
                if (headless)
                {
                    floating = corpses.Kill(floating[0], controller, floating);
                }
                NPC[] body = floating.Where(n => n.active).ToArray();
                Vector2[] shape = body.Select(n => n.position - body[0].position).ToArray();
                float worstOffset = 0, largestStep = 0, minY = float.MaxValue, maxY = float.MinValue;
                for (int tick = 0; tick < 900; tick++)
                {
                    float before = body[0].position.Y;
                    Tick(body);
                    Check(body.All(NpcFrozenController.HasFrozenEffect), "all floating body members remain frozen");
                    for (int i = 0; i < body.Length; i++)
                        worstOffset = Math.Max(worstOffset, Vector2.Distance(body[i].position - body[0].position, shape[i]));
                    if (tick >= 600)
                    { largestStep = Math.Max(largestStep, Math.Abs(body[0].position.Y - before)); minY = Math.Min(minY, body[0].position.Y); maxY = Math.Max(maxY, body[0].position.Y); }
                }
                Result(body.Max(n => n.position.Y) < surfaceRow * 16 && worstOffset < .02f,
                    $"curved frozen body reaches surface with connected shape, headless={headless}, offset error={worstOffset:F4}");
                Result(largestStep < .5f && maxY - minY < 5f,
                    $"whole-body surface bob, headless={headless}, maxStep={largestStep:F3}, bobRange={maxY-minY:F3}");
                for (int i = 0; i < 20; i++) { controller.PreUpdateNPCs(); controller.PostUpdateNPCs(); }
                long startBytes = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 100; i++) { controller.PreUpdateNPCs(); controller.PostUpdateNPCs(); }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - startBytes;
                Result(allocated == 0, $"warmed connected-body controller allocates {allocated} bytes over100updates, headless={headless}");
            }
            for (int x = 110; x < 180; x++)
                for (int y = surfaceRow; y < 230; y++) { Tile tile = GameMain.tile[x, y]; tile.LiquidAmount = 0; }
        }
        finally { clock.SetValue(null, oldClock); GameMain.time = oldTime; GameMain.netMode = oldMode; GameMain.dust[GameMain.maxDust] = oldDust; GameMain.tileSolid[TileID.Dirt] = oldSolid; }
        Check(failures.Count == 0, "connected chain/liquid requirements: " + string.Join("; ", failures));
    }
}
