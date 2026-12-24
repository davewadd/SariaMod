using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Items.Strange;
using SariaMod.SubWorlds;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static class SariaFreeRoamRuntimeLoader
{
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
        try { SetPaths(); return Run(); }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    // Terraria.Main asks for them while it loads. Nothing is written there.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SetPaths()
    {
        typeof(Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run() => SariaFreeRoamRuntimeTests.Run();
}

// Tasks for a freely roaming Saria. Every task says what it is for. The physics, the collision and her keys are the
// mod's own, only the world and her owner are made here.
internal static partial class SariaFreeRoamRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static readonly Assembly Mod = typeof(Saria).Assembly;
    private static readonly string Only = Environment.GetEnvironmentVariable("ROAM_TASKS") ?? "";
    private static readonly bool Trace = Environment.GetEnvironmentVariable("ROAM_TRACE") == "1";
    private static readonly int Seed = int.Parse(Environment.GetEnvironmentVariable("ROAM_SEED") ?? "7429103");
    private static readonly int TraceEvery = int.Parse(Environment.GetEnvironmentVariable("ROAM_EVERY") ?? "15");
    private static int done, failed;
    private static string group = "", purpose = "";
    private static readonly List<(string Group, string Purpose, int Passed, int Failed)> groups = new();

    private static Player player;
    private static FairyPlayer fairy;
    private static SariaFreeRoamPlayer company;
    private static Saria saria;
    private static Projectile body;

    private static T Get<T>(object from, string name)
    {
        for (Type type = from.GetType(); type != null; type = type.BaseType)
        {
            if (type.GetField(name, All | BindingFlags.DeclaredOnly) is { } field) return (T)field.GetValue(from);
            if (type.GetProperty(name, All | BindingFlags.DeclaredOnly) is { } property) return (T)property.GetValue(from);
        }
        throw new MissingMemberException(from.GetType().Name, name);
    }
    private static void Set(object on, string name, object value)
    {
        if (on.GetType().GetField(name, All) is { } field) field.SetValue(on, value);
        else on.GetType().GetProperty(name, All).SetValue(on, value);
    }
    private static readonly Dictionary<(Type, string), MethodInfo> methods = new();
    private static object Call(object on, string name, params object[] args)
    {
        if (!methods.TryGetValue((on.GetType(), name), out MethodInfo method))
            methods[(on.GetType(), name)] = method = on.GetType().GetMethods(All).First(m => m.Name == name && m.GetParameters().Length == args.Length);
        return method.Invoke(on, args);
    }
    private static Type Inside(string name) => Mod.GetType("SariaMod.Items.Strange." + name, true);

    private static void Begin(string name, string why)
    {
        End();
        (group, purpose) = (name, why);
        done = failed = 0;
    }

    private static void End()
    {
        if (group != "" && done > 0)
        {
            groups.Add((group, purpose, done - failed, failed));
            Console.WriteLine($"{(failed == 0 ? "PASS" : "FAIL")} {group}: {done - failed} of {done}. {purpose}");
        }
        group = "";
    }

    private static bool Wants(string name) => Only == "" || Only.Split(',').Any(name.StartsWith);


    private static void Task(string name, Func<string> run)
    {
        if (Environment.GetEnvironmentVariable("ROAM_NAME") is { } part && !name.Contains(part)) return;
        string problem;
        // Every task starts from the same dice, so it does not depend on the ones before it.
        GameMain.rand = new UnifiedRandom(Seed);
        try { problem = run(); }
        catch (Exception error) { problem = (error is TargetInvocationException { InnerException: { } inner } ? inner : error).ToString(); }
        done++;
        if (Dump != null && dumped.Length > 0)
        {
            var map = new System.Text.StringBuilder();
            for (int y = 0; y < GameMain.maxTilesY; y++, map.Append('\n'))
                for (int x = 0; x < GameMain.maxTilesX; x++)
                {
                    Tile tile = GameMain.tile[x, y];
                    map.Append(tile.HasTile && GameMain.tileSolidTop[tile.TileType] ? '-' : tile.HasTile && GameMain.tileSolid[tile.TileType] ? '#' : tile.HasTile ? '+' : tile.LiquidAmount > 60 ? '~' : '.');
                }
            File.WriteAllText(Path.Combine(Dump, "map.txt"), map.ToString());
            File.WriteAllText(Path.Combine(Dump, "way.txt"), dumped.ToString());
            dumped.Clear();
        }
        if (problem == null) { if (Trace) Console.WriteLine($"  ok   {name}"); return; }
        failed++;
        Console.WriteLine($"  FAIL {group} / {name}: {problem}");
    }

    private static void Register<T>(T content) => typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
        .MakeGenericType(typeof(T)).GetProperty("Instance", All).SetValue(null, content);

    internal static int Run()
    {
        GameMain.dedServ = true;
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.rand = new UnifiedRandom(7429103);
        GameMain.myPlayer = 0;
        GameMain.player = Enumerable.Range(0, GameMain.maxPlayers + 1).Select(i => new Player { whoAmI = i }).ToArray();
        GameMain.projectile = Enumerable.Range(0, GameMain.maxProjectiles + 1).Select(i => new Projectile { whoAmI = i }).ToArray();
        GameMain.npc = Enumerable.Range(0, GameMain.maxNPCs + 1).Select(i => new NPC { whoAmI = i }).ToArray();
        GameMain.item = Enumerable.Range(0, GameMain.maxItems + 1).Select(_ => new Item()).ToArray();
        GameMain.dust = Enumerable.Range(0, 6001).Select(i => new Dust { dustIndex = i }).ToArray();
        GameMain.chest = new Chest[GameMain.maxChests];
        GameMain.sign = new Sign[1000];
        typeof(GameMain).GetMethod("Initialize_TileAndNPCData1", All).Invoke(null, null);
        typeof(GameMain).GetMethod("Initialize_TileAndNPCData2", All).Invoke(null, null);
        TileObjectData.Initialize();
        foreach (Type loader in new[] { typeof(TileLoader), typeof(ItemLoader), typeof(NPCLoader), typeof(PlayerLoader), typeof(ProjectileLoader), typeof(BuffLoader) })
            foreach (FieldInfo field in loader.GetFields(All))
                if (field.IsStatic && field.Name.StartsWith("Hook") && field.FieldType.IsArray && field.GetValue(null) == null)
                    field.SetValue(null, Array.CreateInstance(field.FieldType.GetElementType(), 0));
        GameMain.dayTime = true;

        RunBodyTasks();
        RunMindTasks();
        RunPlanTasks();
        End();
        int all = groups.Sum(g => g.Passed + g.Failed), bad = groups.Sum(g => g.Failed);
        Console.WriteLine($"{(bad == 0 ? "PASS" : "FAIL")}: {all - bad} of {all} tasks.");
        long ticks = Math.Max(1, Watch.allTicks);
        foreach (string kind in new[] { "face", "start", "turn" })
        {
            var some = Watch.twitches.Where(t => t.Key.StartsWith(kind)).OrderByDescending(t => t.Value).ToArray();
            Console.WriteLine($"CALM {kind}: {some.Sum(t => t.Value) * 36000f / ticks:F2} in ten minutes. {string.Join(", ", some.Take(8).Select(t => $"{t.Key} {t.Value}"))}");
        }
        return bad == 0 ? 0 : 1;
    }

    // --- The world ---

    private static void NewWorld(int width, int height)
    {
        GameMain.maxTilesX = width;
        GameMain.maxTilesY = height;
        GameMain.worldSurface = height * 0.6;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)width, (ushort)height }, null);
        foreach (NPC npc in GameMain.npc) npc.active = false;
    }

    private static void Block(int left, int top, int right, int bottom, int type = TileID.Stone)
    {
        for (int x = left; x <= right; x++)
            for (int y = top; y <= bottom; y++) { Tile tile = GameMain.tile[x, y]; tile.ClearEverything(); tile.HasTile = true; tile.TileType = (ushort)type; }
    }
    private static void Open(int left, int top, int right, int bottom)
    {
        for (int x = left; x <= right; x++)
            for (int y = top; y <= bottom; y++) GameMain.tile[x, y].ClearEverything();
    }
    private static void Platform(int left, int right, int y) => Block(left, y, right, y, TileID.Platforms);
    private static void Liquid(int left, int top, int right, int bottom, int kind = LiquidID.Water)
    {
        for (int x = left; x <= right; x++)
            for (int y = top; y <= bottom; y++) { Tile tile = GameMain.tile[x, y]; tile.LiquidAmount = 255; tile.LiquidType = kind; }
    }

    // --- Her and her owner ---

    private static void NewSaria(Point place, int form = 0, int facing = 1)
    {
        player = new Player { whoAmI = 0, active = true, maxMinions = 3, maxRunSpeed = 3f, accRunSpeed = 3f, runAcceleration = 0.08f, runSlowdown = 0.2f,
            maxFallSpeed = 10f, statLife = 400, statLifeMax = 400, statLifeMax2 = 400, direction = 1 };
        fairy = new FairyPlayer();
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(fairy, player);
        company = new SariaFreeRoamPlayer();
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(company, player);
        typeof(ModPlayer).GetProperty("Index", All)?.SetValue(company, (ushort)1);
        typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { fairy, company });
        Register(fairy);
        Register(company);
        GameMain.player[0] = player;
        saria = new Saria { CanMove = 1, Transform = form };
        body = new Projectile { owner = 0, active = true, width = 48, height = 78, type = 200, identity = 19, spriteDirection = facing, whoAmI = 0 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, body);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(body, saria);
        GameMain.projectile[0] = body;
        PutSaria(place);
    }

    // Her condition follows from her meter. Set directly, without what happens in the moment it changes.
    private static void Wound(bool wounded = true) => Condition(wounded ? "Wounded" : "Healthy", wounded ? 2400 : 12000);
    private static void TurnCursed() => Condition("CursedForm", 0);
    private static void Condition(string name, int sickness)
    {
        Set(saria, "condition", Enum.Parse(Inside("SariaCondition"), name));
        saria.SicknessBar = sickness;
        Set(saria, "roamHome", body.Center);
    }

    // A place is the tile column right of her middle and the row under her feet.
    private static void PutSaria(Point place) => body.position = new Vector2(place.X * 16f - 24f, place.Y * 16f - 76f);
    private static Vector2 Feet => body.position + new Vector2(24f, 76f);
    private static Point At => new Point((int)MathF.Floor((Feet.X + 8f) / 16f), (int)MathF.Floor((Feet.Y + 0.6f) / 16f));
    // Whole blocks only: on a slope or half a block she stands in part of the tile.
    private static bool InTiles
    {
        get
        {
            for (int x = (int)((Feet.X - 9f) / 16f); x <= (int)((Feet.X + 9f) / 16f); x++)
                for (int y = (int)((Feet.Y - 36f) / 16f); y <= (int)((Feet.Y - 3f) / 16f); y++)
                {
                    Tile tile = GameMain.tile[x, y];
                    if (tile.HasTile && !tile.IsActuated && GameMain.tileSolid[tile.TileType] && !GameMain.tileSolidTop[tile.TileType] && tile.BlockType == BlockType.Solid) return true;
                }
            return false;
        }
    }

    private static void NextTick()
    {
        typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, (uint)GameMain.GameUpdateCount + 1u);
        // Effects she sets off, at a door for example, have no content behind them here.
        for (int i = 1; i < GameMain.maxProjectiles; i++) if (GameMain.projectile[i].type == 0) GameMain.projectile[i].active = false;
    }

    private static string Describe() => $"at {At.X},{At.Y} speed {body.velocity.X:F1}:{body.velocity.Y:F1}";
}
