using System;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader.IO;
using GameMain = Terraria.Main;

internal static partial class DerpyRodMovementRuntimeTests
{
    private static readonly (int Head, int Body, int Tail)[] WormFamilies =
    {
        (NPCID.GiantWormHead, NPCID.GiantWormBody, NPCID.GiantWormTail),
        (NPCID.DevourerHead, NPCID.DevourerBody, NPCID.DevourerTail),
        (NPCID.BoneSerpentHead, NPCID.BoneSerpentBody, NPCID.BoneSerpentTail),
        (NPCID.DiggerHead, NPCID.DiggerBody, NPCID.DiggerTail),
        (NPCID.SeekerHead, NPCID.SeekerBody, NPCID.SeekerTail),
        (NPCID.LeechHead, NPCID.LeechBody, NPCID.LeechTail),
        (NPCID.TombCrawlerHead, NPCID.TombCrawlerBody, NPCID.TombCrawlerTail),
        (NPCID.DuneSplicerHead, NPCID.DuneSplicerBody, NPCID.DuneSplicerTail),
        (NPCID.WyvernHead, NPCID.WyvernBody, NPCID.WyvernTail),
        (NPCID.SolarCrawltipedeHead, NPCID.SolarCrawltipedeBody, NPCID.SolarCrawltipedeTail),
        (NPCID.CultistDragonHead, NPCID.CultistDragonBody1, NPCID.CultistDragonTail),
        (NPCID.BloodEelHead, NPCID.BloodEelBody, NPCID.BloodEelTail),
        (NPCID.EaterofWorldsHead, NPCID.EaterofWorldsBody, NPCID.EaterofWorldsTail),
        (NPCID.TheDestroyer, NPCID.TheDestroyerBody, NPCID.TheDestroyerTail),
    };

    private static void CheckAllWormFamilies()
    {
        foreach (var family in WormFamilies)
        foreach (DerpyRodAIMode mode in Enum.GetValues<DerpyRodAIMode>())
        {
            ResetNPCs();
            int style = family.Head == NPCID.TheDestroyer ? 37 : 6;
            NPC head = Spawn(10, family.Head, style);
            head.life = 500;
            Global(head).Configure(head, 0, mode, DerpyRodCondition.Burned, 120);
            Check(Global(head).PreAI(head) && head.aiStyle == style,
                $"worm {family.Head}, {mode}: head permits initial native chain creation");
            // Cleanup target redirection without adding patrol movement to this fixture.
            Call("RestoreRedirectedPlayer", null);
            NPC previous = head;
            foreach (int type in new[] { family.Body, family.Tail })
            {
                NPC segment = Spawn(previous.whoAmI + 1, type, style);
                Global(segment).OnSpawn(segment, new EntitySource_Parent(previous));
                previous.ai[0] = segment.whoAmI;
                segment.ai[1] = previous.whoAmI;
                segment.realLife = family.Head == NPCID.EaterofWorldsHead ? -1 : head.whoAmI;
                Check(Global(segment).IsDerpyRodSpawned && Global(segment).AIMode == mode
                    && Global(segment).Condition == DerpyRodCondition.Burned && Global(segment).DurationSeconds == 120
                    && segment.life == 500 && Field<int>(Global(segment), "spawnHealthPercent") == 50
                    && Field<int>(Global(segment), "segmentHeadIndex") == head.whoAmI
                    && Field<int>(Global(segment), "controllerIndex") == head.whoAmI,
                    $"worm {family.Head}, part {type}, {mode}: source chain preserves settings and head identity");
                Check(Global(segment).PreAI(segment) && segment.aiStyle == style
                    && segment.friendly == (mode == DerpyRodAIMode.Follow),
                    $"worm {family.Head}, part {type}, {mode}: body retains native AI and allegiance");
                segment.velocity = new Vector2(3, -2);
                Global(segment).PostAI(segment);
                if (mode == DerpyRodAIMode.Sentry)
                    Console.WriteLine($"Sentry segment hold: type={type}, velocity={segment.velocity}, anchor={Field<Vector2>(Global(segment), "guardPosition")}, center={segment.Center}");
                Check(segment.velocity == (mode == DerpyRodAIMode.Sentry ? Vector2.Zero : new Vector2(3, -2))
                    && Global(segment).CanHitNPC(segment, head) == false,
                    $"worm {family.Head}, part {type}, {mode}: body avoids independent steering and family attacks");
                previous = segment;
            }
            if (mode == DerpyRodAIMode.Follow)
                Check((Vector2)Call("GetFollowTargetCenter", null, head)
                    == GameMain.player[0].Center + new Vector2(-80, 0),
                    $"worm {family.Head}: body and tail do not consume follower positions");
        }

        // Milkyway Weaver is a single NPC. Its legacy body/tail IDs are not
        // spawned by the installed native AI and ai[0] remains zero normally.
        foreach (DerpyRodAIMode mode in Enum.GetValues<DerpyRodAIMode>())
        {
            ResetNPCs();
            NPC weaver = Spawn(10, NPCID.StardustWormHead, 6);
            Global(weaver).Configure(weaver, 0, mode, DerpyRodCondition.None, 0);
            if (mode == DerpyRodAIMode.Follow)
                weaver.Center = (Vector2)Call("GetFollowTargetCenter", null, weaver);
            Check(Global(weaver).PreAI(weaver) == (mode is DerpyRodAIMode.Aggressive or DerpyRodAIMode.Sentry)
                && weaver.ai[0] == 0 && weaver.aiStyle == 6,
                mode + " Milkyway Weaver obeys controls without waiting for nonexistent body segments");
            Global(weaver).PostAI(weaver);
        }
    }

