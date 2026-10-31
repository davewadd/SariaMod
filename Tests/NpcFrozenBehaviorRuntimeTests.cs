using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Gores;
using Terraria;
using Terraria.ID;
using Terraria.DataStructures;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class NpcBodySpriteRuntimeTests
{
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void WarmFrozenAICaller(NPC npc) => npc.AI();

    private static void FrozenBehaviorCoverage()
    {
        using var fixture = new ThermalFixture();
        var controller = new NpcFrozenController();
        bool oldServer = GameMain.dedServ;
        double oldTime = GameMain.time;
        int oldMode = GameMain.netMode;
        var installed = new List<(MethodInfo Method, Delegate Handler)>();
        int aiCalls = 0, frameCalls = 0, wetCalls = 0, wetMode = 0;
        float floor = float.PositiveInfinity;
        Action<NPC> recordAI = npc => { aiCalls++; npc.ai[2]++; };
        Action<NPC, int> recordFrame = (npc, height) => { frameCalls++; npc.frame.Y += height; npc.frameCounter++; };
        Func<Vector2, int, int, bool> wet = (_, _, _) =>
        {
            int part = wetCalls++ % 5;
            return wetMode == 1 || wetMode == 2 && (part == 2 || part == 4);
        };
        Func<Vector2, Vector2, int, int, bool, bool, int, Vector2> collision = (position, velocity, width, height, _, _, _) =>
            new Vector2(velocity.X, Math.Min(velocity.Y, Math.Max(0, floor - position.Y - height)));
        void Hook(MethodInfo method, Delegate handler)
        {
            HookEndpointManager.Add(method, handler);
            installed.Add((method, handler));
        }
        Action<NPC> nativeAI = (Action<NPC>)typeof(NPC).GetMethod("AI", All, null, Type.EmptyTypes, null)
            .CreateDelegate(typeof(Action<NPC>));
        Action<NPC> nativeFrame = (Action<NPC>)typeof(NPC).GetMethod("FindFrame", All, null, Type.EmptyTypes, null)
            .CreateDelegate(typeof(Action<NPC>));
        Action<NPC, int> frameDispatch = (Action<NPC, int>)typeof(NPCLoader).GetMethod("FindFrame", All)
            .CreateDelegate(typeof(Action<NPC, int>));
        NPC Spawn(int slot, int style = 3)
        {
            NPC npc = fixture.Spawn(slot);
            npc.type = NPCID.GreekSkeleton;
            npc.aiStyle = style;
            npc.realLife = -1;
            npc.ai = new float[4];
            npc.localAI = new float[4];
            npc.frame = new Rectangle(0, 3, 20, 1);
            npc.frameCounter = 4.25;
            npc.direction = 1;
            npc.spriteDirection = -1;
            npc.rotation = .37f;
            npc.noGravity = true;
            npc.position = new Vector2(300 + slot, 300);
            return npc;
        }
        void Link(NPC head, NPC child, bool sharedLife)
        {
            head.ai[0] = child.whoAmI;
            child.ai[1] = head.whoAmI;
            if (sharedLife) { head.realLife = head.whoAmI; child.realLife = head.whoAmI; }
        }
        void Freeze(NPC npc) => npc.AddBuff(fixture.Frozen, 900, quiet: true);
        void Thaw(NPC npc)
        {
            int index = npc.FindBuffIndex(fixture.Frozen);
            if (index >= 0) npc.DelBuff(index);
        }
        void MoveThenFrame(NPC npc)
        {
            nativeAI(npc);
            // Installed UpdateNPC_Inner's noTileCollide branch integrates velocity
            // after NPC.AI and before FindFrame. Keep that order without world tiles.
            npc.oldPosition = npc.position;
            npc.position += npc.velocity;
            nativeFrame(npc);
        }
        bool loaded = false;
        try
        {
            GameMain.dedServ = true;
            GameMain.netMode = NetmodeID.SinglePlayer;
            Hook(typeof(NPCLoader).GetMethod("NPCAI", All), recordAI);
            Hook(typeof(NPCLoader).GetMethod("FindFrame", All), recordFrame);
            Hook(typeof(Collision).GetMethod("WetCollision", All), wet);
            Hook(typeof(Collision).GetMethod("TileCollision", All), collision);
            Hook(typeof(FairyGlobalNPC).Assembly.GetType("SariaMod.VisualDustLimiter", true)
                .GetMethod("TryReserveColdDustSlots", All), (Func<int, bool>)(_ => false));
            NPC warmed = Spawn(100);
            for (int i = 0; i < 10; i++) WarmFrozenAICaller(warmed);
            int warmedDispatches = aiCalls;
            controller.Load(); loaded = true;
            controller.OnWorldLoad();
            Freeze(warmed);
            WarmFrozenAICaller(warmed);
            Check(aiCalls == warmedDispatches && warmed.velocity.X == 0,
                "a caller optimized before controller installation still reaches the substantive frozen dispatcher gate");
            warmed.active = false;
            Console.WriteLine("Warmed frozen caller maintenance: wetCalls=" + wetCalls + " before scenario reset.");
            wetCalls = 0;

            NPC hoplite = Spawn(10);
            int frozenSize = hoplite.GetGlobalNPC<FairyGlobalNPC>().RandomSize;
            Check(frozenSize >= 9 && frozenSize <= 11, "frozen fixture retains the normal initialized size range");
            Console.WriteLine("Frozen behavior fixture: NPC=" + hoplite.type + ", size=" + frozenSize
                + ", buff arrays=" + hoplite.buffType.Length + "/" + hoplite.buffTime.Length
                + ", immunity=" + hoplite.buffImmune.Length + ", frame=" + hoplite.frame + ".");
            Freeze(hoplite);
            Rectangle pose = hoplite.frame;
            double counter = hoplite.frameCounter;
            int beforeAI = aiCalls, beforeFrames = frameCalls;
            FieldInfo timer = typeof(FairyGlobalNPC).GetField("frozenFrostburnTimer", All);
            for (int i = 0; i < 90; i++)
            {
                controller.PreUpdateNPCs();
                MoveThenFrame(hoplite);
                controller.PostUpdateNPCs();
                Check(hoplite.frame == pose && hoplite.frameCounter == counter && hoplite.rotation == .37f
                    && hoplite.direction == 1 && hoplite.spriteDirection == -1,
                    "frozen Hoplite keeps the captured frame, counter and facing on native frame call " + i);
            }
            Check(aiCalls == beforeAI && frameCalls == beforeFrames && hoplite.ai[2] == 0,
                "native NPC entrypoints never dispatch frozen attack AI or frame animation");
            Console.WriteLine("Frozen Hoplite maintenance: timer=" + timer.GetValue(hoplite.GetGlobalNPC<FairyGlobalNPC>())
                + ", expected timer=90.");
            Check((int)timer.GetValue(hoplite.GetGlobalNPC<FairyGlobalNPC>()) == 90,
                "frozen maintenance runs exactly once per skipped native AI call");
            Check(hoplite.velocity == new Vector2(0, 10), "frozen dry fall retains speed 10");
            int cooldown = 0;
            FairyGlobalNPC fairy = hoplite.GetGlobalNPC<FairyGlobalNPC>();
            Check(!fairy.CanHitPlayer(hoplite, null, ref cooldown) && fairy.CanHitNPC(hoplite, hoplite) == false
                && fairy.CanFallThroughPlatforms(hoplite) == false,
                "effective frozen NPC cannot hurt through contact or fall through platforms");
            hoplite.netOffset = new Vector2(7, -2);
            Vector2 start = hoplite.position;
            nativeFrame(hoplite);
            Near(hoplite.position, start, "native FindFrame wrapper balances its network draw offset exactly once while frozen");
            hoplite.netOffset = Vector2.Zero;

            // Liquid behavior is now verified with real tiles, species gravity
            // and full updates in ConnectedFreezeCoverage, not WetCollision mocks.
            hoplite.noTileCollide = true;
            floor = hoplite.position.Y + hoplite.height + 3;
            controller.PreUpdateNPCs(); MoveThenFrame(hoplite); controller.PostUpdateNPCs();
            Check(hoplite.position.Y == floor - hoplite.height && hoplite.velocity.Y == 0 && hoplite.collideY,
                "tile-passing frozen NPC stops at the existing downward collision surface after integration");
            floor = float.PositiveInfinity;
            Thaw(hoplite);
            nativeAI(hoplite); nativeFrame(hoplite);
            Check(aiCalls == beforeAI + 1 && frameCalls == beforeFrames + 1 && hoplite.ai[2] == 1
                && hoplite.frameCounter == counter + 1, "thaw resumes native AI and frame counters from their paused values");

            foreach (bool sharedLife in new[] { false, true })
            {
                controller.OnWorldLoad();
                NPC head = Spawn(40, sharedLife ? 37 : 6), body = Spawn(4, sharedLife ? 37 : 6);
                head.position = new Vector2(500, 500); body.position = new Vector2(500, 540);
                Link(head, body, sharedLife);
                Freeze(head);
                controller.PreUpdateNPCs();
                Vector2 offset = body.position - head.position;
                int attacks = aiCalls;
                MoveThenFrame(body); MoveThenFrame(head); controller.PostUpdateNPCs();
                Near(body.position - head.position, offset, "reverse-index frozen chain preserves its current shape, sharedLife=" + sharedLife);
                Near(body.position, new Vector2(500, 510) + offset, "whole frozen chain falls only once, sharedLife=" + sharedLife);
                Check(aiCalls == attacks && !body.HasBuff(fixture.Frozen) && NpcFrozenController.HasFrozenEffect(body)
                    && FrozenNPCVisualManager.HasChilledGoreEffect(body.whoAmI)
                    && FrozenNPCVisualManager.GetFrozenTintColor(body.whoAmI).HasValue,
                    "leader pauses and coats an unbuffed follower without copying its EnemyFrozen buff");
                Projectile coldHit = ColdPolicyProjectile(typeof(global::SariaMod.Items.Sapphire.HealBubble));
                body.GetGlobalNPC<FairyGlobalNPC>().OnHitByProjectile(body, coldHit, 1, 0, false);
                Check(head.HasBuff(fixture.Frozen), "cold projectile hits preserve inherited leader freeze");
                floor = body.position.Y + body.height + 2;
                controller.PreUpdateNPCs();
                Vector2 beforeFall = head.position;
                MoveThenFrame(head); MoveThenFrame(body); controller.PostUpdateNPCs();
                Near(head.position, beforeFall + new Vector2(0, 2), "lowest frozen segment limits the group's downward fall");
                Near(body.position - head.position, offset, "group collision retains all relative positions");
                floor = float.PositiveInfinity;
                int shatters = thermalShatters;
                body.GetGlobalNPC<FairyGlobalNPC>().OnHitByItem(body, null, null, 1, 0, false);
                Check(!head.HasBuff(fixture.Frozen) && thermalShatters == shatters + 1
                    && !NpcFrozenController.HasFrozenEffect(body), "ordinary body hit shatters its frozen leader and releases inheritance");

                Freeze(body); controller.PreUpdateNPCs();
                attacks = aiCalls;
                Vector2 beforeFollow = body.position;
                head.position += new Vector2(55, -25);
                MoveThenFrame(body); controller.PostUpdateNPCs();
                Check(aiCalls == attacks && body.position != beforeFollow && body.position != head.position + offset,
                    "individually frozen body follows its live predecessor without running attack AI");
                Vector2 travellingOffset = body.position - head.position;
                Freeze(head); controller.PreUpdateNPCs();
                MoveThenFrame(body); MoveThenFrame(head); controller.PostUpdateNPCs();
                Near(body.position - head.position, travellingOffset,
                    "freezing a formerly live leader captures the follower's current offset without snapping");
                Thaw(head); Thaw(body); controller.PostUpdateNPCs();
                Check(!NpcFrozenController.HasFrozenEffect(body), "all inherited pause ends as soon as the leader thaws");
                Freeze(head); controller.PreUpdateNPCs();
                head.active = false;
                Check(!NpcFrozenController.HasFrozenEffect(body), "dead leader cannot retain inherited freeze");
                NPC replacement = Spawn(head.whoAmI, head.aiStyle);
                Freeze(replacement);
                Check(!NpcFrozenController.HasFrozenEffect(body), "replacement head slot cannot adopt the old body's nonreciprocal link");
                body.active = replacement.active = false;
            }

            controller.OnWorldLoad();
            NPC sourceHead = Spawn(80, 6), sourceChild = Spawn(20, 6);
            Link(sourceHead, sourceChild, false); Freeze(sourceHead);
            sourceChild.frame = new Rectangle(0, 6, 20, 1);
            sourceChild.frameCounter = 8.5;
            sourceChild.rotation = .91f;
            sourceChild.direction = -1;
            sourceChild.spriteDirection = 1;
            byte[] childPose = EncodeThermalSnapshot(sourceChild), headPose = EncodeThermalSnapshot(sourceHead);
            sourceHead.active = sourceChild.active = false;
            NPC clientHead = Spawn(70, 6), clientChild = Spawn(7, 6);
            Link(clientHead, clientChild, false);
            GameMain.dedServ = false; GameMain.netMode = NetmodeID.MultiplayerClient;
            clientChild.frame = new Rectangle(0, 40, 20, 40);
            ApplyThermalSnapshot(clientChild, childPose);
            Check(!NpcFrozenController.HasFrozenEffect(clientChild), "a pending pose never grants a speculative freeze");
            nativeAI(clientChild); frameDispatch(clientChild, 40);
            ApplyThermalSnapshot(clientHead, headPose);
            Console.WriteLine($"Pending child before head alignment: frame={clientChild.frame}, counter={clientChild.frameCounter}.");
            controller.PreUpdateNPCs(); frameDispatch(clientChild, 40);
            Console.WriteLine($"Pending child after head alignment: frame={clientChild.frame}, counter={clientChild.frameCounter}, expectedRow=240/counter8.5.");
            Check(clientChild.frame.Y == 240 && clientChild.frameCounter == 8.5,
                "child-before-leader snapshot retains authoritative frame row and converts server one-pixel coordinates");
            Check(clientChild.rotation == .91f && clientChild.direction == -1 && clientChild.spriteDirection == 1,
                "first chain alignment preserves all received authority pose components");
            Thaw(clientHead); controller.PostUpdateNPCs();
            clientChild.frame.Y = 120; clientChild.frameCounter = 12.5;
            Freeze(clientChild); controller.PreUpdateNPCs(); frameDispatch(clientChild, 40);
            Check(clientChild.frame.Y == 120 && clientChild.frameCounter == 12.5,
                "a later independent freeze cannot retain the previous received pose after thaw");
            Console.WriteLine("PASS: native frozen AI/frame gates, unchanged fall/float, contact suppression, ordered segmented motion, thaw/shatter/reuse, and pending authority pose synchronization.");
        }
        finally
        {
            if (loaded) controller.Unload();
            for (int i = installed.Count - 1; i >= 0; i--) HookEndpointManager.Remove(installed[i].Method, installed[i].Handler);
            GameMain.dedServ = oldServer;
            GameMain.time = oldTime;
            GameMain.netMode = oldMode;
        }
    }

    private delegate int FrozenProjectileRecorder(IEntitySource source, float x, float y, float speedX,
        float speedY, int type, int damage, float knockback, int owner, float ai0, float ai1);
    private delegate void FrozenNativeHitEffect(NPC npc, int direction, double damage);
    private delegate void FrozenNativeHitEffectHook(FrozenNativeHitEffect original, NPC npc, int direction, double damage);

    // Keep the real NPC.UpdateNPC -> UpdateNPC_Inner -> NPCLoader.NPCAI ->
    // VanillaAI -> AI_003_Fighters path. Only projectile allocation and cosmetic
    // dust reservation are intercepted, so no attack-AI recorder can mask a bypass.
    private static void FrozenNativeAttackCoverage()
    {
        using var fixture = new ThermalFixture();
        var controller = new NpcFrozenController();
        Player[] oldPlayers = GameMain.player;
        Tilemap oldTiles = GameMain.tile;
        int oldWidth = GameMain.maxTilesX, oldHeight = GameMain.maxTilesY;
        bool oldServer = GameMain.dedServ, oldDay = GameMain.dayTime;
        int oldMode = GameMain.netMode;
        int projectiles = 0, lastType = -1;
        int nativeLights = 0;
        int remnantHitEffects = 0;
        bool remnantPhase = false;
        MethodInfo hitEffect = typeof(NPC).GetMethod("VanillaHitEffect_Inner", All);
        FrozenNativeHitEffectHook recordRemnantEffect = (original, npc, direction, damage) =>
        {
            if (remnantPhase && npc.life == 0 && npc.realLife == -1
                && (npc.type == NPCID.WyvernLegs || npc.type == NPCID.WyvernTail)
                && (npc.whoAmI == 4 || npc.whoAmI == 8 || npc.whoAmI == 41 || npc.whoAmI == 37))
            {
                remnantHitEffects++;
                Console.WriteLine($"Native remnant cosmetic death: npc={npc.whoAmI}, type={npc.type}, calls={remnantHitEffects}.");
            }
            else original(npc, direction, damage);
        };
        MethodInfo addLight = typeof(Lighting).GetMethod("AddLight", All, null,
            new[] { typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) }, null);
        Action<int, int, float, float, float> recordLight = (_, _, _, _, _) => nativeLights++;
        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(float), typeof(float), typeof(float), typeof(float),
                typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        FrozenProjectileRecorder record = (_, _, _, _, _, type, _, _, _, _, _) =>
        { projectiles++; lastType = type; return 0; };
        MethodInfo reserve = typeof(FairyGlobalNPC).Assembly.GetType("SariaMod.VisualDustLimiter", true)
            .GetMethod("TryReserveColdDustSlots", All);
        FieldInfo updateBuffs = typeof(BuffLoader).GetField("HookUpdateNPC", All);
        object oldUpdateBuffs = updateBuffs.GetValue(null);
        Func<int, bool> noDust = _ => false;
        bool loaded = false;
        HookEndpointManager.Add(spawn, record);
        HookEndpointManager.Add(reserve, noDust);
        HookEndpointManager.Add(addLight, recordLight);
        HookEndpointManager.Add(hitEffect, recordRemnantEffect);
        try
        {
            // BuffLoader.ResizeArrays normally builds this typed empty hook
            // array when there are no GlobalBuff overrides in the loader.
            Console.WriteLine("Native NPC buff update hooks before fixture setup: "
                + (oldUpdateBuffs == null ? "null" : "length=" + ((Array)oldUpdateBuffs).Length) + ".");
            updateBuffs.SetValue(null, Array.CreateInstance(updateBuffs.FieldType.GetElementType(), 0));
            int updateBuffCount = ((Array)updateBuffs.GetValue(null)).Length;
            Console.WriteLine("Native NPC buff update hooks in fixture: length=" + updateBuffCount + ".");
            Check(updateBuffCount == 0, "native BuffSetFlags uses the loader's initialized empty GlobalBuff hook array");
            // These native constructors and Tilemap setup are already used by
            // DerpyRodMovementRuntimeTests. NPC's constructor supplies ai/localAI,
            // buff/immune/trail arrays and thisEntitySourceCache (installed IL).
            for (int i = 0; i < GameMain.npc.Length; i++) GameMain.npc[i] = new NPC { whoAmI = i };
            GameMain.player = new Player[GameMain.maxPlayers + 1];
            for (int i = 0; i < GameMain.player.Length; i++) GameMain.player[i] = new Player();
            Player target = GameMain.player[0];
            target.active = true; target.dead = false; target.statLife = 100;
            target.width = 20; target.height = 40;
            target.position = new Vector2(2350, 2048);
            GameMain.maxTilesX = GameMain.maxTilesY = 512;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
                new object[] { (ushort)512, (ushort)512 }, null);
            GameMain.dedServ = true; GameMain.netMode = NetmodeID.SinglePlayer; GameMain.dayTime = false;

            NPC attached = fixture.Spawn(10);
            NPC hoplite = new NPC { whoAmI = 10, active = true, type = NPCID.GreekSkeleton, aiStyle = 3,
                life = 100, lifeMax = 100, damage = 10, defense = 10, width = 18, height = 40,
                target = 0, direction = 1, spriteDirection = 1, noGravity = true, noTileCollide = true,
                timeLeft = 750, frame = new Rectangle(0, 0, 40, 1), position = new Vector2(2048, 2048) };
            FieldInfo globals = typeof(NPC).GetField("globalNPCs", All);
            globals.SetValue(hoplite, globals.GetValue(attached));
            GameMain.npc[10] = hoplite;
            Check(hoplite.ai.Length == NPC.maxAI && hoplite.localAI.Length == NPC.maxAI
                && hoplite.buffType.Length == NPC.maxBuffs && hoplite.buffImmune.Length == BuffLoader.BuffCount,
                "native Hoplite constructor supplies the installed AI and buff prerequisites");
            Console.WriteLine("Native Hoplite path: complete UpdateNPC_Inner, actual fighter AI, 512x512 empty Tilemap, live target0; attack ai1=51 ai2=3, expected projectile508.");

            // Installed fighter IL9fc4 decrements ai1. NPC481 fires at50 during
            // active ai2 windup and supplies projectile508 to NewProjectile ILae55.
            hoplite.ai[1] = 51; hoplite.ai[2] = 3;
            hoplite.velocity = new Vector2(2, 0);
            hoplite.UpdateNPC(hoplite.whoAmI);
            Check(projectiles == 1 && lastType == 508 && hoplite.ai[1] == 50,
                "unfrozen native Hoplite update actually reaches its spear creation boundary");
            Console.WriteLine("Native positive control: projectiles=" + projectiles + ", type=" + lastType
                + ", attackTimer=" + hoplite.ai[1] + ", velocity=" + hoplite.velocity + ".");

            // UpdateNPC_Inner has now been JIT-compiled before our gate loads.
            controller.Load(); loaded = true; controller.OnWorldLoad();
            hoplite.ai[1] = 51; hoplite.ai[2] = 3;
            hoplite.velocity = new Vector2(2, 0);
            hoplite.AddBuff(fixture.Frozen, 900, quiet: true);
            float frozenX = hoplite.position.X;
            for (int i = 0; i < 60; i++)
            {
                controller.PreUpdateNPCs();
                hoplite.UpdateNPC(hoplite.whoAmI);
                controller.PostUpdateNPCs();
                Check(hoplite.active && hoplite.ai[1] == 51 && hoplite.ai[2] == 3
                    && hoplite.position.X == frozenX && hoplite.velocity.X == 0 && projectiles == 1,
                    "already-compiled complete native update pauses Hoplite movement, windup and projectiles on frozen tick " + i);
            }
            hoplite.DelBuff(hoplite.FindBuffIndex(fixture.Frozen));
            hoplite.velocity.Y = 0; // Put the falling enemy back into its native grounded attack condition.
            hoplite.UpdateNPC(hoplite.whoAmI);
            Check(projectiles == 2 && lastType == 508 && hoplite.ai[1] == 50,
                "thaw resumes the actual paused native spear attack once");
            Console.WriteLine("PASS: real precompiled UpdateNPC_Inner/fighter path: native spear before freeze, 60 frozen updates with no horizontal motion or attack progress, native spear resumes after thaw.");
            remnantPhase = true;
            using var corpses = new CorpseFixture(fixture);
            FrozenNativeSegmentCoverage(fixture, controller);
            FrozenCorpseCoverage(fixture, controller, corpses);
            ConnectedFreezeCoverage(fixture, controller, corpses);
            FrozenWaterFieldCoverage(fixture, controller, corpses);
            FrozenMultiplayerCoverage(fixture, controller, corpses);
            remnantPhase = false;
            Check(remnantHitEffects == 0, "dummy removals do not replay the original enemy's death effects");
            Console.WriteLine("Native cosmetic light submissions intercepted: " + nativeLights + ".");
            Check(nativeLights > 0, "native Destroyer control reaches its cosmetic light boundary without a graphics engine");
        }
        finally
        {
            if (loaded) controller.Unload();
            HookEndpointManager.Remove(hitEffect, recordRemnantEffect);
            HookEndpointManager.Remove(addLight, recordLight);
            HookEndpointManager.Remove(reserve, noDust);
            HookEndpointManager.Remove(spawn, record);
            updateBuffs.SetValue(null, oldUpdateBuffs);
            GameMain.player = oldPlayers; GameMain.tile = oldTiles;
            GameMain.maxTilesX = oldWidth; GameMain.maxTilesY = oldHeight;
            GameMain.dedServ = oldServer; GameMain.dayTime = oldDay; GameMain.netMode = oldMode;
        }
    }
}
