using System;
using System.Collections;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class DerpyRodMovementRuntimeTests
{
    private static NPC BossPart(NPC parent, int slot, int type, int style)
    {
        NPC part = Spawn(slot, type, style);
        Global(part).OnSpawn(part, new EntitySource_Parent(parent));
        return part;
    }

    private static void InvokeControlledTarget(NPC npc, Action<NPC, bool> original, bool faceTarget = true)
    {
        MethodInfo method = Rod.GetMethod("PreserveControlledTarget", All);
        ParameterExpression self = Expression.Parameter(typeof(NPC));
        ParameterExpression face = Expression.Parameter(typeof(bool));
        Delegate callback = Expression.Lambda(method.GetParameters()[0].ParameterType,
            Expression.Invoke(Expression.Constant(original), self, face), self, face).Compile();
        method.Invoke(null, new object[] { callback, npc, faceTarget });
    }

    private static void CheckNativeBossContexts()
    {
        bool dayTime = GameMain.dayTime;
        int oldPlantBoss = NPC.plantBoss;
        bool oldPlayerActive = GameMain.player[1].active;
        try
        {
            CheckNativeBossScopeRestoration();
            CheckNativeFamilyTargetLock();
            CheckNativeAttachedBossParts();
            CheckNativePlanteraDrawResolver();
            CheckNativePlanteraDrawRewrite();
        }
        finally
        {
            Call("RestoreRedirectedPlayer", null);
            GameMain.dayTime = dayTime;
            NPC.plantBoss = oldPlantBoss;
            GameMain.player[1].active = oldPlayerActive;
        }
    }

    private static void CheckNativeBossScopeRestoration()
    {
        ResetNPCs();
        GameMain.dayTime = true;
        foreach (int bossType in new[] { NPCID.SkeletronHead, NPCID.SkeletronPrime })
        {
            NPC boss = Spawn(10, bossType, bossType == NPCID.SkeletronHead ? 11 : 32);
            Global(boss).Configure(boss, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
            int calls = 0;
            InvokeGuard("RunControlledBossAI", boss, _ =>
            {
                calls++;
                Check(!GameMain.dayTime, "controlled " + bossType + " uses native night behavior");
            });
            Check(calls == 1 && GameMain.dayTime, "boss context executes native AI once and restores daytime");
            bool threw = false;
            try { InvokeGuard("RunControlledBossAI", boss, _ => throw new InvalidOperationException("fixture")); }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException) { threw = true; }
            Check(threw && GameMain.dayTime, "boss context restores daytime after native failure");
        }

        ResetNPCs();
        NPC plant = Spawn(10, NPCID.Plantera, 51);
        Global(plant).Configure(plant, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
        NPC ownHook = BossPart(plant, 11, NPCID.PlanterasHook, 52);
        NPC ownTentacle = BossPart(plant, 12, NPCID.PlanterasTentacle, 53);
        NPC otherPlant = Spawn(20, NPCID.Plantera, 51);
        Global(otherPlant).Configure(otherPlant, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
        NPC otherHook = BossPart(otherPlant, 21, NPCID.PlanterasHook, 52);
        NPC otherTentacle = BossPart(otherPlant, 22, NPCID.PlanterasTentacle, 53);
        NPC wildHook = Spawn(30, NPCID.PlanterasHook, 52);
        NPC wildTentacle = Spawn(31, NPCID.PlanterasTentacle, 53);
        NPC.plantBoss = otherPlant.whoAmI;
        plant.target = GameMain.maxPlayers;
        Call("BeginPlayerRedirect", null, 0, new Vector2(2200, 2100));
        foreach (NPC current in new[] { plant, ownHook, ownTentacle })
        {
            InvokeGuard("RunControlledBossAI", current, _ =>
            {
                Check(NPC.plantBoss == plant.whoAmI, "Plantera and both attachment types read their own native root");
                Check(ownHook.aiStyle == 52 && ownTentacle.type == NPCID.PlanterasTentacle,
                    "native aggregate scans retain the current Plantera family");
                Check(new[] { otherHook, otherTentacle, wildHook, wildTentacle }.All(p => p.active
                    && p.type == NPCID.None && p.aiStyle == 0),
                    "native scans exclude foreign parts while preserving occupied NPC slots");
                if (current != plant)
                    Check(plant.target == 0, "attachment direct parent-target reads use the current redirect");
            });
            Console.WriteLine($"Native target restore diagnostic: type={current.type}, plantBoss={NPC.plantBoss}/{otherPlant.whoAmI}, target={plant.target}/{GameMain.maxPlayers}");
            Check(NPC.plantBoss == otherPlant.whoAmI && plant.target == GameMain.maxPlayers,
                "Plantera context restores global root and held parent target");
            Check(otherHook.type == NPCID.PlanterasHook && otherHook.aiStyle == 52
                && otherTentacle.type == NPCID.PlanterasTentacle && otherTentacle.aiStyle == 53
                && wildHook.type == NPCID.PlanterasHook && wildHook.aiStyle == 52
                && wildTentacle.type == NPCID.PlanterasTentacle && wildTentacle.aiStyle == 53,
                "Plantera context restores exact foreign part metadata");
        }
        bool nativeThrew = false;
        try { InvokeGuard("RunControlledBossAI", ownHook, _ => throw new InvalidOperationException("fixture")); }
        catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException) { nativeThrew = true; }
        Check(nativeThrew && NPC.plantBoss == otherPlant.whoAmI && plant.target == GameMain.maxPlayers
            && otherHook.type == NPCID.PlanterasHook && otherHook.aiStyle == 52
            && wildTentacle.type == NPCID.PlanterasTentacle && wildTentacle.aiStyle == 53,
            "native failure restores every temporary Plantera and parent-target value");
        Call("RestoreRedirectedPlayer", null);

        plant.active = false;
        foreach (NPC orphan in new[] { ownHook, ownTentacle })
        {
            InvokeGuard("RunControlledBossAI", orphan, _ => Check(NPC.plantBoss == -1
                && otherHook.type == NPCID.PlanterasHook && otherHook.aiStyle == 52,
                "orphan Plantera attachment observes native parent loss without adopting another boss"));
            Check(NPC.plantBoss == otherPlant.whoAmI,
                "orphan attachment scope restores the unrelated native Plantera root");
        }

        NPC wildBoss = Spawn(40, NPCID.SkeletronHead, 11);
        InvokeGuard("RunControlledBossAI", wildBoss, _ => Check(GameMain.dayTime
            && NPC.plantBoss == otherPlant.whoAmI && otherHook.type == NPCID.PlanterasHook,
            "wild boss native context remains unchanged"));
    }

    private static void CheckNativeFamilyTargetLock()
    {
        ResetNPCs();
        NPC head = Spawn(10, NPCID.SkeletronHead, 11);
        Global(head).Configure(head, 0, DerpyRodAIMode.Aggressive, DerpyRodCondition.None, 0);
        NPC hand = BossPart(head, 11, NPCID.SkeletronHand, 12);
        GameMain.player[1].active = true;
        GameMain.player[1].dead = false;
        GameMain.player[1].ghost = false;
        GameMain.player[1].Center = hand.Center - new Vector2(500, 200);
        head.target = 1;
        int calls = 0;
        InvokeControlledTarget(hand, (_, _) => calls++);
        Check(calls == 0 && hand.target == 1 && hand.direction == -1 && hand.directionY == -1
            && hand.targetRect.Center == GameMain.player[1].Hitbox.Center,
            "child native closest-target request follows the root player and updates target geometry");
        Call("BeginPlayerRedirect", null, 0, head.Center + new Vector2(300, 100));
        InvokeControlledTarget(head, (_, _) => calls++);
        InvokeControlledTarget(hand, (_, _) => calls++);
        Check(calls == 0 && head.target == 0 && hand.target == 0 && hand.direction == 1
            && hand.directionY == 1, "redirected NPC combat target overrides both root and child closest-player scans");
        Call("RestoreRedirectedPlayer", null);
        InvokeControlledTarget(head, (_, _) => calls++);
        Check(calls == 1, "root without a redirected NPC target keeps native target selection");
        NPC wild = Spawn(20, NPCID.SkeletronHand, 12);
        InvokeControlledTarget(wild, (_, _) => calls++);
        Check(calls == 2, "wild NPC closest-target calls pass through unchanged");
        head.active = false;
        InvokeControlledTarget(hand, (_, _) => calls++);
        Check(calls == 3, "missing family controller cannot pin a child to a stale player target");
        GameMain.player[1].active = false;
    }

    private static void CheckNativeAttachedBossParts()
    {
        Action<NPC> native = typeof(NPC).GetMethod("VanillaAI_Inner", All).CreateDelegate<Action<NPC>>();
        foreach (DerpyRodAIMode mode in new[] { DerpyRodAIMode.Stand, DerpyRodAIMode.Patrol, DerpyRodAIMode.Follow })
        foreach (var partType in new[]
        {
            (NPCID.SkeletronHead, 11, NPCID.SkeletronHand, 12),
            (NPCID.SkeletronPrime, 32, NPCID.PrimeCannon, 35),
            (NPCID.SkeletronPrime, 32, NPCID.PrimeSaw, 33),
            (NPCID.SkeletronPrime, 32, NPCID.PrimeVice, 34),
            (NPCID.SkeletronPrime, 32, NPCID.PrimeLaser, 36),
            (NPCID.Plantera, 51, NPCID.PlanterasHook, 52),
            (NPCID.Plantera, 51, NPCID.PlanterasTentacle, 53),
        })
        {
            ResetNPCs();
            NPC head = Spawn(10, partType.Item1, partType.Item2);
            Global(head).Configure(head, 0, mode, DerpyRodCondition.None, 0);
            head.ai[0] = 1f;
            head.localAI[0] = 1f;
            NPC part = BossPart(head, 11, partType.Item3, partType.Item4);
            part.Center = head.Center + new Vector2(-100, 100);
            part.ai[0] = -1f;
            part.ai[1] = head.whoAmI;
            part.localAI[0] = part.type == NPCID.PlanterasHook || part.type == NPCID.PlanterasTentacle ? 1000f : 0f;
            if (part.type == NPCID.PlanterasHook)
            {
                part.ai[0] = (int)head.Center.X / 16;
                part.ai[1] = (int)head.Center.Y / 16;
            }
            NPC.plantBoss = -1;
            head.target = GameMain.maxPlayers;
            for (int tick = 0; tick < 3; tick++)
            {
                Check(Global(part).PreAI(part), mode + " permits native attachment update for " + part.type);
                Console.WriteLine($"Native attachment diagnostic: mode={mode}, type={part.type}, tick={tick}, localAI0={part.localAI[0]}, target={part.target}, parentTarget={head.target}");
                InvokeGuard("RunControlledBossAI", part, native);
                Global(part).PostAI(part);
                part.position += part.velocity;
                Check(part.active && part.life > 0 && part.aiStyle == partType.Item4
                    && float.IsFinite(part.position.X) && float.IsFinite(part.position.Y)
                    && float.IsFinite(part.rotation) && float.IsFinite(part.velocity.X)
                    && part.friendly == (mode == DerpyRodAIMode.Follow),
                    mode + " installed native attachment AI preserves live finite allied parts: " + part.type);
                Check(head.target == GameMain.maxPlayers && NPC.plantBoss == -1,
                    "actual native attachment AI restores held head target and global Plantera root");
            }
        }
    }

    private static void CheckNativePlanteraDrawResolver()
    {
        ResetNPCs();
        NPC first = Spawn(10, NPCID.Plantera, 51);
        NPC second = Spawn(20, NPCID.Plantera, 51);
        Global(first).Configure(first, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
        Global(second).Configure(second, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
        NPC firstHook = BossPart(first, 11, NPCID.PlanterasHook, 52);
        NPC firstTentacle = BossPart(first, 12, NPCID.PlanterasTentacle, 53);
        NPC secondHook = BossPart(second, 21, NPCID.PlanterasHook, 52);
        NPC wild = Spawn(30, NPCID.PlanterasHook, 52);
        foreach (NPC part in new[] { firstHook, firstTentacle, secondHook })
        {
            int expected = part == secondHook ? second.whoAmI : first.whoAmI;
            Check((int)Call("GetPlanteraDrawParent", null, -1, part.whoAmI) == expected
                && (int)Call("GetPlanteraDrawParent", null, 100, part.whoAmI) == expected,
                "Plantera chain rendering uses the correct live family root regardless of global plantBoss");
        }
        Check((int)Call("GetPlanteraDrawParent", null, 123, wild.whoAmI) == 123
            && (int)Call("GetPlanteraDrawParent", null, 123, first.whoAmI) == 123
            && (int)Call("GetPlanteraDrawParent", null, 123, -1) == 123
            && (int)Call("GetPlanteraDrawParent", null, 123, GameMain.maxNPCs) == 123,
            "Plantera rendering preserves native roots for wild/nonpart/out-of-range NPCs");
        first.active = false;
        Check((int)Call("GetPlanteraDrawParent", null, second.whoAmI, firstHook.whoAmI) == -1,
            "orphan Plantera chains do not draw to another boss");
        first = Spawn(10, NPCID.Plantera, 51);
        Global(first).Configure(first, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
        Check((int)Call("GetPlanteraDrawParent", null, second.whoAmI, firstTentacle.whoAmI) == -1,
            "reused controller slot cannot attach an old family's chain to a new boss");
    }

    private static void CheckNativePlanteraDrawRewrite()
    {
        Type moduleType = Assembly.Load("Mono.Cecil").GetType("Mono.Cecil.ModuleDefinition", true);
        using var module = (IDisposable)moduleType.GetMethod("ReadModule", new[] { typeof(string) })
            .Invoke(null, new object[] { typeof(NPC).Assembly.Location });
        object main = ((IEnumerable)moduleType.GetProperty("Types").GetValue(module)).Cast<object>()
            .Single(type => (string)type.GetType().GetProperty("FullName").GetValue(type) == "Terraria.Main");
        object draw = ((IEnumerable)main.GetType().GetProperty("Methods").GetValue(main)).Cast<object>()
            .Single(method => (string)method.GetType().GetProperty("Name").GetValue(method) == "DrawNPCs");
        Type contextType = Rod.GetMethod("ResolvePlanteraDrawParents", All).GetParameters()[0].ParameterType;
        using var context = (IDisposable)Activator.CreateInstance(contextType, new[] { draw });
        Call("ResolvePlanteraDrawParents", null, context);
        object body = draw.GetType().GetProperty("Body").GetValue(draw);
        object[] instructions = ((IEnumerable)body.GetType().GetProperty("Instructions").GetValue(body)).Cast<object>().ToArray();
        int rewritten = instructions.Count(instruction =>
            instruction.GetType().GetProperty("Operand").GetValue(instruction)?.ToString()
                .Contains("GetPlanteraDrawParent") == true);
        int nativeReads = instructions.Count(instruction =>
            instruction.GetType().GetProperty("Operand").GetValue(instruction)?.ToString()
                .Contains("Terraria.NPC::plantBoss") == true);
        Check((int)Rod.GetField("nativePlanteraDrawReadCount", All).GetValue(null) == 9
            && rewritten == 9 && nativeReads == 9,
            "installed DrawNPCs rewrites all nine native root reads, including both chain visibility guards");
        Console.WriteLine($"Native Plantera IL diagnostic: original root reads={nativeReads}, family resolver calls={rewritten}");
    }
}
