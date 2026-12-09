using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class PsychicSpriteGpuTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const string Output = "Performance/Temporary/Reports/PsychicSprites";
    private static int checks;
    public static int Main()
    {
        string install = @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string native = Path.Combine(install, "Libraries/Native/Windows");
        Environment.SetEnvironmentVariable("PATH", native + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
        Environment.SetEnvironmentVariable("FNA3D_FORCE_DRIVER", "D3D11");
        Environment.SetEnvironmentVariable("SDL_AUDIODRIVER", "dummy");
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(native); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    // SariaHorn.png holds the 26 horn slots; the game builds the 99 frames from them (SariaHornComposite).
    private static Texture2D LoadSariaHorn(GraphicsDevice device)
    {
        using var file = File.OpenRead("Items/Strange/GlobalSariaAnimations/SariaHorn.png");
        using var slots = Texture2D.FromStream(device, file);
        return (Texture2D)typeof(SariaHornComposite).GetMethod("Build", All).Invoke(null, new object[] { slots });
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + message);
        checks++;
        Console.WriteLine("PASS: " + message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string native)
    {
        Directory.CreateDirectory(Output);
        NativeLibrary.SetDllImportResolver(typeof(Game).Assembly, (name, assembly, search) =>
        {
            string p = Path.Combine(native, Path.GetFileNameWithoutExtension(name) + ".dll");
            return File.Exists(p) ? NativeLibrary.Load(p) : IntPtr.Zero;
        });
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetFullPath(Output));
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetFullPath(Output));
        using var game = new Game();
        using var manager = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = 512, PreferredBackBufferHeight = 512 };
        ((IGraphicsDeviceManager)manager).CreateDevice();
        GraphicsDevice device = manager.GraphicsDevice;
        using var batch = new SpriteBatch(device);
        using var target = new RenderTarget2D(device, 512, 512, false, SurfaceFormat.Color, DepthFormat.None);
        using var content = new ContentManager(game.Services, Directory.GetCurrentDirectory());
        Effect shader = content.Load<Effect>("Effects/PsychicSprites");
        Check(shader.Parameters["MatrixTransform"] != null, "packaged XNB shader loads through the game's content reader");
        GameMain.spriteBatch = batch; GameMain.screenWidth = GameMain.screenHeight = 512;
        GameMain.screenPosition = Vector2.Zero; GameMain.dedServ = false; GameMain.netMode = 0;
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(device) { Zoom = Vector2.One };
        if (Environment.GetEnvironmentVariable("SARIA_GPU_FILTER") == "base-psychic-arm")
        {
            CaptureBasePsychicArm(device, batch);
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_GPU_FILTER") == "pellet-orbits")
        {
            Texture2D LoadOrbitSprite(string path)
            {
                using var stream = File.OpenRead(path);
                return Texture2D.FromStream(device, stream);
            }
            using var orbitBody = LoadOrbitSprite("Items/Strange/1SariaAnimations/1SariaBody.png");
            using var orbitFace = LoadOrbitSprite("Items/Strange/GlobalSariaAnimations/SariaNormalFace.png");
            using var orbitHorn = LoadSariaHorn(device);
            CheckPsychicPelletOrbits(device, batch, orbitBody, orbitFace, orbitHorn);
            Console.WriteLine($"PASS: {checks} pellet orbit GPU checks.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_GPU_FILTER") == "charging-arms")
        {
            CheckAttackArms(device, batch, target);
            CheckElementalArmStyles(device, batch, target);
            CheckChargingArms(device, batch, target);
            CheckChargingArmConsistency(device, batch, target);
            Console.WriteLine($"PASS: {checks} charging/attack arm GPU checks.");
            return;
        }
        var textures = new Texture2D[14];
        for (int i = 1; i <= 13; i++)
        {
            string file = i <= 11 ? $"Items/Strange/Psychic{i}.png"
                : i == 12 ? "Dusts/StaticDustNormalBlue.png" : "Dusts/PsychicShimmerDust.png";
            using var stream = File.OpenRead(file);
            textures[i] = Texture2D.FromStream(device, stream);
        }
        var sourcePixels = new Color[textures[6].Width * textures[6].Height];
        textures[6].GetData(sourcePixels);
        Console.WriteLine("Native PNG alpha sample: " + sourcePixels[16 * textures[6].Width + 36]);
        Type animation = typeof(Psychic).Assembly.GetType("SariaMod.Items.Strange.PsychicVisuals", true);
        Type renderer = typeof(Psychic).Assembly.GetType("SariaMod.Items.Strange.PsychicSpriteBatch", true);
        InitializeRingDustTestRuntime();
        using var ringFile = File.OpenRead("Dusts/Psychic3.png");
        using var ringSheet = Texture2D.FromStream(device, ringFile);
        renderer.GetMethod("InitializeRingDust", All).Invoke(null, new object[] { ringSheet });
        renderer.GetMethod("Initialize", All).Invoke(null, new object[] { device, textures, shader });
        if (Environment.GetEnvironmentVariable("SARIA_GPU_FILTER") == "head-echo")
        {
            CheckPsychicHeadEchoVisual(device, batch, target);
            renderer.GetMethod("Dispose", All).Invoke(null, null);
            renderer.GetMethod("DisposeRingDust", All).Invoke(null, null);
            foreach (Texture2D texture in textures) texture?.Dispose();
            Console.WriteLine($"PASS: {checks} head echo graphics checks.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_GPU_FILTER") == "hand-flow")
        {
            CheckPsychicHandSequence(device, batch, renderer);
            renderer.GetMethod("Dispose", All).Invoke(null, null);
            renderer.GetMethod("DisposeRingDust", All).Invoke(null, null);
            foreach (Texture2D texture in textures) texture?.Dispose();
            Console.WriteLine($"PASS: {checks} hand-sequence graphics checks.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_GPU_FILTER") == "ring-sprites")
        {
            CheckPsychicRingDust(device, batch, renderer);
            CheckHandRingLight(device, batch, renderer);
            CheckHeadFlashAndExportReferences(device, batch, animation, renderer);
            renderer.GetMethod("Dispose", All).Invoke(null, null);
            renderer.GetMethod("DisposeRingDust", All).Invoke(null, null);
            foreach (Texture2D texture in textures) texture?.Dispose();
            Console.WriteLine($"PASS: {checks} Psychic dust ring GPU checks.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_GPU_FILTER") == "psychic-stack")
        {
            CheckPsychicStack(device, batch, target, animation, renderer);
            renderer.GetMethod("Dispose", All).Invoke(null, null);
            renderer.GetMethod("DisposeRingDust", All).Invoke(null, null);
            foreach (Texture2D texture in textures) texture?.Dispose();
            Console.WriteLine($"PASS: {checks} Psychic stack GPU checks.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_GPU_FILTER") == "foreground")
        {
            CheckPsychicForeground(device, batch, target, animation);
            renderer.GetMethod("Dispose", All).Invoke(null, null);
            foreach (Texture2D texture in textures) texture?.Dispose();
            Console.WriteLine($"PASS: {checks} Psychic foreground GPU checks.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_GPU_FILTER") == "cast-followup")
        {
            CheckHandRingLight(device, batch, renderer);
            CheckHeadFlashAndExportReferences(device, batch, animation, renderer);
            renderer.GetMethod("Dispose", All).Invoke(null, null);
            foreach (Texture2D texture in textures) texture?.Dispose();
            Console.WriteLine($"PASS: {checks} cast and pellet GPU checks.");
            return;
        }
        var draw = (Action<Vector2, float, float, float, bool, bool, bool>)animation.GetMethod("DrawAt", All)
            .CreateDelegate(typeof(Action<Vector2, float, float, float, bool, bool, bool>));
        var clock = (Func<float, float>)animation.GetMethod("AnimationTime", All).CreateDelegate(typeof(Func<float, float>));
        var readSprites = (Func<int>)renderer.GetProperty("SubmittedSprites", All).GetGetMethod(true).CreateDelegate(typeof(Func<int>));
        var readBatches = (Func<int>)renderer.GetProperty("SubmittedBatches", All).GetGetMethod(true).CreateDelegate(typeof(Func<int>));
        using var backgroundStream = File.OpenRead(Output + "/Background.png");
        using var background = Texture2D.FromStream(device, backgroundStream);
        Color[] pixels = new Color[512 * 512], backgroundPixels = new Color[512 * 512];
        background.GetData(backgroundPixels);
        int maxSprites = 0, maxBatches = 0;
        void Render(float t, bool save)
        {
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
            batch.Draw(background, Vector2.Zero, Color.White);
            draw(new Vector2(256, 269), t, 2.24f, 1f, true, true, true);
            // Confirm that the renderer restores the caller's batch.
            batch.Draw(textures[12], new Vector2(3, 3), new Rectangle(0, 0, 8, 8), Color.White);
            batch.End(); device.SetRenderTarget(null);
            int sprites = readSprites();
            int batches = readBatches();
            maxSprites = Math.Max(maxSprites, sprites); maxBatches = Math.Max(maxBatches, batches);
            if (!save) return;
            target.GetData(pixels);
            int colored = Enumerable.Range(12 * 512, pixels.Length - 12 * 512).Count(i => pixels[i] != backgroundPixels[i]);
            Check(t > 0 && t < 9.6f ? colored > 100 : colored == 0, $"visible phase / complete fade at {t:F2}s ({colored} pixels)");
            Check(batches <= 3, $"bounded batch submissions at {t:F2}s: {batches}, sprites: {sprites}");
            using var file = File.Create(Output + $"/Frame{t:F2}.png"); target.SaveAsPng(file, 512, 512);
        }
        foreach (float t in new[] { 0f, 0.5f, 1.3f, 2.15f, 2.85f, 3.8f, 4.75f, 5.25f, 5.75f, 6.5f, 8f, 9.6f }) Render(t, true);
        CheckEruptionRipple(device, batch, target, animation, renderer);
        const string rippleOutput = "Performance/Temporary/Reports/PsychicEruptionRipple";
        Directory.CreateDirectory(rippleOutput);
        foreach (float t in new[] { 2.85f, 4.75f, 6.5f, 8f })
        {
            string name = $"/Frame{t:F2}.png";
            string baselinePath = "Performance/Temporary/Builds/PsychicEruptionRipple/BeforeFrames" + name;
            if (!File.Exists(baselinePath))
            {
                Console.WriteLine($"SKIP: optional pre-change capture at {t:F2}s is no longer retained");
                continue;
            }
            using var beforeFile = File.OpenRead(baselinePath);
            using var before = Texture2D.FromStream(device, beforeFile);
            var beforePixels = new Color[512 * 512]; before.GetData(beforePixels);
            Render(t, false); target.GetData(pixels);
            int changed = Enumerable.Range(0, pixels.Length).Count(i => Math.Abs(pixels[i].R - beforePixels[i].R)
                + Math.Abs(pixels[i].G - beforePixels[i].G) + Math.Abs(pixels[i].B - beforePixels[i].B) > 3);
            Check(changed == 0, $"eruption ripple leaves the rest of Psychic unchanged at {t:F2}s");
        }
        for (int i = 0; i < 49; i++)
        {
            Render(4.9f + i / 24f, false);
            using var file = File.Create(rippleOutput + $"/SlowFrame{i:000}.png"); target.SaveAsPng(file, 512, 512);
        }
        for (int i = 0; i < 40; i++)
        {
            Render(clock(90 + i), false);
            using var file = File.Create(rippleOutput + $"/NormalFrame{i:000}.png"); target.SaveAsPng(file, 512, 512);
        }
        Check(Math.Abs(clock(96) - 5.05f) < 0.00001f && Math.Abs(clock(124) - 9.6f) < 0.00001f
            && clock(116) < 9.6f,
            "normal eruption matches the sound at tick 96 and fades over the longer 28-tick ending");
        int rippleTicks = Enumerable.Range(96, 29).Count(tick => clock(tick) > 5.2f && clock(tick) < 6.45f);
        Check(rippleTicks >= 11 && Enumerable.Range(96, 28).All(tick => clock(tick + 1) > clock(tick)),
            "normal burst gives the ripple at least eleven visible ticks with continuous motion and the same final fade tick");
        for (int i = 0; i < 10; i++) Render(2.85f, false);
        var timer = new Stopwatch();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        timer.Start();
        for (int i = 0; i < 120; i++) Render(2.85f, false);
        timer.Stop();
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Console.WriteLine($"GPU fixture CPU submission: {timer.Elapsed.TotalMilliseconds / 120:F3} ms/frame; allocations: {allocated / 120} bytes/frame; max sprites={maxSprites}; max batches={maxBatches}.");
        Check(allocated == 0, "steady drawing allocates no managed memory");
        Check(maxBatches <= 3 && maxSprites < 256, "all shapes remain present with bounded shared rendering storage");
        for (int i = 0; i < 10; i++) Render(5.75f, false);
        allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++) Render(5.75f, false);
        Check(GC.GetAllocatedBytesForCurrentThread() == allocated && readBatches() <= 3,
            "burst ribbons share existing batches and allocate no managed memory");
        CheckAttackArms(device, batch, target);
        CheckElementalArmStyles(device, batch, target);
        CheckChargingArms(device, batch, target);
        CheckChargingArmConsistency(device, batch, target);
        CheckHeadFlashAndExportReferences(device, batch, animation, renderer);
        GameMain.projectile = Enumerable.Range(0, GameMain.maxProjectiles + 1).Select(_ => new Projectile()).ToArray();
        var body = new Psychic();
        var bodyProjectile = new Projectile { active = true, whoAmI = 0, type = 600, owner = 0, width = 48, height = 48 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(body, bodyProjectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(bodyProjectile, body);
        bodyProjectile.Center = new Vector2(256, 269); bodyProjectile.ai[0] = 1;
        GameMain.projectile[0] = bodyProjectile;
        typeof(Psychic).GetField("age", All).SetValue(body, 39);
        typeof(Psychic).GetField("targetSize", All).SetValue(body, new Vector2(89.6f, 112f));
        object bodyVisual = typeof(Psychic).GetField("visuals", All).GetValue(body);
        var system = new PsychicVisualSystem(); system.OnWorldLoad(); system.PreUpdateProjectiles();
        animation.GetMethod("Update", All).Invoke(bodyVisual, new object[] { bodyProjectile, 39, new Vector2(89.6f, 112f) });
        var enemy = new NPC { active = true, whoAmI = 0 };
        var hooks = new SariaMod.NPCs.PsychicTargetVisuals();
        using var dummyStream = File.OpenRead("Performance/Temporary/Reports/PsychicPreview/VideoReference/TargetDummy.png");
        using var dummy = Texture2D.FromStream(device, dummyStream);
        device.SetRenderTarget(target); device.Clear(Color.Transparent);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
            DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
        batch.Draw(background, Vector2.Zero, Color.White);
        Color targetColor = Color.White;
        hooks.DrawEffects(enemy, ref targetColor);
        hooks.PreDraw(enemy, batch, Vector2.Zero, targetColor);
        Check((bool)animation.GetField("backDrawn", All).GetValue(bodyVisual), "NPC drawing places the enclosure behind its body first");
        batch.Draw(dummy, bodyProjectile.Center, new Rectangle(0, 0, 32, 50), targetColor, 0, new Vector2(16, 25), 2.24f, SpriteEffects.None, 0);
        body.PreDraw(ref targetColor);
        Check(!(bool)animation.GetField("backDrawn", All).GetValue(bodyVisual), "projectile drawing adds only the foreground after the target");
        batch.End(); device.SetRenderTarget(null);
        using (var file = File.Create(Output + "/TargetEnclosure.png")) target.SaveAsPng(file, 512, 512);
        body.Kill(0);
        targetColor = Color.White; hooks.DrawEffects(enemy, ref targetColor);
        Check(targetColor == Color.White, "cleared Psychic leaves no lingering target tint");
        CheckPsychicForeground(device, batch, target, animation);
        renderer.GetMethod("Dispose", All).Invoke(null, null);
        foreach (Texture2D texture in textures) texture?.Dispose();
        Console.WriteLine($"PASS: {checks} native GPU / phase checks.");
    }

    private static void CheckPsychicHeadEchoVisual(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        var attack = new Psychic(); var echo = new PsychicHeadEcho();
        foreach (ModProjectile mod in new ModProjectile[] { attack, echo })
        {
            var p = new Projectile { active = true, width = 48, height = 48, owner = 0, Center = new Vector2(256) };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, p);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, mod);
        }
        Color[] Render(ModProjectile mod, int age)
        {
            mod.GetType().GetField("age", All).SetValue(mod, age);
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
            Color light = Color.White; mod.PreDraw(ref light);
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[512 * 512]; target.GetData(pixels); return pixels;
        }
        foreach (int age in new[] { 1, 20, 55, 96, 110, 123 })
        {
            Color[] original = Render(attack, age), mirrored = Render(echo, age);
            Check(original.SequenceEqual(mirrored), "head echo uses the same Psychic pixels at age " + age);
            if (age == 55) Check(mirrored.Any(c => c != Color.Transparent), "the head enclosure is actually visible");
        }
        attack.Kill(0); echo.Kill(0);
    }

    private static void CheckPsychicForeground(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target, Type animation)
    {
        const string output = "Performance/Temporary/Reports/PsychicForeground";
        Directory.CreateDirectory(output);
        var draw = (Action<Vector2, float, float, float, bool, bool, bool>)animation.GetMethod("DrawAt", All)
            .CreateDelegate(typeof(Action<Vector2, float, float, float, bool, bool, bool>));
        var clock = (Func<float, float>)animation.GetMethod("AnimationTime", All).CreateDelegate(typeof(Func<float, float>));
        var system = new PsychicVisualSystem();
        var game = (GameMain)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GameMain));
        game.DrawCacheProjsOverWiresUI = new System.Collections.Generic.List<int>();
        var earlierCache = new System.Collections.Generic.List<int>();
        using var solid = new Texture2D(device, 1, 1); solid.SetData(new[] { Color.White });
        Projectile previousSlot = GameMain.projectile[0];
        var body = new Psychic();
        var owner = new Projectile { active = true, whoAmI = 0, owner = 0, width = 48, height = 48 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(body, owner);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(owner, body);
        owner.Center = new Vector2(256, 269); owner.ai[0] = 1;
        GameMain.projectile[0] = owner;
        Vector2 size = new(89.6f, 112f);
        typeof(Psychic).GetField("age", All).SetValue(body, 54);
        typeof(Psychic).GetField("targetSize", All).SetValue(body, size);
        object visual = typeof(Psychic).GetField("visuals", All).GetValue(body);
        animation.GetField("owner", All).SetValue(visual, owner);
        animation.GetField("age", All).SetValue(visual, 54);
        animation.GetField("visualSize", All).SetValue(visual, size);
        var hooks = new SariaMod.NPCs.PsychicTargetVisuals();
        var enemy = new NPC { active = true, whoAmI = 0 };
        FieldInfo queued = typeof(PsychicVisualSystem).GetField("foregroundCount", All);
        MethodInfo register = typeof(PsychicVisualSystem).GetMethod("Register", All | BindingFlags.DeclaredOnly);
        MethodInfo queue = typeof(PsychicVisualSystem).GetMethod("QueueFront", All);
        float time = clock(54), scale = 2.24f;
        Color[] Read()
        {
            device.SetRenderTarget(null);
            var pixels = new Color[512 * 512]; target.GetData(pixels); return pixels;
        }
        void Start()
        {
            device.SetRenderTarget(target); device.Clear(new Color(20, 24, 32));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
        }
        void Actors()
        {
            batch.Draw(solid, new Rectangle(190, 205, 38, 110), new Color(65, 205, 145));
            batch.Draw(solid, new Rectangle(245, 245, 120, 14), new Color(245, 180, 65));
        }
        system.OnWorldLoad(); system.Load();
        try
        {
            var nativePass = (Action<GameMain, System.Collections.Generic.List<int>, bool>)typeof(GameMain)
                .GetMethod("DrawCachedProjs", All).CreateDelegate(typeof(Action<GameMain, System.Collections.Generic.List<int>, bool>));
            Start(); draw(owner.Center, time, scale, 1f, true, false, true); Actors();
            draw(owner.Center, time, scale, 1f, false, true, true); batch.End();
            Color[] expected = Read();

            system.PreUpdateProjectiles(); register.Invoke(null, new[] { visual, owner, (object)0 });
            Start(); hooks.PreDraw(enemy, batch, Vector2.Zero, Color.White);
            Color color = Color.White; body.PreDraw(ref color);
            Check((int)queued.GetValue(null) == 1, "the existing foreground is deferred instead of drawn in the ordinary projectile slot");
            queue.Invoke(null, new[] { visual, owner });
            Check((int)queued.GetValue(null) == 1, "a foreground is queued once even if requested twice");
            Actors(); nativePass(game, earlierCache, false);
            Check((int)queued.GetValue(null) == 1, "earlier projectile caches do not consume Psychic's foreground");
            nativePass(game, game.DrawCacheProjsOverWiresUI, false);
            Check((int)queued.GetValue(null) == 0, "the real final native projectile pass draws and consumes the foreground");
            nativePass(game, game.DrawCacheProjsOverWiresUI, false);
            batch.End(); Color[] actual = Read();
            Check(actual.SequenceEqual(expected), "foreground over later player/projectile sprites matches the original artwork pixel for pixel, with no duplicate draw");
            using (var file = File.Create(output + "/Foreground.png")) target.SaveAsPng(file, 512, 512);

            Start(); draw(owner.Center, time, scale, 1f, true, true, true); Actors(); batch.End();
            Color[] oldOrder = Read();
            int coveredPixels = 0;
            foreach (Rectangle actor in new[] { new Rectangle(190, 205, 38, 110), new Rectangle(245, 245, 120, 14) })
            {
                int changed = 0;
                for (int y = actor.Top; y < actor.Bottom; y++)
                    for (int x = actor.Left; x < actor.Right; x++) if (actual[y * 512 + x] != oldOrder[y * 512 + x]) changed++;
                Check(changed > 100, "Psychic's front artwork overlaps the later actor's visible pixels: " + changed);
                coveredPixels += changed;
            }
            using (var file = File.Create(output + "/PreviousOrder.png")) target.SaveAsPng(file, 512, 512);

            foreach (bool expired in new[] { false, true })
            {
                system.PreUpdateProjectiles();
                Start(); body.PreDraw(ref color); Actors(); batch.End();
                if (expired) owner.active = false;
                nativePass(game, game.DrawCacheProjsOverWiresUI, true);
                Color[] captured = Read();
                if (!expired) Check(captured.SequenceEqual(expected), "targetless fallback and the native capture pass preserve both halves and the capture batch state");
                else
                {
                    Start(); draw(owner.Center, time, scale, 1f, true, false, true); Actors(); batch.End();
                    Check(captured.SequenceEqual(Read()), "a projectile removed before the foreground pass leaves no stale overlay");
                }
                owner.active = true;
            }
            system.PreUpdateProjectiles();
            queue.Invoke(null, new[] { visual, owner });
            system.OnWorldUnload();
            Check((int)queued.GetValue(null) == 0, "world unload clears all queued Psychic foregrounds");
            Console.WriteLine("Psychic foreground overlap pixels: " + coveredPixels);
        }
        finally
        {
            GameMain.projectile[0] = previousSlot;
            system.Unload();
        }
    }

    private static void CheckEruptionRipple(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target, Type animation, Type renderer)
    {
        var begin = (Action<Vector2, float, float>)renderer.GetMethod("Begin", All).CreateDelegate(typeof(Action<Vector2, float, float>));
        var transform = (Action<Matrix>)renderer.GetMethod("SetTransform", All).CreateDelegate(typeof(Action<Matrix>));
        var ripple = (Action<float>)animation.GetMethod("EruptionRipple", All).CreateDelegate(typeof(Action<float>));
        var flush = (Action)renderer.GetMethod("Flush", All).CreateDelegate(typeof(Action));
        var pixels = new Color[512 * 512];
        void Render(float time, float opacity = 1f)
        {
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            begin(new Vector2(256), 2.24f, opacity); transform(Matrix.Identity); ripple(time); flush();
            device.SetRenderTarget(null);
        }
        foreach (float t in new[] { 0f, 4.9f, 5.2f, 6.45f, 6.7f, 9.6f })
        {
            Render(t); target.GetData(pixels);
            Check(pixels.All(c => c == Color.Transparent), "traveling ripple is absent outside its short pulse at " + t);
        }
        double lastRadius = 0;
        foreach (float t in new[] { 5.45f, 5.7f, 5.95f, 6.2f })
        {
            Render(t); target.GetData(pixels);
            double total = 0, radiusSum = 0;
            for (int y = 0; y < 512; y++) for (int x = 0; x < 512; x++)
            {
                float weight = pixels[y * 512 + x].A / 255f;
                total += weight; radiusSum += weight * Math.Sqrt((x - 256f) * (x - 256f) + (y - 253.76f) * (y - 253.76f));
            }
            double radius = radiusSum / total;
            Console.WriteLine($"Ripple at {t:F2}: coverage={total:F1}, average radius={radius:F2}");
            Check(total > 0 && radius > lastRadius + 4, "contour pulse travels outward instead of staying on the whole burst");
            Check((int)renderer.GetProperty("SubmittedSprites", All).GetValue(null) == 1
                && (int)renderer.GetProperty("SubmittedBatches", All).GetValue(null) == 1,
                "ripple uses one quad and one bounded submission");
            lastRadius = radius;
        }
        for (int i = 0; i < 10; i++) Render(5.75f);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++) Render(5.75f);
        Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "traveling ripple allocates no steady managed memory");
        Render(5.75f, 0f); target.GetData(pixels);
        Check(pixels.All(c => c == Color.Transparent), "faded Psychic leaves no ripple behind");
    }

    private static void CheckHeadFlashAndExportReferences(GraphicsDevice device, SpriteBatch batch, Type animation, Type renderer)
    {
        const string output = "Performance/Temporary/Reports/PsychicCastSpriteReferences";
        Directory.CreateDirectory(output);
        var head = (Action<Vector2, float, float, float, float, bool>)animation.GetMethod("DrawHeadFlash", All)
            .CreateDelegate(typeof(Action<Vector2, float, float, float, float, bool>));
        var begin = (Action<Vector2, float, float>)renderer.GetMethod("Begin", All).CreateDelegate(typeof(Action<Vector2, float, float>));
        var transform = (Action<Matrix>)renderer.GetMethod("SetTransform", All).CreateDelegate(typeof(Action<Matrix>));
        var ring = (Action<Vector2, Vector2, float, float, float, int>)renderer.GetMethod("HandRing", All)
            .CreateDelegate(typeof(Action<Vector2, Vector2, float, float, float, int>));
        var flush = (Action)renderer.GetMethod("Flush", All).CreateDelegate(typeof(Action));
        using var sample = new RenderTarget2D(device, 96, 96);
        var samples = new Color[96 * 96];
        void RenderHead(float progress, bool front)
        {
            device.SetRenderTarget(sample); device.Clear(Color.Black);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
            head(new Vector2(48), progress, 1f, 1f, 0f, front);
            batch.End(); device.SetRenderTarget(null);
        }
        RenderHead(.24f, false); sample.GetData(samples);
        long backEnergy = samples.Sum(p => (long)p.R + p.G + p.B);
        Console.WriteLine($"Head back: energy={backEnergy}, sprites={renderer.GetProperty("SubmittedSprites", All).GetValue(null)}, batches={renderer.GetProperty("SubmittedBatches", All).GetValue(null)}");
        Check(backEnergy > 0 && (int)renderer.GetProperty("SubmittedSprites", All).GetValue(null) == 16
            && (int)renderer.GetProperty("SubmittedBatches", All).GetValue(null) == 2,
            "head back layer and faint ring trails share two batches");
        RenderHead(.24f, true); sample.GetData(samples);
        long frontEnergy = samples.Sum(p => (long)p.R + p.G + p.B);
        Console.WriteLine($"Head front: energy={frontEnergy}, sprites={renderer.GetProperty("SubmittedSprites", All).GetValue(null)}, batches={renderer.GetProperty("SubmittedBatches", All).GetValue(null)}");
        Check(frontEnergy > 0
            && (int)renderer.GetProperty("SubmittedSprites", All).GetValue(null) == 17
            && (int)renderer.GetProperty("SubmittedBatches", All).GetValue(null) == 2,
            "head front layer combines a gentle face wash and bright rings in two bounded batches");
        foreach (bool front in new[] { false, true })
        {
            RenderHead(.5f, front);
            Check((int)renderer.GetProperty("SubmittedSprites", All).GetValue(null) == (front ? 18 : 17)
                && (int)renderer.GetProperty("SubmittedBatches", All).GetValue(null) == 2,
                "the head's traveling pulse shares existing batches during its short window, front=" + front);
            RenderHead(.82f, front);
            Check((int)renderer.GetProperty("SubmittedSprites", All).GetValue(null) == (front ? 17 : 16),
                "the head pulse finishes before the expanding final fade, front=" + front);
        }
        var swell = (Func<float, float>)animation.GetMethod("HeadSwell", All).CreateDelegate(typeof(Func<float, float>));
        Check(swell(0f) > swell(.18f) * 1.15f && swell(.09f) > swell(.18f), "head sphere starts sixteen percent larger and shrinks into its faded-in size");
        Check(swell(.9f) > swell(.45f) * 1.3f, "the head effect visibly expands during the end of its fade");
        foreach (float progress in new[] { 0f, 1f, 2f })
        {
            RenderHead(progress, false); sample.GetData(samples);
            Check(samples.All(p => p.R == 0 && p.G == 0 && p.B == 0), $"head flash leaves no pixels at progress {progress}");
        }
        for (int i = 0; i < 10; i++) { RenderHead(.24f, false); RenderHead(.24f, true); }
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++) { RenderHead(.24f, false); RenderHead(.24f, true); }
        Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "both head passes allocate no steady managed memory");

        // Capture the runtime geometry on black, then convert its emitted color
        // into conventional PNG alpha for paint programs (the game uses additive blending).
        void Export(string name, int width, int height, Action<Vector2> draw)
        {
            using var target = new RenderTarget2D(device, width, height);
            device.SetRenderTarget(target); device.Clear(Color.Black);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
            draw(new Vector2(width * .5f, height * .5f)); batch.End(); device.SetRenderTarget(null);
            var values = new Color[width * height]; target.GetData(values);
            for (int i = 0; i < values.Length; i++)
            {
                Color c = values[i]; int alpha = Math.Max(c.R, Math.Max(c.G, c.B));
                values[i] = alpha == 0 ? Color.Transparent : new Color(c.R * 255 / alpha, c.G * 255 / alpha, c.B * 255 / alpha, alpha);
            }
            Check(values.Any(p => p.A != 0), name + " contains visible sprite reference pixels");
            using var png = new Texture2D(device, width, height); png.SetData(values);
            using var file = File.Create(output + "/" + name + ".png"); png.SaveAsPng(file, width, height);
        }
        Export("HeadBack", 96, 96, center => head(center, .24f, 1f, 1f, 0f, false));
        Export("HeadFront", 96, 96, center => head(center, .24f, 1f, 1f, 0f, true));
        void DrawHandRing(Vector2 center, Vector2 radius, float width, float opacity)
        {
            batch.End(); begin(center, 1f, 1f); transform(Matrix.Identity);
            ring(Vector2.Zero, radius, 0f, width, opacity, 48); flush();
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
        }
        Export("HandOuter", 20, 44, center => DrawHandRing(center, new Vector2(5.5f, 18f), .9f, .72f));
        Export("HandSupport", 16, 36, center => DrawHandRing(center, new Vector2(4.2f, 14f), .65f, .42f));
        Export("HandInner", 8, 12, center => DrawHandRing(center, new Vector2(1.634f, 4.3f), .5f, .72f));
        var arc = (Action<Vector2, Vector2, float, float, float, int, float, float, float>)renderer.GetMethod("HandRingArc", All)
            .CreateDelegate(typeof(Action<Vector2, Vector2, float, float, float, int, float, float, float>));
        foreach (bool front in new[] { false, true })
            Export("ArmLoop" + (front ? "Front" : "Back"), 20, 44, center =>
            {
                batch.End(); begin(center, 1f, 1f); transform(Matrix.Identity);
                arc(Vector2.Zero, new Vector2(5.5f, 18f), 0f, .9f, .72f, 24,
                    front ? -MathHelper.PiOver2 : MathHelper.PiOver2, MathHelper.Pi, 0f); flush();
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
            });
        var half = (Action<SpriteBatch, Vector2, Vector2, float, float, float, bool>)renderer
            .GetMethod("DrawFootDustHalf", All).CreateDelegate(typeof(Action<SpriteBatch, Vector2, Vector2, float, float, float, bool>));
        foreach (bool flat in new[] { false, true })
            foreach (bool front in new[] { false, true })
                Export((flat ? "FeetFlat" : "Feet") + (front ? "Front" : "Back"), 96, flat ? 20 : 32,
                    center => half(batch, center, new Vector2(42f, flat ? 42f * .09f * 1.45f : 8f), 0f, .8f, .64f, front));

        Texture2D Load(string path)
        {
            using var stream = File.OpenRead(path); return Texture2D.FromStream(device, stream);
        }
        using var palette = Load("Effects/Saria/Palettes/ColorsForSaria1-2-4Faces.png");
        var palettePixels = new Color[palette.Width * palette.Height]; palette.GetData(palettePixels);
        using var body = Load("Items/Strange/1SariaAnimations/1SariaBody.png");
        using var face = Load("Items/Strange/GlobalSariaAnimations/SariaNormalFace.png");
        using var horn = LoadSariaHorn(device);
        using var arm = Load("Items/Strange/1SariaAnimations/1SariaRight.png");
        var facePixels = new Color[face.Width * face.Height]; face.GetData(facePixels);
        using var idleFace = Load("Items/Strange/GlobalSariaAnimations/IdleFaces/SariaNormalFaceIdle.png");
        var idleFacePixels = new Color[idleFace.Width * idleFace.Height]; idleFace.GetData(idleFacePixels);
        var saria = new Saria(); var sariaProjectile = new Projectile { width = 48, height = 78, scale = 1.7f, rotation = .35f, gfxOffY = 3f };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, sariaProjectile);
        sariaProjectile.Center = new Vector2(100, 120);
        for (int frame = 0; frame <= 56; frame++)
        {
            Color[] poseFace = frame <= 3 ? idleFacePixels : facePixels;
            int minX = 128, maxX = -1, minY = 80, maxY = -1;
            for (int y = 0; y < 80; y++)
                for (int x = 0; x < 128; x++)
                    if (poseFace[(frame * 80 + y) * 128 + x].A != 0)
                    { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
            Vector2 offset = new Vector2((minX + maxX + 1) * .5f - 2f - 64f, (minY + maxY + 1) * .5f - 6f - 40f);
            foreach (int direction in new[] { -1, 1 })
            {
                sariaProjectile.frame = frame; sariaProjectile.spriteDirection = direction;
                Vector2 expected = sariaProjectile.Center + new Vector2(0, sariaProjectile.gfxOffY + 1f)
                    + (new Vector2(offset.X * direction, offset.Y) * sariaProjectile.scale).RotatedBy(sariaProjectile.rotation);
                Vector2 actual = (Vector2)typeof(Saria).GetProperty("PsychicHeadCenter", All).GetValue(saria);
                Check(Vector2.Distance(expected, actual) < .001f, $"head flash matches actual face artwork at frame {frame}, facing {direction}");
            }
        }
        foreach (Texture2D texture in new[] { face, horn })
        {
            var colors = new Color[texture.Width * texture.Height]; texture.GetData(colors);
            for (int i = 0; i < colors.Length; i++)
                for (int y = 0; y < palette.Height; y++)
                    if (colors[i] == palettePixels[y * palette.Width] && colors[i].A > 0)
                    { colors[i] = palettePixels[y * palette.Width + palette.Width / 2]; break; }
            texture.SetData(colors);
        }
        Color[] FaceComposite(bool overlay)
        {
            device.SetRenderTarget(sample); device.Clear(new Color(30, 35, 44));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
            batch.Draw(face, new Vector2(48, 49), new Rectangle(0, 48 * 80, 128, 80),
                Color.White, 0f, new Vector2(64, 40), 1f, SpriteEffects.None, 0f);
            if (overlay) head(new Vector2(54.5f, 35f), .24f, 1f, 1f, 0f, true);
            batch.End(); device.SetRenderTarget(null);
            var data = new Color[96 * 96]; sample.GetData(data); return data;
        }
        Color[] faceWithout = FaceComposite(false), faceWith = FaceComposite(true);
        int solidFacePixels = 0, tintedFacePixels = 0;
        for (int y = 0; y < 80; y++) for (int x = 0; x < 128; x++)
        {
            if (facePixels[(48 * 80 + y) * 128 + x].A < 200 || x < 16 || x >= 112 || y >= 87) continue;
            int pixelIndex = (y + 9) * 96 + x - 16;
            if (pixelIndex >= faceWith.Length) continue;
            Color plain = faceWithout[pixelIndex], tinted = faceWith[pixelIndex];
            solidFacePixels++;
            if (Math.Abs(plain.R - tinted.R) + Math.Abs(plain.G - tinted.G) + Math.Abs(plain.B - tinted.B) >= 12)
                tintedFacePixels++;
        }
        Console.WriteLine($"Actual face overlay: {tintedFacePixels}/{solidFacePixels} opaque sprite pixels visibly tinted.");
        Check(solidFacePixels > 0 && tintedFacePixels >= solidFacePixels / 2,
            "the pink-purple front wash visibly overlaps the authored face instead of appearing only behind it");
        using var strip = new RenderTarget2D(device, 384, 96);
        device.SetRenderTarget(strip); device.Clear(new Color(30, 35, 44));
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
        float[] phases = { 0f, .24f, .6f, .9f };
        for (int i = 0; i < phases.Length; i++)
        {
            Vector2 center = new Vector2(48 + 96 * i, 48);
            Vector2 headCenter = center + new Vector2(6.5f, -13f);
            head(headCenter, phases[i], 1f, 1f, 0f, false);
            foreach (Texture2D texture in new[] { body, arm, face, horn })
            {
                int height = texture.Height / 99;
                batch.Draw(texture, center + Vector2.UnitY, new Rectangle(0, 48 * height, texture.Width, height),
                    Color.White, 0f, new Vector2(texture.Width * .5f, height * .5f), 1f, SpriteEffects.None, 0f);
            }
            head(headCenter, phases[i], 1f, 1f, 0f, true);
        }
        batch.End(); device.SetRenderTarget(null);
        using var preview = new RenderTarget2D(device, 1152, 288);
        device.SetRenderTarget(preview); device.Clear(Color.Transparent);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
        batch.Draw(strip, Vector2.Zero, null, Color.White, 0f, Vector2.Zero, 3f, SpriteEffects.None, 0f);
        batch.End(); device.SetRenderTarget(null);
        using (var file = File.Create(output + "/HeadFlashPreview.png")) preview.SaveAsPng(file, 1152, 288);
        CheckArmLoops(device, batch, renderer, body, face, horn, arm);
        CheckLegLoopLifecycle();
        CheckPsychicPelletOrbits(device, batch, body, face, horn);
    }

    private static void CheckLegLoopLifecycle()
    {
        var saria = new Saria();
        var p = new Projectile { width = 48, height = 78, scale = 1.7f, rotation = .35f, gfxOffY = 3f };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, p);
        p.Center = new Vector2(100, 120); p.ai[0] = 2;
        var update = (Action)typeof(Saria).GetMethod("UpdatePsychicLegVisual", All).CreateDelegate(typeof(Action), saria);
        var updateHead = (Action)typeof(Saria).GetMethod("UpdatePsychicHeadVisual", All).CreateDelegate(typeof(Action), saria);
        T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
        Array Loops() => Field<Array>(saria, "psychicLegLoops");
        foreach (int direction in new[] { -1, 1 })
        {
            p.spriteDirection = direction; saria.AttackSequenceId++;
            p.frame = 45; update();
            Check(Loops().Cast<object>().All(l => !Field<bool>(l, "Active")), "leg rings wait for an exposed-leg pose");
            p.frame = 46; update();
            object first = Loops().GetValue(0);
            Vector2 world = Field<Vector2>(first, "Center");
            Vector2 local = (world - p.Center - new Vector2(0, p.gfxOffY + 1)).RotatedBy(-p.rotation) / p.scale;
            Check(Math.Abs(local.X + direction) < .001f && local.Y < 10f,
                "one broad ring starts above the combined feet, respecting facing, rotation and scale");
            for (int i = 0; i < 5; i++) update();
            first = Loops().GetValue(0);
            Vector2 lower = (Field<Vector2>(first, "Center") - world).RotatedBy(-p.rotation);
            Check(lower.Y > 10f * p.scale && !Field<bool>(first, "Detached"), "ring slides down the lower body while attached");
            p.frame = 48; update();
            Check(Loops().Length == 2 && Loops().Cast<object>().All(l => Field<bool>(l, "Active")),
                "the second exposed pose adds one more shared ring, not a ring for each leg");
            for (int i = 0; i < 12; i++) update();
            first = Loops().GetValue(0);
            Vector2 center = Field<Vector2>(first, "Center"), velocity = Field<Vector2>(first, "Velocity");
            Check(Field<bool>(first, "Detached"), "leg ring releases after its downward slide");
            p.Center += new Vector2(20, -10); update();
            Check(Vector2.Distance(Field<Vector2>(Loops().GetValue(0), "Center"), center + velocity) < .001f,
                "released leg ring falls independently of later body movement");
            for (int i = 0; i < 60; i++) update();
            Check(Loops().Cast<object>().All(l => !Field<bool>(l, "Active")),
                "both leg rings expire without respawning on a held attack frame");
        }
        foreach (int frame in new[] { 0, 44, 45, 50, 56 })
        {
            saria.AttackSequenceId++; p.frame = frame; update();
            Check(Loops().Cast<object>().All(l => !Field<bool>(l, "Active")), "no late or covered-pose leg-ring spawn at frame " + frame);
        }
        p.frame = 46; saria.Transform = 2; saria.AttackSequenceId++; update();
        Check(Loops().Cast<object>().All(l => !Field<bool>(l, "Active")), "other forms keep their existing feet visuals");
        saria.Transform = 0; saria.ChannelAttack = 1; update();
        Check(Loops().Cast<object>().Any(l => Field<bool>(l, "Active")), "charged Psychic casts also produce the shared leg rings");
        saria.ChannelAttack = 0; saria.AttackSequenceId++; p.frame = 48; updateHead();
        for (int i = 0; i < 24; i++) updateHead();
        Check(Field<int>(saria, "psychicHeadAge") == 24 && (int)typeof(Saria).GetField("PsychicHeadFlashTicks", All).GetRawConstantValue() == 84,
            "head flash remains active beyond its old 24-tick duration");
        for (int i = 0; i < 60; i++) updateHead();
        Check(Field<int>(saria, "psychicHeadAge") == 84, "extended head flash still ends without retriggering");
    }

    private static void CheckArmLoops(GraphicsDevice device, SpriteBatch batch, Type renderer,
        Texture2D body, Texture2D face, Texture2D horn, Texture2D directionArm)
    {
        var saria = new Saria();
        var p = new Projectile { width = 48, height = 78, scale = 1f, spriteDirection = 1, active = true };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, p);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, saria);
        p.Center = new Vector2(80, 56); p.ai[0] = 2; saria.AttackSequenceId = 1;
        var update = (Action)typeof(Saria).GetMethod("UpdatePsychicArmVisual", All).CreateDelegate(typeof(Action), saria);
        var updateHead = (Action)typeof(Saria).GetMethod("UpdatePsychicHeadVisual", All).CreateDelegate(typeof(Action), saria);
        var updateHand = (Action)typeof(Saria).GetMethod("UpdatePsychicHandVisual", All).CreateDelegate(typeof(Action), saria);
        var updateLeg = (Action)typeof(Saria).GetMethod("UpdatePsychicLegVisual", All).CreateDelegate(typeof(Action), saria);
        var draw = (Action<bool>)typeof(Saria).GetMethod("DrawPsychicArmVisual", All).CreateDelegate(typeof(Action<bool>), saria);
        var drawHead = (Action<bool>)typeof(Saria).GetMethod("DrawPsychicHeadVisual", All).CreateDelegate(typeof(Action<bool>), saria);
        var drawLeg = (Action<bool>)typeof(Saria).GetMethod("DrawPsychicLegVisual", All).CreateDelegate(typeof(Action<bool>), saria);
        using var feetStream = File.OpenRead("Items/Strange/GlobalSariaAnimations/SariaFeet.png");
        using var feetTexture = Texture2D.FromStream(device, feetStream);
        var getFrame = (ArmFrame)typeof(SariaAttackArmVisuals).GetMethod("GetFrame", All).CreateDelegate(typeof(ArmFrame));
        using var armStream = File.OpenRead("Items/Strange/1SariaAnimations/1SariaChargingRightMask1.png");
        using var attackArm = Texture2D.FromStream(device, armStream);
        using var target = new RenderTarget2D(device, 224, 112);
        var shots = new Texture2D[10];
        var pixels = new Color[224 * 112];
        void Begin() => batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
        void RenderHalf(bool front)
        {
            device.SetRenderTarget(target); device.Clear(Color.Black); Begin(); draw(front);
            batch.End(); device.SetRenderTarget(null);
        }
        int[] frames = { 45, 46, 47, 48, 49, 50, 52, 0, 0, 0 };
        int[] ticks = { 8, 5, 4, 5, 5, 4, 18, 4, 6, 14 };
        for (int shot = 0; shot < frames.Length; shot++)
        {
            p.frame = frames[shot];
            for (int tick = 0; tick < ticks[shot]; tick++) { updateHand(); update(); updateHead(); updateLeg(); }
            if (shot == 1)
            {
                long[] halves = new long[4];
                for (int pass = 0; pass < 2; pass++)
                {
                    RenderHalf(pass == 1); target.GetData(pixels);
                    for (int y = 0; y < 112; y++)
                        for (int x = 0; x < 224; x++)
                        {
                            Color color = pixels[y * 224 + x];
                            halves[pass * 2 + (x >= 81 ? 1 : 0)] += color.R + color.G + color.B;
                        }
                }
                Check(halves[0] > halves[1] * 4 && halves[3] > halves[2] * 4,
                    "arm loop back and front passes draw complementary halves around the wrist");
            }
            if (shot == 4)
            {
                for (int i = 0; i < 10; i++) { RenderHalf(false); RenderHalf(true); }
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 120; i++) { RenderHalf(false); RenderHalf(true); }
                Check(GC.GetAllocatedBytesForCurrentThread() == allocated,
                    "three arm loops in both depth passes allocate no steady managed memory");
                Check((int)renderer.GetProperty("SubmittedBatches", All).GetValue(null) == 1
                    && (int)renderer.GetProperty("SubmittedSprites", All).GetValue(null) <= 384,
                    "three arm halves, cylindrical light, and faint trails share one batch per depth pass");
                void RenderLeg(bool front)
                {
                    device.SetRenderTarget(target); device.Clear(Color.Black); Begin(); drawLeg(front);
                    batch.End(); device.SetRenderTarget(null);
                }
                RenderLeg(false); Color[] back = new Color[pixels.Length]; target.GetData(back);
                RenderLeg(true); target.GetData(pixels);
                Check(back.Any(c => c.R > 0) && pixels.Any(c => c.R > 0) && !back.SequenceEqual(pixels),
                    "broad leg rings draw distinct back and front halves");
                Check((int)renderer.GetProperty("SubmittedSprites", All).GetValue(null) <= 768
                    && (int)renderer.GetProperty("SubmittedBatches", All).GetValue(null) == 1,
                    "two broad leg rings, cylinders, and trails share one batch per depth pass");
                for (int i = 0; i < 10; i++) { RenderLeg(false); RenderLeg(true); }
                allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 120; i++) { RenderLeg(false); RenderLeg(true); }
                Check(GC.GetAllocatedBytesForCurrentThread() == allocated,
                    "leg rings and their trails allocate no steady managed memory");
            }
            if (shot == 6)
            {
                Array loops = (Array)typeof(Saria).GetField("psychicArmLoops", All).GetValue(saria);
                Check(loops.Length == 3 && loops.Cast<object>().All(loop =>
                    (bool)loop.GetType().GetField("Binding", All).GetValue(loop)),
                    "the final visual consists of the original three traveling arm rings");
                RenderHalf(true);
                Check((int)renderer.GetProperty("SubmittedSprites", All).GetValue(null) <= 512
                    && (int)renderer.GetProperty("SubmittedBatches", All).GetValue(null) == 1,
                    "bound rings keep their light and motion echoes in one batch per depth pass");
            }
            device.SetRenderTarget(target); device.Clear(new Color(30, 35, 44)); Begin();
            drawHead(false); draw(false); drawLeg(false);
            batch.Draw(feetTexture, p.Center + Vector2.UnitY, new Rectangle(0, p.frame * 80, 128, 80),
                Color.White, 0f, new Vector2(64, 40), 1f, SpriteEffects.None, 0f);
            foreach (Texture2D texture in new[] { body, horn, face, directionArm })
            {
                int height = texture.Height / 99;
                batch.Draw(texture, p.Center + Vector2.UnitY, new Rectangle(0, p.frame * height, texture.Width, height),
                    Color.White, 0f, new Vector2(texture.Width * .5f, height * .5f), 1f, SpriteEffects.None, 0f);
                if (texture == body) drawLeg(true);
            }
            Texture2D softened = getFrame(attackArm, p.frame, 99, out Rectangle region);
            if (softened != null) batch.Draw(softened, p.Center + Vector2.UnitY, region, Color.White, 0,
                region.Size() * .5f, 1f, SpriteEffects.None, 0f);
            draw(true); drawHead(true);
            batch.End(); device.SetRenderTarget(null);
            target.GetData(pixels);
            shots[shot] = new Texture2D(device, 224, 112); shots[shot].SetData(pixels);
        }
        using var preview = new RenderTarget2D(device, 1792, 672);
        device.SetRenderTarget(preview); device.Clear(new Color(30, 35, 44)); Begin();
        for (int i = 0; i < shots.Length; i++)
            batch.Draw(shots[i], new Vector2(i % 4 * 448, i / 4 * 224), null, Color.White, 0f,
                Vector2.Zero, 2f, SpriteEffects.None, 0f);
        batch.End(); device.SetRenderTarget(null);
        using (var file = File.Create("Performance/Temporary/Reports/PsychicCastSpriteReferences/ArmLoopPreview.png"))
            preview.SaveAsPng(file, 1792, 672);
        foreach (Texture2D shot in shots) shot.Dispose();
    }

    private static void CheckHandRingLight(GraphicsDevice device, SpriteBatch batch, Type renderer)
    {
        var light = (Action<Vector2, Vector2, float, float, float, int, float, float, float>)renderer.GetMethod("HandRingLightArc", All)
            .CreateDelegate(typeof(Action<Vector2, Vector2, float, float, float, int, float, float, float>));
        var begin = (Action<Vector2, float, float>)renderer.GetMethod("Begin", All).CreateDelegate(typeof(Action<Vector2, float, float>));
        var flush = (Action)renderer.GetMethod("Flush", All).CreateDelegate(typeof(Action));
        using var target = new RenderTarget2D(device, 192, 192);
        var transform = (Action<Matrix>)renderer.GetMethod("SetTransform", All).CreateDelegate(typeof(Action<Matrix>));
        Color[] pixels = new Color[192 * 192];
        Color background = new(30, 35, 44);
        void Render(float opacity)
        {
            device.SetRenderTarget(target); device.Clear(background);
            begin(new Vector2(96), 4f, 1f);
            transform(Matrix.Identity);
            light(Vector2.Zero, new Vector2(5.5f, 18f), 0f, .9f, opacity, 48, 0f, MathHelper.TwoPi, 0f);
            flush(); device.SetRenderTarget(null);
        }
        Render(.075f); target.GetData(pixels);
        int Delta(int x, int y) => pixels[y * 192 + x].R - background.R;
        Console.WriteLine($"Ring light: left={Delta(56, 96)}, right={Delta(136, 96)}, maximum={pixels.Max(c => c.R - background.R)}");
        Check(Delta(56, 96) > 0 && Delta(136, 96) > 0, "cylindrical light reaches both sides beyond the ring line");
        Check(Delta(32, 96) < Delta(48, 96) && Delta(160, 96) < Delta(144, 96),
            "both ends of the cylinder fade continuously toward empty space");
        Check(pixels.Max(c => c.R - background.R) < 42 && pixels.All(c => c.R >= background.R && c.G >= background.G && c.B >= background.B),
            "ring light stays faint and preserves the scene beneath it");
        string folder = "Performance/Temporary/Reports/PsychicRingLight";
        Directory.CreateDirectory(folder);
        using (var file = File.Create(folder + "/Cylinder.png")) target.SaveAsPng(file, 192, 192);
        for (int i = 0; i < 10; i++) Render(.075f);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++) Render(.075f);
        Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "ring light allocates no managed memory while drawing");
        Render(0f); target.GetData(pixels);
        Check(pixels.All(c => c == background), "faded ring light leaves no residual cylinder");
        var footLight = (Action<Vector2, Vector2, float, float, float, int, float, float, float>)renderer.GetMethod("FootRingLightArc", All)
            .CreateDelegate(typeof(Action<Vector2, Vector2, float, float, float, int, float, float, float>));
        device.SetRenderTarget(target); device.Clear(background);
        begin(new Vector2(96), 4f, 1f); transform(Matrix.Identity);
        footLight(Vector2.Zero, new Vector2(18f, 5.5f), 0f, 1.3f, .06f, 48, 0f, MathHelper.TwoPi, 0f);
        flush(); device.SetRenderTarget(null); target.GetData(pixels);
        Check(Delta(96, 56) > 0 && Delta(96, 136) > 0 && Delta(96, 32) < Delta(96, 48),
            "leg cylinders extend and fade vertically above and below the horizontal ring");
        Check(pixels.Max(c => c.R - background.R) < 36, "leg cylinder stays faint enough to see the body through it");
        using (var file = File.Create(folder + "/FootCylinder.png")) target.SaveAsPng(file, 192, 192);

    }

    private delegate Texture2D ArmFrame(Texture2D source, int frame, int count, out Rectangle rectangle);
    private delegate Texture2D StyledArmFrame(Texture2D source, int frame, int count, int form, out Rectangle rectangle);

    private static void CheckElementalArmStyles(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        const string output = "Performance/Temporary/Reports/ElementalArmVisuals";
        Directory.CreateDirectory(output);
        Type type = typeof(SariaAttackArmVisuals);
        var original = (ArmFrame)type.GetMethod("GetFrame", All).CreateDelegate(typeof(ArmFrame));
        var styled = (StyledArmFrame)type.GetMethod("GetStyledFrame", All).CreateDelegate(typeof(StyledArmFrame));
        var draw = (Action<Projectile, Texture2D, int, Color>)type.GetMethod("Draw", All)
            .CreateDelegate(typeof(Action<Projectile, Texture2D, int, Color>));
        var p = new Projectile { active = true, whoAmI = 991, type = 600, width = 128, height = 80,
            frame = 48, scale = 2f, oldPos = new Vector2[3] };
        GameMain.projFrames[600] = 99;
        Color background = new(72, 77, 89);
        FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All);
        object savedClock = clock.GetValue(null);
        using var comparison = new RenderTarget2D(device, 512, 512);
        Color[] Read(Texture2D texture) { var data = new Color[texture.Width * texture.Height]; texture.GetData(data); return data; }
        Color[] Crop(Texture2D texture, Rectangle area)
        {
            Color[] data = Read(texture), crop = new Color[area.Width * area.Height];
            for (int y = 0; y < area.Height; y++) Array.Copy(data, (area.Y + y) * texture.Width + area.X, crop, y * area.Width, area.Width);
            return crop;
        }
        double Variation(Color[] data, int width)
        {
            double edges = 0, energy = 0;
            for (int i = 0; i < data.Length; i++)
            {
                Vector3 value = data[i].ToVector3(); energy += value.X + value.Y + value.Z;
                if (i % width != 0) edges += Vector3.Distance(value, data[i - 1].ToVector3());
                if (i >= width) edges += Vector3.Distance(value, data[i - width].ToVector3());
            }
            return edges / energy;
        }
        void Begin() => batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
            DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
        for (int side = 0; side < 2; side++)
        {
            p.spriteDirection = side == 0 ? -1 : 1;
            var sources = new Texture2D[3];
            var previous = new Texture2D[3];
            var previousFrames = new Rectangle[3];
            int[] forms = { 2, 4, 6 };
            for (int row = 0; row < forms.Length; row++)
            {
                int form = forms[row];
                using var stream = File.OpenRead($"Items/Strange/{form + 1}SariaAnimations/{form + 1}SariaCharging{(side == 0 ? "Left" : "Right")}Mask1.png");
                Texture2D source = sources[row] = Texture2D.FromStream(device, stream);
                Texture2D result = styled(source, 48, 99, form, out Rectangle area);
                Check(area.Size() == new Vector2(136, 88), $"elemental arm {form}, side {side} retains its authored alignment");
                Check(styled(source, 0, 99, form, out _) == null, "elemental effects are absent on empty arm frames");
                previous[row] = form == 6 ? source : original(source, 48, 99, out _);
                previousFrames[row] = form == 6 ? new Rectangle(0, 48 * 80, 128, 80) : area;
                Color[] actual = Crop(result, area);
                Color[] old = form == 6 ? null : Crop(previous[row], area);
                if (form == 2 || form == 4) Check(actual.SequenceEqual(old), "elemental arm uses the unchanged first-form soft-gradient treatment with its own source colors");
                if (form == 4)
                {
                    double before = Variation(old, area.Width), after = Variation(actual, area.Width);
                    Check(Math.Abs(after - before) < .0001, "gemstone gradient now matches the first-form baseline treatment");
                    Vector3 priorHue = Vector3.Zero, nextHue = Vector3.Zero;
                    for (int i = 0; i < actual.Length; i++) { priorHue += old[i].ToVector3(); nextHue += actual[i].ToVector3(); }
                    Check(Vector3.Distance(Vector3.Normalize(priorHue), Vector3.Normalize(nextHue)) < .04f,
                        "gemstone smoothing preserves the authored purple color balance");
                }
                object prepared = type.GetMethod("GetPrepared", All).Invoke(null, new object[] { source, 99, form });
                Texture2D accent = (Texture2D)prepared.GetType().GetField("Accent", All).GetValue(prepared);
                if (form == 6)
                {
                    Color[] baseline = Crop(original(source, 48, 99, out _), area);
                    Check(actual.SequenceEqual(baseline) && actual.All(c => c.A == 0),
                        "ghost uses the first-form additive gradient while retaining its own source colors");
                    Check(accent != null && Crop(accent, area).Any(c => c.A > 0 && c.R < c.A / 4),
                        "ghost aura is a dark translucent silhouette, not an additive white glow");
                }
                if (form == 2)
                {
                    Color[] colors = Crop(source, new Rectangle(0, 48 * 80, 128, 80)), flames = Crop(accent, area);
                    int selected = 0;
                    for (int y = 0; y < 80; y++)
                        for (int x = 0; x < 128; x++)
                        {
                            Color c = colors[y * 128 + x], flame = flames[(y + 4) * 136 + x + 4];
                            bool hot = c.A > 0 && c.R >= 180 && c.G >= 95 && c.R >= c.G && c.G > c.B;
                            bool visible = flame.R + flame.G + flame.B > 0;
                            if (hot && !visible) throw new InvalidOperationException("Fire arm shimmer lost a hot source pixel.");
                            if (visible && (flame.R < flame.G || flame.G < flame.B))
                                throw new InvalidOperationException($"Fire shimmer introduced a color outside its warm source ramp: {flame} at {x},{y}.");
                            if (visible) selected++;
                        }
                    Check(selected > colors.Count(c => c.A > 0 && c.R >= 180 && c.G >= 95 && c.R >= c.G && c.G > c.B),
                        "fire shimmer softens the hot source colors rather than repeating their hard pixel edges");
                }
                p.Center = new Vector2(256, 256);
                void Render()
                {
                    device.SetRenderTarget(target); device.Clear(background); Begin();
                    draw(p, source, form, Color.White); batch.End(); device.SetRenderTarget(null);
                }
                for (int i = 0; i < 10; i++) Render();
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 120; i++) Render();
                Check(GC.GetAllocatedBytesForCurrentThread() == allocated,
                    $"elemental arm {form}, side {side} draws without steady managed allocations");
                if (form == 2)
                {
                    clock.SetValue(null, (uint)0); Render(); Color[] first = Read(target);
                    clock.SetValue(null, (uint)5); Render(); Color[] same = Read(target);
                    clock.SetValue(null, (uint)6); Render(); Color[] next = Read(target);
                    Check(first.SequenceEqual(same) && !first.SequenceEqual(next),
                        "fire arm follows the hair/Rova six-tick flame flicker cadence");
                }
                p.alpha = 255; Render();
                Check(Read(target).All(c => c == background), "faded Saria leaves no elemental arm accent behind");
                p.alpha = 0;
            }
            device.SetRenderTarget(comparison); device.Clear(background); Begin();
            for (int row = 0; row < forms.Length; row++)
            {
                p.Center = new Vector2(128, 80 + row * 170);
                Rectangle crop = previousFrames[row];
                batch.Draw(previous[row], p.Center + Vector2.UnitY, crop, Color.White, 0,
                    crop.Size() * .5f, p.scale, SpriteEffects.None, 0f);
                p.Center += new Vector2(256, 0);
                draw(p, sources[row], forms[row], Color.White);
            }
            batch.End(); device.SetRenderTarget(null);
            using (var file = File.Create(output + $"/ArmComparison{(side == 0 ? "Left" : "Right")}.png")) comparison.SaveAsPng(file, 512, 512);
            foreach (Texture2D source in sources) source.Dispose();
        }
        using (var stream = File.OpenRead("Items/Strange/6SariaAnimations/6SariaChargingLeftMask1.png"))
        using (var bugLeft = Texture2D.FromStream(device, stream))
        {
            Texture2D current = original(bugLeft, 48, 99, out Rectangle before);
            Texture2D unchanged = styled(bugLeft, 48, 99, 5, out Rectangle after);
            Check(ReferenceEquals(current, unchanged) && before == after,
                "the separate left-facing bug arm retains its own texture and existing treatment");
        }
        clock.SetValue(null, savedClock);
    }

    private static void CheckChargingArms(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        var draw = (Action<Projectile, Texture2D, int, Color>)typeof(SariaAttackArmVisuals).GetMethod("DrawCharging", All)
            .CreateDelegate(typeof(Action<Projectile, Texture2D, int, Color>));
        var styled = (StyledArmFrame)typeof(SariaAttackArmVisuals).GetMethod("GetChargingFrame", All).CreateDelegate(typeof(StyledArmFrame));
        var p = new Projectile { type = 600, whoAmI = 992, width = 48, height = 78, frame = 8, scale = 2f, oldPos = new Vector2[3] };
        GameMain.projFrames[600] = 99;
        Color background = new(72, 77, 89);
        using var preview = new RenderTarget2D(device, 1024, 784);
        var sources = new Texture2D[14];
        void Begin() => batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
            DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
        for (int form = 0; form < 7; form++)
            for (int side = 0; side < 2; side++)
            {
                using var stream = File.OpenRead($"Items/Strange/{form + 1}SariaAnimations/{form + 1}SariaCharging{(side == 0 ? "Left" : "Right")}Mask1.png");
                Texture2D source = sources[form * 2 + side] = Texture2D.FromStream(device, stream);
                Texture2D smooth = styled(source, 8, 99, form, out Rectangle area);
                Check(smooth != null && area.Size() == new Vector2(136, 88), $"charging form {form + 1}, side {side}: softened mask retains authored frame alignment");
                Check(styled(source, 0, 99, form, out _) == null, "empty charging frame stays empty");
                var raw = new Color[source.Width * source.Height]; source.GetData(raw);
                var energyColors = raw.Skip(9 * 80 * 128).Take(80 * 128).Where(c => c.A > 0)
                    .Select(c => c.PackedValue & 0x00ffffff).ToHashSet();
                var result = new Color[smooth.Width * smooth.Height]; smooth.GetData(result);
                Vector3 before = Vector3.Zero, after = Vector3.Zero;
                for (int y = 0; y < 80; y++) for (int x = 0; x < 128; x++)
                {
                    Color c = raw[(8 * 80 + y) * 128 + x];
                    if (energyColors.Contains(c.PackedValue & 0x00ffffff)) before += c.ToVector3() * (c.A / 255f);
                }
                for (int y = 0; y < area.Height; y++) for (int x = 0; x < area.Width; x++)
                    after += result[(area.Y + y) * smooth.Width + x].ToVector3();
                Check(result.Any(c => c.A == 255), "charging arm retains a solid center instead of only additive transparency");
                p.Center = new Vector2(256); p.spriteDirection = side == 0 ? -1 : 1;
                void Render()
                {
                    device.SetRenderTarget(target); device.Clear(background); Begin(); draw(p, source, form, Color.White);
                    batch.End(); device.SetRenderTarget(null);
                }
                for (int i = 0; i < 5; i++) Render();
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 30; i++) Render();
                Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "warmed charging-arm draw has no managed allocations");
            }
        device.SetRenderTarget(preview); device.Clear(background); Begin();
        for (int form = 0; form < 7; form++)
            for (int side = 0; side < 2; side++)
            {
                Texture2D source = sources[form * 2 + side];
                p.Center = new Vector2(side * 512 + 128, form * 112 + 62); p.spriteDirection = side == 0 ? -1 : 1;
                batch.Draw(source, p.Center + Vector2.UnitY, new Rectangle(0, 8 * 80, 128, 80), Color.White, 0f,
                    new Vector2(64, 40), p.scale, SpriteEffects.None, 0f);
                p.Center += new Vector2(256, 0); draw(p, source, form, Color.White);
            }
        batch.End(); device.SetRenderTarget(null);
        using (var file = File.Create("Performance/Temporary/Reports/PsychicCastTrails/ChargingArmComparison.png")) preview.SaveAsPng(file, 1024, 784);
        foreach (Texture2D source in sources) source.Dispose();
    }

    private static void CheckAttackArms(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        var getFrame = (ArmFrame)typeof(SariaAttackArmVisuals).GetMethod("GetFrame", All).CreateDelegate(typeof(ArmFrame));
        var sources = new Texture2D[12];
        var softened = new Texture2D[12];
        var frames = new Rectangle[12];
        for (int form = 1; form <= 6; form++)
            for (int side = 0; side < 2; side++)
            {
                int index = (form - 1) * 2 + side;
                using var stream = File.OpenRead($"Items/Strange/{form}SariaAnimations/{form}SariaCharging{(side == 0 ? "Left" : "Right")}Mask1.png");
                Texture2D source = sources[index] = Texture2D.FromStream(device, stream);
                softened[index] = getFrame(source, 48, 99, out frames[index]);
                Check(softened[index] != null && frames[index].Size() == new Vector2(136, 88),
                    $"form {form}, side {side} retains frame alignment with padded soft edges");
                Check(getFrame(source, 0, 99, out _) == null, "empty attack frames remain empty");
                var input = new Color[source.Width * source.Height]; source.GetData(input);
                var output = new Color[softened[index].Width * softened[index].Height]; softened[index].GetData(output);
                int expanded = 0;
                Vector3 before = Vector3.Zero, after = Vector3.Zero;
                int visibleFrames = 0;
                for (int frame = 0; frame < 99; frame++)
                {
                    Texture2D cached = getFrame(source, frame, 99, out Rectangle region);
                    bool occupied = false;
                    for (int y = 0; y < 80; y++)
                        for (int x = 0; x < 128; x++) occupied |= input[(frame * 80 + y) * 128 + x].A > 0;
                    Check((cached != null) == occupied, $"form {form}, side {side}, frame {frame}: visibility retained");
                    if (occupied) visibleFrames++;
                }
                Check(softened[index].Height == visibleFrames * 88, "cache stores only occupied frames");
                Rectangle crop = frames[index];
                for (int y = 0; y < 88; y++)
                    for (int x = 0; x < 136; x++)
                    {
                        Color result = output[(crop.Y + y) * 136 + x];
                        Color original = x >= 4 && x < 132 && y >= 4 && y < 84
                            ? input[(48 * 80 + y - 4) * 128 + x - 4] : Color.Transparent;
                        before += original.ToVector3(); after += result.ToVector3();
                        if (original.A == 0 && result.ToVector3().LengthSquared() > 0) expanded++;
                        if (result.A != 0) throw new InvalidOperationException("Arm gradient must use the Locator's additive alpha.");
                    }
                Check(expanded > 20, "soft gradient extends beyond the hard original silhouette");
                Check(Vector3.Distance(Vector3.Normalize(before), Vector3.Normalize(after)) < 0.04f,
                    "softening preserves the form's original overall hue");
                long beforeAllocation = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 100; i++) getFrame(source, 48, 99, out _);
                Check(GC.GetAllocatedBytesForCurrentThread() == beforeAllocation, "warmed arm frame lookup allocates nothing");
            }
        for (int side = 0; side < 2; side++)
        {
            device.SetRenderTarget(target); device.Clear(new Color(30, 35, 44));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
            for (int form = 0; form < 6; form++)
            {
                int i = form * 2 + side;
                Vector2 position = new(128, 42 + form * 82);
                batch.Draw(sources[i], position, new Rectangle(0, 48 * 80, 128, 80), Color.White, 0,
                    new Vector2(64, 40), 2f, SpriteEffects.None, 0);
                batch.Draw(softened[i], position + new Vector2(256, 0), frames[i], Color.White, 0,
                    new Vector2(68, 44), 2f, SpriteEffects.None, 0);
            }
            batch.End(); device.SetRenderTarget(null);
            string folder = "Performance/Temporary/Reports/PsychicArms"; Directory.CreateDirectory(folder);
            using var file = File.Create(folder + $"/ArmComparison{side}.png"); target.SaveAsPng(file, 512, 512);
        }
        var drawArm = (Action<Projectile, Texture2D, Rectangle, Color>)typeof(SariaMod.SariaDrawingExtensions)
            .GetMethod("DrawAttackArm", All).CreateDelegate(typeof(Action<Projectile, Texture2D, Rectangle, Color>));
        GameMain.projFrames[600] = 99;
        var armProjectile = new Projectile { active = true, whoAmI = 990, type = 600, frame = 48,
            width = 128, height = 80, scale = 2f, oldPos = new Vector2[3] };
        armProjectile.Center = new Vector2(300, 230);
        Color background = new(30, 35, 44);
        Color[] DrawArm(float travel, string file)
        {
            armProjectile.velocity = new Vector2(travel, 0);
            armProjectile.oldPos[0] = armProjectile.position;
            armProjectile.oldPos[1] = armProjectile.position - new Vector2(travel, 0);
            armProjectile.oldPos[2] = armProjectile.position - new Vector2(travel * 2, 0);
            device.SetRenderTarget(target); device.Clear(background);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
            drawArm(armProjectile, softened[0], frames[0], Color.White);
            batch.End(); device.SetRenderTarget(null);
            var image = new Color[512 * 512]; target.GetData(image);
            if (file != null)
            {
                using var output = File.Create("Performance/Temporary/Reports/PsychicCast/" + file);
                target.SaveAsPng(output, 512, 512);
            }
            return image;
        }
        Directory.CreateDirectory("Performance/Temporary/Reports/PsychicCast");
        Color[] still = DrawArm(0f, "ArmStill.png"), moving = DrawArm(60f, "ArmShortTrail.png");
        int firstStill = 512, firstMoving = 512;
        long stillLight = 0, movingLight = 0;
        for (int i = 0; i < still.Length; i++)
        {
            if (still[i] != background) firstStill = Math.Min(firstStill, i % 512);
            if (moving[i] != background) firstMoving = Math.Min(firstMoving, i % 512);
            stillLight += still[i].R + still[i].G + still[i].B - background.R - background.G - background.B;
            movingLight += moving[i].R + moving[i].G + moving[i].B - background.R - background.G - background.B;
        }
        Check(firstMoving < firstStill && firstStill - firstMoving <= 13,
            "fast movement adds only a short arm trail capped at six scaled pixels");
        Check(movingLight > stillLight && movingLight < stillLight * 1.18,
            "two faint arm echoes retain the base colors without the old stacked brightness");
        Check(DrawArm(400f, null).SequenceEqual(still), "teleports do not stretch the arm trail across the screen");
        foreach (Texture2D source in sources) source.Dispose();
    }
}
