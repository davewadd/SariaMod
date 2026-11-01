using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using SariaMod.Dusts;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using Terraria.ID;
using Terraria.Audio;
using ReLogic.Utilities;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static partial class LocatorPelletScalingTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const string Install = "C:/Program Files (x86)/Steam/steamapps/common/tModLoader";
    private const string Output = "Performance/Temporary/Reports/PsychicPelletScaling";
    private static readonly List<(int X, int Y, float R, float G, float B)> lights = new();
    private static readonly FieldInfo tickField = typeof(GameMain).GetField("_gameUpdateCount", All);
    private static Type shapeType;
    private static ModDust shapeDust;
    private static Action clearShapes, refresh;
    private static uint tick;
    private static int checks;
    private static Func<Vector2, Vector2, float, float, int, bool, Dust> spawnBolt;
    private static Func<Vector2, Vector2, float, float, Color, Dust> spawnTriangle;
    private static Func<Dust, int> captureShapePoints;
    private static Func<LocatorPellet, bool> drawFlight;
    private static Action<GameMain> drawNativeDust;
    private static GameMain nativeMain;
    private delegate SlotId RecordSound(in SoundStyle style, Vector2? position);
    private static readonly Action<Projectile> drawTrail = (Action<Projectile>)typeof(LocatorTrailRenderer)
        .GetMethod("Draw", All).CreateDelegate(typeof(Action<Projectile>));

    public static int Main()
    {
        string native = Path.Combine(Install, "Libraries/Native/Windows");
        Environment.SetEnvironmentVariable("PATH", native + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
        Environment.SetEnvironmentVariable("FNA3D_FORCE_DRIVER", "D3D11");
        Environment.SetEnvironmentVariable("SDL_AUDIODRIVER", "dummy");
        string[] libraries = Directory.GetFiles(Path.Combine(Install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(Install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(native); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + message);
        checks++;
    }

    private static Asset<Texture2D> Asset(Texture2D texture)
    {
        var result = (Asset<Texture2D>)Activator.CreateInstance(typeof(Asset<Texture2D>), All, null, new object[] { "scaling-fixture" }, null);
        foreach (FieldInfo field in typeof(Asset<Texture2D>).GetFields(All).Where(f => !f.IsStatic))
        {
            if (field.FieldType == typeof(Texture2D)) field.SetValue(result, texture);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(result, Enum.Parse(field.FieldType, "Loaded"));
        }
        return result;
    }

    private static void Register<T>(T instance) => ContentInstance.Register(instance);

    private static void RegisterDust(ModDust dust)
    {
        int type = (int)typeof(DustLoader).GetMethod("ReserveDustID", All).Invoke(null, null);
        typeof(ModDust).GetProperty("Type", All).SetValue(dust, type);
        ((IList<ModDust>)typeof(DustLoader).GetField("dusts", All).GetValue(null)).Add(dust);
        ContentInstance.Register(dust);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string native)
    {
        if (Environment.GetEnvironmentVariable("SARIA_PELLET_DEFAULTS_OPT") == "1")
            typeof(LocatorPellet).Assembly.GetType("SariaMod.Items.Strange.LocatorPelletDefaults", true)
                .GetMethod("TryInstall", All).Invoke(null, null);
        if (Environment.GetEnvironmentVariable("SARIA_DISPATCH_IDENTITY_CONTROL") == "1") InstallVanillaIdentityControl();
        if (Environment.GetEnvironmentVariable("SARIA_VANILLA_DISPATCH_OPT") == "1") InstallVanillaDispatchExperiment();
        if (Environment.GetEnvironmentVariable("SARIA_COMBAT_COLLISION_OPT") == "1"
            && Environment.GetEnvironmentVariable("SARIA_PELLET_COMBAT_TEST") != "1")
            typeof(LocatorPellet).Assembly.GetType("SariaMod.Items.Strange.LocatorPelletCollision", true)
                .GetMethod("TryInstall", All).Invoke(null, null);
        Directory.CreateDirectory(Output);
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetFullPath(Output));
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetFullPath(Output));
        NativeLibrary.SetDllImportResolver(typeof(Game).Assembly, (name, assembly, search) =>
        {
            string path = Path.Combine(native, Path.GetFileNameWithoutExtension(name) + ".dll");
            return File.Exists(path) ? NativeLibrary.Load(path) : IntPtr.Zero;
        });
        using var game = new Game();
        using var manager = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = 800, PreferredBackBufferHeight = 500 };
        ((IGraphicsDeviceManager)manager).CreateDevice();
        var device = manager.GraphicsDevice;
        using var batch = new SpriteBatch(device);
        using var target = new RenderTarget2D(device, 800, 500);
        using var content = new Microsoft.Xna.Framework.Content.ContentManager(game.Services,
            "C:/Program Files (x86)/Steam/steamapps/common/Terraria/Content");
        TextureAssets.Dust = Asset(content.Load<Texture2D>("Images/Dust"));
        TextureAssets.MagicPixel = Asset(content.Load<Texture2D>("Images/MagicPixel"));
        using var pixelEffect = new BasicEffect(device);
        GameMain.PixelShaderRef = new Ref<Effect>(pixelEffect);
        nativeMain = (GameMain)FormatterServices.GetUninitializedObject(typeof(GameMain));
        drawNativeDust = (Action<GameMain>)typeof(GameMain).GetMethod("DrawDust", All).CreateDelegate(typeof(Action<GameMain>));
        GameMain.spriteBatch = batch;
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(device) { Zoom = Vector2.One };
        GameMain.player = Enumerable.Range(0, GameMain.maxPlayers + 1).Select(_ => new Player()).ToArray();
        GameMain.npc = Enumerable.Range(0, GameMain.maxNPCs + 1).Select(_ => new NPC()).ToArray();
        GameMain.projectile = Enumerable.Range(0, GameMain.maxProjectiles + 1).Select(_ => new Projectile()).ToArray();
        GameMain.myPlayer = 0;
        GameMain.maxDustToDraw = GameMain.maxDust;
        GameMain.screenWidth = 800; GameMain.screenHeight = 500;
        GameMain.screenPosition = new Vector2(1000, 1000);
        GameMain.gameMenu = GameMain.gamePaused = GameMain.dedServ = false;
        GameMain.netMode = 0;
        Lighting.Initialize();
        shapeType = typeof(LocatorPellet).Assembly.GetType("SariaMod.Dusts.LocatorLightShapeDust");
        if (shapeType != null)
        {
            shapeDust = (ModDust)Activator.CreateInstance(shapeType);
            RegisterDust(shapeDust);
            typeof(ModDust).GetProperty("Texture2D", All).SetValue(shapeDust, TextureAssets.Dust);
            shapeDust.Load();
            clearShapes = (Action)shapeType.GetMethod("Clear", All).CreateDelegate(typeof(Action));
            spawnBolt = (Func<Vector2, Vector2, float, float, int, bool, Dust>)shapeType.GetMethod("SpawnLightning", All)
                .CreateDelegate(typeof(Func<Vector2, Vector2, float, float, int, bool, Dust>));
            spawnTriangle = (Func<Vector2, Vector2, float, float, Color, Dust>)shapeType.GetMethod("SpawnTriangle", All)
                .CreateDelegate(typeof(Func<Vector2, Vector2, float, float, Color, Dust>));
            MethodInfo pointCounter = shapeType.GetMethod("CapturePointCount", All);
            if (pointCounter != null) captureShapePoints = (Func<Dust, int>)pointCounter.CreateDelegate(typeof(Func<Dust, int>));
        }
        var shimmer = new PsychicShimmerDust(); RegisterDust(shimmer);
        using var shimmerStream = File.OpenRead("Dusts/PsychicShimmerDust.png");
        using var shimmerTexture = Texture2D.FromStream(device, shimmerStream);
        typeof(ModDust).GetProperty("Texture2D", All).SetValue(shimmer, Asset(shimmerTexture));
        var field = new PsychicFieldProjectile();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(field, new Projectile { type = ProjectileID.Count + 11 });
        Register(field);
        var pellet = new LocatorPellet();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(pellet, new Projectile { type = ProjectileID.Count + 10 }); Register(pellet);
        Type limiter = typeof(LocatorPellet).Assembly.GetType("SariaMod.VisualDustLimiter");
        refresh = (Action)limiter.GetMethod("RefreshCapacityCount", All).CreateDelegate(typeof(Action));
        MethodInfo flightMethod = typeof(LocatorTrailRenderer).GetMethod("TryDrawFlightPellet", All);
        if (flightMethod != null)
        {
            var parameter = Expression.Parameter(typeof(LocatorPellet));
            drawFlight = Expression.Lambda<Func<LocatorPellet, bool>>(Expression.Call(flightMethod, parameter,
                Expression.Field(parameter, typeof(LocatorPellet).GetField("tailVisuals", All))), parameter).Compile();
            new LocatorTrailRenderer().Load();
        }
        MethodInfo light = typeof(Lighting).GetMethod("AddLight", All, null,
            new[] { typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) }, null);
        Action<int, int, float, float, float> recordLight = (x, y, r, g, b) => lights.Add((x, y, r, g, b));
        MethodInfo vectorLight = typeof(Lighting).GetMethod("AddLight", All, null, new[] { typeof(Vector2), typeof(Vector3) }, null);
        Action<Vector2, Vector3> ignoreLight = (_, _) => { };
        HookEndpointManager.Add(light, recordLight);
        HookEndpointManager.Add(vectorLight, ignoreLight);
        MethodInfo drawTimer = typeof(TimeLogger).GetMethod("DetailedDrawTime", All);
        Action<int> skipDrawTimer = _ => { };
        HookEndpointManager.Add(drawTimer, skipDrawTimer);
        try
        {
            if (Environment.GetEnvironmentVariable("SARIA_PELLET_SPAWN_TEST") == "1")
            {
                CheckNativePelletSpawning();
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_PELLET_COMBAT_TEST") == "1")
            {
                CheckNativePelletCombat();
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_VANILLA_DISPATCH_TEST") == "1")
            {
                BenchmarkVanillaDispatch();
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_PELLET_ALLOCATION_TEST") == "1")
            {
                CheckPelletAllocations();
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_PELLET_SOUND_TEST") == "1")
            {
                CheckPelletStartupSound(content);
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_FIELD_BENCHMARK_ONLY") == "1")
            {
                BenchmarkFieldSearch();
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_SCALING_PACKAGE_ONLY") == "1")
            {
                CheckPackage(Environment.GetEnvironmentVariable("SARIA_SCALING_PACKAGE"));
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_SCALING_BENCHMARK") == "999")
            {
                BenchmarkPellets(device, batch, target);
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_ALCHEMIST_ALPHA_TEST") == "1")
            {
                CheckAlchemistAlpha(device, batch, target);
                return;
            }
            string guidedTracePath = Environment.GetEnvironmentVariable("SARIA_GUIDED_TRACE");
            if (!string.IsNullOrEmpty(guidedTracePath))
            {
                WriteGuidedDustTrace(device, target, guidedTracePath);
                return;
            }
            if (shapeType != null)
            {
                if (shapeType.GetMethod("BeginTriangleGuidance", All) != null) CheckGuidanceOwnership();
                CheckShapes(device, batch, target);
                CheckShapeLifecycle();
                CheckNativeDustPass(device, target);
                Console.WriteLine($"PASS: {checks} composite point, light, pixel, random, lifecycle and dust-slot checks.");
            }
            if (Environment.GetEnvironmentVariable("SARIA_SHAPE_REGRESSION_ONLY") == "1") return;
            if (drawFlight != null)
            {
                LocatorTrailPerformanceTests.Run();
                CheckFlightBatch(device, batch, target);
                CheckHeadCallbackBatch(device, batch, target);
            }
            CheckOrdinaryMovement();
            CheckPelletDensity();
            CheckPelletFieldHookOrdering();
            BenchmarkPellets(device, batch, target);
            string packagePath = Environment.GetEnvironmentVariable("SARIA_SCALING_PACKAGE");
            if (!string.IsNullOrEmpty(packagePath)) CheckPackage(packagePath);
        }
        finally
        {
            HookEndpointManager.Remove(light, recordLight);
            HookEndpointManager.Remove(vectorLight, ignoreLight);
            HookEndpointManager.Remove(drawTimer, skipDrawTimer);
            clearShapes?.Invoke();
            shapeDust?.Unload();
            typeof(LocatorTrailRenderer).GetMethod("UnloadFlightBatch", All)?.Invoke(null, null);
        }
    }

    private static Dust[] NewPool() => Enumerable.Range(0, GameMain.maxDust + 1)
        .Select(i => new Dust { dustIndex = i }).ToArray();

    private static void Reset(int seed = 517)
    {
        clearShapes?.Invoke();
        GameMain.dust = NewPool();
        GameMain.rand = new UnifiedRandom(seed);
        Dust.dCount = 0;
        tickField.SetValue(null, ++tick);
        refresh();
    }

    private static Dust[] NativeBolt(Vector2 start, Vector2 velocity, float direction, float size, int segments, bool precise)
    {
        var result = new List<Dust>();
        Vector2 current = start;
        for (int segment = 0; segment < segments; segment++)
        {
            float angle = direction + GameMain.rand.NextFloat(-.8f, .8f);
            Vector2 next = current + (precise ? new Vector2((float)Math.Cos(angle) * size, (float)Math.Sin(angle) * size)
                : new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * size);
            for (int point = 0; point <= 3; point++)
            {
                float progress = point / 3f;
                Color color = Color.Lerp(Color.DarkViolet, Color.MediumPurple, progress);
                Dust dust = Dust.NewDustPerfect(Vector2.Lerp(current, next, progress), 267, velocity, 0, color,
                    GameMain.rand.NextFloat(1f, 1.6f));
                dust.noGravity = true; dust.fadeIn = 1.5f;
                dust.color = color * (1f - segment / (float)segments);
                if (dust.active && dust.dustIndex < GameMain.maxDust) result.Add(dust);
            }
            current = next;
        }
        return result.ToArray();
    }

    private static Dust[] NativeTriangle(Vector2 center, Vector2 velocity, float rotation, float size, Color color)
    {
        var result = new List<Dust>();
        Vector2 a = new Vector2(size, 0).RotatedBy(rotation);
        Vector2 b = new Vector2(size, 0).RotatedBy(rotation + MathHelper.TwoPi / 3f);
        Vector2 c = new Vector2(size, 0).RotatedBy(rotation + MathHelper.TwoPi * 2f / 3f);
        void Add(Vector2 position)
        {
            Dust dust = Dust.NewDustPerfect(position, 267, velocity, 0, color, .8f);
            dust.noGravity = true; dust.fadeIn = 1f;
            if (dust.active && dust.dustIndex < GameMain.maxDust) result.Add(dust);
        }
        for (int edge = 0; edge < 3; edge++)
        {
            float t = edge / 3f;
            Add(center + Vector2.Lerp(a, b, t)); Add(center + Vector2.Lerp(b, c, t)); Add(center + Vector2.Lerp(c, a, t));
        }
        return result.ToArray();
    }

    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);

    private static Dictionary<(int X, int Y), Vector3> MergedLights()
    {
        var merged = new Dictionary<(int X, int Y), Vector3>();
        foreach (var light in lights)
        {
            var color = new Vector3(light.R, light.G, light.B);
            merged[(light.X, light.Y)] = merged.TryGetValue((light.X, light.Y), out Vector3 old) ? Vector3.Max(old, color) : color;
        }
        return merged;
    }

    private static void CheckShapes(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        var flush = typeof(LocatorPellet).Assembly.GetType("SariaMod.Items.Strange.LocatorPelletLights", true)
            .GetMethod("Flush", All);
        Action flushPelletLights = () => flush.Invoke(null, new object[] { null });
        foreach (bool precise in new[] { false, true })
        foreach (int segments in Enumerable.Range(1, 7))
        foreach (int seed in new[] { 17, 517, 7919 })
            Compare(false, segments, precise, seed, Color.White);
        foreach (Color color in new[] { Color.LimeGreen, Color.Cyan, new Color(200, 100, 255) })
            Compare(true, 0, false, 517, color);

        void Compare(bool triangle, int segments, bool precise, int seed, Color tint)
        {
            Vector2 start = new(1390.25f, 1230.5f), velocity = new(1.25f, -.4f);
            Reset(seed);
            Dust[] reference = triangle ? NativeTriangle(start, velocity, .73f, 3.2f, tint)
                : NativeBolt(start, velocity, -.3f, precise ? 7.3f : 13.7f, segments, precise);
            Dust[] referencePool = GameMain.dust;
            int nextRandom = GameMain.rand.Next();
            Reset(seed);
            Dust owner = triangle ? spawnTriangle(start, velocity, .73f, 3.2f, tint)
                : spawnBolt(start, velocity, -.3f, precise ? 7.3f : 13.7f, segments, precise);
            Dust[] compositePool = GameMain.dust;
            Check(owner != null && compositePool.Count(d => d.active) == 1, "one actual dust slot per whole shape");
            Check(GameMain.rand.Next() == nextRandom, "unsaturated spawn retains every native random call");
            object shape = owner.customData;
            Check(Field<int>(shape, "Count") == reference.Length, "shape retains all visible native points");
            for (int age = 0; age <= 100; age++)
            {
                if (captureShapePoints != null)
                    Check(captureShapePoints(owner) == reference.Count(d => d.active), "PERF reports actual live points throughout the whole shape lifetime");
                Array points = Field<Array>(shape, "Points");
                for (int i = 0; i < reference.Length; i++)
                {
                    Dust expected = reference[i]; object actual = points.GetValue(i);
                    Check(expected.active == Field<bool>(actual, "Active"), $"point lifetime at age {age}, point {i}");
                    if (!expected.active) continue;
                    Check(expected.position == Field<Vector2>(actual, "Position"), $"point position at age {age}, point {i}");
                    Check(expected.frame == Field<Rectangle>(actual, "Frame") && expected.color == Field<Color>(actual, "Color"),
                        "native frame and color remain independent");
                    Check(expected.scale == Field<float>(actual, "Scale") && expected.fadeIn == Field<float>(actual, "FadeIn"),
                        $"native independent scale/fade at age {age}, point {i}");
                    Check(expected.rotation == Field<float>(shape, "Rotation") && expected.velocity == Field<Vector2>(shape, "Velocity"),
                        $"native rotation and velocity at age {age}, point {i}");
                }
                if (seed == 517 && (triangle || segments == 7) && age % 10 == 0)
                {
                    Color[] before = Render(false, reference, owner);
                    Color[] after = Render(true, reference, owner);
                    Check(before.SequenceEqual(after), $"native GPU pixels match at age {age}, triangle={triangle}, precise={precise}");
                }
                if (!owner.active) { Check(reference.All(d => !d.active), "owner lives until its final point expires"); break; }
                GameMain.dust = referencePool; Dust.dCount = 0; lights.Clear(); Dust.UpdateDust();
                var expectedLights = MergedLights();
                GameMain.dust = compositePool; Dust.dCount = 0; lights.Clear(); Dust.UpdateDust(); flushPelletLights();
                var actualLights = MergedLights();
                // Shape lights are merged per tile by maximum before reaching the
                // lighting engine (Items/Strange/LocatorPelletLights.cs), which
                // merges per tile by maximum itself, so the per-tile result must match.
                Check(expectedLights.Count == actualLights.Count && expectedLights.All(pair =>
                    actualLights.TryGetValue(pair.Key, out Vector3 value) && value == pair.Value),
                    $"all native point light contributions match per tile at age {age}");
            }
        }

        Color[] Render(bool composite, Dust[] reference, Dust owner)
        {
            device.SetRenderTarget(target); device.Clear(new Color(18, 23, 34));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
            if (composite)
            {
                shapeType.GetField("drawingDust", All).SetValue(null, true);
                try { if (owner.active) shapeDust.GetAlpha(owner, Color.White); }
                finally { shapeType.GetField("drawingDust", All).SetValue(null, false); }
            }
            else foreach (Dust dust in reference.Where(d => d.active))
            {
                Color color = dust.GetAlpha(Color.White);
                batch.Draw(TextureAssets.Dust.Value, dust.position - GameMain.screenPosition, dust.frame, color,
                    dust.rotation, new Vector2(4), dust.scale, SpriteEffects.None, 0);
                color = dust.GetColor(color);
                if (color.PackedValue != 0)
                    batch.Draw(TextureAssets.Dust.Value, dust.position - GameMain.screenPosition, dust.frame, color,
                        dust.rotation, new Vector2(4), dust.scale, SpriteEffects.None, 0);
            }
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[800 * 500]; target.GetData(pixels); return pixels;
        }
    }

    private static void CheckShapeLifecycle()
    {
        Reset();
        Dust owner = spawnBolt(new Vector2(1400, 1200), new Vector2(2, -1), 0, 9, 7, false);
        Check(shapeDust.GetAlpha(owner, Color.White) == Color.Transparent, "GetAlpha outside the dust pass never draws");
        object previous = owner.customData;
        owner.active = false;
        refresh();
        Dust reused = spawnBolt(new Vector2(1400, 1200), Vector2.Zero, 0, 9, 4, false);
        Check(ReferenceEquals(owner, reused) && Field<int>(reused.customData, "Count") == 16,
            "native slot reuse fully resets point state");
        reused.customData = new object();
        clearShapes();
        Check(reused.active, "world cleanup preserves a slot taken over by another effect");
        Reset();
        GameMain.dedServ = true;
        Check(spawnBolt(new Vector2(1400, 1200), Vector2.Zero, 0, 9, 7, false) == null
            && GameMain.dust.All(d => !d.active), "dedicated server allocates no shape dust");
        GameMain.dedServ = false;
        Reset();
        for (int i = 0; i < GameMain.maxDust / 2 - 1; i++) GameMain.dust[i].active = true;
        refresh();
        owner = spawnBolt(new Vector2(1400, 1200), Vector2.Zero, 0, 9, 7, false);
        Check(owner != null && Field<int>(owner.customData, "Count") == 28, "one remaining reserved slot admits one complete bolt");
        Check(spawnBolt(new Vector2(1400, 1200), Vector2.Zero, 0, 9, 7, false) == null,
            "the next bolt respects the shared half-pool cap");
    }

    private static double Measure(Action action, int iterations)
    {
        for (int i = 0; i < 10; i++) action();
        var timings = new double[5];
        for (int pass = 0; pass < timings.Length; pass++)
        {
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < iterations; i++) action();
            watch.Stop(); timings[pass] = watch.Elapsed.TotalMilliseconds / iterations;
        }
        Array.Sort(timings); return timings[2];
    }

    private static void CheckNativeDustPass(GraphicsDevice device, RenderTarget2D target)
    {
        Vector2 center = new(1380, 1220);
        foreach (Vector2 cameraShift in new[] { Vector2.Zero, new Vector2(1390, 0), new Vector2(-1450, 0), new Vector2(0, 1600) })
        {
            GameMain.screenPosition = new Vector2(1000, 1000);
            Reset(7919);
            NativeBolt(center, new Vector2(2, -.5f), 0, 17, 7, false);
            Dust[] referencePool = GameMain.dust;
            Reset(7919);
            Dust owner = spawnBolt(center, new Vector2(2, -.5f), 0, 17, 7, false);
            Dust[] compositePool = GameMain.dust;
            GameMain.screenPosition += cameraShift;
            Color[] Render(Dust[] pool)
            {
                GameMain.dust = pool;
                device.SetRenderTarget(target); device.Clear(new Color(18, 23, 34));
                drawNativeDust(nativeMain);
                device.SetRenderTarget(null);
                var pixels = new Color[800 * 500]; target.GetData(pixels); return pixels;
            }
            Color[] reference = Render(referencePool), composite = Render(compositePool);
            Check(reference.SequenceEqual(composite), "actual Main.DrawDust retains native pixels after a camera change " + cameraShift);
            int live = referencePool.Count(d => d.active);
            int shapeLive = Field<Array>(owner.customData, "Points").Cast<object>()
                .Take(Field<int>(owner.customData, "Count")).Count(p => Field<bool>(p, "Active"));
            Check(live == shapeLive || live == 0 && !owner.active, "actual native pass clips individual shape points");
        }
        GameMain.screenPosition = new Vector2(1000, 1000);
        Console.WriteLine("PASS: actual native dust draw, custom texture routing, hook guard and camera clipping.");
    }

    private static LocatorPellet NewPellet(int index, Vector2 center)
    {
        var mod = new LocatorPellet();
        var p = new Projectile { active = true, whoAmI = index, owner = 0, identity = index,
            type = ProjectileID.Count + 10, oldPos = new Vector2[30] };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, p);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, mod);
        mod.SetDefaults(); p.active = true; p.timeLeft = 300; p.scale = .5f;
        p.Center = center;
        p.velocity = new Vector2(15 + index % 23, -2 + index % 5);
        for (int h = 0; h < p.oldPos.Length; h++)
            p.oldPos[h] = p.position - new Vector2((h + 1) * (2f + index % 13), MathF.Sin(h * .2f) * 8);
        var visuals = typeof(LocatorPellet).GetField("tailVisuals", All).GetValue(mod);
        visuals.GetType().GetField("DrawRings", All).SetValue(visuals, false);
        visuals.GetType().GetField("age", All).SetValue(visuals, 20);
        return mod;
    }

    private static void CheckFlightBatch(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        Reset(); GameMain.screenPosition = Vector2.Zero;
        var pellets = Enumerable.Range(0, 45).Select(i => NewPellet(i,
            new Vector2(390 + i % 5 * 2.7f, 220 + i / 5 * 1.3f))).ToArray();
        var heads = pellets.Select(p => (Action)typeof(LocatorPellet).GetMethod("DrawHexagonHeadWithSparks", All)
            .CreateDelegate(typeof(Action), p)).ToArray();
        var applyAlpha = (Func<Projectile, Color, Color>)typeof(LocatorTrailRenderer).GetMethod("ApplyAlpha", All)
            .CreateDelegate(typeof(Func<Projectile, Color, Color>));
        foreach (int opacity in new[] { 0, 1, 63, 127, 254, 255 })
        foreach (Color color in new[] { Color.White, Color.DeepPink, Color.HotPink, Color.MediumPurple * .7f,
            new Color(0, 128, 255, 0), new Color(255, 255, 128, 178) })
        {
            pellets[0].Projectile.alpha = opacity;
            Check(applyAlpha(pellets[0].Projectile, color) == pellets[0].Projectile.GetAlpha(color),
                "head alpha arithmetic matches the native projectile color path");
        }
        Color[] Render(bool combined, int interference)
        {
            device.SetRenderTarget(target); device.Clear(new Color(18, 23, 34));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
            batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(385, 212, 19, 35), Color.CornflowerBlue);
            for (int i = 0; i < pellets.Length; i++)
            {
                if (combined) Check(drawFlight(pellets[i]), "flight batching is available in the native deferred batch");
                else { drawTrail(pellets[i].Projectile); heads[i](); }
                if (interference != 0 && i % 3 == 0)
                    batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(389, 216, 9, 30), new Color(130, 50, 210, 180));
                if (interference == 2 && i % 7 == 0)
                {
                    batch.End();
                    batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                        DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
                }
            }
            batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(410, 210, 6, 35), Color.Goldenrod);
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[800 * 500]; target.GetData(pixels); return pixels;
        }
        foreach (float zoom in new[] { 1f, 1.5f, .85f, 1f })
        foreach (int alpha in new[] { 0, 127, 254 })
        foreach (int interference in new[] { 0, 1, 2 })
        {
            GameMain.GameViewMatrix.Zoom = new Vector2(zoom);
            foreach (var pellet in pellets) pellet.Projectile.alpha = alpha;
            Color[] expected = Render(false, interference), actual = Render(true, interference);
            int changed = expected.Zip(actual, (a, b) => a != b ? 1 : 0).Sum();
            Console.WriteLine($"Flight batch pixel comparison: zoom={zoom}, alpha={alpha}, interference={interference}, changed={changed}");
            Check(changed == 0, "batch retains every original tail/head/intervening-sprite pixel");
        }
        pellets = Enumerable.Range(0, 999).Select(i => NewPellet(i, new Vector2(400, 250))).ToArray();
        heads = pellets.Select(p => (Action)typeof(LocatorPellet).GetMethod("DrawHexagonHeadWithSparks", All)
            .CreateDelegate(typeof(Action), p)).ToArray();
        foreach (var scene in new[] { (Zoom: 1f, Alpha: 0, Interference: 0), (Zoom: 1.5f, Alpha: 127, Interference: 1),
            (Zoom: .85f, Alpha: 254, Interference: 2) })
        {
            GameMain.GameViewMatrix.Zoom = new Vector2(scene.Zoom);
            foreach (var pellet in pellets) pellet.Projectile.alpha = scene.Alpha;
            Check(Render(false, scene.Interference).SequenceEqual(Render(true, scene.Interference)),
                "999 visible heads/tails preserve pixels through repeated unsigned-index batch overflows, zoom and intervening sprites");
        }
        GameMain.GameViewMatrix.Zoom = Vector2.One;
        Console.WriteLine("PASS: flight batch native GPU parity, overlapping heads/tails, alpha, zoom, intervening sprites and batch boundaries.");
    }

    private static void BenchmarkPellets(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        var scenarios = Environment.GetEnvironmentVariable("SARIA_SCALING_BENCHMARK") == "999"
            ? new[] { (Count: 999, SameOrigin: true), (Count: 999, SameOrigin: false) }
            : new[] { (Count: 63, SameOrigin: false), (Count: 100, SameOrigin: true),
                (Count: 100, SameOrigin: false), (Count: 300, SameOrigin: false), (Count: 500, SameOrigin: false) };
        foreach (var scenario in scenarios)
        {
            int count = scenario.Count;
            Reset();
            GameMain.screenPosition = Vector2.Zero;
            var pellets = new LocatorPellet[count];
            for (int i = 0; i < GameMain.maxProjectiles; i++) GameMain.projectile[i].active = false;
            for (int i = 0; i < count; i++)
            {
                Vector2 center = scenario.SameOrigin ? new Vector2(400, 250)
                    : count == 999 ? new Vector2(180 + i % 40 * 12, 90 + i / 40 * 12)
                    : new Vector2(180 + i % 20 * 23, 120 + i / 20 * 9);
                var mod = NewPellet(i, center);
                var p = mod.Projectile;
                GameMain.projectile[i] = p; pellets[i] = mod;
            }
            var heads = pellets.Select(p => (Action)typeof(LocatorPellet).GetMethod("DrawHexagonHeadWithSparks", All)
                .CreateDelegate(typeof(Action), p)).ToArray();
            void Draw(bool combined, bool includeDust = false)
            {
                device.SetRenderTarget(target); device.Clear(Color.Black);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
                for (int i = 0; i < pellets.Length; i++)
                    if (!combined || drawFlight == null || !drawFlight(pellets[i])) { drawTrail(pellets[i].Projectile); heads[i](); }
                batch.End();
                if (includeDust) drawNativeDust(nativeMain);
                device.SetRenderTarget(null);
            }
            double legacyDrawMs = Measure(() => Draw(false), 10);
            double drawMs = Measure(() => Draw(true), 10);
            void Update()
            {
                tickField.SetValue(null, ++tick);
                foreach (var mod in pellets)
                {
                    mod.Projectile.numUpdates = 1; mod.AI();
                    mod.Projectile.numUpdates = 0; mod.AI();
                }
                lights.Clear(); Dust.UpdateDust();
            }
            double updateMs = Measure(Update, 20);
            int slots = GameMain.dust.Count(d => d.active);
            int shapeCount = GameMain.dust.Count(d => d.active && (d.type == 267 || d.type == shapeDust?.Type));
            int shimmerCount = GameMain.dust.Count(d => d.active && d.type == ModContent.DustType<PsychicShimmerDust>());
            Check(shimmerCount > 0, "inclusive benchmark retains mature loose shimmers");
            int visiblePoints = GameMain.dust.Where(d => d.active && (d.type == 267 || d.type == shapeDust?.Type)).Sum(d => d.type == 267 ? 1
                : Field<Array>(d.customData, "Points").Cast<object>().Take(Field<int>(d.customData, "Count"))
                    .Count(p => Field<bool>(p, "Active")));
            void DrawDust()
            {
                device.SetRenderTarget(target); device.Clear(Color.Black);
                drawNativeDust(nativeMain);
                device.SetRenderTarget(null);
            }
            double dustDrawMs = Measure(DrawDust, 10);
            double allDrawMs = Measure(() => Draw(true, true), 10);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++) Draw(true);
            long drawAllocation = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Console.WriteLine($"Fixed-layout pellets={count}, layout={(scenario.SameOrigin ? "same origin" : "spread")}: AI+dust={updateMs:F3} ms, trails+heads={drawMs:F3} ms, legacyTrails+heads={legacyDrawMs:F3} ms, allDustDraw={dustDrawMs:F3} ms, allVisualsDraw={allDrawMs:F3} ms, activeDustSlots={slots}, shapes={shapeCount}, visiblePoints={visiblePoints}, looseShimmers={shimmerCount}, drawAlloc/10={drawAllocation} bytes");
        }
    }

    private static void CheckOrdinaryMovement()
    {
        tick = 100000;
        Reset(7919);
        GameMain.screenPosition = new Vector2(1000, 1000);
        foreach (Projectile p in GameMain.projectile) p.active = false;
        foreach (NPC n in GameMain.npc) n.active = false;
        var pellets = Enumerable.Range(0, 6).Select(i => NewPellet(i, new Vector2(1320 + i * 2, 1220 + i * 3))).ToArray();
        for (int i = 0; i < pellets.Length; i++)
        {
            GameMain.projectile[i] = pellets[i].Projectile;
            pellets[i].Projectile.timeLeft = 600;
        }
        GameMain.projectile[80] = new Projectile { active = true, type = ProjectileID.Count + 11, owner = 0,
            whoAmI = 80, width = 40, height = 40, Center = new Vector2(1340, 1240) };
        GameMain.projectile[81] = new Projectile { active = true, type = ProjectileID.Count + 11, owner = 2,
            whoAmI = 81, width = 40, height = 40, Center = new Vector2(1300, 1240) };
        var foreign = new Projectile { active = true, type = 1, owner = 0, whoAmI = 7, width = 20, height = 20 };
        GameMain.projectile[7] = foreign;
        GameMain.npc[0] = new NPC { type = 1, active = false, whoAmI = 0, width = 30, height = 50,
            life = 1000, lifeMax = 1000, chaseable = true };
        GameMain.npc[1] = new NPC { type = 1, active = false, whoAmI = 1, width = 300, height = 160,
            life = 1000, lifeMax = 1000, chaseable = true };
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        MethodInfo play = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        RecordSound record = (in SoundStyle style, Vector2? position) =>
        {
            writer.Write(style.SoundPath); writer.Write(style.Volume); writer.Write(style.Pitch);
            writer.Write(position?.X ?? 0); writer.Write(position?.Y ?? 0);
            return SlotId.Invalid;
        };
        HookEndpointManager.Add(play, record);
        try
        {
            for (int age = 0; age < 95; age++)
            {
                tickField.SetValue(null, ++tick);
                foreign.position = pellets[0].Projectile.position + new Vector2(age % 3 - 1, 2);
                foreign.owner = age % 5 == 0 ? 1 : 0;
                foreign.active = age % 7 != 0;
                GameMain.npc[0].active = age >= 65 && age < 85;
                GameMain.npc[1].active = age >= 75;
                GameMain.npc[0].Center = new Vector2(1450 + age % 11 * 4, 1210);
                GameMain.npc[1].Center = new Vector2(1500, 1260);
                foreach (var mod in pellets)
                for (int update = 1; update >= 0; update--)
                {
                    Projectile p = mod.Projectile;
                    p.numUpdates = update; mod.AI();
                    writer.Write(p.position.X); writer.Write(p.position.Y);
                    writer.Write(p.velocity.X); writer.Write(p.velocity.Y); writer.Write(p.rotation);
                    writer.Write(p.friendly); writer.Write(p.scale); writer.Write(p.knockBack);
                    writer.Write(p.ai[0]); writer.Write(p.ai[1]); writer.Write(p.timeLeft); mod.SendExtraAI(writer);
                    Array.Copy(p.oldPos, 0, p.oldPos, 1, p.oldPos.Length - 1); p.oldPos[0] = p.position;
                    p.position += p.velocity; p.timeLeft--;
                }
                lights.Clear(); Dust.UpdateDust();
            }
            writer.Write(GameMain.rand.Next()); writer.Flush();
            string hash = Convert.ToHexString(SHA256.HashData(bytes.ToArray()));
            Console.WriteLine("Ordinary pellet movement/sound/network/random SHA256: " + hash);
            // Re-pinned 2026-11-01. The original trace (17DF81E0...1652) held until the
            // 10-29 relaxation in Learning/Performance/PsychicPelletSwarmPieceA/OmegaShenronLedger.md
            // (I12): the per-tick sound budget (4 launch sounds, the trace launches 6 pellets in
            // one tick) and the lighter tail effects both change the sound and random streams.
            // Every commit in git history gives this same trace, so it is the current baseline.
            Check(hash == "B0EBA8177877521940317EE9FE731558B96C050B949155B869A904B85B0DBB13",
                "ordinary movement, sound, networking and random sequence match the current reference trace");
        }
        finally { HookEndpointManager.Remove(play, record); }
    }

    private static void CheckPackage(string path)
    {
        Type type = typeof(GameMain).Assembly.GetType("Terraria.ModLoader.Core.TmodFile", true);
        object package = Activator.CreateInstance(type, All, null, new object[] { path, null, null }, null);
        using var opened = (IDisposable)type.GetMethod("Open", All).Invoke(package, null);
        byte[] compiled = (byte[])type.GetMethod("GetBytes", All, null, new[] { typeof(string) }, null)
            .Invoke(package, new object[] { "SariaMod.dll" });
        byte[] tested = File.ReadAllBytes(typeof(LocatorPellet).Assembly.Location);
        Check(compiled != null && compiled.SequenceEqual(tested), "packaged assembly exactly matches the tested assembly");
        Console.WriteLine("PASS: package contains the exact tested assembly, SHA256=" + Convert.ToHexString(SHA256.HashData(compiled)));
        byte[] packagedShader = (byte[])type.GetMethod("GetBytes", All, null, new[] { typeof(string) }, null)
            .Invoke(package, new object[] { "Effects/PsychicSprites.xnb" });
        byte[] testedShader = File.ReadAllBytes("Effects/PsychicSprites.xnb");
        Check(packagedShader != null && packagedShader.SequenceEqual(testedShader), "packaged Psychic shader exactly matches the rendered shader");
        Console.WriteLine("PASS: package contains the exact rendered Psychic shader, SHA256=" + Convert.ToHexString(SHA256.HashData(packagedShader)));
    }
}