    private static void CheckBossAssemblyControls()
    {
        foreach (var boss in new[]
        {
            (NPCID.SkeletronHead, 11, new[] { NPCID.SkeletronHand }),
            (NPCID.SkeletronPrime, 32, new[] { NPCID.PrimeCannon, NPCID.PrimeSaw, NPCID.PrimeVice, NPCID.PrimeLaser }),
            (NPCID.Plantera, 51, new[] { NPCID.PlanterasHook, NPCID.PlanterasTentacle }),
        })
        foreach (DerpyRodAIMode mode in Enum.GetValues<DerpyRodAIMode>())
        {
            ResetNPCs();
            NPC head = Spawn(10, boss.Item1, boss.Item2);
            Global(head).Configure(head, 0, mode, DerpyRodCondition.None, 0);
            Check(Global(head).PreAI(head) && head.aiStyle == boss.Item2,
                $"boss {boss.Item1}, {mode}: initial native update creates attached NPCs");
            Call("RestoreRedirectedPlayer", null);
            if (head.type == NPCID.Plantera) head.localAI[0] = 1;
            else head.ai[0] = 1;
            if (mode == DerpyRodAIMode.Stand || mode == DerpyRodAIMode.Patrol)
                Check(!Global(head).PreAI(head) && head.aiStyle == boss.Item2,
                    $"boss {boss.Item1}, {mode}: completed assembly stops independent head AI without invalidating parts");
            if (head.type == NPCID.Plantera)
            {
                head.life = head.lifeMax / 2;
                Check(Global(head).PreAI(head) && head.aiStyle == 51,
                    mode + " Plantera permits its native second-phase tentacle creation at half health");
                Call("RestoreRedirectedPlayer", null);
                head.localAI[0] = 2;
            }
            int slot = 11;
            foreach (int partType in boss.Item3)
            {
                // Native defaults establish each hand, weapon and vine's actual AI style.
                var native = new NPC();
                native.SetDefaults(partType);
                NPC part = Spawn(slot++, partType, native.aiStyle);
                Global(part).OnSpawn(part, new EntitySource_Parent(head));
                part.ai[1] = head.whoAmI;
                Check(Global(part).PreAI(part) && part.aiStyle == native.aiStyle
                    && part.friendly == (mode == DerpyRodAIMode.Follow)
                    && Field<int>(Global(part), "controllerIndex") == head.whoAmI,
                    $"boss part {partType}, {mode}: attached NPC retains native style, controller and allegiance");
                part.velocity = new Vector2(2, -3);
                Global(part).PostAI(part);
                Check(part.velocity == (mode == DerpyRodAIMode.Sentry ? Vector2.Zero : new Vector2(2, -3)),
                    $"boss part {partType}, {mode}: parent controls do not replace attachment motion");
            }
            if (mode == DerpyRodAIMode.Follow)
                Check((Vector2)Call("GetFollowTargetCenter", null, head)
                    == GameMain.player[0].Center + new Vector2(-80, 0),
                    $"boss {boss.Item1}: all attached NPCs share the head's single follower position");
        }
    }

