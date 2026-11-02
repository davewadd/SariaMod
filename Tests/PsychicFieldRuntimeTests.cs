using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Items.Strange;
using SariaMod.NPCs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static class PsychicFieldRuntimeLoader
{
    internal const string Install = "C:/Program Files (x86)/Steam/steamapps/common/tModLoader";
    public static int Main()
    {
        string[] libraries = Directory.GetFiles(Path.Combine(Install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(Install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(); return 0; } catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Run() => PsychicFieldRuntimeTests.Run();
}

internal static partial class PsychicFieldRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Authority = typeof(PsychicFieldSystem).Assembly.GetType("SariaMod.Netcode.PsychicFieldAuthority", true);
    private static readonly Type Grant = typeof(PsychicFieldSystem).Assembly.GetType("SariaMod.Netcode.PsychicFieldGrant", true);
    private static int checks, nextSlot;
    private static ulong nextId;
    private static uint tick;
    private static object Call(Type type, object target, string method, params object[] args) => type.GetMethod(method, All).Invoke(target, args);
    private static object AuthorityCall(string method, params object[] args) => Call(Authority, null, method, args);
    private static T Get<T>(object value, string name) => (T)(value.GetType().GetField(name, All)?.GetValue(value)
        ?? value.GetType().GetProperty(name, All).GetValue(value));
    private static void Set(object value, string name, object data)
    {
        var field = value.GetType().GetField(name, All);
        if (field != null) field.SetValue(value, data); else value.GetType().GetProperty(name, All).SetValue(value, data);
    }
    private static ulong World => (ulong)Authority.GetProperty("WorldSession", All).GetValue(null);
    private static IDictionary Fields => (IDictionary)Authority.GetField("fields", All).GetValue(null);
    private static uint Session(int owner) => (uint)AuthorityCall("Session", owner);
    private static void Check(bool condition, string message)
    { checks++; if (!condition) throw new InvalidOperationException("FAIL: " + message); }
    private static void Step()
    {
        typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, ++tick);
        Call(typeof(PsychicFieldSystem), null, "UpdateRuntime");
    }
    private static void Register(object value)
        => typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(value.GetType()).GetProperty("Instance", All).SetValue(null, value);
    private static void Reset(int mode = NetmodeID.SinglePlayer)
    {
        GameMain.netMode = mode; GameMain.myPlayer = mode == NetmodeID.Server ? 255 : 0;
        foreach (Projectile p in GameMain.projectile) p.active = false;
        foreach (NPC n in GameMain.npc) n.active = false;
        for (int i = 0; i < 3; i++) { GameMain.player[i].active = true; GameMain.player[i].dead = false; GameMain.player[i].team = 0; }
        AuthorityCall("Reset", true);
        for (int i = 0; i < 3; i++) Session(i);
        nextSlot = 10; nextId = 0;
    }
    private static object Pending(int owner, Vector2 position)
    {
        object grant = Activator.CreateInstance(Grant, true);
        Set(grant, "Id", ++nextId); Set(grant, "Owner", owner); Set(grant, "Session", Session(owner));
        Set(grant, "CreatedTick", tick); Set(grant, "Position", position); Set(grant, "Damage", 100);
        Fields.Add(nextId, grant);
        return grant;
    }
    private static PsychicFieldProjectile NewField(int owner, Vector2 center)
    {
        var field = new PsychicFieldProjectile();
        var p = new Projectile { active = true, owner = owner, identity = nextSlot, whoAmI = nextSlot++, type = 991 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(field, p);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, field);
        field.SetDefaults(); p.Center = center; GameMain.projectile[p.whoAmI] = p;
        object grant = Pending(owner, center);
        Call(typeof(PsychicFieldProjectile), field, "InstallField", World, Session(owner), Get<ulong>(grant, "Id"), center, 100);
        AuthorityCall("Register", grant, field);
        return field;
    }
    private static NPC NewNpc(int slot, Vector2 center, uint lifetime)
    {
        var n = new NPC { whoAmI = slot, type = NPCID.Zombie, active = true, friendly = false,
            life = 100, lifeMax = 100, width = 20, height = 20 };
        n.Center = center;
        var fairy = new FairyGlobalNPC(); Set(fairy, "Index", (ushort)0); Set(fairy, "FrozenLifetime", lifetime);
        var psychic = new PsychicFieldGlobalNPC(); Set(psychic, "Index", (ushort)1);
        var globals = typeof(NPC).GetField("globalNPCs", All); Type entry = globals.FieldType.GetElementType();
        Array instances = Array.CreateInstance(entry, 2);
        instances.SetValue(Activator.CreateInstance(entry, All, null, new object[] { (ushort)0, fairy }, null), 0);
        instances.SetValue(Activator.CreateInstance(entry, All, null, new object[] { (ushort)1, psychic }, null), 1);
        globals.SetValue(n, instances); GameMain.npc[slot] = n;
        return n;
    }
    private static int Power(NPC n, int team) => (int)Call(typeof(PsychicFieldGlobalNPC), n.GetGlobalNPC<PsychicFieldGlobalNPC>(), "Power", team);

    internal static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        GameMain.dedServ = true; GameMain.rand = new UnifiedRandom(3);
        GameMain.maxTilesX = GameMain.maxTilesY = 2000;
        GameMain.player = Enumerable.Range(0, GameMain.maxPlayers + 1).Select(i => new Player { whoAmI = i }).ToArray();
        GameMain.projectile = Enumerable.Range(0, GameMain.maxProjectiles + 1).Select(i => new Projectile { whoAmI = i }).ToArray();
        GameMain.npc = Enumerable.Range(0, GameMain.maxNPCs + 1).Select(i => new NPC { whoAmI = i }).ToArray();
        var template = new PsychicFieldProjectile();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(template, new Projectile { type = 991 }); Register(template);
        var fairy = new FairyGlobalNPC(); Set(fairy, "Index", (ushort)0); Register(fairy);
        var psychic = new PsychicFieldGlobalNPC(); Set(psychic, "Index", (ushort)1); Register(psychic);
        ModBuff[] buffs = { new PsychicFieldDebuff(), new PsychicFieldRedDebuff(), new PsychicFieldGreenDebuff(),
            new PsychicFieldBlueDebuff(), new PsychicFieldYellowDebuff(), new PsychicFieldPinkDebuff() };
        for (int i = 0; i < buffs.Length; i++) { Set(buffs[i], "Type", 100 + i); Register(buffs[i]); GameMain.debuff[100 + i] = true; }
        var hook = typeof(BuffLoader).GetField("HookReApplyNPC", All);
        hook.SetValue(null, Array.CreateInstance(hook.FieldType.GetElementType(), 0));
        if (Environment.GetEnvironmentVariable("SARIA_THERMAL_TILE_ONLY") == "1")
        {
            Reset(); TileVisualRules(); ThermalTileDrawRules();
            Console.WriteLine($"Thermal tile drawing: {checks} checks passed.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_FIELD_SEARCH_ONLY") == "1")
        {
            FieldSearchRules();
            Console.WriteLine($"Psychic field search: {checks} checks passed.");
            return;
        }
        // Visual-only runs: skip the logic checks and go straight to the renders.
        if (Environment.GetEnvironmentVariable("SARIA_FIELD_CROWD_ONLY") == "1"
            || Environment.GetEnvironmentVariable("SARIA_FIELD_VISUAL_ONLY") == "1")
        {
            Reset(); ReserveVisualRules();
            Console.WriteLine("Psychic field visual render finished.");
            return;
        }
        NativeContract(); FingerprintRules(); LinkingAndDrift(); ClusterRules(); EnemyMarks(); FieldAuthority(); PelletRules(); ReserveHeadRules();
        CrossingRules(); OldPsychicRules(); FieldLifecycleRules(); StaffFieldRules(); StaffSceneRules();
        GapRules(); TileVisualRules(); ThermalTileDrawRules(); EnemyLoadRules(); EnemyBuffSlotRules(); ImpactBudgetRules();
        if (Environment.GetEnvironmentVariable("SARIA_FIELD_VISUAL_TEST") == "1") ReserveVisualRules();
        Console.WriteLine($"Psychic field runtime: {checks} checks passed.");
    }

    private static void NativeContract()
    {
        using var module = ModuleDefinition.ReadModule(Path.Combine(PsychicFieldRuntimeLoader.Install, "tModLoader.dll"));
        var method = module.GetType("Terraria.MessageBuffer").Methods.First(m => m.Name == "GetData");
        var instructions = method.Body.Instructions;
        int readExtra = instructions.ToList().FindIndex(i => i.Operand is MethodReference m
            && m.DeclaringType.FullName == "Terraria.ModLoader.ProjectileLoader" && m.Name == "ReadExtraAI");
        Check(readExtra >= 0 && instructions.Skip(Math.Max(0, readExtra - 9)).Take(9)
            .Any(i => i.OpCode.Code == Mono.Cecil.Cil.Code.Ldc_I4_2), "installed native projectile ExtraAI uses bit2");
        var spawn = module.GetType("Terraria.Projectile").Methods.First(m => m.Name == "NewProjectile"
            && m.HasBody && m.Body.Instructions.Any(i => i.Operand is MethodReference r
                && r.DeclaringType.FullName == "Terraria.ModLoader.ProjectileLoader" && r.Name == "OnSpawn"));
        var spawnInstructions = spawn.Body.Instructions.ToList();
        int onSpawn = spawnInstructions.FindIndex(i => i.Operand is MethodReference r
            && r.DeclaringType.FullName == "Terraria.ModLoader.ProjectileLoader" && r.Name == "OnSpawn");
        int nativeSend = spawnInstructions.FindIndex(onSpawn, i => i.Operand is MethodReference r
            && r.DeclaringType.FullName == "Terraria.NetMessage" && r.Name == "SendData");
        int identityWrite = spawnInstructions.FindIndex(i => i.OpCode.Code == Mono.Cecil.Cil.Code.Stfld
            && i.Operand is FieldReference f && f.Name == "identity");
        Check(identityWrite >= 0 && identityWrite < onSpawn && nativeSend > onSpawn,
            "installed native spawn assigns identity then calls OnSpawn then publishes native packet");
    }

    private static void FingerprintRules()
    {
        var clauses = typeof(PsychicFieldRuntimeTests).GetMethod(nameof(FingerprintFixture), All)
            .GetMethodBody().ExceptionHandlingClauses;
        foreach (ExceptionHandlingClauseOptions kind in new[] { ExceptionHandlingClauseOptions.Clause,
            ExceptionHandlingClauseOptions.Filter, ExceptionHandlingClauseOptions.Finally })
            Check(clauses.Any(c => c.Flags == kind), "fingerprint fixture includes " + kind);
        Type type = Authority.Assembly.GetType("SariaMod.Performance.BuildFingerprint", true);
        var method = type.GetMethod("ComputeStableIlFingerprint", All);
        string first = (string)method.Invoke(null, new object[] { typeof(PsychicFieldRuntimeTests).Assembly });
        string second = (string)method.Invoke(null, new object[] { typeof(PsychicFieldRuntimeTests).Assembly });
        Check(first.Length == 64 && first == second, "IL fingerprint handles catch, filter and finally without fallback");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int FingerprintFixture(int value)
    {
        try { if (value < 0) throw new InvalidOperationException(); return value; }
        catch (InvalidOperationException) when (value == -1) { return 1; }
        catch (InvalidOperationException) { return 2; }
        finally { GC.KeepAlive(typeof(PsychicFieldRuntimeTests)); }
    }

    private static void LinkingAndDrift()
    {
        Reset();
        var a = NewField(0, new Vector2(3000, 3000)); var b = NewField(1, new Vector2(3400, 3000));
        var linked = new System.Collections.Generic.List<Projectile>();
        Step(); Check(PsychicFieldSystem.GetLinkedFieldsTouching(a.Projectile, linked) == 2, "different neutral owners link");
        Vector2 sum = a.Projectile.Center + b.Projectile.Center;
        GameMain.player[1].team = 1;
        Step(); Check(PsychicFieldSystem.GetLinkedFieldsTouching(a.Projectile, linked) == 1, "team switch breaks link immediately");
        Check(Vector2.Distance(a.Projectile.Center + b.Projectile.Center, sum) < 0.01f, "pair drift keeps shared center");
        Check(a.Projectile.Center.X < 3000 && b.Projectile.Center.X > 3400, "pair moves equally apart");
        for (int i = 0; i < 500; i++) Step();
        Check(Vector2.Distance(a.Projectile.Center, b.Projectile.Center) >= PsychicFieldSystem.FieldRadius * 2f, "drift resolves overlap");
        Reset(); a = NewField(0, new Vector2(3000, 3000)); b = NewField(1, new Vector2(3000, 3000));
        var c = NewField(2, new Vector2(3000, 3000)); GameMain.player[1].team = 1; GameMain.player[2].team = 2;
        sum = a.Projectile.Center + b.Projectile.Center + c.Projectile.Center;
        for (int i = 0; i < 800; i++) Step();
        Check(Vector2.Distance(sum, a.Projectile.Center + b.Projectile.Center + c.Projectile.Center) < 0.1f, "three-way drift balances motion");
        Check(Vector2.Distance(a.Projectile.Center, b.Projectile.Center) >= 1279.9f
            && Vector2.Distance(a.Projectile.Center, c.Projectile.Center) >= 1279.9f
            && Vector2.Distance(b.Projectile.Center, c.Projectile.Center) >= 1279.9f, "coincident fields separate without loop");
        GameMain.netMode = NetmodeID.MultiplayerClient;
        Set(a, "Acknowledged", false);
        Check(!PsychicFieldSystem.IsActiveField(a.Projectile), "unacknowledged field cannot supply gameplay geometry");
        Set(a, "Acknowledged", true);
        Check(PsychicFieldSystem.IsActiveField(a.Projectile), "acknowledged field supplies geometry");
    }

    private static void EnemyMarks()
    {
        Reset(); GameMain.player[0].team = GameMain.player[1].team = 2;
        var fields = new[] { NewField(0, new Vector2(3000, 3000)), NewField(0, new Vector2(3500, 3000)), NewField(1, new Vector2(4000, 3000)) };
        NPC zombie = NewNpc(0, new Vector2(3000, 3000), 1), slime = NewNpc(1, new Vector2(4000, 3000), 2);
        Step(); Check(Power(zombie, 2) == 3 && Power(slime, 2) == 3, "whole cluster gives same three contributions to both enemies");
        zombie.Center = slime.Center = new Vector2(12000, 12000);
        for (int i = 0; i < 239; i++) Step();
        Check(Power(zombie, 2) == 3, "marks linger239 ticks"); Step(); Check(Power(zombie, 2) == 0, "marks expire at240 ticks");
        zombie.Center = fields[0].Projectile.Center; Step();
        GameMain.player[1].team = 1; zombie.Center = new Vector2(12000, 12000); Step();
        Check(Power(zombie, 2) == 2 && Power(zombie, 1) == 0, "team change removes old contribution without retroactive new team");
        Set(zombie.GetGlobalNPC<FairyGlobalNPC>(), "FrozenLifetime", 99u); Step();
        Check(Power(zombie, 2) == 0, "NPC reincarnation clears marks");
        Reset(); GameMain.player[0].team = 2;
        for (int i = 0; i < 7; i++) NewField(0, new Vector2(3000 + i * 100, 3000));
        zombie = NewNpc(0, new Vector2(3000, 3000), 3); Step();
        object marks = Get<object>(zombie.GetGlobalNPC<PsychicFieldGlobalNPC>(), "Marks");
        Check(Power(zombie, 2) == 6 && Get<int>(marks, "Count") == 7, "runtime keeps seventh origin while displaying six");
    }

    private static void FieldAuthority()
    {
        Reset(NetmodeID.Server);
        object grant = Pending(0, new Vector2(3000, 3000)); ulong id = Get<ulong>(grant, "Id"); uint session = Session(0);
        Check((bool)AuthorityCall("Bind", World, session, id, 0, 30), "authenticated pending native binding");
        byte[] Header(int type, byte bits, byte owner = 0)
        {
            using var bytes = new MemoryStream(); using var writer = new BinaryWriter(bytes);
            writer.Write((short)30); writer.Write(1f); writer.Write(2f); writer.Write(0f); writer.Write(0f);
            writer.Write(owner); writer.Write((short)type); writer.Write(bits); return bytes.ToArray();
        }
        bool Block(byte message, byte[] bytes)
        {
            using var stream = new MemoryStream(bytes); using var reader = new BinaryReader(stream);
            bool blocked = (bool)AuthorityCall("BlockNativePacket", message, reader, 0);
            Check(stream.Position == 0, "native guard restores reader position"); return blocked;
        }
        Check(!Block(MessageID.SyncProjectile, Header(991, 4)), "pending first native field packet admitted");
        Check(Block(MessageID.SyncProjectile, Header(991, 0)), "initial field missing metadata rejected");
        Check(Block(MessageID.SyncProjectile, Header(1, 4)), "registered identity cannot be replaced with another type");
        var field = NewField(1, new Vector2(5000, 5000));
        var p = field.Projectile; p.owner = 0; p.identity = 30;
        Check((bool)AuthorityCall("ReceiveField", field, World, session, id), "server binds initial exact field");
        Check(p.Center == new Vector2(3000, 3000) && p.damage == 100, "initial client position/damage replaced by grant");
        Check(Block(MessageID.SyncProjectile, Header(991, 4)), "owner cannot rewind server field after binding");
        Check(Block(MessageID.KillProjectile, new byte[] { 30, 0, 9 }), "native kill guard uses actual sender despite spoofed owner byte");
        var replacement = new Player { active = true, whoAmI = 0 };
        GameMain.player[0] = replacement;
        Check(!(bool)AuthorityCall("IsCurrent", World, 0, session), "connection lifetime checked before update sweep");
        p.identity = 44; p.type = 1; typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, null);
        var network = Authority.Assembly.GetType("SariaMod.Netcode.PsychicFieldNetworking", true);
        MethodInfo retirement = network.GetMethod("SendRetirement", All);
        int retirePackets = 0;
        Action<ulong, uint, ulong> record = (world, generation, fieldId) =>
        { Check(world == World && generation == session && fieldId == id, "retirement carries exact lifetime"); retirePackets++; };
        HookEndpointManager.Add(retirement, record);
        try { AuthorityCall("Retire", id); }
        finally { HookEndpointManager.Remove(retirement, record); }
        Check(p.active, "retiring stale field never kills reused unrelated projectile");
        Check(retirePackets == 1, "stale field retirement still notifies client replicas once");
        GameMain.netMode = NetmodeID.MultiplayerClient;
        var exact = NewField(1, new Vector2(6000, 6000));
        ulong exactId = Get<ulong>(exact, "FieldId"); uint exactSession = Get<uint>(exact, "OwnerSession");
        Call(network, null, "RetireLocally", World, exactSession, exactId + 100);
        Check(exact.Projectile.active && p.active, "old field retirement cannot affect other lifetime or base slot");
        Call(network, null, "RetireLocally", World, exactSession, exactId);
        Check(!exact.Projectile.active && p.active, "exact client retirement removes field only");
        GameMain.netMode = NetmodeID.Server;
        var orphan = new PsychicFieldProjectile(); var orphanP = new Projectile { active = true, owner = 0, type = 991, whoAmI = 70 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(orphan, orphanP);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(orphanP, orphan); GameMain.projectile[70] = orphanP;
        Check(!PsychicFieldSystem.IsActiveField(orphanP), "unregistered server field excluded from geometry");
        orphan.AI(); Check(!orphanP.active, "unregistered native field cannot keep itself alive");
        Check(!(bool)AuthorityCall("Issue", p, new Vector2(float.NaN, 10), 3), "authoritative NaN position rejected");
        Check(!(bool)AuthorityCall("Issue", p, new Vector2(float.PositiveInfinity, 10), 3), "authoritative infinite position rejected");
    }
}
