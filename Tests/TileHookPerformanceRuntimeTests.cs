using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Sapphire;
using SariaMod.TileGlow;
using SariaMod.Tiles;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.Graphics.Light;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using Terraria.Utilities;
using GameMain = Terraria.Main;

// Times Terraria's real per-tile drawing and light scan with and without
// SariaMod's tile hooks. Only texture lookup, light sampling and the final
// SpriteBatch submission are stubbed, so the baseline is cheaper than the game
// and the reported share is an upper bound. The fingerprints hash every
// submitted sprite and every scanned light value for a world with torches
// inside and outside a Water Ball; they must not change between builds.
internal static class TileHookPerformanceRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault(arg => !arg.StartsWith("--"))
            ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        typeof(MonoModHooks).GetMethod("Initialize", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).Invoke(null, null);
        TileHookPerformanceRuntimeTests.Run();
    }
}

internal static class TileHookPerformanceRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    // A 1920x1080 screen plus Terraria's 192 pixel render target margin.
    private const int DrawLeft = 30, DrawTop = 40, DrawWidth = 144, DrawHeight = 92;
    // The light scan covers the screen plus Lighting.OffScreenTiles on each side.
    private const int LightLeft = 10, LightTop = 10, LightWidth = 220, LightHeight = 168;
    private const int WorldSize = 260;

    private delegate void DrawSingleTileCall(TileDrawing self, TileDrawInfo data, bool solidLayer, int waterStyle,
        Vector2 screen, Vector2 offset, int x, int y);
    private delegate void SliceColors(int x, int y, ref Vector3[] corners);
    private delegate void GetTileLightCall(TileLightScanner self, int x, int y, out Vector3 color);
    private delegate void PushRecorder(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects);

    private static DrawSingleTileCall drawSingleTile;
    private static GetTileLightCall getTileLight;
    private static TileDrawing renderer;
    private static TileLightScanner scanner;
    private static TileDrawInfo drawInfo;
    private static SpriteBatch batch;
    private static bool hashing;
    private static ulong hash;
    private static long sprites;

    private static void Mix(ulong value) => hash = (hash ^ value) * 1099511628211UL;
    private static void Mix(float value) => Mix((ulong)BitConverter.SingleToInt32Bits(value));

    private static void Push(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
    {
        sprites++;
        if (!hashing) return;
        Mix(sx); Mix(sy); Mix(sw); Mix(sh); Mix(dx); Mix(dy); Mix(dw); Mix(dh);
        Mix(color.PackedValue); Mix(ox); Mix(oy); Mix(sin); Mix(cos); Mix(depth); Mix(effects);
    }

    private static T Fake<T>() where T : class
    {
        var value = (T)FormatterServices.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(value);
        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run()
    {
        Console.WriteLine("Compiled mod: " + typeof(WaterBallTileLighting).Assembly.ManifestModule.ModuleVersionId);
        CreateWorld();
        var texture = Fake<Texture2D>();
        typeof(Texture2D).GetField("<Width>k__BackingField", All).SetValue(texture, 288);
        typeof(Texture2D).GetField("<Height>k__BackingField", All).SetValue(texture, 288);
        batch = Fake<SpriteBatch>();
        typeof(SpriteBatch).GetField("beginCalled", All).SetValue(batch, true);
        GameMain.spriteBatch = batch;
        renderer = new TileDrawing(null);
        typeof(TileDrawing).GetField("_localPlayer", All).SetValue(renderer, new Player());
        typeof(TileDrawing).GetField("_isActiveAndNotPaused", All).SetValue(renderer, true);
        scanner = new TileLightScanner();
        drawInfo = new TileDrawInfo();
        drawSingleTile = typeof(TileDrawing).GetMethod("DrawSingleTile", All).CreateDelegate<DrawSingleTileCall>();
        getTileLight = typeof(TileLightScanner).GetMethod("GetTileLight", All).CreateDelegate<GetTileLightCall>();

        var savedHooks = new List<(FieldInfo Field, object Value)>();
        foreach (FieldInfo field in typeof(TileLoader).GetFields(All).Concat(typeof(WallLoader).GetFields(All)))
            if (field.IsStatic && field.FieldType.IsArray && typeof(Delegate).IsAssignableFrom(field.FieldType.GetElementType()))
            {
                savedHooks.Add((field, field.GetValue(null)));
                field.SetValue(null, Array.CreateInstance(field.FieldType.GetElementType(), 0));
            }
        MethodInfo textureMethod = typeof(TileDrawing).GetMethod("GetTileDrawTexture", All, null, new[] { typeof(Tile), typeof(int), typeof(int) }, null);
        Func<TileDrawing, Tile, int, int, Texture2D> getTexture = (_, _, _, _) => texture;
        MethodInfo lighting = typeof(Lighting).GetMethod("GetColor", All, null, new[] { typeof(int), typeof(int) }, null);
        // Requirements for full graphics quality, with lights spread over the
        // single, 4-piece and 9-piece block paths.
        typeof(TileDrawing).GetField("_highQualityLightingRequirement", All).SetValue(renderer, new Color(30, 33, 36));
        typeof(TileDrawing).GetField("_mediumQualityLightingRequirement", All).SetValue(renderer, new Color(2, 2, 2));
        Func<int, int, Color> color = (x, y) => ((x * 7 + y * 13) % 3) switch
        {
            0 => new Color(1, 1, 1),
            1 => new Color(20, 22, 24),
            _ => new Color(40, 44, 48)
        };
        SliceColors slices = (int x, int y, ref Vector3[] corners) =>
        {
            for (int i = 0; i < corners.Length; i++) corners[i] = new Vector3(.1f + i * .01f, .12f, .14f + (x + y) % 5 * .01f);
        };
        MethodInfo slice9 = typeof(Lighting).GetMethod("GetColor9Slice", All, null, new[] { typeof(int), typeof(int), typeof(Vector3[]).MakeByRefType() }, null);
        MethodInfo slice4 = typeof(Lighting).GetMethod("GetColor4Slice", All, null, new[] { typeof(int), typeof(int), typeof(Vector3[]).MakeByRefType() }, null);
        HookEndpointManager.Add(slice9, slices);
        HookEndpointManager.Add(slice4, slices);
        MethodInfo pushMethod = typeof(SpriteBatch).GetMethod("PushSprite", All);
        PushRecorder push = Push;
        // Render targets are in use, as in the recording.
        MethodInfo everyFrame = typeof(Lighting).GetProperty("UpdateEveryFrame", All).GetGetMethod(true);
        Func<bool> notEveryFrame = () => false;
        HookEndpointManager.Add(everyFrame, notEveryFrame);
        HookEndpointManager.Add(textureMethod, getTexture);
        HookEndpointManager.Add(lighting, color);
        HookEndpointManager.Add(pushMethod, push);
        try
        {
            Projectile ball = AttachBall();
            var water = new WaterBallTileLighting();
            var ice = new IceTileLighting();
            FieldInfo effectsHooks = typeof(TileLoader).GetField("HookDrawEffects", All);
            Type effectsType = effectsHooks.FieldType.GetElementType();
            Array iceEffects = Array.CreateInstance(effectsType, 1);
            iceEffects.SetValue(Delegate.CreateDelegate(effectsType, ice, nameof(IceTileLighting.DrawEffects)), 0);
            // Ice lighting has two parts: its GlobalTile DrawEffects callback
            // and the sliced-block draw patch installed by Load.
            const int Water = 1, IcePatch = 2, IceCallback = 4, Ball = 8, Ice = IcePatch | IceCallback, Every = Water | Ice;
            // Patches that change nothing, to separate the cost of patching a
            // native method from the cost of the checks added to it.
            const int EmptyPatches = 16;
            // The frost coating renderer for objects, measured for comparison.
            const int ObjectFrost = 32, ForcedTint = 64;
            var objectFrost = new IceObjectSpriteRenderer();
            MonoMod.Cil.ILContext.Manipulator empty = _ => { };
            MethodBase[] patched = { typeof(TileLightScanner).GetMethod("GetTileLight", All),
                typeof(TileDrawing).GetMethod("DrawSingleTile", All), typeof(TileDrawing).GetMethod("DrawBasicTile", All) };
            void Configure(int hooks)
            {
                if ((hooks & EmptyPatches) != 0)
                {
                    foreach (MethodBase method in patched) HookEndpointManager.Modify(method, empty);
                }
                if ((hooks & Water) != 0) water.Load();
                if ((hooks & IcePatch) != 0) ice.Load();
                if ((hooks & IceCallback) != 0) effectsHooks.SetValue(null, iceEffects);
                if ((hooks & ObjectFrost) != 0) objectFrost.Load();
            }
            void Restore(int hooks)
            {
                if ((hooks & ObjectFrost) != 0) objectFrost.Unload();
                if ((hooks & IceCallback) != 0) effectsHooks.SetValue(null, Array.CreateInstance(effectsType, 0));
                if ((hooks & IcePatch) != 0) ice.Unload();
                if ((hooks & Water) != 0) water.Unload();
                if ((hooks & EmptyPatches) != 0)
                {
                    foreach (MethodBase method in patched) HookEndpointManager.Unmodify(method, empty);
                }
            }
            var configurations = new[] {
                ("vanilla", 0),
                ("empty patches of the light scan, tile and block draws", EmptyPatches),
                ("ice DrawEffects callback only", IceCallback),
                ("ice sliced-block patch only", IcePatch),
                ("ice tile lighting", Ice),
                ("water ball lighting only, no Water Ball", Water),
                ("all SariaMod tile lighting hooks, no Water Ball", Every),
                ("vanilla, Water Ball present", Ball),
                ("all SariaMod tile lighting hooks, Water Ball on screen", Every | Ball),
                ("object frost renderer (IceObjectSpriteRenderer)", ObjectFrost),
                ("ice tile lighting, psychic tint on every fourth tile", Ice | ForcedTint) };
            // Three interleaved rounds; each configuration keeps its best time.
            var best = new (double Draw, double Light, ulong DrawHash, ulong LightHash, long Sprites)[configurations.Length];
            for (int round = 0; round < 3; round++)
            for (int i = 0; i < configurations.Length; i++)
            {
                int hooks = configurations[i].Item2;
                ball.active = (hooks & Ball) != 0;
                forceTint = (hooks & ForcedTint) != 0;
                Configure(hooks);
                try
                {
                    var result = Measure();
                    if (round > 0 && (result.DrawHash != best[i].DrawHash || result.LightHash != best[i].LightHash))
                        throw new InvalidOperationException("FAIL: fingerprint changed between rounds for " + configurations[i].Item1);
                    if (round == 0 || result.Draw < best[i].Draw) { best[i].Draw = result.Draw; }
                    if (round == 0 || result.Light < best[i].Light) { best[i].Light = result.Light; }
                    (best[i].DrawHash, best[i].LightHash, best[i].Sprites) = (result.DrawHash, result.LightHash, result.Sprites);
                }
                finally { Restore(hooks); forceTint = false; tintedX.SetValue(null, -1); tintedY.SetValue(null, -1); }
            }
            for (int i = 0; i < configurations.Length; i++) Report(configurations[i].Item1, best[i]);
        }
        finally
        {
            HookEndpointManager.Remove(pushMethod, push);
            HookEndpointManager.Remove(lighting, color);
            HookEndpointManager.Remove(textureMethod, getTexture);
            HookEndpointManager.Remove(everyFrame, notEveryFrame);
            HookEndpointManager.Remove(slice4, slices);
            HookEndpointManager.Remove(slice9, slices);
            foreach (var saved in savedHooks) saved.Field.SetValue(null, saved.Value);
        }
    }

    private static void CreateWorld()
    {
        GameMain.dedServ = false;
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        GameMain.rand = new UnifiedRandom(17);
        GameMain.maxTilesX = GameMain.maxTilesY = WorldSize;
        GameMain.rightWorld = GameMain.bottomWorld = WorldSize * 16;
        GameMain.worldSurface = 5;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)WorldSize, (ushort)WorldSize }, null);
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile { whoAmI = i };
        for (int i = 0; i < GameMain.dust.Length; i++) GameMain.dust[i] = new Dust();
        GameMain.player[0] = new Player { active = true, whoAmI = 0 };
        typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, 1000u);
        TileObjectData.Initialize();
        TorchID.Initialize();
        foreach (int type in new[] { TileID.Dirt, TileID.Stone, TileID.Torches })
        {
            GameMain.tileGlowMask[type] = -1;
            GameMain.tileFrame[type] = 0;
        }
        GameMain.tileSolid[TileID.Dirt] = GameMain.tileSolid[TileID.Stone] = true;
        GameMain.tileBlockLight[TileID.Dirt] = GameMain.tileBlockLight[TileID.Stone] = true;
        GameMain.tileLighted[TileID.Torches] = true;
        GameMain.tileFrameImportant[TileID.Torches] = true;
        GameMain.tileSolid[TileID.Torches] = false;
        var random = new Random(41771);
        int torches = 0;
        for (int x = 1; x < WorldSize - 1; x++)
        for (int y = 1; y < WorldSize - 1; y++)
        {
            Tile tile = GameMain.tile[x, y];
            tile.WallType = WallID.Stone;
            int roll = random.Next(1000);
            if (roll < 560) { tile.HasTile = true; tile.TileType = TileID.Stone; }
            else if (roll < 640) { tile.HasTile = true; tile.TileType = TileID.Dirt; }
            else if (roll < 655)
            {
                tile.HasTile = true; tile.TileType = TileID.Torches; torches++;
                tile.TileFrameX = 0; tile.TileFrameY = (short)(random.Next(4) == 0 ? 8 * 22 : 0);
            }
            if (tile.HasTile && tile.TileType != TileID.Torches)
            {
                tile.TileFrameX = (short)(random.Next(12) * 18);
                tile.TileFrameY = (short)(random.Next(5) * 18);
            }
        }
        // A cluster around the Water Ball's center, with candles, so many
        // fixtures sit inside, across and outside its edge.
        int centerX = DrawLeft + DrawWidth / 2, centerY = DrawTop + DrawHeight / 2;
        GameMain.tileGlowMask[TileID.Candles] = -1;
        GameMain.tileLighted[TileID.Candles] = GameMain.tileFrameImportant[TileID.Candles] = true;
        GameMain.tileSolid[TileID.Candles] = false;
        for (int x = centerX - 12; x <= centerX + 12; x++)
        for (int y = centerY - 12; y <= centerY + 12; y++)
        {
            if ((x + y) % 3 != 0) continue;
            Tile tile = GameMain.tile[x, y];
            tile.HasTile = true; torches++;
            bool candle = (x * 5 + y) % 7 == 0;
            tile.TileType = candle ? TileID.Candles : TileID.Torches;
            tile.TileFrameX = 0;
            tile.TileFrameY = (short)(!candle && (x + 2 * y) % 4 == 0 ? 8 * 22 : 0);
        }
        Console.WriteLine($"World: {WorldSize}x{WorldSize}, light fixtures={torches} (a quarter of torches waterproof), draw area {DrawWidth}x{DrawHeight}, light area {LightWidth}x{LightHeight}.");
    }

    private static Projectile AttachBall()
    {
        var mod = new WaterBall();
        var projectile = new Projectile { active = true, whoAmI = 61, owner = 0, identity = 905, type = 300 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, mod);
        mod.SetDefaults();
        projectile.timeLeft = 1500;
        projectile.scale = 5f;
        projectile.Center = new Vector2((DrawLeft + DrawWidth / 2) * 16, (DrawTop + DrawHeight / 2) * 16);
        GameMain.projectile[61] = projectile;
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(WaterBall)).GetProperty("Instance", All).SetValue(null, mod);
        var liquid = new WaterBallLiquidSystem(); liquid.OnWorldLoad();
        return projectile;
    }

    // Marks every fourth tile as brightened by the psychic tint, as
    // IceTileLighting.DrawEffects does, with untinted light below the medium,
    // below the high and above the high quality requirements.
    private static bool forceTint;
    private static readonly FieldInfo tintedX = typeof(IceTileLighting).GetField("tintedX", All);
    private static readonly FieldInfo tintedY = typeof(IceTileLighting).GetField("tintedY", All);
    private static readonly FieldInfo untintedLight = typeof(IceTileLighting).GetField("untintedLight", All);
    private static readonly Color[] untinted = { new Color(1, 1, 1), new Color(20, 22, 24), new Color(40, 44, 48) };

    private static void DrawPass()
    {
        Vector2 screen = new Vector2(DrawLeft * 16, DrawTop * 16), offset = Vector2.Zero;
        for (int y = DrawTop; y < DrawTop + DrawHeight; y++)
        for (int x = DrawLeft; x < DrawLeft + DrawWidth; x++)
        {
            Tile tile = GameMain.tile[x, y];
            if (!tile.HasTile) continue;
            if (forceTint && (x + y) % 4 == 0)
            {
                tintedX.SetValue(null, x); tintedY.SetValue(null, y);
                untintedLight.SetValue(null, untinted[(x / 4 + y) % 3]);
            }
            drawSingleTile(renderer, drawInfo, true, 0, screen, offset, x, y);
            TileLoader.PostDraw(x, y, tile.TileType, batch);
        }
    }

    private static void LightPass()
    {
        for (int y = LightTop; y < LightTop + LightHeight; y++)
        for (int x = LightLeft; x < LightLeft + LightWidth; x++)
        {
            getTileLight(scanner, x, y, out Vector3 light);
            if (hashing) { Mix(light.X); Mix(light.Y); Mix(light.Z); }
        }
    }

    private static (double Draw, double Light, ulong DrawHash, ulong LightHash, long Sprites) Measure()
    {
        // A new game tick refreshes the Water Ball candidate cache.
        FieldInfo tick = typeof(GameMain).GetField("_gameUpdateCount", All);
        tick.SetValue(null, (uint)tick.GetValue(null) + 1);
        hashing = true;
        hash = 14695981039346656037UL; sprites = 0; DrawPass();
        ulong drawHash = hash; long count = sprites;
        hash = 14695981039346656037UL; LightPass();
        ulong lightHash = hash;
        hashing = false;
        return (Fastest(DrawPass), Fastest(LightPass), drawHash, lightHash, count);
    }

    // Best of many short samples: other processes only ever add time.
    private static double Fastest(Action pass)
    {
        for (int i = 0; i < 30; i++) pass();
        double best = double.MaxValue;
        var watch = new Stopwatch();
        for (int s = 0; s < 61; s++)
        {
            watch.Restart();
            for (int i = 0; i < 5; i++) pass();
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds / 5);
        }
        return best;
    }

    private static (double Draw, double Light) baseline;

    private static void Report(string name, (double Draw, double Light, ulong DrawHash, ulong LightHash, long Sprites) result)
    {
        if (name == "vanilla") baseline = (result.Draw, result.Light);
        Console.WriteLine($"{name}: draw pass {result.Draw:F3} ms (+{result.Draw - baseline.Draw:F3}), "
            + $"light scan {result.Light:F3} ms (+{result.Light - baseline.Light:F3}), "
            + $"sprites={result.Sprites}, draw fingerprint={result.DrawHash:X16}, light fingerprint={result.LightHash:X16}");
    }
}
