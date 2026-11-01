using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using SariaMod.SubWorlds;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.GameContent.UI.Chat;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.ObjectData;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static partial class TrainingDimensionRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static int passed;
    private static int CourseWidth => (int)Feature("TrainingDimensionCourse").GetField("Width", All).GetRawConstantValue();
    private static int CourseHeight => (int)Feature("TrainingDimensionCourse").GetField("Height", All).GetRawConstantValue();

    private sealed class MenuCallbackProbe : ModSystem
    {
        internal int Calls;
        public override void UpdateUI(GameTime gameTime) => Calls++;
    }

    private sealed class ChatMonitor : IChatMonitor
    {
        public void NewText(string text, byte r = 255, byte g = 255, byte b = 255) { }
        public void NewTextMultiline(string text, bool force = false, Color color = default, int widthLimit = -1) { }
        public void DrawChat(bool drawingPlayerChat) { }
        public void Clear() { }
        public void Update() { }
        public void Offset(int linesOffset) { }
        public void ResetOffset() { }
        public void OnResolutionChange() { }
    }

    public static int Main()
    {
        string install = @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes") && !path.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(file => Path.GetFileNameWithoutExtension(file) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { InitializePaths(); Run(); Console.WriteLine($"PASS: {passed} TrainingDimension checks."); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally { ReleaseTestFiles(); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        PrepareTestFiles();
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, TestBuildRoot);
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, TestBuildRoot);
    }

    private static Type Feature(string name) => typeof(TrainingDimension).Assembly.GetType("SariaMod.SubWorlds." + name, true);
    private static object Call(string type, string method, params object[] args) => Feature(type).GetMethod(method, All).Invoke(null, args);
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception("FAIL: " + description);
        passed++;
        Console.WriteLine("PASS: " + description);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        GameMain.dedServ = true;
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.chatMonitor = new ChatMonitor();
        GameMain.rand = new UnifiedRandom(7429103);
        GameMain.myPlayer = 0;
        GameMain.player = Enumerable.Range(0, GameMain.maxPlayers + 1).Select(_ => new Player()).ToArray();
        GameMain.projectile = Enumerable.Range(0, GameMain.maxProjectiles + 1).Select(_ => new Projectile()).ToArray();
        GameMain.npc = Enumerable.Range(0, GameMain.maxNPCs + 1).Select(_ => new NPC()).ToArray();
        GameMain.item = Enumerable.Range(0, GameMain.maxItems + 1).Select(_ => new Item()).ToArray();
        GameMain.dust = Enumerable.Range(0, 6001).Select(_ => new Dust()).ToArray();
        GameMain.chest = new Chest[GameMain.maxChests];
        GameMain.sign = new Sign[1000];
        typeof(GameMain).GetMethod("Initialize_TileAndNPCData1", All).Invoke(null, null);
        typeof(GameMain).GetMethod("Initialize_TileAndNPCData2", All).Invoke(null, null);
        TileObjectData.Initialize();
        Type serializer = typeof(TagCompound).Assembly.GetType("Terraria.ModLoader.IO.TagSerializer");
        foreach (Type valueType in new[] { typeof(bool), typeof(Vector2) })
        {
            Type nativeSerializer = serializer.Assembly.GetTypes().Single(type => !type.IsAbstract
                && serializer.IsAssignableFrom(type) && type.BaseType.IsGenericType
                && type.BaseType.GetGenericArguments()[0] == valueType);
            Console.WriteLine("Fixture: initializing native " + nativeSerializer.FullName);
            serializer.GetMethod("AddSerializer", All).Invoke(null, new[] { Activator.CreateInstance(nativeSerializer, true) });
        }
        foreach (Type loader in new[] { typeof(TileLoader), typeof(ItemLoader), typeof(NPCLoader), typeof(PlayerLoader), typeof(ProjectileLoader) })
            foreach (FieldInfo field in loader.GetFields(All))
                if (field.IsStatic && field.Name.StartsWith("Hook") && field.FieldType.IsArray && field.GetValue(null) == null)
                    field.SetValue(null, Array.CreateInstance(field.FieldType.GetElementType(), 0));

        CheckOwnerPersistence();
        Generate();
        CheckTerrain();
        CheckExpandedCourse();
        CheckHouseTeleporter();
        CheckTrainingLifecycle();
        CheckFollowSessionNavigation();
        CheckSchematicFidelityAndMigration();
        CheckExpansion();
        CheckRoutes();
        CheckWorldPersistence();
        CheckTravelGuards();
        CheckFade();
        CheckNativeTileSave();
        CheckNativeWorldFile();
        CheckRecording();
        CheckCourseSafety();
        CheckHookRegistration();
        CheckMenuGenerationContinuation();
    }

    private static void CheckOwnerPersistence()
    {
        var first = new TrainingDimensionPlayer(); first.Initialize();
        var second = new TrainingDimensionPlayer(); second.Initialize();
        var saved = new TagCompound(); first.SaveData(saved);
        var other = new TagCompound(); second.SaveData(other);
        Check(saved.GetString("TrainingDimensionOwner") != other.GetString("TrainingDimensionOwner"), "new characters receive separate training owners");
        second.LoadData(saved);
        var reloaded = new TagCompound(); second.SaveData(reloaded);
        Check(saved.GetString("TrainingDimensionOwner") == reloaded.GetString("TrainingDimensionOwner"), "character identity survives save and load");
        Guid owner = Guid.Parse(saved.GetString("TrainingDimensionOwner"));
        string path = (string)Call("TrainingDimensionStorage", "WorldPath", owner);
        Check(path.Contains(Path.Combine("SubWorlds", "Saves", owner.ToString("N"))), "personal world is stored under SubWorlds/Saves/owner");
        Check((bool)Call("TrainingDimensionStorage", "BelongsTo", owner, path), "owner may resolve their own world");
        Check(!(bool)Call("TrainingDimensionStorage", "BelongsTo", Guid.NewGuid(), path), "another character cannot resolve that world as their own");
        Check(!(bool)Call("TrainingDimensionStorage", "BelongsTo", owner, Path.Combine(Path.GetDirectoryName(path), "Other.wld")), "an arbitrary world path is not accepted");
        Check((string)Call("TrainingDimensionBackups", "BackupDirectory", path, "normal") == Path.Combine(Path.GetDirectoryName(path), "Backups"), "training world archives stay beside its personal save");
        string practice = (string)Call("TrainingDimensionStorage", "PracticePlayerPath", owner);
        Check((string)Call("TrainingDimensionBackups", "BackupDirectory", practice, "normal") == Path.Combine(Path.GetDirectoryName(practice), "Backups"), "practice character archives stay in its own folder");
        Check((string)Call("TrainingDimensionBackups", "BackupDirectory", Path.GetFullPath("Other.wld"), "normal") == "normal", "ordinary world backup locations are unchanged");
        try { Call("TrainingDimensionStorage", "WorldPath", Guid.Empty); throw new Exception("Accepted empty owner"); }
        catch (TargetInvocationException error) when (error.InnerException is ArgumentException) { Check(true, "empty owner is rejected"); }
    }

    private static void Generate()
    {
        GameMain.maxTilesX = CourseWidth;
        GameMain.maxTilesY = CourseHeight;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)CourseWidth, (ushort)CourseHeight }, null);
        typeof(WorldGen).GetField("_genRand", All).SetValue(null, new UnifiedRandom(7429103));
        WorldGen.gen = true;
        WorldGen.noTileActions = true;
        Call("TrainingDimensionCourse", "Build");
        WorldGen.gen = false;
        WorldGen.noTileActions = false;
    }

    private static void CheckTerrain()
    {
        int outside = 0, half = 0, leftSlope = 0, rightSlope = 0, doors = 0, chests = 0, books = 0, music = 0;
        for (int x = 0; x < GameMain.maxTilesX; x++)
        for (int y = 0; y < GameMain.maxTilesY; y++)
        {
            Tile tile = GameMain.tile[x, y];
            if (!(x >= 249 && x <= 885 && y >= 185 && y <= 248)
                && !(x >= 887 && x < 1076 && y >= 140 && y < 248)
                && !(x >= 1076 && x < 2210 && y >= 110 && y < 402)
                && !(x >= 2210 && x <= 3900 && y >= 170 && y <= 405))
                if (tile.HasTile || tile.WallType != 0 || tile.LiquidAmount != 0) outside++;
            if (x >= 356 && x <= 389 && tile.HasTile)
            {
                if (tile.IsHalfBlock) half++;
                if (tile.Slope == SlopeType.SlopeDownLeft) leftSlope++;
                if (tile.Slope == SlopeType.SlopeDownRight) rightSlope++;
            }
            if (tile.HasTile && tile.TileType == TileID.ClosedDoor) doors++;
            if (tile.HasTile && tile.TileType == TileID.Bookcases) books++;
            if (tile.HasTile && tile.TileType == TileID.MusicBoxes) music++;
        }
        foreach (Chest chest in GameMain.chest) if (chest != null) chests++;
        Check(outside == 0, "world outside the extended course and complete castle remains empty");
        Check(half > 0 && leftSlope > 0 && rightSlope > 0, "natural terrain contains half blocks and slopes in both directions");
        Check(GameMain.tile[365, 232].HasTile && !GameMain.tile[365, 230].HasTile, "natural dip extends below the starting floor instead of resting on an invisible flat floor");
        Check(doors >= 12, "native doors retain usable frames in the course and imported buildings");
        Check(chests >= 3, "entrance and both house floors have usable native chests");
        Check(books >= 24 && music >= 8, "ordinary bookcases and multiple music boxes survive native placement and framing");
        Array waterExercises = (Array)Feature("TrainingDimensionSession").GetField("Exercises", All).GetValue(null);
        object deepWater = waterExercises.GetValue(27);
        int waterX = (int)deepWater.GetType().GetProperty("X").GetValue(deepWater);
        int waterY = (int)deepWater.GetType().GetProperty("Y").GetValue(deepWater);
        Check(GameMain.tile[waterX, waterY].LiquidAmount == 255, "the deep-water exercise is inside the saved natural pond");
        Check(GameMain.tile[786, 230].HasTile && !GameMain.tile[786, 233].HasTile
            && GameMain.tile[810, 240].LiquidAmount == 0, "the former wooden pool is a dry connector to the existing course");
        Player player = GameMain.player[0];
        player.width = 20; player.height = 42;
        Vector2 entrance = (Vector2)Feature("TrainingDimensionCourse").GetProperty("PlayerEntrance", All).GetValue(null);
        Check((bool)Call("TrainingDimensionTravel", "SafePlayerPosition", player, entrance), "player entrance has clear standing room");
        Check(!(bool)Call("TrainingDimensionTravel", "SafePlayerPosition", player, new Vector2(260 * 16, 230 * 16)), "blocked return position is rejected");
        Check(!(bool)Call("TrainingDimensionTravel", "SafePlayerPosition", player, new Vector2(float.NaN, 500)), "invalid return coordinates are rejected");
    }

    private static void CheckRoutes()
    {
        Array exercises = (Array)Feature("TrainingDimensionSession").GetField("Exercises", All).GetValue(null);
        bool wraith = false;
        var failures = new List<string>();
        for (int i = 0; i < exercises.Length; i++)
        {
            Vector2 start = (Vector2)Call("TrainingDimensionCourse", "SectionStart", i);
            object exercise = exercises.GetValue(i);
            Type type = exercise.GetType();
            int x = (int)type.GetProperty("X").GetValue(exercise);
            int y = (int)type.GetProperty("Y").GetValue(exercise);
            int enemy = (int)type.GetProperty("Enemy").GetValue(exercise);
            wraith |= enemy == NPCID.Wraith;
            Vector2 goal = new Vector2(x * 16 + 8, y * 16 + 8);
            Check(y > GameMain.worldSurface * 0.35 + 3 && y < GameMain.worldSurface,
                "objective stays in the forest surface height band " + (i + 1));
            List<Vector2> path = SariaPathfinder.FindPath(start, goal, 2, 3, 200, true);
            if (path == null || path.Count == 0 || Vector2.Distance(path[^1], goal) > 24f)
            {
                string failure = $"leg {i + 1}, from {start / 16f}, goal {goal / 16f}, actual {(path?.Count > 0 ? (path[^1] / 16f).ToString() : "no route")}";
                Console.WriteLine("ROUTE DIAGNOSTIC: " + failure);
                failures.Add(failure);
                start = path?.Count > 0 ? path[^1] : goal;
                continue;
            }
            Check(path != null && path.Count > 0, "existing Saria A* finds course leg " + (i + 1));
            Check(Vector2.Distance(path[^1], goal) <= 24f, "course leg reaches its intended destination " + (i + 1));
            start = path[^1];
        }
        Check(wraith, "course includes a Wraith encounter");
        Check(failures.Count == 0, "all course routes reach their intended goals: " + string.Join("; ", failures));
    }

    private static void CheckExpansion()
    {
        GameMain.maxTilesX = 1200;
        GameMain.maxTilesY = 600;
        Tile marker = GameMain.tile[280, 210];
        marker.HasTile = true;
        marker.TileType = TileID.GoldBrick;
        marker.RedWire = true;
        Call("TrainingDimensionWorld", "ExpandWorldBounds");
        Check(GameMain.maxTilesX == CourseWidth && GameMain.maxTilesY == CourseHeight, "old personal world bounds expand to fit the complete course");
        Check(GameMain.tile[280, 210].TileType == TileID.GoldBrick && GameMain.tile[280, 210].RedWire,
            "expansion preserves player construction and wiring at the same coordinates");
        marker.ClearEverything();
        Check(GameMain.rightWorld == CourseWidth * 16 && GameMain.bottomWorld == CourseHeight * 16,
            "camera world boundaries grow with the saved dimensions");
        object castle = Feature("TrainingDimensionCastleLayout").GetField("Data", All).GetValue(null);
        Check((int)castle.GetType().GetProperty("Width", All).GetValue(castle) == 979
            && (int)castle.GetType().GetProperty("Height", All).GetValue(castle) == 265,
            "the full 979 by 265 castle is included without cropping");
        Check(!SariaPathfinder.FootprintFits(1100, 234, 2, 3) && SariaPathfinder.FootprintFits(1100, 227, 2, 3),
            "L tunnel has a three-tile entrance with solid geometry below");
        Check(!SariaPathfinder.FootprintFits(1130, 232, 2, 3) && SariaPathfinder.FootprintFits(1130, 245, 2, 3),
            "the direct line across the tunnel bend is blocked while its lower passage is open");
    }

    private static void CheckWorldPersistence()
    {
        var world = new TrainingDimensionWorld();
        Guid owner = Guid.NewGuid();
        world.LoadWorldData(new TagCompound
        {
            ["owner"] = owner.ToString("N"), ["hasPlayerPosition"] = true, ["hasSariaPosition"] = true,
            ["playerPosition"] = new Vector2(4160, 3638), ["sariaPosition"] = new Vector2(5200, 3600)
        });
        Tile changed = GameMain.tile[295, 220];
        changed.HasTile = true;
        changed.TileType = TileID.GoldBrick;
        var tag = new TagCompound();
        world.SaveWorldData(tag);
        using var stream = new MemoryStream();
        TagIO.ToStream(tag, stream, false);
        stream.Position = 0;
        world.OnWorldUnload();
        world.OnWorldLoad();
        world.LoadWorldData(TagIO.FromStream(stream, false));
        Check((Guid)Feature("TrainingDimensionWorld").GetProperty("Owner", All).GetValue(null) == owner, "world ownership survives native TagIO serialization");
        Check((Vector2)Feature("TrainingDimensionWorld").GetProperty("LastSariaPosition", All).GetValue(null) == new Vector2(5200, 3600), "last Saria position survives world metadata reload");
        Check(GameMain.tile[295, 220].TileType == TileID.GoldBrick, "loading course metadata does not regenerate over player edits");
        Check(!WorldGen.oceanDepths(260, 228) && !WorldGen.oceanDepths(865, 228), "both course ends use forest conditions rather than ocean conditions");
        world.OnWorldUnload();
        Check((Guid)Feature("TrainingDimensionWorld").GetProperty("Owner", All).GetValue(null) == Guid.Empty, "ordinary worlds do not inherit training ownership");
        Check(WorldGen.beachDistance == 380, "leaving training restores the normal ocean boundary");
    }

    private static void CheckTravelGuards()
    {
        GameMain.dedServ = false;
        GameMain.chatMonitor = new ChatMonitor();
        GameMain.netMode = NetmodeID.MultiplayerClient;
        Call("TrainingDimensionTravel", "Toggle", GameMain.player[0]);
        Check(!(bool)Feature("TrainingDimensionTravel").GetProperty("Busy", All).GetValue(null), "multiplayer item use does not start travel");
        GameMain.netMode = NetmodeID.SinglePlayer;
        Call("TrainingDimensionSession", "Start");
        Check(!(bool)Feature("TrainingDimensionSession").GetProperty("Started", All).GetValue(null), "training cannot start outside the personal dimension");
        Check(typeof(Terraria.IO.WorldFile).GetField("IOLock", All)?.GetValue(null) != null, "native world-save serialization lock is available");
        GameMain.dedServ = true;
    }

    private static float FadeOpacity => (float)Feature("TrainingDimensionFade").GetProperty("Opacity", All).GetValue(null);

    private static void CheckFade()
    {
        Call("TrainingDimensionFade", "Clear");
        int callbacks = 0;
        Call("TrainingDimensionFade", "Begin", (Action)(() => callbacks++));
        for (int i = 0; i < 3; i++) Call("TrainingDimensionFade", "Advance", 0.05f);
        Check(FadeOpacity > 0f && FadeOpacity < 1f && callbacks == 0, "travel waits while fading out");
        for (int i = 0; i < 10; i++) Call("TrainingDimensionFade", "Advance", 0.05f);
        Check(FadeOpacity == 1f && callbacks == 1, "travel starts once, after full black");
        for (int i = 0; i < 120; i++) Call("TrainingDimensionFade", "Advance", 0.05f);
        Check(FadeOpacity == 1f && callbacks == 1, "black holds through an arbitrarily long world load");
        Call("TrainingDimensionFade", "Reveal");
        Call("TrainingDimensionFade", "Advance", 0.05f);
        Check(FadeOpacity > 0f && FadeOpacity < 1f, "arrival gradually reveals the loaded world");
        for (int i = 0; i < 10; i++) Call("TrainingDimensionFade", "Advance", 0.05f);
        Check(FadeOpacity == 0f, "arrival fade finishes completely");
        Call("TrainingDimensionFade", "Begin", (Action)(() => callbacks++));
        Call("TrainingDimensionFade", "Clear");
        Call("TrainingDimensionFade", "Advance", 1f);
        Check(FadeOpacity == 0f && callbacks == 1, "aborted travel clears the overlay and pending action");
    }

    private static void CheckNativeTileSave()
    {
        Lang.gen[49] = Language.GetText("LegacyWorldGen.49");
        Lang.gen[51] = Language.GetText("LegacyWorldGen.51");
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
            Terraria.IO.WorldFile.SaveWorldTiles(writer);
        GameMain.tile.ClearEverything();
        stream.Position = 0;
        using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true))
            Terraria.IO.WorldFile.LoadWorldTiles(reader, GameMain.tileFrameImportant);
        Check(GameMain.tile[295, 220].HasTile && GameMain.tile[295, 220].TileType == TileID.GoldBrick,
            "native binary tile save and reload preserve a player-built edit");
        CheckTerrain();
    }

    private static void CheckRecording()
    {
        Type recorder = typeof(TrainingDimension).Assembly.GetType("SariaMod.Performance.TrainingDimensionRecorder", true);
        Guid owner = Guid.NewGuid();
        GameMain.ActiveWorldFileData = new WorldFileData("fixture.wld", false) { UniqueId = Guid.NewGuid() };
        recorder.GetMethod("BeginObservation", All).Invoke(null, new object[] { owner });
        string recordingDirectory = (string)recorder.GetMethod("DirectoryFor", All).Invoke(null, new object[] { owner });
        Call("TrainingDimensionSession", "SetExercise", 11);
        recorder.GetMethod("Event", All).Invoke(null, new object[] { "fixture", new { velocity = new Vector2(1, 2) } });
        Call("TrainingDimensionSession", "SetCheckpoint", 12, true);
        recorder.GetMethod("Event", All).Invoke(null, new object[] { "second-checkpoint", new { continued = true } });
        var saria = new Saria();
        var projectile = new Projectile { width = 48, height = 78, owner = 0, position = new Vector2(400, 400) };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, projectile);
        Check(System.Threading.SpinWait.SpinUntil(() => recorder.GetProperty("LastPath", All).GetValue(null) is string path && File.Exists(path), 5000)
            && Directory.GetFiles(recordingDirectory, "*.jsonl", SearchOption.AllDirectories).Length == 1,
            "starting a section automatically opens exactly one temporary recording");
        var saved = (Task<string>)recorder.GetMethod("FlagIssue", All).Invoke(null, new object[] { owner, saria });
        string flag = saved.GetAwaiter().GetResult();
        string originalFlag = File.ReadAllText(flag);
        string nextFlag = ((Task<string>)recorder.GetMethod("FlagIssue", All).Invoke(null, new object[] { owner, saria }))
            .GetAwaiter().GetResult();
        Check(Path.GetFileName(flag) == "flag-001.jsonl" && Path.GetFileName(nextFlag) == "flag-002.jsonl"
            && File.ReadAllText(flag) == originalFlag, "short numbered flags preserve existing recordings instead of overwriting them");
        recorder.GetMethod("End", All).Invoke(null, new object[] { "fixture-stop" });
        ((Task)recorder.GetProperty("Completion", All).GetValue(null)).GetAwaiter().GetResult();
        Check(File.Exists(flag) && Directory.GetFiles(recordingDirectory, "*", SearchOption.AllDirectories).Length == 2,
            "only explicitly flagged files remain after the observation ends");
        var lines = File.ReadAllLines(flag);
        Check(lines.Any(line => line.Contains("issue-flag")) && lines.Any(line => line.Contains("fixture"))
            && lines[0].Contains("Follow"), "flag includes prior section activity and normal Follow state");
        Check(lines.Any(line => line.Contains("second-checkpoint")) && lines[0].Contains("sections")
            && lines.Any(line => { using var record = JsonDocument.Parse(line);
                return record.RootElement.GetProperty("kind").GetString() == "issue-flag"
                    && record.RootElement.GetProperty("data").GetProperty("section").GetInt32() == 6; }),
            "flag preserves earlier checkpoints in the same grouped section and records the displayed section number");
        Check(flag.Length < 240 && Path.GetFileName(flag).Length <= 14,
            "recording names and isolated harness paths leave room below the Windows copy limit");
        Check(recorder.GetProperty("Error", All).GetValue(null) == null, "diagnostic recording drains without missing samples");

        recorder.GetMethod("BeginObservation", All).Invoke(null, new object[] { owner });
        recorder.GetMethod("BeginIssueSection", All).Invoke(null, null);
        recorder.GetMethod("Event", All).Invoke(null, new object[] { "discarded-section", new { } });
        recorder.GetMethod("BeginIssueSection", All).Invoke(null, null);
        recorder.GetMethod("Event", All).Invoke(null, new object[] { "current-section", new { } });
        string currentFlag = ((Task<string>)recorder.GetMethod("FlagIssue", All).Invoke(null, new object[] { owner, saria })).GetAwaiter().GetResult();
        string currentText = File.ReadAllText(currentFlag);
        Check(!currentText.Contains("discarded-section") && currentText.Contains("current-section")
            && Directory.GetFiles(Path.Combine(recordingDirectory, "PendingObservations")).Length == 1,
            "starting a new section deletes its predecessor and records only the current section");
        recorder.GetMethod("End", All).Invoke(null, new object[] { "section-stop" });
        ((Task)recorder.GetProperty("Completion", All).GetValue(null)).GetAwaiter().GetResult();

        Guid unflaggedOwner = Guid.NewGuid();
        recorder.GetMethod("BeginObservation", All).Invoke(null, new object[] { unflaggedOwner });
        recorder.GetMethod("BeginIssueSection", All).Invoke(null, null);
        recorder.GetMethod("Event", All).Invoke(null, new object[] { "never-saved", new { } });
        recorder.GetMethod("End", All).Invoke(null, new object[] { "unflagged-stop" });
        ((Task)recorder.GetProperty("Completion", All).GetValue(null)).GetAwaiter().GetResult();
        string unflaggedDirectory = (string)recorder.GetMethod("DirectoryFor", All).Invoke(null, new object[] { unflaggedOwner });
        Check(Directory.GetFiles(unflaggedDirectory, "*", SearchOption.AllDirectories).Length == 0,
            "a complete run without flags leaves no recording files");
        string staleDirectory = Path.Combine(unflaggedDirectory, "PendingObservations");
        string stale = Path.Combine(staleDirectory, "run-001.jsonl");
        string legacy = Path.Combine(staleDirectory, "old.observation.jsonl");
        string active = Path.Combine(staleDirectory, "run-002.jsonl");
        File.WriteAllText(stale, "abandoned section");
        File.WriteAllText(legacy, "abandoned older recording");
        Type cleanup = typeof(TrainingDimension).Assembly.GetType("SariaMod.Performance.TrainingDimensionRecordingCleanup", true);
        using (var activeWriter = new FileStream(active, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        {
            int removed = (int)cleanup.GetMethod("RemoveAbandoned", All).Invoke(null, null);
            Check(removed == 2 && !File.Exists(stale) && !File.Exists(legacy) && File.Exists(active)
                && File.ReadAllText(flag) == originalFlag,
                "startup cleanup removes abandoned unsaved files while preserving saved flags and another game's open recording");
        }
        Check((int)cleanup.GetMethod("RemoveAbandoned", All).Invoke(null, null) == 1 && !File.Exists(active),
            "an unsaved recording becomes removable after its owning game releases it");
    }

    private static void CheckCourseSafety()
    {
        Check(!(bool)Call("TrainingDimensionCourseSafety", "OutsideCourse", new Vector2(810 * 16, 241 * 16)),
            "course recovery allows the deep pool and legitimate descents");
        Check(!(bool)Call("TrainingDimensionCourseSafety", "OutsideCourse", new Vector2(957 * 16, 157 * 16)),
            "course recovery allows the new tall cabin attic");
        Check((bool)Call("TrainingDimensionCourseSafety", "OutsideCourse", new Vector2(500 * 16, 255 * 16)),
            "falling below the course triggers recovery before descending into the empty underground");
        var player = new Player { width = 20, height = 42, position = new Vector2(100, 200), velocity = new Vector2(3, 4) };
        Vector2 target = new Vector2(300, 400);
        bool sawDot = false;
        try
        {
            Call("TrainingDimensionCourseSafety", "WithSimulatedPlayer", player, target, (Action)(() =>
            {
                sawDot = player.Center == target;
                throw new InvalidOperationException("fixture");
            }));
        }
        catch (TargetInvocationException) { }
        Check(sawDot && player.position == new Vector2(100, 200) && player.velocity == new Vector2(3, 4),
            "scripted enemies see the player dot while the real character is restored even if enemy AI throws");
        Check(!(bool)Call("TrainingDimensionCourse", "ExtensionAreaIsEmpty"), "extension placement refuses an already occupied wing");
    }

    private static void CheckNativeWorldFile()
    {
        string path = Path.Combine(Terraria.Program.SavePath, "NativeCourseRoundTrip.wld");
        var data = new Terraria.IO.WorldFileData(path, false)
        {
            Name = "TrainingDimension fixture", CreationTime = DateTime.Now,
            Metadata = FileMetadata.FromCurrentSettings(FileType.World), UniqueId = Guid.NewGuid(),
            WorldGeneratorVersion = 1065151889409UL
        };
        data.SetSeed("7429103");
        data.SetWorldSize(CourseWidth, CourseHeight);
        data.SetAsActive();
        GameMain.worldName = data.Name;
        GameMain.WorldFileMetadata = data.Metadata;
        GameMain.BestiaryTracker = new Terraria.GameContent.Bestiary.BestiaryUnlocksTracker();
        Lang.gen[73] = Language.GetText("LegacyWorldGen.73");
        WorldGen.setWorldSize();
        typeof(Terraria.IO.WorldFile).GetMethod("SetTempToOngoing", All).Invoke(null, null);
        using (var file = File.Create(path))
        using (var writer = new BinaryWriter(file))
            Terraria.IO.WorldFile.SaveWorld_Version2(writer);
        string workingDirectory = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Terraria.Program.SavePath);
            using var file = File.OpenRead(path);
            using var reader = new BinaryReader(file);
            Check(Terraria.IO.WorldFile.ValidateWorld(reader), "complete compact world passes native world-file validation");
        }
        finally { Directory.SetCurrentDirectory(workingDirectory); }
        Terraria.IO.WorldFileData metadata = Terraria.IO.WorldFile.GetAllMetadata(path, false);
        Check(metadata != null && metadata.IsValid && metadata.WorldSizeX == CourseWidth && metadata.WorldSizeY == CourseHeight,
            "native world metadata accepts the compact dimensions and saved course");
    }

    private static void CheckHookRegistration()
    {
        GameMain.dedServ = false;
        foreach (ModSystem system in new ModSystem[] { new TrainingDimensionBackups(), new TrainingDimensionTravel(), new TrainingDimensionFade() })
        {
            try
            {
                system.Load();
                Check(true, "native hooks register for " + system.GetType().Name);
            }
            finally { system.Unload(); }
        }
        GameMain.dedServ = true;
    }

    private static void CheckMenuGenerationContinuation()
    {
        bool oldMenu = GameMain.gameMenu;
        object hook = typeof(SystemLoader).GetField("HookUpdateUI", All).GetValue(null);
        FieldInfo hookArray = hook.GetType().GetField("arr", All);
        object previousHooks = hookArray.GetValue(hook);
        var probe = new MenuCallbackProbe();
        MethodInfo drain = typeof(GameMain).GetMethod("ConsumeAllMainThreadActions", All);
        try
        {
            hookArray.SetValue(hook, new ModSystem[] { probe });
            GameMain.gameMenu = false;
            SystemLoader.UpdateUI(new GameTime());
            Check(probe.Calls == 1, "native UI callback runs in a world");
            GameMain.gameMenu = true;
            SystemLoader.UpdateUI(new GameTime());
            Check(probe.Calls == 1, "reproduced: native tModLoader skips ModSystem.UpdateUI during world loading menus");

            int calls = 0;
            int mainThread = Environment.CurrentManagedThreadId;
            int callbackThread = -1;
            Exception result = null;
            Action<Exception> callback = error => { calls++; callbackThread = Environment.CurrentManagedThreadId; result = error; };
            var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task queued = (Task)Call("TrainingDimensionTravel", "QueueAfterCompletion", pending.Task, callback);
            drain.Invoke(null, null);
            Check(calls == 0, "destination loading waits for generation to finish");
            Task.Run(() => pending.SetResult(true)).GetAwaiter().GetResult();
            Check(queued.Wait(TimeSpan.FromSeconds(5)), "background generation queues its continuation without a world UI callback");
            Check(calls == 0, "background generation does not load a world off the main thread");
            drain.Invoke(null, null);
            Check(calls == 1 && callbackThread == mainThread && result == null && GameMain.gameMenu,
                "destination continuation runs on the native main thread while still in the menu");
            drain.Invoke(null, null);
            Check(calls == 1, "generation completion starts its continuation only once");

            var failure = new IOException("fixture generation error");
            ((Task)Call("TrainingDimensionTravel", "QueueAfterCompletion", Task.FromException(failure), callback)).GetAwaiter().GetResult();
            drain.Invoke(null, null);
            Check(calls == 2 && ReferenceEquals(result, failure) && callbackThread == mainThread,
                "failed generation reaches main-thread error handling while in a menu");
            ((Task)Call("TrainingDimensionTravel", "QueueAfterCompletion", Task.CompletedTask, callback)).GetAwaiter().GetResult();
            drain.Invoke(null, null);
            Check(calls == 3 && result == null, "already-completed generation also resumes during menus");
        }
        finally
        {
            hookArray.SetValue(hook, previousHooks);
            GameMain.gameMenu = oldMenu;
        }
    }
}
