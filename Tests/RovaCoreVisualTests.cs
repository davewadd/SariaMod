using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using SariaMod.Dusts;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static class RovaCoreVisualLoader
{
    public static int Main(string[] args)
    {
        string install = @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string native = Path.Combine(install, "Libraries", "Native", "Windows");
        Environment.SetEnvironmentVariable("PATH", native + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
        Environment.SetEnvironmentVariable("FNA3D_FORCE_DRIVER", "D3D11");
        Environment.SetEnvironmentVariable("SDL_AUDIODRIVER", "dummy");
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes") && !path.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(file => Path.GetFileNameWithoutExtension(file) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(native, args.FirstOrDefault()); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string native, string package)
    {
        NativeLibrary.SetDllImportResolver(typeof(Game).Assembly, (name, assembly, search) =>
        {
            string path = Path.Combine(native, Path.GetFileNameWithoutExtension(name) + ".dll");
            return File.Exists(path) ? NativeLibrary.Load(path) : IntPtr.Zero;
        });
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        RovaCoreVisualTests.Run(package);
    }
}

internal static partial class RovaCoreVisualTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Visual = typeof(RovaCenter).Assembly.GetType("SariaMod.Items.Ruby.RovaLavaCoreVisual", true);
    private static readonly Type Animation = typeof(RovaCenter).Assembly.GetType("SariaMod.Items.Ruby.RovaCoreLayerAnimation", true);
    private static int checks;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        checks++;
        Console.WriteLine("PASS: " + message);
    }

    private static void Set(object instance, string name, object value) => instance.GetType().GetField(name, All).SetValue(instance, value);
    private static T Field<T>(object instance, string name) => (T)instance.GetType().GetField(name, All).GetValue(instance);
    private static object Pose(int layer, int tick, bool charging = true, int? age = null, bool initialFormation = true)
        => Animation.GetMethod("GetPose", All).Invoke(null, new object[] { layer, age ?? tick, tick, charging, initialFormation });
    private static float Value(int layer, int tick, string name, bool charging = true)
        => Field<float>(Pose(layer, tick, charging), name);
    private static void Update(Projectile projectile) => Visual.GetMethod("Update", All).Invoke(null, new object[] { projectile });

    private static RovaCenter Center(int identity = 1)
    {
        var center = new RovaCenter();
        var projectile = new Projectile { whoAmI = 0, owner = 0, identity = identity, active = true, width = 86, height = 86 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(center, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, center);
        GameMain.projectile[0] = projectile;
        return center;
    }

    internal static void Run(string package)
    {
        var lightMethod = typeof(Lighting).GetMethod("AddLight", new[] { typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) });
        using var lightingFixture = new MonoMod.RuntimeDetour.Hook(lightMethod, (Action<int, int, float, float, float>)((x, y, r, g, b) => { }));
        Console.WriteLine("Lighting fixture: intercept world-light submission because the harness has no running world lighting engine.");
        GameMain.dedServ = false;
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.rand = new Terraria.Utilities.UnifiedRandom(184);
        CheckPoses();
        CheckChargePhases();
        CheckRibbonMotion();
        CheckOuterRingTransition();
        CheckBeamFade();
        CheckEdges();
        CheckBurst();
        CheckBeamSpriteMotion();
        CheckBeamIntensity();
        CheckImpactPulseGameplay();
        Capture();
        if (package != null) CheckPackage(package);
        Console.WriteLine($"Passed {checks} Rova core visual checks.");
    }

    private static void CheckPoses()
    {
        float previousSpeed = 0f;
        for (int layer = 0; layer < 5; layer++)
        {
            float speed = Value(layer, 301, "Rotation", false) - Value(layer, 300, "Rotation", false);
            Check(speed > previousSpeed && speed < 0.04f, $"layer {layer + 1} has a progressively faster resting spin");
            if (layer >= 3) Check(speed >= 0.029f, $"layer {layer + 1} spins faster than its old 0.018/0.022 rate");
            previousSpeed = speed;
        }
        for (int layer = 0; layer < 4; layer++)
        {
            Check(Value(layer, 0, "Scale") > Value(layer, 150, "Scale") * 4 && Value(layer, 0, "Opacity") < 0.15f,
                $"layer {layer + 1} starts large and faded");
            bool inward = true;
            for (int tick = 1; tick <= 150; tick++)
                inward &= Value(layer, tick, "Scale") / Value(layer, tick, "Scale", false)
                    <= Value(layer, tick - 1, "Scale") / Value(layer, tick - 1, "Scale", false) + 0.00001f
                    && Value(layer, tick, "Opacity") >= Value(layer, tick - 1, "Opacity");
            Check(inward, $"layer {layer + 1} shrinks and fades in underneath its idle pulse");
        }
        bool growth = true, settling = true, continuous = true, decelerates = true;
        float lastSpeed = float.MaxValue;
        for (int tick = 163; tick <= 216; tick++)
        {
            if (tick <= 197)
                growth &= Value(4, tick, "Scale") >= Value(4, tick - 1, "Scale");
            else
                settling &= Value(4, tick, "Scale") <= Value(4, tick - 1, "Scale");
            continuous &= Value(4, tick, "Opacity") == 1f;
            float speed = Value(4, tick, "Rotation") - Value(4, tick - 1, "Rotation");
            if (tick == 163 || speed <= 0f || speed >= 0.25f || speed > lastSpeed + 0.00001f)
                Console.WriteLine($"Star spin diagnostic: tick={tick}, speed={speed}, previous={lastSpeed}");
            continuous &= speed > 0f && speed < 0.25f;
            decelerates &= speed <= lastSpeed + 0.00001f;
            lastSpeed = speed;
        }
        Check(growth && settling && Value(4, 197, "Scale") > 1.119f && Value(4, 197, "Scale") <= 1.12f
            && Value(4, 216, "Scale") == 1f && continuous && decelerates,
            "layer 5 grows 12 percent past its normal size, settles before firing and smoothly slows its forward spin");
        Check(Value(4, 161, "Opacity") == 0 && Value(4, 162, "Scale") == 0, "the star stays hidden until the second charge cue");
        for (int layer = 0; layer < 5; layer++)
            Check(Value(layer, 228, "Scale") == Value(layer, 228, "Scale", false) && Value(layer, 228, "Opacity") == 1f
                && Value(layer, 228, "Rotation") == Value(layer, 228, "Rotation", false),
                $"layer {layer + 1} settles at twice the original size before the beam and does not snap on firing");
        for (int layer = 0; layer < 2; layer++)
        {
            float[] sizes = Enumerable.Range(0, 360).Select(t => Value(layer, t, "Scale", false)).ToArray();
            Check(sizes.Min() >= 0.975f && sizes.Min() < 0.978f && sizes.Max() <= 1.025f && sizes.Max() > 1.022f,
                $"layer {layer + 1} gently grows and shrinks within 2.5 percent of its native size");
        }
        var center = Center();
        Set(center, "StateTimer", 999); Set(center, "BeamFired", true);
        typeof(RovaCenter).GetMethod("BeginChargeSequence", All).Invoke(center, null);
        Check((int)typeof(RovaCenter).GetProperty("CoreVisualChargeTimer", All).GetValue(center) == 0
            && (bool)typeof(RovaCenter).GetProperty("CoreVisualCharging", All).GetValue(center),
            "a repeat charge restarts the entrance from the canonical center state");
        Check((int)typeof(RovaCenter).GetField("ChargeStartupTicks", All).GetRawConstantValue() == 228,
            "the existing beam startup duration is unchanged");
    }

    private static void CheckChargePhases()
    {
        var center = Center();
        bool IsForming(RovaCenter value) => (bool)typeof(RovaCenter).GetProperty("CoreVisualForming", All).GetValue(value);
        Check(IsForming(center), "a newly created Rova forms its body during the initial charge");
        Set(center, "BeamShotSequence", 1); Set(center, "BeamFired", true);
        typeof(RovaCenter).GetMethod("BeginChargeSequence", All).Invoke(center, null);
        Check(!IsForming(center) && (bool)typeof(RovaCenter).GetProperty("CoreVisualCharging", All).GetValue(center),
            "starting the next beam charge does not restart the body's initial formation");
        for (int layer = 0; layer < 3; layer++)
        {
            bool unchanged = true;
            for (int tick = 0; tick <= 228; tick++)
            {
                object charge = Pose(layer, tick, true, 1000 + tick, IsForming(center));
                object idle = Pose(layer, tick, false, 1000 + tick, false);
                unchanged &= Field<float>(charge, "Scale") == Field<float>(idle, "Scale")
                    && Field<float>(charge, "Opacity") == Field<float>(idle, "Opacity")
                    && Field<float>(charge, "Rotation") == Field<float>(idle, "Rotation");
            }
            Check(unchanged, $"layer {layer + 1} keeps its settled size, opacity and uninterrupted spin throughout later beam charges");
        }
        for (int layer = 3; layer < 5; layer++)
        {
            bool sameEntrance = true;
            for (int tick = 0; tick <= 228; tick++)
            {
                object first = Pose(layer, tick, true, 1000 + tick, true);
                object later = Pose(layer, tick, true, 1000 + tick, false);
                sameEntrance &= Field<float>(first, "Scale") == Field<float>(later, "Scale")
                    && Field<float>(first, "Opacity") == Field<float>(later, "Opacity")
                    && Field<float>(first, "Rotation") == Field<float>(later, "Rotation");
            }
            Check(sameEntrance, $"layer {layer + 1} repeats its original individual entrance on every beam charge");
        }
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) center.SendExtraAI(writer);
        stream.Position = 0;
        var observer = Center(2);
        using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true)) observer.ReceiveExtraAI(reader);
        Check(!IsForming(observer), "an observer joining a later charge does not replay initial body formation");
        Console.WriteLine("Charge phase diagnostic: initial body forms once; repeat charge keeps layers 1-3 settled; layers 4-5 retain their entrance curves.");
    }

    private static void CheckBurst()
    {
        var flame = new FlameDust2();
        typeof(ModDust).GetProperty("Type", All).SetValue(flame, 504);
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(FlameDust2)).GetProperty("Instance", All).SetValue(null, flame);
        var dusts = new List<Dust>();
        var dustMethod = typeof(Dust).GetMethod("NewDustPerfect", All);
        Func<Vector2, int, Vector2?, int, Color, float, Dust> emit = (position, type, velocity, alpha, color, scale) =>
        {
            var dust = new Dust { active = true, type = type, position = position, velocity = velocity ?? Vector2.Zero };
            flame.OnSpawn(dust); dusts.Add(dust); return dust;
        };
        var lightMethod = typeof(Lighting).GetMethod("AddLight", new[] { typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) });
        Action<int, int, float, float, float> light = (_, _, _, _, _) => { };
        HookEndpointManager.Add(dustMethod, emit); HookEndpointManager.Add(lightMethod, light);
        try
        {
            var center = Center();
            for (int tick = 0; tick < 162; tick++) { Set(center, "StateTimer", tick); Update(center.Projectile); }
            Check(dusts.Count == 0, "the first phase does not emit the star burst early");
            for (int tick = 162; tick < 230; tick++) { Set(center, "StateTimer", tick); Update(center.Projectile); }
            Check(dusts.Count == 16 && dusts.All(d => d.type == 504 && d.noGravity
                && Vector2.Dot(d.velocity, d.position - center.Projectile.Center) > 0),
                "one burst of existing flame particles flies outward from the star");
            Set(center, "StateTimer", 163); Update(center.Projectile);
            Check(dusts.Count == 16, "a repeated network timer does not duplicate the burst");
            Set(center, "BeamShotSequence", 1); Set(center, "StateTimer", 162); Update(center.Projectile);
            Check(dusts.Count == 32, "the next charge gets its own burst");
            Visual.GetMethod("Remove", All).Invoke(null, new object[] { 0 });
            center = Center(2); Set(center, "StateTimer", 400); Set(center, "BeamFired", true); Update(center.Projectile);
            Check(dusts.Count == 32, "joining after the beam fires does not replay its startup burst");
            GameMain.dedServ = true; Set(center, "BeamFired", false); Set(center, "StateTimer", 162); Update(center.Projectile);
            Check(dusts.Count == 32, "a dedicated server does not spawn presentation particles");
        }
        finally
        {
            HookEndpointManager.Remove(dustMethod, emit); HookEndpointManager.Remove(lightMethod, light);
            GameMain.dedServ = false; Visual.GetMethod("Unload", All).Invoke(null, null);
        }
    }

    private static void CheckBeamFade()
    {
        var beam = new RovaBeam();
        Set(beam, "BeamEnding", true);
        float lastScale = 0f, lastRingAlpha = 1f;
        bool growing = true, fading = true, synchronized = true, bodiesStayVisible = true;
        object ring = null, star = null;
        for (int tick = 0; tick <= 24; tick++)
        {
            Set(beam, "BeamFadeTimer", tick);
            float progress = (float)typeof(RovaBeam).GetProperty("CoreFadeProgress", All).GetValue(beam);
            float alpha = (float)typeof(RovaBeam).GetMethod("GetBeamEndpointAlpha", All).Invoke(beam, null);
            object Fade(int layer) => Animation.GetMethod("ApplyBeamFade", All)
                .Invoke(null, new object[] { layer, Pose(layer, 400, false), progress, alpha, tick / 60f });
            ring = Fade(3); star = Fade(4);
            growing &= Field<float>(star, "Scale") >= lastScale;
            fading &= Field<float>(ring, "Opacity") <= lastRingAlpha;
            synchronized &= Field<float>(star, "Opacity") == alpha;
            lastScale = Field<float>(star, "Scale"); lastRingAlpha = Field<float>(ring, "Opacity");
            for (int layer = 0; layer < 3; layer++)
                bodiesStayVisible &= Field<float>(Fade(layer), "Opacity") == 1f
                    && Field<float>(Fade(layer), "Scale") == Value(layer, 400, "Scale", false);
        }
        Check(growing && lastScale > 1.7f, "layer 5 expands while the beam ends");
        Check(synchronized, "layer 5 uses the beam's exact fade and flicker on every ending tick");
        Check(fading && lastRingAlpha > 0.6f, "layer 4 retains over 60 percent opacity when the beam's 24-tick fade finishes");
        for (int tick = 25; tick <= 60; tick++)
        {
            ring = Animation.GetMethod("ApplyBeamFade", All).Invoke(null,
                new object[] { 3, Pose(3, 400, false), 1f, 0f, tick / 60f });
            fading &= Field<float>(ring, "Opacity") <= lastRingAlpha;
            lastRingAlpha = Field<float>(ring, "Opacity");
        }
        Check(fading && lastRingAlpha == 0f, "layer 4 continues its smooth fade until 60 ticks, with no flicker");
        Check(Field<float>(star, "Opacity") == 0f && bodiesStayVisible, "layer 5 disappears with the beam while layers 1 through 3 remain visible");
        var center = Center();
        Set(center, "BeamFired", true); Set(center, "BeamCooldownTimer", 1);
        Check((bool)typeof(RovaCenter).GetProperty("CoreVisualResting", All).GetValue(center),
            "cooldown carries the remaining ring fade after the beam projectile is gone");
        Set(center, "AwaitingBeamConfirmation", true);
        Check(!(bool)typeof(RovaCenter).GetProperty("CoreVisualResting", All).GetValue(center),
            "waiting for a network beam does not hide the charged core");
        typeof(RovaCenter).GetMethod("BeginChargeSequence", All).Invoke(center, null);
        Check(!(bool)typeof(RovaCenter).GetProperty("CoreVisualResting", All).GetValue(center),
            "a fresh charge releases the cooldown fade");
    }

    private static void CheckEdges()
    {
        var color = new Color(180, 10, 4, 255);
        var pixels = new Color[81];
        for (int y = 1; y < 8; y++)
        for (int x = 1; x < 8; x++) pixels[y * 9 + x] = color;
        Type edges = typeof(RovaCenter).Assembly.GetType("SariaMod.Items.Ruby.RovaCoreLayerEdges", true);
        edges.GetMethod("SoftenEdges", All).Invoke(null, new object[] { pixels, 9, 9 });
        Check(pixels[4 * 9 + 1] == color * 0.65f && pixels[4 * 9 + 2] == color * 0.85f,
            "the two boundary pixels receive a small graded opacity fade");
        Check(pixels[4 * 9 + 3] == color && pixels[4 * 9 + 4] == color && pixels[0] == Color.Transparent,
            "edge softness preserves the solid interior and transparent background");
    }

    private static Asset<T> Asset<T>(T texture) where T : class
    {
        var asset = (Asset<T>)Activator.CreateInstance(typeof(Asset<T>), All, null, new object[] { "rova-layer-fixture" }, null);
        foreach (FieldInfo field in asset.GetType().GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(T)) field.SetValue(asset, texture);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        return asset;
    }

    private static void Capture()
    {
        // CreateDevice leaves the FNA window hidden; do not call Game.Run.
        using var game = new Game();
        using var manager = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = 1800, PreferredBackBufferHeight = 1200 };
        ((IGraphicsDeviceManager)manager).CreateDevice();
        var device = manager.GraphicsDevice;
        using var batch = new SpriteBatch(device);
        GameMain.spriteBatch = batch;
        using var content = new Microsoft.Xna.Framework.Content.ContentManager(game.Services, Directory.GetCurrentDirectory());
        Effect effect = content.Load<Effect>("Effects/RovaCoreWarp");
        typeof(RovaCenter).Assembly.GetType("SariaMod.Items.Ruby.RovaCoreLayerWarp", true)
            .GetField("warpEffect", All).SetValue(null, Asset(effect));
        Effect beamHeat = content.Load<Effect>("Effects/RovaBeamHeatWarp");
        typeof(RovaCenter).Assembly.GetType("SariaMod.Items.Ruby.RovaBeamHeatWarp", true)
            .GetField("warpEffect", All).SetValue(null, Asset(beamHeat));
        using var magicPixel = new Texture2D(device, 1, 1);
        magicPixel.SetData(new[] { Color.White });
        Terraria.GameContent.TextureAssets.MagicPixel = Asset(magicPixel);
        var assets = (Asset<Texture2D>[])Visual.GetField("Layers", All).GetValue(null);
        var textures = new List<Texture2D>();
        for (int layer = 0; layer < assets.Length; layer++)
        {
            using var file = File.OpenRead($"Items/Ruby/RovaLayer{(layer == 5 ? "3.5" : (layer + 1).ToString())}.png");
            var texture = Texture2D.FromStream(device, file);
            textures.Add(texture); assets[layer] = Asset(texture);
        }
        LoadBeamSprites(device, textures);
        CheckRovaAssetPreparation(device, manager);
        CheckRovaRenderPerformance(device, batch, assets[0].Value);
        CaptureMeteorFireballs(device, batch);
        using var target = new RenderTarget2D(device, 1800, 1200, false, SurfaceFormat.Color, DepthFormat.None);
        var center = Center();
        var draw = Visual.GetMethod("Draw", All, null, new[] { typeof(Projectile), typeof(Vector2) }, null);
        var states = (IDictionary)Visual.GetField("States", All).GetValue(null);
        string output = "Performance/Temporary/Reports/RovaLayeredCore";
        Directory.CreateDirectory(output);
        device.SetRenderTarget(target); device.Clear(new Color(24, 28, 35));
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
        int[] times = { 0, 60, 150, 174, 195, 228 };
        for (int i = 0; i < times.Length; i++)
        {
            Set(center, "StateTimer", times[i]);
            Visual.GetMethod("GetState", All).Invoke(null, new object[] { center.Projectile });
            Set(states[0], "Age", times[i]);
            SampleRibbons(states[0], times[i], times[i], true);
            draw.Invoke(null, new object[] { center.Projectile, new Vector2(300 + i % 3 * 600, 300 + i / 3 * 600) });
        }
        batch.End(); device.SetRenderTarget(null);
        var pixels = new Color[1800 * 1200]; target.GetData(pixels);
        Check(pixels.Count(c => c.R > 150 && c.G > 80) > 1500, "the actual core renderer draws the edited sprite textures through FNA");
        using (var png = File.Create(Path.Combine(output, "StartupStagesLarger.png"))) target.SaveAsPng(png, 1800, 1200);
        Console.WriteLine("GPU capture: " + Path.GetFullPath(Path.Combine(output, "StartupStagesLarger.png")) + " (ticks 0,60,150 / 174,195,228; all at in-game size)");
        Set(center, "BeamShotSequence", 1);
        device.SetRenderTarget(target); device.Clear(new Color(24, 28, 35));
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
        for (int i = 0; i < times.Length; i++)
        {
            Set(center, "StateTimer", times[i]); Set(states[0], "Age", 1200 + times[i]);
            SampleRibbons(states[0], 1200 + times[i], times[i], false);
            draw.Invoke(null, new object[] { center.Projectile, new Vector2(300 + i % 3 * 600, 300 + i / 3 * 600) });
        }
        batch.End(); device.SetRenderTarget(null);
        using (var png = File.Create(Path.Combine(output, "RepeatBeamChargeStages.png"))) target.SaveAsPng(png, 1800, 1200);
        Console.WriteLine("GPU capture: " + Path.GetFullPath(Path.Combine(output, "RepeatBeamChargeStages.png")) + " (same charge times after the first beam)");
        using var fadeTarget = new RenderTarget2D(device, 1800, 300, false, SurfaceFormat.Color, DepthFormat.None);
        device.SetRenderTarget(fadeTarget); device.Clear(new Color(24, 28, 35));
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
        var beam = Beam(); Set(beam, "BeamEnding", true);
        Set(center, "BeamFired", true); Set(center, "StateTimer", 400);
        MethodInfo drawWithBeam = Visual.GetMethod("Draw", All, null, new[] { typeof(Projectile), typeof(Vector2), typeof(RovaBeam) }, null);
        int[] fadeTimes = { 0, 8, 22, 24, 42, 60 };
        for (int i = 0; i < fadeTimes.Length; i++)
        {
            Set(beam, "BeamFadeTimer", fadeTimes[i]); Set(states[0], "Age", 400 + fadeTimes[i]);
            Vector2 point = new Vector2(150 + i * 300, 150);
            beam.Projectile.Center = point;
            Set(center, "BeamCooldownTimer", Math.Max(0, fadeTimes[i] - 24));
            drawWithBeam.Invoke(null, new object[] { center.Projectile, point, fadeTimes[i] > 24 ? null : beam });
        }
        batch.End(); device.SetRenderTarget(null);
        using (var png = File.Create(Path.Combine(output, "BeamEndingStages.png"))) fadeTarget.SaveAsPng(png, 1800, 300);
        Check(((Texture2D[])Visual.GetField("SoftenedLayers", All).GetValue(null)).All(t => t != null && !t.IsDisposed),
            "both outer layers use the cached edge softness during actual rendering");
        CheckOuterRingRendering(device, batch, center, assets, states, drawWithBeam);
        CheckEchoAndFlicker(device, batch, center, assets, states, drawWithBeam);
        CheckWarpAndConnector(device, batch, center, assets, states, drawWithBeam);
        CheckRestoredFireRing(device, batch);
        CheckBeamHeadSeam(device, batch);
        CheckBeamSurfaceHead(device, batch);
        CheckBeamUnderlayRendering(device, batch);
        CaptureSpriteBeam(device, batch, center, states, drawWithBeam);
        CheckHeatAndBeamLayers(device, batch, center, assets, states, drawWithBeam);
        Visual.GetMethod("Unload", All).Invoke(null, null);
        foreach (var texture in textures) texture.Dispose();
    }

    private static RovaBeam Beam()
    {
        var beam = new RovaBeam();
        var projectile = new Projectile { active = true, owner = 0, identity = 2 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(beam, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, beam);
        Set(beam, "BeamTravelLength", 90f);
        return beam;
    }

    private static void CheckWarpAndConnector(GraphicsDevice device, SpriteBatch batch, RovaCenter center,
        Asset<Texture2D>[] assets, IDictionary states, MethodInfo drawWithBeam)
    {
        using var target = new RenderTarget2D(device, 256, 256, false, SurfaceFormat.Color, DepthFormat.None);
        Type warp = typeof(RovaCenter).Assembly.GetType("SariaMod.Items.Ruby.RovaCoreLayerWarp", true);
        var softened = (Texture2D[])Visual.GetField("SoftenedLayers", All).GetValue(null);
        object fixedPose = Activator.CreateInstance(Animation.GetNestedType("LayerPose", All), All, null,
            new object[] { 0f, 1f, 1f }, null);
        Color[] WarpFrame(int age)
        {
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            var transform = Matrix.CreateTranslation(3, 4, 0);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, transform);
            warp.GetMethod("Draw", All).Invoke(null,
                new object[] { batch, softened[0], new Vector2(125, 124), fixedPose, age, 0 });
            Check(Field<Matrix>(batch, "transformMatrix") == transform
                && Field<SamplerState>(batch, "samplerState") == SamplerState.PointClamp
                && Field<Effect>(batch, "customEffect") == null,
                "the warp restores the caller's transform, sampling and shader");
            batch.Draw(Terraria.GameContent.TextureAssets.MagicPixel.Value, Vector2.Zero, Color.White);
            batch.End(); device.SetRenderTarget(null);
            var result = new Color[256 * 256]; target.GetData(result);
            Check(result[4 * 256 + 3] == Color.White, "the following sprite retains its original draw position and color");
            return result;
        }
        Color[] first = WarpFrame(0), moved = WarpFrame(40), repeated = WarpFrame(40);
        int changed = first.Zip(moved).Count(pair => pair.First != pair.Second);
        Check(changed > 250 && repeated.SequenceEqual(moved),
            $"the live warp moves edge pixels continuously and deterministically with rotation and scale fixed ({changed} changed pixels)");

        using var ringTexture = new Texture2D(device, 100, 100);
        ringTexture.SetData(Enumerable.Repeat(Color.Red, 100 * 100).ToArray());
        using var starTexture = new Texture2D(device, 64, 64);
        starTexture.SetData(Enumerable.Repeat(Color.Lime, 64 * 64).ToArray());
        var oldRing = assets[3]; var oldStar = assets[4];
        ResetFlames();
        assets[3] = Asset(ringTexture); assets[4] = Asset(starTexture);
        var beam = Beam(); beam.Projectile.Center = new Vector2(128, 128);
        Set(beam, "BeamActiveTimer", 120); Set(beam, "BeamTravelLength", 300f);
        Set(center, "BeamFired", true); Set(center, "BeamCooldownTimer", 0);
        Set(states[0], "BeamFadeStartAge", -1); Set(states[0], "Age", 0);
        Color[] ConnectorFrame()
        {
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            drawWithBeam.Invoke(null, new object[] { center.Projectile, beam.Projectile.Center, beam });
            typeof(RovaBeam).GetMethod("DrawCoreConnectorOverCore", All).Invoke(beam, null);
            batch.End(); device.SetRenderTarget(null);
            var result = new Color[256 * 256]; target.GetData(result); return result;
        }
        var originalBeamSprites = BeamSprites.ToArray();
        using var sourceMarker = new Texture2D(device, 18, 18);
        using var narrowMarker = new Texture2D(device, 18, 18);
        using var wideMarker = new Texture2D(device, 26, 18);
        sourceMarker.SetData(Enumerable.Repeat(Color.Blue, 18 * 18).ToArray());
        narrowMarker.SetData(Enumerable.Repeat(Color.Cyan, 18 * 18).ToArray());
        wideMarker.SetData(Enumerable.Repeat(Color.Magenta, 26 * 18).ToArray());
        BeamSprites[0] = Asset(sourceMarker); BeamSprites[1] = Asset(narrowMarker); BeamSprites[2] = Asset(wideMarker);
        using var impactMarker = new Texture2D(device, 46, 52);
        impactMarker.SetData(Enumerable.Repeat(Color.Blue, 46 * 52).ToArray());
        for (int i = 6; i < 9; i++) BeamSprites[i] = Asset(impactMarker);
        beam.Projectile.whoAmI = 1; GameMain.projectile[1] = beam.Projectile;
        var pulse = Pulse(beam);
        Set(pulse, "hasPreviousPosition", true); Set(pulse, "age", 12); pulse.Projectile.active = false;
        foreach (float angle in new[] { 0f, MathHelper.PiOver2, MathHelper.Pi })
        {
            beam.Projectile.rotation = angle;
            Color[] result = ConnectorFrame();
            Color At(float distance, float side = 0f)
            {
                Vector2 point = beam.Projectile.Center + angle.ToRotationVector2() * distance
                    + (angle + MathHelper.PiOver2).ToRotationVector2() * side;
                return result[(int)Math.Round(point.Y) * 256 + (int)Math.Round(point.X)];
            }
            Console.WriteLine($"Sprite order diagnostic angle={angle}: source={At(0)}, narrow={At(20)}, under-ring={At(40,11)}, wide={At(80,11)}");
            Check(At(0).B >= 220 && At(0).R < 35 && At(0).G < 35
                && At(20).G >= 220 && At(20).B >= 220 && At(20).R < 35,
                "BeamCenter overlaps layer 5 and Body1 continues in front of the core");
            Check(At(40, 14).R >= 220 && At(40, 14).G < 35 && At(40, 14).B < 35
                && At(96, 7).R >= 220 && At(96, 7).B >= 220 && At(96, 7).G < 35,
                "Body2 is hidden under layer 4 and its deeper edges emerge outside the core");
            Check(At(80).R > 0 && At(80).G > 0 && At(80).B >= 220
                && At(96).R >= 220 && At(96).B >= 220 && At(96).G < 35,
                "Body1 blends into Body2 beyond the core before Body2 continues alone");
            Check(At(-12, 11) != Color.Magenta,
                "Body2 starts at the exact layer 4 center without protruding behind its source");
            pulse.Projectile.active = true; pulse.Projectile.ai[1] = 20f;
            pulse.Projectile.Center = beam.Projectile.Center + angle.ToRotationVector2() * 20f;
            result = ConnectorFrame();
            Check(At(34, 14).R >= 220 && At(34, 14).G < 35 && At(34, 14).B < 35,
                "the traveling impact remains underneath layer 4 as it leaves the center, below the faint connector heat");
            pulse.Projectile.ai[1] = 80f;
            pulse.Projectile.Center = beam.Projectile.Center + new Vector2(200, 200);
            result = ConnectorFrame();
            Check(At(92, 11).B >= 220 && At(92, 11).R < 35 && At(92, 11).G < 35,
                "the impact stays over Body2 using the beam's current angle even when its previous position is stale");
            pulse.Projectile.active = false;
        }
        beam.Projectile.active = false;
        for (int i = 0; i < BeamSprites.Length; i++) BeamSprites[i] = originalBeamSprites[i];
        // The beam retires later in the update than its center; cooldown is still zero for one draw.
        using var empty = new Texture2D(device, 1, 1);
        empty.SetData(new[] { Color.Transparent });
        Asset<Texture2D>[] savedBodies = assets.ToArray();
        Texture2D[] savedEdges = softened.ToArray();
        for (int i = 0; i < 3; i++) assets[i] = Asset(empty);
        assets[5] = Asset(empty);
        ResetFlames();
        for (int i = 0; i < 2; i++) softened[i] = empty;
        starTexture.SetData(Enumerable.Repeat(Color.Lime, 64 * 64).ToArray());
        Set(beam, "BeamTravelLength", 0f);
        Set(states[0], "Age", 423); Set(beam, "BeamEnding", true); Set(beam, "BeamFadeTimer", 23);
        ConnectorFrame();
        Set(states[0], "Age", 424);
        device.SetRenderTarget(target); device.Clear(Color.Transparent);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone);
        drawWithBeam.Invoke(null, new object[] { center.Projectile, beam.Projectile.Center, null });
        batch.End(); device.SetRenderTarget(null);
        var transition = new Color[256 * 256]; target.GetData(transition);
        Color transitionCenter = transition[128 * 256 + 128];
        Console.WriteLine($"Retirement diagnostic: cooldown=0, pixel={transitionCenter}, expected red with alpha about 165");
        Check(transitionCenter.G == 0 && transitionCenter.A >= 164 && transitionCenter.A <= 166,
            "beam retirement keeps the star hidden and the ring at its 24-tick fade opacity before cooldown advances");
        Set(center, "BeamFired", false); Set(center, "StateTimer", 0);
        ConnectorFrame();
        Check(Field<int>(states[0], "BeamFadeStartAge") == -1,
            "a new charge clears the previous beam fade without changing its entrance");
        for (int i = 0; i < 3; i++) assets[i] = savedBodies[i];
        assets[5] = savedBodies[5];
        for (int i = 0; i < 2; i++) softened[i] = savedEdges[i];
        assets[3] = oldRing; assets[4] = oldStar;
        ResetFlames();
        Set(beam, "BeamTravelLength", 180f);
        Set(center, "BeamFired", true); Set(center, "StateTimer", 400);
        Set(states[0], "Age", 0); Set(beam, "BeamEnding", false);

        beam.Projectile.rotation = 0f;
        device.SetRenderTarget(target); device.Clear(new Color(24, 28, 35));
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone, null,
            Matrix.CreateScale(2f) * Matrix.CreateTranslation(-128, -128, 0));
        drawWithBeam.Invoke(null, new object[] { center.Projectile, beam.Projectile.Center, beam });
        typeof(RovaBeam).GetMethod("DrawCoreConnectorOverCore", All).Invoke(beam, null);
        batch.End(); device.SetRenderTarget(null);
        using (var png = File.Create("Performance/Temporary/Reports/RovaLayeredCore/BeamBaseOverlap.png"))
            target.SaveAsPng(png, 256, 256);
    }

    private static void CheckPackage(string path)
    {
        Type type = typeof(GameMain).Assembly.GetType("Terraria.ModLoader.Core.TmodFile", true);
        object package = Activator.CreateInstance(type, All, null, new object[] { path, null, null }, null);
        using var opened = (IDisposable)type.GetMethod("Open", All).Invoke(package, null);
        byte[] compiled = (byte[])type.GetMethod("GetBytes", All, null, new[] { typeof(string) }, null)
            .Invoke(package, new object[] { "SariaMod.dll" });
        byte[] exercised = File.ReadAllBytes(typeof(RovaCenter).Assembly.Location);
        string Hash(byte[] bytes) => bytes == null ? "missing" : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        Console.WriteLine($"Assembly diagnostic: packaged={Hash(compiled)}, exercised={Hash(exercised)}, current build={Hash(File.ReadAllBytes("bin/Debug/net6.0/SariaMod.dll"))}");
        Check(compiled != null && compiled.SequenceEqual(exercised),
            "the packaged mod contains the same assembly exercised by the runtime checks");
        byte[] shader = (byte[])type.GetMethod("GetBytes", All, null, new[] { typeof(string) }, null)
            .Invoke(package, new object[] { "Effects/RovaCoreWarp.xnb" });
        Check(shader != null && shader.SequenceEqual(File.ReadAllBytes("Effects/RovaCoreWarp.xnb")),
            "the packaged mod contains the GPU-tested edge warp shader");
        byte[] beamHeat = (byte[])type.GetMethod("GetBytes", All, null, new[] { typeof(string) }, null)
            .Invoke(package, new object[] { "Effects/RovaBeamHeatWarp.xnb" });
        Check(beamHeat != null && beamHeat.SequenceEqual(File.ReadAllBytes("Effects/RovaBeamHeatWarp.xnb")),
            "the packaged mod contains the GPU-tested beam heat warp shader");
        Type imageIO = typeof(GameMain).Assembly.GetType("Terraria.ModLoader.IO.ImageIO", true);
        foreach (string sprite in new[] { "1", "2", "3", "3.5", "4", "5" }.Select(n => "RovaLayer" + n)
            .Concat(BeamSpriteNames.Select(n => "RovaBeam" + n)))
        {
            string asset = $"Items/Ruby/{sprite}.png";
            string packedName = Path.ChangeExtension(asset, ".rawimg");
            byte[] bytes = (byte[])type.GetMethod("GetBytes", All, null, new[] { typeof(string) }, null).Invoke(package, new object[] { packedName });
            using var png = File.OpenRead(asset);
            using var expected = new MemoryStream();
            bool converted = (bool)imageIO.GetMethod("ToRaw", All).Invoke(null, new object[] { png, expected });
            byte[] reference = expected.ToArray();
            Console.WriteLine($"Package diagnostic: {packedName}, packed={bytes?.Length ?? 0}, source converted={reference.Length}");
            Check(converted && bytes != null && bytes.SequenceEqual(reference), $"packaged {sprite} preserves every visible pixel of the user's PNG");
        }
    }
}
