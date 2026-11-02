using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Xna.Framework;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

// Exercise the compiled hooks with synthetic callbacks, without opening a game.
// The writer integration test keeps disposable records under Performance/Temporary.
internal static partial class PerformanceProfilerRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static int checks;
    private static string fixtureRoot;

    public static int Main(string[] args)
    {
        string install = args.Length > 0 ? args[0] : @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { InitializePaths(); Run(); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        do
        {
            fixtureRoot = Path.GetFullPath(Path.Combine("Performance", "Temporary", "Reports",
                "Perf", Guid.NewGuid().ToString("N").Substring(0, 8)));
        }
        while (Directory.Exists(fixtureRoot));
        Directory.CreateDirectory(fixtureRoot);
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, fixtureRoot);
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, fixtureRoot);
    }

    private static Type Profiler => typeof(PerformanceProfiler);
    private static Type Writer => Profiler.Assembly.GetType("SariaMod.Performance.PerformanceTelemetryWriter");
    private static T Get<T>(Type type, string field) => (T)type.GetField(field, All).GetValue(null);
    private static void Set(Type type, string field, object value) => type.GetField(field, All).SetValue(null, value);
    private static object Call(Type type, string method, params object[] args) => type.GetMethod(method, All).Invoke(null, args);
    private static T Bind<T>(Type type, string method) where T : Delegate => (T)type.GetMethod(method, All).CreateDelegate(typeof(T));
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        checks++;
        Console.WriteLine("PASS: " + message);
    }

    private static void Reset(bool recording = false)
    {
        Set(Writer, "_recording", false);
        Set(Profiler, "_initialized", true);
        Set(Profiler, "_updateStartTimestamp", 0L);
        PerformanceProfiler.Enabled = true;
        PerformanceProfiler.Reset();
        object queue = Get<object>(Writer, "PendingRecords");
        queue.GetType().GetMethod("Clear").Invoke(queue, null);
        Set(Writer, "_pendingRecordCount", 0);
        Set(Writer, "_recording", recording);
        GameMain.dedServ = false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        ThermalEnvironmentProfilerRuntimeTests.Run();
        GameMain.player = new Player[256];
        var owner = new Player { active = true, whoAmI = 0 };
        var fairy = new SariaMod.FairyPlayer();
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(fairy, owner);
        typeof(Player).GetField("modPlayers", All).SetValue(owner, new ModPlayer[] { fairy });
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(SariaMod.FairyPlayer)).GetProperty("Instance", All).SetValue(null, fairy);
        GameMain.player[0] = owner;
        Check(SariaMod.MiscUtilities.Fairy(owner) == fairy, "profiler fixtures initialize the player backing StoredPower");
        var system = new PerformanceProfilerSystem();
        var update = (On.Terraria.Main.hook_DoUpdate)typeof(PerformanceProfilerSystem)
            .GetMethod("MeasureWholeUpdate", All).CreateDelegate(typeof(On.Terraria.Main.hook_DoUpdate), system);
        Action frame = Bind<Action>(Profiler, "RecordFrame");
        Action begin = Bind<Action>(Profiler, "BeginUpdate");
        Action complete = Bind<Action>(Profiler, "CompleteUpdate");
        var time = new GameTime();
        On.Terraria.Main.orig_DoUpdate poll = (GameMain _, ref GameTime gameTime) => { };
        On.Terraria.Main.orig_DoUpdate gameplay = (GameMain _, ref GameTime gameTime) =>
        {
            system.PreUpdateEntities();
            using var scope = PerformanceProfiler.Measure(PerformanceCategory.PlayersPhase);
            Busy(0.05);
        };

        Reset();
        for (int i = 0; i < 1000; i++) update(poll, null, ref time);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100000; i++) update(poll, null, ref time);
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(Get<long>(Profiler, "_updateSequence") == 0 && Get<int>(Profiler, "_updateHistoryCount") == 0
            && Get<int>(Profiler, "_updatesSinceRate") == 0 && Get<long>(Profiler, "_updateStartTimestamp") == 0,
            "101,000 frame-limiter polls leave update histories, counts and pending timing untouched");
        Check(allocated == 0, "100,000 warmed frame-limiter polls allocate zero managed bytes");

        frame();
        update(gameplay, null, ref time);
        for (int i = 0; i < 100; i++) update(poll, null, ref time);
        update(gameplay, null, ref time);
        Check(Get<long>(Profiler, "_updateSequence") == 2 && Get<int>(Profiler, "_updatesSinceRate") == 2,
            "only the two gameplay updates count toward UPS");
        frame();
        var frames = new PerformanceFrameSample[10];
        int count = PerformanceProfiler.CopyRecentFrames(frames);
        Check(count == 1 && frames[0].LinkedUpdateCount == 2 && frames[0].HasFreshUpdate
            && frames[0].UpdateMilliseconds > 0, "catch-up updates share the next frame without counting intervening polls");
        update((GameMain _, ref GameTime gameTime) =>
        {
            using (PerformanceProfiler.Measure(PerformanceCategory.NpcAI)) Busy(0.1);
            using (PerformanceProfiler.Measure(PerformanceCategory.PerformanceUI)) Busy(0.1);
        }, null, ref time);
        Check(Get<long[]>(Profiler, "CurrentUpdateCategoryTicks").All(x => x == 0)
            && Get<long[]>(Profiler, "CurrentRenderCategoryTicks")[(int)PerformanceCategory.PerformanceUI] > 0,
            "discarded menu work clears update buckets and preserves render work");
        frame();
        count = PerformanceProfiler.CopyRecentFrames(frames);
        Check(count == 2 && !frames[1].HasFreshUpdate && frames[1].LinkedUpdateCount == 0
            && frames[1].UpdateMilliseconds == 0, "menu and paused frames do not repeat the previous update");

        Reset();
        var expected = new InvalidOperationException("synthetic callback failure");
        try
        {
            update((GameMain _, ref GameTime gameTime) =>
            {
                system.PreUpdateEntities();
                using var scope = PerformanceProfiler.Measure(PerformanceCategory.NpcAI);
                throw expected;
            }, null, ref time);
            throw new Exception("Expected original callback exception.");
        }
        catch (InvalidOperationException error) when (ReferenceEquals(error, expected)) { }
        Check(Get<long>(Profiler, "_updateSequence") == 1 && Get<int[]>(Profiler, "CurrentCategoryDepth").All(x => x == 0),
            "a gameplay exception propagates unchanged while timing commits and scopes unwind");
        Reset();
        GameMain.dedServ = true;
        update(gameplay, null, ref time);
        update(poll, null, ref time);
        count = PerformanceProfiler.CopyRecentFrames(frames);
        Check(count == 1 && frames[0].LinkedUpdateCount == 1, "headless updates commit once and ignore polls");
        Reset();
        PerformanceProfiler.Enabled = false;
        int disabledCalls = 0;
        update((GameMain _, ref GameTime gameTime) => disabledCalls++, null, ref time);
        Check(disabledCalls == 1 && Get<long>(Profiler, "_updateSequence") == 0, "disabled profiler calls gameplay exactly once");

        CheckEntities(begin, complete);
        CheckFrameAttribution(begin, complete, frame);
        CheckProjectileCosts();
        CheckFollowRecording(begin, complete, frame);
        CheckLocatorRecording(begin, complete, frame);
        CheckWriter(begin, complete);
        PerformanceSlowdownRuntimeTests.Run();
        Console.WriteLine($"Completed {checks} gameplay-boundary, entity-attribution and writer integration checks.");
    }

    private static void CheckEntities(Action begin, Action complete)
    {
        Type diagnostics = typeof(PerformanceEntityDiagnostics);
        var npcUpdate = Bind<On.Terraria.NPC.hook_UpdateNPC>(diagnostics, "MeasureNpcUpdate");
        var projectileUpdate = Bind<On.Terraria.Projectile.hook_Update>(diagnostics, "MeasureProjectileUpdate");
        var npcAi = Bind<On.Terraria.NPC.hook_AI>(diagnostics, "MeasureNpcAI");
        var vanillaAi = Bind<On.Terraria.NPC.hook_VanillaAI>(diagnostics, "MeasureNpcVanillaAI");
        var measure = Bind<Func<PerformanceCategory, PerformanceScope>>(diagnostics, "Measure");
        var npc = new NPC { active = true, type = NPCID.BlueSlime };
        var projectile = new Projectile { active = true, type = ProjectileID.WoodenArrowFriendly, identity = 123, owner = 2 };
        int calls = 0;
        On.Terraria.NPC.orig_UpdateNPC fastNpc = (NPC entity, int index) => { calls++; entity.life = index; };
        On.Terraria.Projectile.orig_Update fastProjectile = (Projectile entity, int index) => { calls++; entity.damage = index; };
        Reset();
        for (int i = 0; i < 1000; i++) { npcUpdate(fastNpc, npc, 7); projectileUpdate(fastProjectile, projectile, 9); }
        calls = 0;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) { npcUpdate(fastNpc, npc, 7); projectileUpdate(fastProjectile, projectile, 9); }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(calls == 20000 && npc.life == 7 && projectile.damage == 9 && allocated == 0,
            "recording-off entity hooks preserve every callback and allocate zero managed bytes");

        Reset(true);
        begin();
        npcUpdate((NPC entity, int index) => npcAi((NPC aiEntity) =>
        {
            vanillaAi((NPC vanillaEntity) => Busy(5), aiEntity);
            using var scope = measure(PerformanceCategory.SariaNpcAI);
            byte[] memory = new byte[4096];
            Busy(1);
            GC.KeepAlive(memory);
        }, entity), npc, 7);
        complete();
        object savedRecord = EntityRecords().Single();
        using var savedJson = JsonDocument.Parse(SerializeEntity(savedRecord));
        JsonElement row = savedJson.RootElement;
        Check(row.GetProperty("kind").GetString() == "npc" && row.GetProperty("type").GetInt32() == NPCID.BlueSlime
            && row.GetProperty("slot").GetInt32() == 7 && row.GetProperty("content").GetString() == "Terraria/BlueSlime"
            && row.GetProperty("updateSequence").GetInt64() == 1 && row.GetProperty("elapsedMs").GetDouble() >= 4,
            "slow NPC record identifies content, slot, exact update and duration after buckets have cleared");
        JsonElement timings = row.GetProperty("timingsMs");
        Check(timings.GetProperty("NpcAI").GetDouble() >= 6 && timings.GetProperty("NpcVanillaAI").GetDouble() >= 5
            && timings.GetProperty("SariaNpcAI").GetDouble() >= 1 && row.GetProperty("allocatedBytes").GetInt64() >= 4096,
            "nested vanilla and SariaMod timings and allocations survive asynchronous serialization");

        Reset(true);
        begin();
        npcUpdate((NPC entity, int index) =>
        {
            using (measure(PerformanceCategory.SariaNpcAI)) Busy(1);
            projectileUpdate((Projectile child, int childIndex) =>
            {
                using var scope = measure(PerformanceCategory.SariaAI);
                Busy(5);
                child.type = ProjectileID.FireArrow;
            }, projectile, 9);
        }, npc, 7);
        complete();
        object[] nested = EntityRecords();
        Check(nested.Length == 2 && Get<int>(diagnostics, "depth") == 0, "nested entity updates capture both entities and restore their stack");
        using var childJson = JsonDocument.Parse(SerializeEntity(nested[0]));
        row = childJson.RootElement;
        Check(row.GetProperty("kind").GetString() == "projectile" && row.GetProperty("identity").GetInt32() == 123
            && row.GetProperty("owner").GetInt32() == 2 && row.GetProperty("type").GetInt32() == ProjectileID.WoodenArrowFriendly
            && row.GetProperty("endType").GetInt32() == ProjectileID.FireArrow
            && !row.GetProperty("timingsMs").TryGetProperty("SariaNpcAI", out _),
            "projectile record retains identity and transformations without inheriting earlier NPC work");

        Reset(true);
        begin();
        var expected = new InvalidOperationException("entity failure");
        npc.type = int.MaxValue;
        try
        {
            npcUpdate((NPC entity, int index) => { Busy(5); throw expected; }, npc, 7);
            throw new Exception("Expected original entity exception.");
        }
        catch (InvalidOperationException error) when (ReferenceEquals(error, expected)) { }
        complete();
        using var failedJson = JsonDocument.Parse(SerializeEntity(EntityRecords().Single()));
        Check(failedJson.RootElement.GetProperty("failed").GetBoolean() && Get<int>(diagnostics, "depth") == 0,
            "slow entity exceptions propagate unchanged even with an invalid content id");

        Reset(true);
        begin();
        npcUpdate((NPC entity, int index) => { Busy(5); PerformanceProfiler.Reset(); }, npc, 7);
        complete();
        Check(EntityRecords().Length == 0 && Get<int>(diagnostics, "depth") == 0,
            "reset during an entity update discards the old measurement epoch");
        Array domains = Get<Array>(Profiler, "CategoryDomains");
        Check((int)PerformanceCategory.NpcAI == (int)PerformanceCategory.ThermalSpriteFlush + 1
            && Enumerable.Range((int)PerformanceCategory.NpcAI, (int)PerformanceCategory.SariaFollowValidation + 1 - (int)PerformanceCategory.NpcAI)
                .All(i => domains.GetValue(i).ToString() == "Update"), "entity timings append without changing old indexes and use the update domain");
        Reset();
    }

    private static object[] EntityRecords() => ((IEnumerable)Get<object>(Writer, "PendingRecords")).Cast<object>()
        .Where(x => x.GetType().GetProperty("Kind").GetValue(x).ToString() == "Entity")
        .Select(x => x.GetType().GetProperty("EntityRecord").GetValue(x)).ToArray();
    private static string SerializeEntity(object record) => (string)Call(Writer, "BuildEntityLine", record);

    private static void CheckWriter(Action begin, Action complete)
    {
        Reset();
        Check(Path.GetFullPath(GameMain.SavePath).StartsWith(fixtureRoot, StringComparison.OrdinalIgnoreCase),
            "writer fixture resolves inside the harness output, away from game saves");
        Call(Writer, "Initialize");
        try
        {
            Call(Writer, "SetRecording", true);
            Check(PerformanceProfiler.IsCaptureEnabled, "background writer starts recording in the fixture");
            begin();
            var npcUpdate = Bind<On.Terraria.NPC.hook_UpdateNPC>(typeof(PerformanceEntityDiagnostics), "MeasureNpcUpdate");
            npcUpdate((NPC entity, int index) => Busy(5), new NPC { active = true, type = NPCID.BlueSlime }, 4);
            complete();
        }
        finally { Call(Writer, "Stop"); }
        string path = (string)Writer.GetProperty("EntityLogPath").GetValue(null);
        string[] lines = File.ReadAllLines(path);
        using var json = JsonDocument.Parse(lines.Single());
        Check(json.RootElement.GetProperty("slot").GetInt32() == 4
            && (string)Writer.GetProperty("LastError").GetValue(null) == string.Empty,
            "normal shutdown drains and flushes the slow-entity JSONL file without writer errors");
        Console.WriteLine("Writer fixture: " + path);
    }

    private static void Busy(double milliseconds)
    {
        long until = Stopwatch.GetTimestamp() + (long)(milliseconds * Stopwatch.Frequency / 1000d);
        while (Stopwatch.GetTimestamp() < until) { }
    }
}
