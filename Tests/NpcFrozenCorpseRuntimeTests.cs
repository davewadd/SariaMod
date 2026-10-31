using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using Terraria;
using Terraria.ID;
using Terraria.GameContent;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class NpcBodySpriteRuntimeTests
{
    private static readonly Type CorpseSnapshot = typeof(FairyGlobalNPC).Assembly.GetType("SariaMod.FrozenCorpseSnapshot", true);
    private static object CorpseData(NPC npc) => typeof(FrozenCorpseNPC).GetField("Snapshot", All).GetValue(npc.ModNPC);
    private static object CorpseField(NPC npc, string name) => CorpseSnapshot.GetField(name, All).GetValue(CorpseData(npc));
    private static uint Lifetime(NPC npc) => (uint)typeof(FairyGlobalNPC).GetProperty("FrozenLifetime", All).GetValue(npc.GetGlobalNPC<FairyGlobalNPC>());

    // Only world allocation and loot output are replaced. Selection, native
    // checkDead, vetoes, descriptor creation, grouping and movement are real.
    private sealed class CorpseFixture : IDisposable
    {
        private readonly ThermalFixture thermal;
        private readonly MethodInfo factory = typeof(NpcFrozenController).GetMethod("SpawnCorpse", All);
        private readonly MethodInfo loot = typeof(NPC).GetMethod("NPCLoot", All);
        private readonly MethodInfo check = typeof(NPCLoader).GetMethod("CheckDead", All);
        private readonly Delegate create;
        private readonly FieldInfo allocationHandler;
        private readonly Action<NPC> countLoot;
        private readonly CheckDeathHook veto;
        internal int LootCalls;
        internal bool Veto;
        private delegate bool CheckDeath(NPC npc);
        private delegate bool CheckDeathHook(CheckDeath original, NPC npc);

        internal CorpseFixture(ThermalFixture thermal)
        {
            this.thermal = thermal;
            var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("FrozenCorpseFixtureAdapter"), AssemblyBuilderAccess.RunAndCollect);
            TypeBuilder adapter = assembly.DefineDynamicModule("Adapter").DefineType("CorpseAllocationAdapter", TypeAttributes.Public);
            FieldBuilder handler = adapter.DefineField("Handler", typeof(Func<object, int, NPC>), FieldAttributes.Public | FieldAttributes.Static);
            MethodBuilder invoke = adapter.DefineMethod("Invoke", MethodAttributes.Public | MethodAttributes.Static,
                typeof(NPC), new[] { CorpseSnapshot, typeof(int) });
            ILGenerator il = invoke.GetILGenerator();
            il.Emit(OpCodes.Ldsfld, handler); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Callvirt, typeof(Func<object, int, NPC>).GetMethod("Invoke")); il.Emit(OpCodes.Ret);
            Type concrete = adapter.CreateType();
            allocationHandler = concrete.GetField("Handler");
            allocationHandler.SetValue(null, (Func<object, int, NPC>)Create);
            create = concrete.GetMethod("Invoke").CreateDelegate(Expression.GetFuncType(CorpseSnapshot, typeof(int), typeof(NPC)));
            countLoot = _ => LootCalls++;
            veto = (original, npc) => !Veto && original(npc);
            Console.WriteLine("Corpse fixture delegate: target=" + create.Target?.GetType() + ", method=" + create.Method + ", parameters=" + string.Join(", ", create.Method.GetParameters().Select(p => p.ParameterType.FullName)));
            Check(create.Method.DeclaringType != null && create.Method.IsStatic && create.Method.ReturnType == typeof(NPC)
                && create.Method.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { CorpseSnapshot, typeof(int) }),
                "allocation adapter has a declared static method and exact native boundary signature");
            HookEndpointManager.Add(factory, create);
            HookEndpointManager.Add(loot, countLoot);
            HookEndpointManager.Add(check, veto);
        }

        private NPC Create(object snapshot, int slot)
        {
            Console.WriteLine("Corpse allocation boundary reached: slot=" + slot);
            NPC attached = thermal.Spawn(slot);
            var npc = new NPC { whoAmI = slot, active = true, life = 1, lifeMax = 1,
                type = NPCID.BlueSlime, realLife = -1, scale = 1, timeLeft = 750 };
            typeof(NPC).GetField("globalNPCs", All).SetValue(npc, typeof(NPC).GetField("globalNPCs", All).GetValue(attached));
            var corpse = new FrozenCorpseNPC();
            typeof(ModNPC).GetProperty("Entity", All).SetValue(corpse, npc);
            typeof(NPC).GetProperty("ModNPC", All).SetValue(npc, corpse);
            corpse.SetDefaults();
            GameMain.npc[slot] = npc;
            typeof(FrozenCorpseNPC).GetMethod("Initialize", All).Invoke(corpse, new[] { snapshot });
            return npc;
        }

        internal NPC[] Kill(NPC head, NpcFrozenController controller, NPC[] ordered = null)
        {
            uint[] ids = ordered?.Select(Lifetime).ToArray();
            head.life = 0;
            head.checkDead();
            controller.PostUpdateEverything();
            NPC[] result = GameMain.npc.Where(n => n?.active == true && n.ModNPC is FrozenCorpseNPC).ToArray();
            return ids == null ? result : ids.Select(id => result.SingleOrDefault(n => (uint)CorpseField(n, "SourceLifetime") == id)).Where(n => n != null).ToArray();
        }

        public void Dispose()
        {
            HookEndpointManager.Remove(check, veto);
            HookEndpointManager.Remove(loot, countLoot);
            HookEndpointManager.Remove(factory, create);
            allocationHandler.SetValue(null, null);
        }
    }

    private static void FrozenCorpseCoverage(ThermalFixture fixture, NpcFrozenController controller, CorpseFixture corpses)
    {
        void Reset()
        { controller.OnWorldLoad(); foreach (NPC npc in GameMain.npc) npc.active = false; }
        NPC Spawn(int slot, int type = NPCID.GreekSkeleton)
        {
            NPC attached = fixture.Spawn(slot);
            var npc = new NPC { whoAmI = slot, type = type, active = true, life = 100, lifeMax = 100,
                realLife = -1, width = 24, height = 40, scale = 1, frame = new Rectangle(0, 2, 40, 1),
                position = new Vector2(2200, 2100), direction = 1, spriteDirection = -1, target = 0 };
            typeof(NPC).GetField("globalNPCs", All).SetValue(npc, typeof(NPC).GetField("globalNPCs", All).GetValue(attached));
            GameMain.npc[slot] = npc; return npc;
        }
        NPC[] Chain()
        {
            Reset();
            NPC[] chain = Enumerable.Range(30, 6).Select(slot => Spawn(slot, slot == 30 ? NPCID.WyvernHead : NPCID.WyvernBody)).ToArray();
            for (int i = 0; i < chain.Length; i++)
            {
                NPC npc = chain[i]; npc.aiStyle = 6; npc.realLife = chain[0].whoAmI;
                npc.position.X -= i * 42; npc.width = npc.height = 32;
                if (i > 0) { npc.ai[1] = chain[i - 1].whoAmI; chain[i - 1].ai[0] = npc.whoAmI; }
            }
            return chain;
        }
        object Group(NPC npc)
        {
            object state = ((Array)typeof(NpcFrozenController).GetField("states", All).GetValue(null)).GetValue(npc.whoAmI);
            return state.GetType().GetField("Group", All).GetValue(state);
        }
        Reset();
        NPC ordinary = Spawn(10);
        int lootBefore = corpses.LootCalls;
        Check(corpses.Kill(ordinary, controller).Length == 0 && !ordinary.active && corpses.LootCalls == lootBefore + 1,
            "native ordinary death runs loot once and leaves no frozen replica");
        ordinary.checkDead(); controller.PostUpdateEverything();
        Check(corpses.LootCalls == lootBefore + 1, "repeated dead callback cannot run loot or create a duplicate");

        Reset(); ordinary = Spawn(10); ordinary.AddBuff(fixture.Frozen, 900, true);
        corpses.Veto = true;
        Check(corpses.Kill(ordinary, controller).Length == 0 && ordinary.active, "native CheckDead veto prevents corpse creation");
        corpses.Veto = false; ordinary.life = 100;
        ordinary.color = new Color(71, 133, 196, 215); ordinary.frameCounter = 4.75; ordinary.scale = 1.25f;
        ordinary.ai[0] = -34; ordinary.localAI[1] = .23f;
        NPC replica = corpses.Kill(ordinary, controller).Single();
        Check((int)CorpseField(replica, "Type") == ordinary.type && (uint)CorpseField(replica, "Color") == ordinary.color.PackedValue
            && (double)CorpseField(replica, "FrameCounter") == 4.75 && (float)CorpseField(replica, "Scale") == 1.25f,
            "replica retains source type, exact packed color, scale and frozen frame timing");
        Check(replica.damage == 0 && replica.npcSlots == 1 && replica.realLife == -1 && !replica.boss
            && NpcFrozenController.HasFrozenEffect(replica), "dummy is inert and counts as one normal NPC spawn slot");
        using (var stream = new MemoryStream())
        {
            CorpseSnapshot.GetMethod("Write", All).Invoke(CorpseData(replica), new object[] { new BinaryWriter(stream) });
            stream.Position = 0;
            object copy = CorpseSnapshot.GetMethod("Read", All).Invoke(null, new object[] { new BinaryReader(stream) });
            foreach (FieldInfo field in CorpseSnapshot.GetFields(All).Where(f => !f.IsStatic && !f.FieldType.IsArray))
                Check(Equals(field.GetValue(copy), field.GetValue(CorpseData(replica))), "late-client corpse metadata retains " + field.Name);
            Check(((float[])CorpseSnapshot.GetField("AI", All).GetValue(copy)).SequenceEqual(ordinary.ai)
                && ((float[])CorpseSnapshot.GetField("LocalAI", All).GetValue(copy)).SequenceEqual(ordinary.localAI),
                "native slime/deformation AI inputs survive descriptor serialization");
        }
        int shatters = thermalShatters, corpseLoot = corpses.LootCalls;
        corpses.Kill(replica, controller);
        Check(!replica.active && corpses.LootCalls == corpseLoot && thermalShatters == shatters + 1,
            "breaking dummy shatters once without original loot or another corpse");

        NPC[] body = Chain();
        body[0].AddBuff(fixture.Frozen, 900, true);
        Vector2[] positions = body.Select(n => n.position).ToArray();
        NPC[] complete = corpses.Kill(body[0], controller, body);
        Check(complete.Length == 6 && complete.Select(Group).Distinct().Count() == 1,
            "frozen head death produces entire connected corpse including dummy head");
        for (int i = 0; i < 6; i++) Near(complete[i].position, positions[i], "death preserves original piece position " + i);
        bool oldSolid = GameMain.tileSolid[TileID.Dirt];
        GameMain.tileSolid[TileID.Dirt] = true;
        Tile ledge = GameMain.tile[137, 134]; ledge.HasTile = true; ledge.TileType = TileID.Dirt;
        for (int tick = 0; tick < 10; tick++) { controller.PreUpdateNPCs(); controller.PostUpdateNPCs(); }
        float supportedY = complete[0].position.Y, freeY = complete[3].position.Y;
        corpses.Kill(complete[2], controller);
        for (int tick = 0; tick < 5; tick++) { controller.PreUpdateNPCs(); controller.PostUpdateNPCs(); }
        Check(!ReferenceEquals(Group(complete[1]), Group(complete[3])) && ReferenceEquals(Group(complete[3]), Group(complete[5])),
            "broken bridge splits independent connected corpse components");
        Check(complete[0].position.Y == supportedY && complete[3].position.Y >= freeY + 49.9f,
            "unsupported broken section falls while the other component stays on its actual tile ledge");
        ledge.HasTile = false; GameMain.tileSolid[TileID.Dirt] = oldSolid;

        body = Chain(); body[1].AddBuff(fixture.Frozen, 900, true); body[2].AddBuff(fixture.Frozen, 900, true); body[4].AddBuff(fixture.Frozen, 900, true);
        NPC[] partial = corpses.Kill(body[0], controller, body);
        Check(partial.Length == 3 && partial.All(n => (int)CorpseField(n, "Type") != NPCID.WyvernHead)
            && ReferenceEquals(Group(partial[0]), Group(partial[1])) && !ReferenceEquals(Group(partial[1]), Group(partial[2])),
            "unfrozen head death preserves only frozen sections with their own topology, no dummy head");

        NPC living = Spawn(90); living.AddBuff(fixture.Frozen, 900, true);
        int active = GameMain.npc.Count(n => n?.active == true);
        for (int i = 0; i < GameMain.maxNPCs && active < 59; i++)
            if (!GameMain.npc[i].active) { Spawn(i); active++; }
        controller.PreUpdateNPCs();
        Check(partial.All(n => n.active) && living.active, "59 active NPCs retain corpses and living frozen NPCs");
        Spawn(Enumerable.Range(0, GameMain.maxNPCs).First(i => !GameMain.npc[i].active));
        controller.PreUpdateNPCs();
        Check(partial.All(n => n.active) && living.active && NpcFrozenController.HasFrozenEffect(living),
            "60 active NPCs no longer clear corpses");
        var frozenBuff = new global::SariaMod.Buffs.EnemyFrozen();
        int corpseBuff = partial[0].FindBuffIndex(fixture.Frozen);
        partial[0].buffTime[corpseBuff] = 2;
        frozenBuff.Update(partial[0], ref corpseBuff);
        Check(partial[0].buffTime[corpseBuff] == 2, "corpse buff no longer refreshes its one-minute lifetime");
        partial[0].UpdateNPC(partial[0].whoAmI); partial[0].UpdateNPC(partial[0].whoAmI);
        controller.PreUpdateNPCs();
        Check(!partial[0].active && partial[1].active && living.active, "native buff expiration removes only the expired corpse");
        Reset();
        NPC boss = Spawn(10); boss.boss = true;
        boss.AddBuff(fixture.Frozen, 900, true);
        Check(!boss.HasBuff(fixture.Frozen) && !NpcFrozenController.HasFrozenEffect(boss), "boss cannot receive even one tick of hard freeze");
        Check(corpses.Kill(boss, controller).Length == 0, "ordinary boss killing hit leaves no frozen corpse");
        SlimeCorpseDrawCoverage(fixture);
        FrozenCorpseHitCoverage(fixture, controller, corpses);
        FrozenCorpseGoreRelayCoverage(fixture, controller, corpses, CorpseData(replica));
        Console.WriteLine("PASS: native death, inert replicas, connected/split sections, normal spawn weight, no population cutoff and timed expiry.");
    }

    private delegate int CorpseGoreSpawn(Terraria.DataStructures.IEntitySource source, Vector2 position,
        Vector2 velocity, int type, float scale);

    private static void FrozenCorpseGoreRelayCoverage(ThermalFixture fixture, NpcFrozenController controller,
        CorpseFixture corpses, object metadata)
    {
        int oldMode = GameMain.netMode;
        var events = new List<(int Type, float Damage)>();
        var gores = new List<(int Type, float Scale)>();
        var content = new List<(PropertyInfo Property, object Old)>();
        MethodInfo send = typeof(NetMessage).GetMethod("SendData", All);
        MethodInfo nativeEffect = typeof(NPC).GetMethod("VanillaHitEffect_Inner", All);
        MethodInfo globalsEffect = typeof(NPCLoader).GetMethod("HitEffect", All);
        MethodInfo goreSpawn = typeof(Gore).GetMethod("NewGore", All, null,
            new[] { typeof(Terraria.DataStructures.IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(float) }, null);
        FrozenSend record = (type, _, ignore, _, slot, damage, _, _, _, _, _) =>
        {
            if (slot != 25 || type != MessageID.SyncNPC && type != MessageID.DamageNPC) return;
            Check(ignore == -1, "corpse death notification includes the breaking client");
            events.Add((type, damage));
        };
        FrozenNativeHitEffect quietNative = (_, _, _) => { };
        FrozenNativeHitEffect actualGlobal = (npc, direction, damage) => npc.GetGlobalNPC<FairyGlobalNPC>().HitEffect(npc, direction, damage);
        CorpseGoreSpawn recordGore = (_, _, _, type, scale) => { gores.Add((type, scale)); return GameMain.maxGore; };
        NPC MakeCorpse()
        {
            NPC npc = (NPC)typeof(CorpseFixture).GetMethod("Create", All).Invoke(corpses, new[] { metadata, (object)25 });
            npc.AddBuff(fixture.Frozen, 900, true);
            return npc;
        }
        void ReplayHit(NPC npc, int damage)
        {
            // Use the installed network receiver, including the negative-damage
            // death branch and the late ordinary hit on an inactive NPC.
            var buffer = new MessageBuffer { whoAmI = 256 };
            using var stream = new MemoryStream(buffer.readBuffer, writable: true);
            using var writer = new BinaryWriter(stream);
            writer.Write((byte)MessageID.DamageNPC); writer.Write((short)npc.whoAmI);
            writer.Write(damage); writer.Write(0f); writer.Write((byte)1); writer.Write((byte)0);
            buffer.GetData(0, (int)stream.Position, out int type);
            Check(type == MessageID.DamageNPC, "native receiver consumes captured corpse death event");
        }
        try
        {
            foreach (ModGore gore in new ModGore[] { new global::SariaMod.Gores.IceGore1(), new global::SariaMod.Gores.IceGore2() })
            {
                typeof(ModGore).GetProperty("Type", All).SetValue(gore, content.Count + 1);
                Type holder = typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true).MakeGenericType(gore.GetType());
                PropertyInfo instance = holder.GetProperty("Instance", All);
                content.Add((instance, instance.GetValue(null))); instance.SetValue(null, gore);
            }
            HookEndpointManager.Add(send, record);
            HookEndpointManager.Add(nativeEffect, quietNative);
            HookEndpointManager.Add(globalsEffect, actualGlobal);
            HookEndpointManager.Add(goreSpawn, recordGore);
            GameMain.netMode = NetmodeID.SinglePlayer;
            NPC server = MakeCorpse(); byte[] pose = EncodeThermalSnapshot(server);
            // This fixture is a remnant, not a new living freeze.
            object state = ((Array)typeof(NpcFrozenController).GetField("states", All).GetValue(null)).GetValue(25);
            state.GetType().GetField("Remnant", All).SetValue(state, true);
            foreach (Type pulseType in new[] { typeof(global::SariaMod.Items.Sapphire.WaterBarrier), typeof(global::SariaMod.Items.Sapphire.WaterBarrier3) })
                Check(new FairyProjectile().CanHitNPC(ColdPolicyProjectile(pulseType), server) == false,
                    pulseType.Name + " excludes a frozen remnant reusing an ordinary NPC slot");
            GameMain.netMode = NetmodeID.Server;
            corpses.Kill(server, controller);
            Console.WriteLine("Corpse server death events: " + string.Join(",", events.Select(e => $"{e.Type}:{e.Damage}")));
            (int Type, float Scale)[] ownerGores = null;
            foreach (bool predicts in new[] { true, false })
            {
                GameMain.netMode = NetmodeID.MultiplayerClient;
                NPC client = MakeCorpse(); ApplyThermalSnapshot(client, pose); gores.Clear();
                if (predicts) { client.life = 0; client.HitEffect(); }
                foreach (var message in events)
                {
                    if (message.Type == MessageID.DamageNPC) ReplayHit(client, (int)message.Damage);
                    else client.active = false;
                }
                ReplayHit(client, 200); // Original hit relay arrives after death/removal.
                Console.WriteLine($"Corpse gore relay: predictingOwner={predicts}, large={gores.Count(g => g.Type == 1)}, small={gores.Count(g => g.Type == 2)}.");
                Check(gores.Count(g => g.Type == 1) == 2 && gores.Count(g => g.Type == 2) == 2,
                    "both clients receive the complete ice death gores exactly once");
                if (predicts) ownerGores = gores.ToArray();
                else Check(gores.SequenceEqual(ownerGores), "observer ice gore types and scales match the breaking client");
            }
            Check(events.FindIndex(e => e.Type == MessageID.DamageNPC && e.Damage < 0) >= 0
                && events.FindIndex(e => e.Type == MessageID.DamageNPC) < events.FindIndex(e => e.Type == MessageID.SyncNPC),
                "corpse death effect is broadcast before slot removal");
        }
        finally
        {
            HookEndpointManager.Remove(goreSpawn, recordGore);
            HookEndpointManager.Remove(globalsEffect, actualGlobal);
            HookEndpointManager.Remove(nativeEffect, quietNative);
            HookEndpointManager.Remove(send, record);
            foreach (var entry in content) entry.Property.SetValue(null, entry.Old);
            GameMain.netMode = oldMode; controller.OnWorldLoad();
        }
    }

    private static void SlimeCorpseDrawCoverage(ThermalFixture fixture)
    {
        MethodInfo native = typeof(GameMain).GetMethod("DrawNPCDirect_Inner", All);
        MethodInfo capture = CorpseSnapshot.GetMethod("Capture", All), apply = CorpseSnapshot.GetMethod("ApplyDrawingPose", All);
        var main = Fake<GameMain>();
        MemberInfo mainMember = typeof(GameMain).GetMember("instance", All).Single(m => m is FieldInfo || m is PropertyInfo);
        object oldMain = mainMember is FieldInfo mainField ? mainField.GetValue(null) : ((PropertyInfo)mainMember).GetValue(null);
        void SetMain(object value)
        { if (mainMember is FieldInfo field) field.SetValue(null, value); else ((PropertyInfo)mainMember).SetValue(null, value); }
        SetMain(main);
        SpriteBatch batch = Batch();
        bool wasServer = GameMain.dedServ;
        var oldNinja = TextureAssets.Ninja;
        var oldCrown = TextureAssets.Extra[39];
        Console.WriteLine("King Slime crown asset before fixture=" + (oldCrown?.State.ToString() ?? "null"));
        Texture2D ninja = Fake<Texture2D>(); Set(ninja, "<Width>k__BackingField", 40); Set(ninja, "<Height>k__BackingField", 40);
        TextureAssets.Ninja = Asset(ninja);
        TextureAssets.Extra[39] = Asset(ninja);
        var ordered = new List<Submission>();
        MethodInfo push = typeof(SpriteBatch).GetMethod("PushSprite", All);
        PushHook record = (original, self, texture, sx, sy, sw, sh, dx, dy, dw, dh, color, ox, oy, sin, cos, depth, effects) =>
        {
            original(self, texture, sx, sy, sw, sh, dx, dy, dw, dh, color, ox, oy, sin, cos, depth, effects);
            ordered.Add(last);
        };
        HookEndpointManager.Add(push, record);
        try
        {
            GameMain.dedServ = false;
            foreach (int type in new[] { NPCID.BlueSlime, NPCID.MotherSlime, NPCID.KingSlime })
            {
                var oldTexture = TextureAssets.Npc[type];
                int oldFrames = GameMain.npcFrameCount[type];
                Texture2D texture = Fake<Texture2D>(); Set(texture, "<Width>k__BackingField", 80); Set(texture, "<Height>k__BackingField", 288);
                TextureAssets.Npc[type] = Asset(texture); GameMain.npcFrameCount[type] = 6;
                try
                {
                    foreach (int row in new[] { 0, 2, 5 })
                    foreach (float scale in new[] { .65f, 1.4f })
                    {
                        NPC source = fixture.Spawn(10); source.type = type; source.netID = type; source.realLife = -1;
                        source.ai = new float[4]; source.localAI = new float[4]; source.aiStyle = 1;
                        source.position = new Vector2(2175.25f, 2133.5f); source.width = 23; source.height = 19;
                        source.frame = new Rectangle(0, row * 48, 80, 48); source.frameCounter = 2.75;
                        source.scale = scale; source.rotation = .27f; source.spriteDirection = -1;
                        source.velocity = new Vector2(2, -3); source.gfxOffY = 2.5f;
                        object metadata = capture.Invoke(null, new object[] { source });
                        using var stream = new MemoryStream();
                        CorpseSnapshot.GetMethod("Write", All).Invoke(metadata, new object[] { new BinaryWriter(stream) });
                        stream.Position = 0;
                        metadata = CorpseSnapshot.GetMethod("Read", All).Invoke(null, new object[] { new BinaryReader(stream) });
                        NPC proxy = fixture.Spawn(11); proxy.type = type; proxy.aiStyle = 1; proxy.realLife = -1;
                        proxy.ai = new float[4]; proxy.localAI = new float[4];
                        typeof(NPC).GetField("setFrameSize", All).SetValue(proxy, true);
                        apply.Invoke(metadata, new object[] { proxy, source.position });
                        Check(!(bool)typeof(NPC).GetField("setFrameSize", All).GetValue(proxy) && proxy.frame == source.frame,
                            "first native frame initialization completes before snapshot pose restoration");
                        int before = submissions;
                        ordered.Clear();
                        try { native.Invoke(main, new object[] { batch, source, false, Vector2.Zero, Color.White }); }
                        catch (TargetInvocationException error)
                        {
                            foreach (var frame in new System.Diagnostics.StackTrace(error.InnerException).GetFrames())
                            {
                                Console.WriteLine($"Slime draw diagnostic: type={type} row={row} frame={frame.GetMethod()} IL={frame.GetILOffset():x}");
                                byte[] instructions = frame.GetMethod().GetMethodBody()?.GetILAsByteArray();
                                int at = frame.GetILOffset();
                                if (instructions != null && at >= 0)
                                    for (int index = Math.Max(0, at - 20); index <= at + 12 && index + 4 < instructions.Length; index++)
                                        if (instructions[index] == 0x7b || instructions[index] == 0x7e || instructions[index] == 0x28 || instructions[index] == 0x6f)
                                        { try { Console.WriteLine($"IL {index:x}: {frame.GetMethod().Module.ResolveMember(BitConverter.ToInt32(instructions, index + 1))}"); } catch { } }
                            }
                            throw;
                        }
                        Submission expected = last;
                        Submission[] expectedAll = ordered.ToArray(); ordered.Clear();
                        Check(submissions > before, "actual native slime renderer submits source artwork");
                        proxy.SetFrameSize(); // DrawNPCDirect's real first-frame entry.
                        native.Invoke(main, new object[] { batch, proxy, false, Vector2.Zero, Color.White });
                        Check(ordered.Count == expectedAll.Length && ordered.Select((command, i) => command.Same(expectedAll[i])).All(same => same),
                            $"all native slime and serialized frozen replica commands match exactly: type={type}, frame={row}, scale={scale}");
                        Console.WriteLine($"Native slime submission comparison: type={type}, row={row}, count={ordered.Count}.");
                        ordered.Clear(); apply.Invoke(metadata, new object[] { proxy, source.position }); proxy.SetFrameSize();
                        native.Invoke(main, new object[] { batch, proxy, false, Vector2.Zero, Color.White });
                        Check(ordered.Count == expectedAll.Length && ordered.Select((command, i) => command.Same(expectedAll[i])).All(same => same),
                            "subsequent native draw retains identical complete frozen slime pose");
                        Check(proxy.width == 23 && last.Dw != 23 && last.Dh != 19,
                            "slime replica renders the actual sprite proportions rather than its collision rectangle");
                    }
                }
                finally { TextureAssets.Npc[type] = oldTexture; GameMain.npcFrameCount[type] = oldFrames; }
            }
        }
        finally { HookEndpointManager.Remove(push, record); GameMain.dedServ = wasServer; TextureAssets.Ninja = oldNinja; TextureAssets.Extra[39] = oldCrown; SetMain(oldMain); }
        Console.WriteLine("PASS: actual native Blue/Mother/King Slime draw commands match serialized replica across frames/scales.");
    }

}
