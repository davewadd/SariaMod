using System;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using GameMain = Terraria.Main;

internal static class DerpyRodMovementRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault() ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { InitializePaths(); Run(args.Contains("--menu-only")); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(bool menuOnly)
    {
        if (!menuOnly) DerpyRodNpcRuntimeTests.Run();
        DerpyRodSlimeMenuRuntimeTests.Run();
        if (!menuOnly) DerpyRodMovementRuntimeTests.Run();
    }
}

internal static partial class DerpyRodMovementRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Rod = typeof(DerpyRodGlobalNPC);
    private static readonly FieldInfo Globals = typeof(NPC).GetField("globalNPCs", All);
    private static int checks;
    private static object Call(string name, object instance, params object[] args) => Rod.GetMethod(name, All).Invoke(instance, args);
    private static T Field<T>(DerpyRodGlobalNPC value, string name) => (T)Rod.GetField(name, All).GetValue(value);
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: Derpy movement: " + description);
        checks++;
    }

    private static NPC Spawn(int slot, int type = NPCID.WyvernHead, int style = 6)
    {
        NPC npc = new NPC { whoAmI = slot, type = type, aiStyle = style, active = true,
            width = 40, height = 40, life = 1000, lifeMax = 1000, noGravity = true, noTileCollide = true,
            realLife = -1, direction = 1, spriteDirection = 1, target = 0,
            buffType = new int[5], buffTime = new int[5], buffImmune = new bool[BuffID.Count] };
        npc.Center = new Vector2(2048f, 2048f);
        var global = new DerpyRodGlobalNPC();
        global.SetDefaults(npc);
        Array entries = Array.CreateInstance(Globals.FieldType.GetElementType(), 1);
        entries.SetValue(Activator.CreateInstance(Globals.FieldType.GetElementType(), All, null,
            new object[] { (ushort)0, global }, null), 0);
        Globals.SetValue(npc, entries);
        GameMain.npc[slot] = npc;
        return npc;
    }

    private static DerpyRodGlobalNPC Global(NPC npc) => npc.GetGlobalNPC<DerpyRodGlobalNPC>();
    private static NPC Head(DerpyRodAIMode mode, int slot = 10)
    {
        NPC npc = Spawn(slot);
        Global(npc).Configure(npc, 0, mode, DerpyRodCondition.None, 10);
        return npc;
    }

    private static NPC Segment(NPC head, int slot = 11)
    {
        NPC body = Spawn(slot, NPCID.WyvernBody);
        Global(body).OnSpawn(body, new EntitySource_Parent(head));
        body.realLife = head.whoAmI;
        body.ai[1] = head.whoAmI;
        head.ai[0] = body.whoAmI;
        return body;
    }

    private static void ResetNPCs()
    {
        for (int i = 0; i < GameMain.maxNPCs; i++) GameMain.npc[i].active = false;
    }

    public static void Run()
    {
        var contentInstance = typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true).MakeGenericType(Rod);
        contentInstance.GetProperty("Instance", All).SetValue(null, new DerpyRodGlobalNPC());
        GameMain.npc = new NPC[GameMain.maxNPCs + 1];
        for (int i = 0; i < GameMain.npc.Length; i++) GameMain.npc[i] = new NPC { whoAmI = i };
        GameMain.player = new Player[GameMain.maxPlayers + 1];
        for (int i = 0; i < GameMain.player.Length; i++) GameMain.player[i] = new Player();
        GameMain.player[0].active = true;
        GameMain.player[0].width = 20; GameMain.player[0].height = 40;
        GameMain.player[0].direction = 1; GameMain.player[0].Center = new Vector2(2400, 2048);
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.maxTilesX = GameMain.maxTilesY = 512;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)512, (ushort)512 }, null);
        CheckChainModes();
        CheckOffspringModes();
        CheckFollow();
        CheckWyvernOrientation();
        CheckPatrol();
        CheckNetworking();
        CheckProjectiles();
        CheckNativeBodyAI();
        CheckBossSegments();
        CheckNativeTrainingContexts();
        CheckSplitControls();
        CheckAllWormFamilies();
        CheckBossAssemblyControls();
        CheckFamilyCombatTargets();
        CheckFamilyControlNetworking();
        CheckAllWormTrainingContexts();
        CheckPlanteraTeleportAnchors();
        CheckPatrolAndHoldBehaviours();
        CheckBehaviourCombat();
        Console.WriteLine($"Passed {checks} Derpy Rod movement, family, target and setting checks before native attachment checks.");
        CheckNativeBossContexts();
        CheckNativeEnvironment();
        CheckSentryMode();
        Console.WriteLine($"Passed {checks} Derpy Rod chain, follow, patrol and network checks.");
    }

    private static void CheckChainModes()
    {
        foreach (DerpyRodAIMode mode in Enum.GetValues<DerpyRodAIMode>())
        {
            ResetNPCs();
            NPC head = Spawn(10);
            head.life = 500;
            Global(head).Configure(head, 0, mode, DerpyRodCondition.None, 10);
            int emptyInactive = GameMain.npc.Count(n => !n.active && ((Array)Globals.GetValue(n)).Length == 0);
            Console.WriteLine($"Target scan diagnostic: mode={mode}, active={GameMain.npc.Count(n => n.active)}, emptyInactive={emptyInactive}");
            Check(!(bool)Call("IsEligibleCombatTarget", Global(head), head, GameMain.npc[0]),
                mode + " rejects inactive engine slots before inspecting mod globals");
            Check(Global(head).PreAI(head) && head.aiStyle == 6, mode + " allows native chain creation");
            head.life = 100;
            NPC body = Segment(head);
            DerpyRodGlobalNPC global = Global(body);
            Check(global.IsDerpyRodSpawned && global.OwnerPlayerIndex == 0 && global.AIMode == mode
                && global.DurationSeconds == 10 && Field<int>(global, "segmentHeadIndex") == head.whoAmI,
                mode + " inherits ownership and controls");
            Check(body.life == 500, mode + " retains selected spawn health after damage to the parent");
            Check(global.PreAI(body) && body.aiStyle == 6, mode + " retains native segment movement");
            body.velocity = new Vector2(1.2f, -2.3f);
            global.PostAI(body);
            Check(body.velocity == (mode == DerpyRodAIMode.Sentry ? Vector2.Zero : new Vector2(1.2f, -2.3f)),
                mode + " retains native body motion except for the stationary Sentry mode");
            Check(body.friendly == (mode == DerpyRodAIMode.Follow), mode + " preserves head allegiance");
            int cooldown = 0;
            Check(global.CanHitPlayer(body, GameMain.player[0], ref cooldown) ==
                (mode != DerpyRodAIMode.Follow && mode != DerpyRodAIMode.Ignore
                    && mode != DerpyRodAIMode.AttackAndDefend && mode != DerpyRodAIMode.Feral),
                mode + " applies head player-contact rules to segments");
            Check(global.CanHitNPC(body, head) == false && Global(head).CanHitNPC(head, body) == false,
                mode + " cannot hit its own linked body");
            if (mode == DerpyRodAIMode.Stand)
            {
                head.velocity = new Vector2(5f);
                Global(head).PostAI(head);
                Global(head).PreAI(head);
                Check(head.velocity == Vector2.Zero && head.aiStyle == 6, "Stand holds the head without invalidating native body links");
            }
        }

        ResetNPCs();
        NPC linkedHead = Head(DerpyRodAIMode.Follow);
        NPC lateBody = Spawn(11, NPCID.WyvernTail);
        lateBody.realLife = linkedHead.whoAmI;
        Check(Global(lateBody).PreAI(lateBody) && Global(lateBody).IsDerpyRodSpawned
            && lateBody.friendly, "late segment state can resolve its synchronized realLife head");
        Global(lateBody).PostAI(lateBody);
        NPC minion = Spawn(12, NPCID.BlueSlime, 1);
        Global(minion).OnSpawn(minion, new EntitySource_Parent(linkedHead));
        Check(Global(minion).IsDerpyRodSpawned && Global(minion).AIMode == DerpyRodAIMode.Follow
            && Field<int>(Global(minion), "segmentHeadIndex") == -1,
            "ordinary offspring inherit controls without becoming chain segments");
        NPC wild = Spawn(13);
        NPC wildBody = Spawn(14, NPCID.WyvernBody);
        Global(wildBody).OnSpawn(wildBody, new EntitySource_Parent(wild));
        Check(!Global(wildBody).IsDerpyRodSpawned, "natural wyverns are untouched");
    }

    private static void CheckOffspringModes()
    {
        foreach (DerpyRodAIMode mode in Enum.GetValues<DerpyRodAIMode>())
        {
            ResetNPCs();
            NPC parent = Spawn(10, NPCID.QueenBee, 43);
            parent.life = 500;
            Global(parent).Configure(parent, 0, mode, DerpyRodCondition.Burned, 120);
            parent.life = 1;
            NPC child = Spawn(11, NPCID.Bee, 5);
            child.life = 23;
            child.lifeMax = 45;
            Global(child).OnSpawn(child, new EntitySource_Parent(parent));
            Check(Global(child).IsDerpyRodSpawned && Global(child).AIMode == mode
                && Global(child).OwnerPlayerIndex == 0 && Field<int>(Global(child), "originalAIStyle") == 5,
                mode + " offspring copy controls while preserving their own native AI");
            Check(child.life == 22 && child.lifeMax == 45 && Global(child).Condition == DerpyRodCondition.Burned
                && Global(child).DurationSeconds == 120 && Field<int>(Global(child), "spawnHealthPercent") == 50,
                mode + " offspring inherit the initial health percentage and condition settings after parent damage");
            Check(Field<int>(Global(child), "familyId") == Field<int>(Global(parent), "familyId")
                && Field<int>(Global(child), "segmentHeadIndex") == -1,
                mode + " independent offspring share a family but not a body chain");
            Check(Global(parent).CanHitNPC(parent, child) == false && Global(child).CanHitNPC(child, parent) == false,
                mode + " parent and independent offspring cannot attack each other");
            NPC grandchild = Spawn(12, NPCID.BeeSmall, 5);
            child.active = false;
            Global(grandchild).OnSpawn(grandchild, new EntitySource_Parent(child));
            Check(Global(grandchild).AIMode == mode && Global(grandchild).IsDerpyRodSpawned
                && Field<int>(Global(grandchild), "familyId") == Field<int>(Global(parent), "familyId")
                && Field<int>(Global(grandchild), "controllerIndex") == parent.whoAmI
                && grandchild.life == 500 && Global(grandchild).Condition == DerpyRodCondition.Burned,
                mode + " descendants retain controls even when spawned by a dying parent");
            child.active = true;
            if (mode == DerpyRodAIMode.Follow)
                Check((Vector2)Call("GetFollowTargetCenter", null, parent) != (Vector2)Call("GetFollowTargetCenter", null, child),
                    "independent children reserve their own follower positions");
            if (mode == DerpyRodAIMode.Ignore || mode == DerpyRodAIMode.AttackAndDefend)
                Check(Call("FindNearestNPC", null, parent, false, 1200f) == null,
                    mode + " target search excludes its hostile-flagged family");

            NPC outsider = Spawn(30, NPCID.Bee, 5);
            Global(outsider).Configure(outsider, 0, mode, DerpyRodCondition.None, 0);
            Check(Field<int>(Global(outsider), "familyId") != Field<int>(Global(parent), "familyId"),
                "separately spawned families retain distinct identities");
        }
    }

    private static void CheckFollow()
    {
        ResetNPCs();
        NPC head = Head(DerpyRodAIMode.Follow);
        NPC body = Segment(head);
        Vector2 slot = (Vector2)Call("GetFollowTargetCenter", null, head);
        Check(slot == GameMain.player[0].Center + new Vector2(-80f, 0f), "body does not reserve an extra follower slot");
        NPC second = Head(DerpyRodAIMode.Follow, 20);
        NPC secondBody = Segment(second, 21);
        Check((Vector2)Call("GetFollowTargetCenter", null, head) == slot + new Vector2(0, -18)
            && (Vector2)Call("GetFollowTargetCenter", null, second) == slot + new Vector2(0, 18),
            "multiple wyverns each occupy exactly one slot");
        second.active = secondBody.active = false;
        Vector2 originalPlayer = GameMain.player[0].position;
        Console.WriteLine($"FOLLOW FIXTURE start: player={originalPlayer}, redirect={Rod.GetField("redirectedPlayer", All).GetValue(null)}, "
            + $"savedPlayer={Rod.GetField("redirectedPlayerPosition", All).GetValue(null)}");
        for (int i = 0; i < 240; i++)
        {
            Check(!Global(head).PreAI(head), "idle follow uses head arrival steering");
            Global(head).PostAI(head);
            head.position += head.velocity;
            if (!float.IsFinite(head.rotation) || GameMain.player[0].position != originalPlayer)
                Console.WriteLine($"FOLLOW FIXTURE failed tick={i}, rotation={head.rotation}, player={GameMain.player[0].position}, expected={originalPlayer}");
            Check(float.IsFinite(head.rotation) && GameMain.player[0].position == originalPlayer,
                "follow keeps finite rotation and leaves player untouched");
        }
        Check(Vector2.Distance(head.Center, slot) < 0.01f && head.velocity == Vector2.Zero && head.aiStyle == 6,
            "wyvern arrives and stops at owner slot");

        NPC enemy = Spawn(30, NPCID.DemonEye, 2);
        enemy.Center = head.Center + new Vector2(100, 0);
        Check(Global(head).PreAI(head) && head.aiStyle == 6 && GameMain.player[0].Center == enemy.Center,
            "a real enemy retains vanilla Wyvern attack AI");
        Global(head).PostAI(head);
        Check(GameMain.player[0].position == originalPlayer, "combat target redirect restores owner immediately");
        enemy.active = false;

        head.Center = new Vector2(5000, 4000);
        body.Center = head.Center + new Vector2(-30, 40);
        Vector2 relative = body.Center - head.Center;
        Check(!Global(head).PreAI(head), "distant follower teleports back to its slot");
        Check(head.Center == slot && body.Center - head.Center == relative,
            "catch-up teleports the entire body without stretching the chain");

        Global(head).AIMode = Global(body).AIMode = DerpyRodAIMode.AttackAndDefend;
        head.friendly = body.friendly = false;
        Check(Call("FindNearestNPC", null, head, false, 1200f) == null,
            "guard cannot choose its own hostile-flagged body as an enemy");
    }

    private static void CheckWyvernOrientation()
    {
        Action<NPC> nativeWormAI = typeof(NPC).GetMethod("AI_006_Worms", All).CreateDelegate<Action<NPC>>();
        foreach (Vector2 initialVelocity in new[] {
            new Vector2(-6f, 0f), new Vector2(6f, 0f),
            new Vector2(-6f, 4f), new Vector2(6f, 4f),
            new Vector2(-6f, -4f), new Vector2(6f, -4f) })
        {
            ResetNPCs();
            NPC head = Head(DerpyRodAIMode.Aggressive);
            Segment(head);
            head.velocity = initialVelocity;
            nativeWormAI(head);
            Vector2 movement = head.velocity;
            float nativeRotation = head.rotation;
            int nativeFacing = head.spriteDirection;
            Check(Math.Sign(movement.X) == Math.Sign(initialVelocity.X),
                "native orientation fixture keeps the same horizontal heading");
            head.rotation = 0f;
            head.spriteDirection = -nativeFacing;
            Call("FaceWyvernMovement", null, head, movement);
            Check(head.rotation == nativeRotation && head.spriteDirection == nativeFacing,
                "custom Wyvern steering matches native rotation and facing for " + initialVelocity);
            Check(head.velocity == movement, "correcting Wyvern facing leaves movement unchanged");
        }

        NPC verticalHead = Head(DerpyRodAIMode.Follow);
        foreach (int facing in new[] { -1, 1 })
        {
            verticalHead.spriteDirection = facing;
            Call("FaceWyvernMovement", null, verticalHead, new Vector2(0f, 6f));
            Check(verticalHead.spriteDirection == facing,
                "vertical flight preserves the previous horizontal sprite facing");
            float rotation = verticalHead.rotation;
            Call("FaceWyvernMovement", null, verticalHead, Vector2.Zero);
            Check(verticalHead.rotation == rotation && verticalHead.spriteDirection == facing,
                "stopping preserves the last valid Wyvern orientation");
        }
    }

    private static void CheckPatrol()
    {
        ResetNPCs();
        NPC head = Head(DerpyRodAIMode.Patrol);
        Segment(head);
        Vector2 center = head.Center;
        bool[] quadrants = new bool[4];
        for (int i = 1; i <= 2160; i++)
        {
            Check(!Global(head).PreAI(head), "patrol steers only the completed head");
            Global(head).PostAI(head);
            Check(head.velocity.Length() < 4f && float.IsFinite(head.rotation), "figure eight stays smooth at every step");
            head.position += head.velocity;
            Vector2 offset = head.Center - center;
            Check(Math.Abs(offset.X) <= 480.01f && Math.Abs(offset.Y) <= 240.01f, "enlarged patrol remains centered and bounded");
            if (Math.Abs(offset.X) > 1 && Math.Abs(offset.Y) > 1)
                quadrants[(offset.X > 0 ? 1 : 0) + (offset.Y > 0 ? 2 : 0)] = true;
            if (i % 540 == 0)
                Check(offset.Length() < 0.01f, "figure eight crosses its spawn center every half-cycle");
        }
        Check(quadrants.All(value => value), "both figure-eight loops cover all four quadrants");
    }

    private static byte[] Encode(NPC npc)
    {
        var bits = new BitWriter();
        using var extra = new MemoryStream();
        using (var extraWriter = new BinaryWriter(extra, System.Text.Encoding.UTF8, true))
            Global(npc).SendExtraAI(npc, bits, extraWriter);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        bits.Flush(writer);
        writer.Write(extra.ToArray());
        return stream.ToArray();
    }

    private static void CheckNetworking()
    {
        ResetNPCs();
        NPC head = Head(DerpyRodAIMode.Patrol);
        NPC body = Segment(head);
        for (int i = 0; i < 199; i++)
        {
            Global(head).PostAI(head);
            head.position += head.velocity;
        }
        NPC clone = Spawn(30);
        clone.position = head.position;
        using (var reader = new BinaryReader(new MemoryStream(Encode(head))))
            Global(clone).ReceiveExtraAI(clone, new BitReader(reader), reader);
        Global(head).PostAI(head); Global(clone).PostAI(clone);
        Check(head.velocity == clone.velocity && head.rotation == clone.rotation,
            "late network receiver resumes identical figure-eight phase and anchor");
        NPC bodyClone = Spawn(31, NPCID.WyvernBody);
        using (var reader = new BinaryReader(new MemoryStream(Encode(body))))
            Global(bodyClone).ReceiveExtraAI(bodyClone, new BitReader(reader), reader);
        Check(Global(bodyClone).PreAI(bodyClone) && bodyClone.aiStyle == 6
            && Field<int>(Global(bodyClone), "segmentHeadIndex") == head.whoAmI,
            "network receiver retains body role and native AI");
        Global(bodyClone).PostAI(bodyClone);
    }

    private static void CheckProjectiles()
    {
        ResetNPCs();
        NPC head = Head(DerpyRodAIMode.AttackAndDefend);
        NPC body = Segment(head);
        NPC enemy = Spawn(30, NPCID.DemonEye, 2);
        var projectile = new Projectile { active = true };
        var global = new DerpyRodGlobalProjectile();
        global.SetDefaults(projectile);
        global.OnSpawn(projectile, new EntitySource_Parent(head));
        Check(projectile.friendly && !projectile.hostile && global.CanHitNPC(projectile, body) == false
            && global.CanHitNPC(projectile, head) == false && global.CanHitNPC(projectile, enemy) == true,
            "friendly rod projectiles cannot hit their own head or segments");

        var projectileContent = typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(DerpyRodGlobalProjectile));
        projectileContent.GetProperty("Instance", All).SetValue(null, new DerpyRodGlobalProjectile());
        foreach (DerpyRodAIMode mode in Enum.GetValues<DerpyRodAIMode>())
        {
            ResetNPCs();
            NPC parent = Spawn(10, NPCID.DukeFishron, 69);
            parent.life = 500;
            Global(parent).Configure(parent, 0, mode, DerpyRodCondition.Burned, 120);
            Projectile first = NewProjectileSource(parent);
            Projectile second = NewProjectileSource(first);
            parent.life = 1;
            NPC child = Spawn(11, NPCID.Sharkron, 68);
            Global(child).OnSpawn(child, new EntitySource_Parent(second));
            Check(Global(child).IsDerpyRodSpawned && Global(child).AIMode == mode
                && Field<int>(Global(child), "familyId") == Field<int>(Global(parent), "familyId")
                && Field<int>(Global(child), "controllerIndex") == parent.whoAmI
                && Global(child).Condition == DerpyRodCondition.Burned && Global(child).DurationSeconds == 120
                && child.life == 500 && Field<int>(Global(child), "spawnHealthPercent") == 50,
                mode + " projectile-created descendants retain the original NPC's controls and family");
            DerpyRodGlobalProjectile firstGlobal = first.GetGlobalProjectile<DerpyRodGlobalProjectile>();
            Check(firstGlobal.CanHitNPC(first, child) == false, mode + " projectiles exclude independent descendants");
            bool allied = mode == DerpyRodAIMode.Follow || mode == DerpyRodAIMode.Ignore
                || mode == DerpyRodAIMode.AttackAndDefend || mode == DerpyRodAIMode.Feral;
            Check(first.friendly == allied && first.hostile != allied, mode + " source tracking preserves projectile allegiance");

            var bits = new BitWriter();
            using var payload = new MemoryStream();
            using (var writer = new BinaryWriter(payload, System.Text.Encoding.UTF8, true)) firstGlobal.SendExtraAI(first, bits, writer);
            using var encoded = new MemoryStream();
            using (var writer = new BinaryWriter(encoded, System.Text.Encoding.UTF8, true)) { bits.Flush(writer); writer.Write(payload.ToArray()); }
            encoded.Position = 0;
            Projectile received = NewProjectileSource(null);
            using (var reader = new BinaryReader(encoded))
                received.GetGlobalProjectile<DerpyRodGlobalProjectile>().ReceiveExtraAI(received, new BitReader(reader), reader);
            parent.active = false;
            NPC networkChild = Spawn(12, NPCID.Sharkron, 68);
            Global(networkChild).OnSpawn(networkChild, new EntitySource_Parent(received));
            Check(Global(networkChild).AIMode == mode && Global(networkChild).IsDerpyRodSpawned
                && Field<int>(Global(networkChild), "familyId") == Field<int>(Global(parent), "familyId")
                && Field<int>(Global(networkChild), "controllerIndex") == parent.whoAmI
                && Global(networkChild).Condition == DerpyRodCondition.Burned
                && Global(networkChild).DurationSeconds == 120 && networkChild.life == 500
                && Field<int>(Global(networkChild), "spawnHealthPercent") == 50,
                mode + " synchronized projectile lineage retains spawn settings after its NPC parent dies");
        }
    }

    private static Projectile NewProjectileSource(Entity parent)
    {
        var projectile = new Projectile { active = true, hostile = true };
        var global = new DerpyRodGlobalProjectile();
        global.SetDefaults(projectile);
        FieldInfo field = typeof(Projectile).GetField("globalProjectiles", All);
        Array entries = Array.CreateInstance(field.FieldType.GetElementType(), 1);
        entries.SetValue(Activator.CreateInstance(field.FieldType.GetElementType(), All, null,
            new object[] { (ushort)0, global }, null), 0);
        field.SetValue(projectile, entries);
        if (parent != null) global.OnSpawn(projectile, new EntitySource_Parent(parent));
        return projectile;
    }

    private static void InvokeGuard(string name, NPC npc, Action<NPC> native)
    {
        MethodInfo method = Rod.GetMethod(name, All);
        Type originalType = method.GetParameters()[0].ParameterType;
        ParameterExpression self = Expression.Parameter(typeof(NPC));
        Delegate original = Expression.Lambda(originalType, Expression.Invoke(Expression.Constant(native), self), self).Compile();
        method.Invoke(null, new object[] { original, npc });
    }

    private static void CheckBossSegments()
    {
        Action<NPC> wormAI = typeof(NPC).GetMethod("AI_006_Worms", All).CreateDelegate<Action<NPC>>();
        Action<NPC> destroyerAI = typeof(NPC).GetMethod("AI_037_Destroyer", All).CreateDelegate<Action<NPC>>();
        bool previousPaused = GameMain.gamePaused;
        // Native AddLight returns before touching an uninitialized GPU lighting
        // engine while paused. Calling native AI directly still exercises links.
        GameMain.gamePaused = true;
        try
        {
        foreach (int headType in new[] { NPCID.EaterofWorldsHead, NPCID.TheDestroyer })
        foreach (DerpyRodAIMode mode in new[] { DerpyRodAIMode.Stand, DerpyRodAIMode.Patrol, DerpyRodAIMode.Follow })
        {
            ResetNPCs();
            int style = headType == NPCID.TheDestroyer ? 37 : 6;
            NPC head = Spawn(10, headType, style);
            Global(head).Configure(head, 0, mode, DerpyRodCondition.None, 0);
            Check(Global(head).PreAI(head) && head.aiStyle == style, mode + " permits native boss chain bootstrap");
            Global(head).PostAI(head);
            NPC previous = head;
            for (int i = 0; i < 4; i++)
            {
                int type = headType == NPCID.TheDestroyer
                    ? (i == 3 ? NPCID.TheDestroyerTail : NPCID.TheDestroyerBody)
                    : (i == 3 ? NPCID.EaterofWorldsTail : NPCID.EaterofWorldsBody);
                NPC segment = Spawn(11 + i, type, style);
                Global(segment).OnSpawn(segment, new EntitySource_Parent(previous));
                previous.ai[0] = segment.whoAmI;
                segment.ai[1] = previous.whoAmI;
                segment.ai[2] = 3 - i;
                segment.ai[3] = head.whoAmI;
                segment.localAI[0] = -1000f;
                segment.realLife = style == 37 ? head.whoAmI : -1;
                segment.Center = previous.Center + new Vector2(-40, 0);
                previous = segment;
            }
            for (int tick = 0; tick < 3; tick++)
            for (int i = 11; i <= 14; i++)
            {
                NPC segment = GameMain.npc[i];
                Check(Global(segment).PreAI(segment), mode + " keeps native boss segment AI");
                if (style == 37) InvokeGuard("KeepControlledDestroyerActive", segment, destroyerAI);
                else wormAI(segment);
                Global(segment).PostAI(segment);
                Check(segment.active && segment.life > 0 && segment.aiStyle == style
                    && float.IsFinite(segment.rotation) && Field<int>(Global(segment), "segmentHeadIndex") == head.whoAmI,
                    mode + " native boss segments remain alive and linked");
            }
            NPC offspring = Spawn(20, NPCID.Probe, 5);
            Global(offspring).OnSpawn(offspring, new EntitySource_Parent(GameMain.npc[11]));
            Check(Global(offspring).IsDerpyRodSpawned && Global(offspring).AIMode == mode
                && Field<int>(Global(offspring), "segmentHeadIndex") == -1,
                "segment-spawned independent children inherit AI without joining the worm chain");
        }
        }
        finally { GameMain.gamePaused = previousPaused; }
    }

    private static void CheckNativeTrainingContexts()
    {
        ResetNPCs();
        NPC destroyer = Spawn(10, NPCID.TheDestroyerBody, 37);
        Global(destroyer).Configure(destroyer, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
        GameMain.dayTime = true;
        destroyer.target = GameMain.maxPlayers;
        int calls = 0;
        InvokeGuard("KeepControlledDestroyerActive", destroyer, npc =>
        {
            calls++;
            Check(!GameMain.dayTime && npc.target == 0 && !GameMain.player[npc.target].dead,
                "controlled Destroyer native AI receives a live night target");
        });
        Check(calls == 1 && GameMain.dayTime && destroyer.target == GameMain.maxPlayers,
            "Destroyer native context restores daytime and original target");
        GameMain.player[0].dead = true;
        InvokeGuard("KeepControlledDestroyerActive", destroyer, _ => calls++);
        Check(calls == 1, "no living target skips the native whole-Destroyer deactivation branch");
        GameMain.player[0].dead = false;

        NPC eater = Spawn(20, NPCID.EaterofWorldsHead, 6);
        Global(eater).Configure(eater, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
        GameMain.player[0].ZoneCorrupt = false;
        InvokeGuard("KeepControlledWormActive", eater, npc => Check(GameMain.player[npc.target].ZoneCorrupt,
            "controlled Eater native AI does not retreat from the testing biome"));
        Check(!GameMain.player[0].ZoneCorrupt, "Eater guard restores the actual player biome");
        foreach (var hook in new[] { ("KeepControlledDestroyerActive", destroyer), ("KeepControlledWormActive", eater) })
        {
            bool threw = false;
            try { InvokeGuard(hook.Item1, hook.Item2, _ => throw new InvalidOperationException("fixture")); }
            catch (TargetInvocationException exception) when (exception.InnerException is InvalidOperationException) { threw = true; }
            Check(threw && GameMain.dayTime && !GameMain.player[0].ZoneCorrupt,
                "native AI exceptions restore temporary world and player context");
        }
    }

    private static void CheckSplitControls()
    {
        ResetNPCs();
        NPC head = Spawn(10, NPCID.EaterofWorldsHead, 6);
        Global(head).Configure(head, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
        NPC body = Spawn(11, NPCID.EaterofWorldsBody, 6);
        Global(body).OnSpawn(body, new EntitySource_Parent(head));
        NPC tail = Spawn(12, NPCID.EaterofWorldsTail, 6);
        Global(tail).OnSpawn(tail, new EntitySource_Parent(body));
        body.ai[0] = tail.whoAmI;
        tail.ai[1] = body.whoAmI;
        int family = Field<int>(Global(body), "familyId");
        Action<NPC, int> reset = (npc, type) =>
        {
            npc.SetDefaultsKeepPlayerInteraction(type);
            var global = new DerpyRodGlobalNPC();
            global.SetDefaults(npc);
            Array entries = Array.CreateInstance(Globals.FieldType.GetElementType(), 1);
            entries.SetValue(Activator.CreateInstance(Globals.FieldType.GetElementType(), All, null,
                new object[] { (ushort)0, global }, null), 0);
            Globals.SetValue(npc, entries);
        };
        MethodInfo hook = Rod.GetMethod("PreserveWormSplitControls", All);
        ParameterExpression self = Expression.Parameter(typeof(NPC)), typeParameter = Expression.Parameter(typeof(int));
        Delegate original = Expression.Lambda(hook.GetParameters()[0].ParameterType,
            Expression.Invoke(Expression.Constant(reset), self, typeParameter), self, typeParameter).Compile();
        body.type = NPCID.EaterofWorldsHead;
        hook.Invoke(null, new object[] { original, body, NPCID.EaterofWorldsHead });
        body.ai[0] = tail.whoAmI;
        Check(Global(body).IsDerpyRodSpawned && Global(body).AIMode == DerpyRodAIMode.Follow
            && Field<int>(Global(body), "familyId") == family && Field<int>(Global(body), "segmentHeadIndex") == -1,
            "native Eater head reset preserves controls and promotes the fragment to a head");
        Global(tail).PreAI(tail);
        Check(Field<int>(Global(tail), "segmentHeadIndex") == body.whoAmI,
            "segments reconnect their steering identity to the newly split head");
        Global(tail).PostAI(tail);
        Check(Global(body).CanHitNPC(body, head) == false,
            "split Eater fragments remain in the same nonhostile family");
    }

    private static void CheckNativeBodyAI()
    {
        Action<NPC> nativeWormAI = typeof(NPC).GetMethod("AI_006_Worms", All).CreateDelegate<Action<NPC>>();
        int[] types = { NPCID.WyvernBody, NPCID.WyvernLegs, NPCID.WyvernBody, NPCID.WyvernBody,
            NPCID.WyvernBody, NPCID.WyvernBody, NPCID.WyvernBody, NPCID.WyvernBody, NPCID.WyvernLegs,
            NPCID.WyvernBody, NPCID.WyvernBody, NPCID.WyvernBody2, NPCID.WyvernBody3, NPCID.WyvernTail };
        foreach (DerpyRodAIMode mode in new[] { DerpyRodAIMode.Stand, DerpyRodAIMode.Follow, DerpyRodAIMode.Patrol })
        {
            ResetNPCs();
            NPC head = Head(mode);
            NPC previous = head;
            head.realLife = head.whoAmI;
            for (int i = 0; i < types.Length; i++)
            {
                NPC segment = Spawn(11 + i, types[i]);
                Global(segment).OnSpawn(segment, new EntitySource_Parent(head));
                segment.realLife = head.whoAmI;
                segment.ai[3] = head.whoAmI;
                segment.ai[1] = previous.whoAmI;
                previous.ai[0] = segment.whoAmI;
                segment.Center = previous.Center + new Vector2(-40f, 0f);
                previous = segment;
            }
            if (mode == DerpyRodAIMode.Follow)
                head.Center = (Vector2)Call("GetFollowTargetCenter", null, head);

            for (int tick = 0; tick < 40; tick++)
            {
                if (Global(head).PreAI(head)) nativeWormAI(head);
                Global(head).PostAI(head);
                head.position += head.velocity;
                for (int i = 11; i <= 24; i++)
                {
                    NPC segment = GameMain.npc[i];
                    Check(Global(segment).PreAI(segment), mode + " allows native body update");
                    nativeWormAI(segment);
                    Global(segment).PostAI(segment);
                    Check(segment.active && segment.life > 0 && segment.aiStyle == 6
                        && float.IsFinite(segment.position.X) && float.IsFinite(segment.rotation)
                        && segment.friendly == (mode == DerpyRodAIMode.Follow),
                        mode + " native engine retains live, aligned, correctly allied segments");
                }
            }
        }
    }
}