    private static void CheckFamilyCombatTargets()
    {
        foreach (var family in new[]
        {
            (NPCID.SkeletronHead, 11, NPCID.SkeletronHand, 12),
            (NPCID.EaterofWorldsHead, 6, NPCID.EaterofWorldsBody, 6),
            (NPCID.TheDestroyer, 37, NPCID.TheDestroyerBody, 37),
        })
        foreach (DerpyRodAIMode mode in new[]
            { DerpyRodAIMode.Follow, DerpyRodAIMode.Ignore, DerpyRodAIMode.AttackAndDefend })
        {
            ResetNPCs();
            NPC parent = Spawn(10, family.Item1, family.Item2);
            Global(parent).Configure(parent, 0, mode, DerpyRodCondition.None, 0);
            parent.ai[0] = 1;
            NPC hand = Spawn(11, family.Item3, family.Item4);
            Global(hand).OnSpawn(hand, new EntitySource_Parent(parent));
            hand.ai[1] = parent.whoAmI;
            parent.ai[0] = hand.whoAmI;
            hand.Center = parent.Center + new Vector2(400, 0);
            NPC child = Spawn(12, NPCID.Bee, 5);
            Global(child).OnSpawn(child, new EntitySource_Parent(parent));
            child.Center = hand.Center;
            NPC parentTarget = Spawn(30, NPCID.DemonEye, 2);
            parentTarget.Center = parent.Center + new Vector2(100, 0);
            NPC closerToChildren = Spawn(31, NPCID.DemonEye, 2);
            closerToChildren.Center = hand.Center + new Vector2(80, 0);
            parentTarget.friendly = closerToChildren.friendly = mode == DerpyRodAIMode.Ignore;
            Vector2 playerPosition = GameMain.player[0].position;
            Check(Global(parent).PreAI(parent) && Call("GetCombatTarget", Global(parent), parent) == parentTarget,
                $"{mode}, parent {parent.type}: parent selects the nearest valid target before its offspring update");
            Global(parent).PostAI(parent);
            foreach (NPC descendant in new[] { hand, child })
            {
                Check(Global(descendant).PreAI(descendant)
                    && Call("GetCombatTarget", Global(descendant), descendant) == parentTarget
                    && GameMain.player[0].Center == parentTarget.Center,
                    $"{mode}, child {descendant.type}: offspring attack the parent's target despite a closer competing NPC");
                Global(descendant).PostAI(descendant);
                Check(GameMain.player[0].position == playerPosition,
                    mode + " child targeting restores the actual owner position after native AI");
            }
            parentTarget.active = false;
            Check(Global(parent).PreAI(parent) && Call("GetCombatTarget", Global(parent), parent) == closerToChildren,
                mode + " parent chooses the remaining target after its previous enemy disappears");
            Global(parent).PostAI(parent);
            Check(Call("GetCombatTarget", Global(hand), hand) == closerToChildren
                && Call("GetCombatTarget", Global(child), child) == closerToChildren,
                mode + " descendants immediately share the parent's replacement target");
        }
    }

    private static void CheckFamilyControlNetworking()
    {
        ResetNPCs();
        NPC parent = Spawn(10, NPCID.SkeletronPrime, 32);
        parent.life = 500;
        Global(parent).Configure(parent, 0, DerpyRodAIMode.Follow, DerpyRodCondition.Burned, 120);
        parent.ai[0] = 1;
        NPC arm = Spawn(11, NPCID.PrimeLaser, 36);
        Global(arm).OnSpawn(arm, new EntitySource_Parent(parent));
        NPC enemy = Spawn(30, NPCID.DemonEye, 2);
        enemy.Center = parent.Center + new Vector2(150, 0);
        Global(parent).PreAI(parent);
        Global(parent).PostAI(parent);
        NPC parentClone = Spawn(40, NPCID.SkeletronPrime, 32);
        using (var reader = new BinaryReader(new MemoryStream(Encode(parent))))
            Global(parentClone).ReceiveExtraAI(parentClone, new BitReader(reader), reader);
        Check(Field<int>(Global(parentClone), "combatTargetIndex") == enemy.whoAmI
            && Field<int>(Global(parentClone), "spawnHealthPercent") == 50,
            "network parent state includes its target decision and initial health setting");
        NPC armClone = Spawn(41, NPCID.PrimeLaser, 36);
        using (var reader = new BinaryReader(new MemoryStream(Encode(arm))))
            Global(armClone).ReceiveExtraAI(armClone, new BitReader(reader), reader);
        Check(Global(armClone).IsDerpyRodSpawned && Global(armClone).AIMode == DerpyRodAIMode.Follow
            && Global(armClone).Condition == DerpyRodCondition.Burned && Global(armClone).DurationSeconds == 120
            && Field<int>(Global(armClone), "controllerIndex") == parent.whoAmI
            && Field<int>(Global(armClone), "familyId") == Field<int>(Global(parent), "familyId")
            && Field<int>(Global(armClone), "spawnHealthPercent") == 50,
            "network attached NPC state preserves controller, family, condition, duration and health setting");
        Check(Global(armClone).PreAI(armClone) && armClone.aiStyle == 36
            && GameMain.player[0].Center == enemy.Center,
            "network attached NPC resumes native movement against its parent's selected target");
        Global(armClone).PostAI(armClone);
    }

    private static void CheckAllWormTrainingContexts()
    {
        bool savedCorrupt = GameMain.player[0].ZoneCorrupt;
        bool savedDesert = GameMain.player[0].ZoneUndergroundDesert;
        bool savedDay = GameMain.dayTime;
        double savedSurface = GameMain.worldSurface;
        try
        {
            foreach (var worm in new[]
            {
                (NPCID.DevourerHead, true, false, false, false),
                (NPCID.EaterofWorldsHead, true, false, false, false),
                (NPCID.DuneSplicerHead, false, true, false, true),
                (NPCID.TombCrawlerHead, false, true, false, false),
                (NPCID.BloodEelHead, false, false, true, false),
                (NPCID.GiantWormHead, false, false, false, true),
                (NPCID.BoneSerpentHead, false, false, false, true),
                (NPCID.DiggerHead, false, false, false, true),
                (NPCID.LeechHead, false, false, false, true),
            })
            {
                ResetNPCs();
                GameMain.player[0].ZoneCorrupt = false;
                GameMain.player[0].ZoneUndergroundDesert = false;
                GameMain.dayTime = true;
                GameMain.worldSurface = 300;
                NPC head = Spawn(10, worm.Item1, 6);
                Global(head).Configure(head, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
                head.target = GameMain.maxPlayers;
                int calls = 0;
                InvokeGuard("KeepControlledWormActive", head, npc =>
                {
                    calls++;
                    Check(npc.target == 0 && GameMain.player[0].ZoneCorrupt == worm.Item2
                        && GameMain.player[0].ZoneUndergroundDesert == worm.Item3
                        && GameMain.dayTime == !worm.Item4
                        && GameMain.worldSurface == (worm.Item5 ? 0 : 300),
                        $"worm {worm.Item1}: native training context prevents biome, day and altitude retreat");
                });
                Check(calls == 1 && head.target == GameMain.maxPlayers && !GameMain.player[0].ZoneCorrupt
                    && !GameMain.player[0].ZoneUndergroundDesert && GameMain.dayTime && GameMain.worldSurface == 300,
                    $"worm {worm.Item1}: native context restores player biome, daytime, altitude and target");
                bool threw = false;
                try { InvokeGuard("KeepControlledWormActive", head, _ => throw new InvalidOperationException("fixture")); }
                catch (System.Reflection.TargetInvocationException error) when (error.InnerException is InvalidOperationException)
                { threw = true; }
                Check(threw && head.target == GameMain.maxPlayers && !GameMain.player[0].ZoneCorrupt
                    && !GameMain.player[0].ZoneUndergroundDesert && GameMain.dayTime && GameMain.worldSurface == 300,
                    $"worm {worm.Item1}: native failures restore every temporary training context field");
            }
        }
        finally
        {
            GameMain.player[0].ZoneCorrupt = savedCorrupt;
            GameMain.player[0].ZoneUndergroundDesert = savedDesert;
            GameMain.dayTime = savedDay;
            GameMain.worldSurface = savedSurface;
        }
    }

    private static void CheckPlanteraTeleportAnchors()
    {
        ResetNPCs();
        NPC parent = Spawn(10, NPCID.Plantera, 51);
        Global(parent).Configure(parent, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
        NPC hook = Spawn(11, NPCID.PlanterasHook, 52);
        Global(hook).OnSpawn(hook, new EntitySource_Parent(parent));
        hook.Center = parent.Center + new Vector2(80, 50);
        hook.ai[0] = 120;
        hook.ai[1] = 130;
        hook.localAI[0] = 300;
        NPC tentacle = Spawn(12, NPCID.PlanterasTentacle, 53);
        Global(tentacle).OnSpawn(tentacle, new EntitySource_Parent(parent));
        tentacle.Center = parent.Center + new Vector2(-80, 50);
        NPC otherPlant = Spawn(20, NPCID.Plantera, 51);
        Global(otherPlant).Configure(otherPlant, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
        NPC otherHook = Spawn(21, NPCID.PlanterasHook, 52);
        Global(otherHook).OnSpawn(otherHook, new EntitySource_Parent(otherPlant));
        otherHook.ai[0] = 200;
        Vector2 otherPosition = otherHook.position;
        Vector2 destination = new Vector2(4000, 3000);
        Check((bool)Call("TryTeleportToFollowSlot", null, parent, destination)
            && parent.Center == destination && hook.Center == destination + new Vector2(80, 50)
            && tentacle.Center == destination + new Vector2(-80, 50),
            "Plantera catch-up teleports its full attached assembly while retaining relative positions");
        Check(hook.ai[0] == 0 && hook.ai[1] == 0 && hook.localAI[0] == 0
            && otherHook.ai[0] == 200 && otherHook.position == otherPosition,
            "Plantera catch-up clears stale vine tile anchors and leaves other families unchanged");
    }
}
