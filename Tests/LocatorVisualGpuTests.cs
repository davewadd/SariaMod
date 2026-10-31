using System;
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
using SariaMod.Items.Strange;
using SariaMod.Dusts;
using Terraria.ModLoader;
using SariaMod.Performance;
using Terraria;
using GameMain = Terraria.Main;
using Psychic = SariaMod.Items.Strange.Psychic;

internal static class LocatorVisualGpuTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const string Output = "Performance/Temporary/Reports/PsychicAttack";

    public static int Main()
    {
        if (Environment.GetEnvironmentVariable("SARIA_GPU_FILTER") == "psychic")
            return PsychicSpriteGpuTests.Main();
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
        try { Run(native); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        Console.WriteLine("PASS: " + message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string native)
    {
        Directory.CreateDirectory(Output);
        NativeLibrary.SetDllImportResolver(typeof(Game).Assembly, (name, assembly, search) =>
        {
            string path = Path.Combine(native, Path.GetFileNameWithoutExtension(name) + ".dll");
            return File.Exists(path) ? NativeLibrary.Load(path) : IntPtr.Zero;
        });
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetFullPath(Output));
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetFullPath(Output));
        using var game = new Game();
        using var manager = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = 800, PreferredBackBufferHeight = 500 };
        // Creating the device leaves FNA's window hidden; do not run its event loop.
        ((IGraphicsDeviceManager)manager).CreateDevice();
        GraphicsDevice device = manager.GraphicsDevice;
        using var batch = new SpriteBatch(device);
        using var target = new RenderTarget2D(device, 800, 500, false, SurfaceFormat.Color, DepthFormat.None);
        using var content = new Microsoft.Xna.Framework.Content.ContentManager(game.Services,
            @"C:\Program Files (x86)\Steam\steamapps\common\Terraria\Content");
        Texture2D pixel = content.Load<Texture2D>("Images/MagicPixel");
        Console.WriteLine($"Native MagicPixel texture: {pixel.Width}x{pixel.Height}");
        using var stream = File.OpenRead("Dusts/PsychicShimmerDust.png");
        using var shimmer = Texture2D.FromStream(device, stream);
        GameMain.spriteBatch = batch; GameMain.screenWidth = 800; GameMain.screenHeight = 500;
        GameMain.screenPosition = Vector2.Zero; GameMain.dedServ = false; GameMain.netMode = 0;
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(device) { Zoom = Vector2.One };
        Console.WriteLine($"Locator GPU fixture: viewport={device.Viewport}, view={GameMain.GameViewMatrix.TransformationMatrix}");
        MethodInfo light = typeof(Lighting).GetMethod("AddLight", All, null, new[] { typeof(Vector2), typeof(Vector3) }, null);
        Action<Vector2, Vector3> ignoreLight = (position, color) => { };
        HookEndpointManager.Add(light, ignoreLight);
        MethodInfo lightRgb = typeof(Lighting).GetMethod("AddLight", All, null,
            new[] { typeof(Vector2), typeof(float), typeof(float), typeof(float) }, null);
        Action<Vector2, float, float, float> ignoreLightRgb = (position, r, g, b) => { };
        HookEndpointManager.Add(lightRgb, ignoreLightRgb);
        var nativeShimmer = new PsychicShimmerDust();
        typeof(ModDust).GetProperty("Type", All).SetValue(nativeShimmer, 400);
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(PsychicShimmerDust)).GetProperty("Instance", All).SetValue(null, nativeShimmer);
        GameMain.dust = Enumerable.Range(0, GameMain.maxDust).Select(i => new Dust { dustIndex = i }).ToArray();
        GameMain.gameMenu = false;
        MethodInfo newDust = typeof(Dust).GetMethod("NewDustPerfect", All);
        Func<Vector2, int, Vector2?, int, Color, float, Dust> createDust = (p, type, v, a, c, scale) =>
        {
            var dust = new Dust { active = true, type = type };
            nativeShimmer.OnSpawn(dust); dust.position = p; return dust;
        };
        HookEndpointManager.Add(newDust, createDust);
        uint renderTick = 0;
        float animationTime = 0f;
        FieldInfo timeField = typeof(GameMain).GetField("GlobalTimeWrappedHourly", All);
        MethodInfo timeGetter = typeof(GameMain).GetProperty("GlobalTimeWrappedHourly", All)?.GetGetMethod(true);
        Func<float> readTime = () => animationTime;
        if (timeField == null) HookEndpointManager.Add(timeGetter, readTime);
        try
        {
            LocatorTrailPerformanceTests.Run();
            Type visuals = typeof(Locator).Assembly.GetType("SariaMod.Items.Strange.LocatorShimmerVisuals", true);
            MethodInfo draw = visuals.GetMethod("DrawVisuals", All);
            MethodInfo updateRings = visuals.GetMethod("UpdateRings", All);
            MethodInfo drawTail = typeof(LocatorTrailRenderer).GetMethod("Draw", All);
            Color background = new Color(18, 23, 34);
            Color[] Render(Projectile projectile, string name, bool tailOnly, int age = 28, bool ringsOnly = false, int onlyLayer = -1)
            {
                typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, ++renderTick);
                animationTime = age / 60f;
                timeField?.SetValue(null, animationTime);
                device.SetRenderTarget(target); device.Clear(background);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
                if (tailOnly) drawTail.Invoke(null, new object[] { projectile });
                else
                {
                    object instance = Activator.CreateInstance(visuals, true);
                    visuals.GetField("age", All).SetValue(instance, age + 1);
                    visuals.GetField("effectUpdates", All).SetValue(instance, age * 2);
                    projectile.timeLeft = 500 - age * 2;
                    updateRings.Invoke(instance, new object[] { projectile });
                    if (!ringsOnly) draw.Invoke(instance, new object[] { projectile, pixel, shimmer });
                    var patterns = (Array)visuals.GetField("rings", All).GetValue(instance);
                    for (int layer = 0; layer < patterns.Length; layer++)
                    {
                        if (onlyLayer >= 0 && onlyLayer != layer) continue;
                        object pattern = patterns.GetValue(layer);
                        var particles = (Dust[])pattern.GetType().GetField("Particles", All).GetValue(pattern);
                        if (particles == null) continue;
                        foreach (Dust dust in particles)
                            if (dust.active)
                                batch.Draw(shimmer, dust.position - GameMain.screenPosition, dust.frame,
                                    nativeShimmer.GetAlpha(dust, Color.White).Value, dust.rotation,
                                    new Vector2(4f), dust.scale, SpriteEffects.None, 0f);
                    }
                    visuals.GetMethod("Clear", All).Invoke(instance, null);
                }
                // A sprite after the ribbon confirms its batch has been resumed.
                batch.Draw(pixel, new Rectangle(400, 400, 2, 2), Color.White);
                batch.End(); device.SetRenderTarget(null);
                Color[] data = new Color[800 * 500]; target.GetData(data);
                using var png = File.Create(Path.Combine(Output, name + ".png")); target.SaveAsPng(png, 800, 500);
                Vector2 marker = Vector2.Transform(new Vector2(400.5f, 400.5f), GameMain.GameViewMatrix.TransformationMatrix);
                Color markerColor = data[(int)marker.Y * 800 + (int)marker.X];
                if (markerColor != Color.White) Console.WriteLine($"Batch marker: screen={marker}, actual={markerColor}");
                Check(markerColor == Color.White, name + " restores sprite drawing after the ribbon");
                return data;
            }
            var straight = new Projectile { width = 100, height = 100, Center = new Vector2(700, 250),
                oldPos = new Vector2[100] };
            for (int i = 0; i < 100; i++) straight.oldPos[i] = straight.position - new Vector2((i + 1) * 5f, 0f);
            Color[] straightPixels = Render(straight, "StraightTail", true);
            typeof(PerformanceProfiler).GetField("_initialized", All).SetValue(null, true);
            PerformanceProfiler.Enabled = false;
            PerformanceProfiler.Reset();
            Color[] unmeasured = Render(straight, "LocatorUnmeasured", false);
            PerformanceProfiler.Enabled = true;
            PerformanceProfiler.Reset();
            Color[] measured = Render(straight, "LocatorMeasured", false);
            Check(unmeasured.SequenceEqual(measured), "locator measurement preserves every rendered pixel");
            long[] renderTicks = (long[])typeof(PerformanceProfiler).GetField("CurrentRenderCategoryTicks", All).GetValue(null);
            foreach (PerformanceCategory category in Enum.GetValues<PerformanceCategory>().Where(c => c >= PerformanceCategory.LocatorVisualDraw && c <= PerformanceCategory.LocatorTrailLighting
                && c != PerformanceCategory.LocatorTriangleDraw && c != PerformanceCategory.LocatorRingDraw))
                Check(renderTicks[(int)category] > 0, "real GPU draw reaches " + category);
            Check(Enumerable.Range(260, 425).All(x => straightPixels[250 * 800 + x].R > background.R + 3),
                "tail center stays continuous through every old-position joint");
            int core = straightPixels[250 * 800 + 650].R - background.R;
            int halo = straightPixels[261 * 800 + 650].R - background.R;
            int edge = straightPixels[272 * 800 + 650].R - background.R;
            Console.WriteLine($"Tail fade GPU: center={core}, halo11px={halo}, outside22px={edge}");
            Check(core > halo && halo > 3 && edge == 0, "outer tail glow is visible and fades smoothly to the background");
            Check(straightPixels[250 * 800 + 205].R < straightPixels[250 * 800 + 450].R,
                "tail fades toward its far end");

            var curve = new Projectile { width = 100, height = 100, Center = new Vector2(560, 260), oldPos = new Vector2[100] };
            for (int i = 0; i < 100; i++)
            {
                float angle = -(i + 1) * MathHelper.TwoPi / 240f;
                curve.oldPos[i] = new Vector2(496, 260) + angle.ToRotationVector2() * 64f - curve.Size * 0.5f;
            }
            Color[] curvedPixels = Render(curve, "LoopTail", true);
            Check(Enumerable.Range(4, 85).All(i =>
            {
                Vector2 center = new Vector2(496, 260) + (-i * MathHelper.TwoPi / 240f).ToRotationVector2() * 64f;
                return curvedPixels[(int)MathF.Round(center.Y) * 800 + (int)MathF.Round(center.X)].R > background.R + 3;
            }), "small circle retains an unbroken tail around the bend");
            foreach (int age in new[] { 12, 28, 48, 64 }) Render(curve, "LoopAge" + age, false, age);
            foreach (int age in new[] { 12, 28, 48, 64 }) Render(straight, "FlightAge" + age, false, age);

            var ringOnly = new Projectile { width = 100, height = 100, Center = new Vector2(400, 250), oldPos = new Vector2[100] };
            foreach (int age in new[] { 0, 6, 12, 24, 36, 42, 48, 60, 72, 84, 96, 108, 120, 144 })
            {
                Color[] combined = Render(ringOnly, "ShimmerRingsAge" + age, false, age, true);
                Check(combined[250 * 800 + 400] == background, "rings leave the center hollow at age " + age);
                if (age == 0) continue;
                for (int layer = 0; layer < 2; layer++)
                {
                    Color[] ringPixels = Render(ringOnly, $"RingLayer{layer}Age{age}", false, age, true, layer);
                    int ringAge = (age - layer * 36) % 72;
                    bool visible = age >= layer * 36 && ringAge > 0;
                    int pixels = Enumerable.Range(160, 180).Sum(y => Enumerable.Range(310, 180)
                        .Count(x => ringPixels[y * 800 + x] != background));
                    Check(visible ? pixels > 0 : pixels == 0, "native ring fade and restart render correctly for layer " + layer + " age " + age);
                }
                if (age >= 42)
                {
                    int widestClearGap = 0;
                    for (int ray = 0; ray < 16; ray++)
                    {
                        Vector2 direction = (ray * MathHelper.TwoPi / 16f).ToRotationVector2();
                        float[] boundaries = new float[2];
                        for (int layer = 0; layer < 2; layer++)
                        {
                            int ringAge = (age - layer * 36) % 72;
                            float radius = 20f + 45f * ringAge / 72f;
                            float rotation = ringAge * MathHelper.TwoPi / (layer == 0 ? 96f : 120f) + layer * MathHelper.PiOver4;
                            Vector2 local = direction.RotatedBy(-rotation);
                            boundaries[layer] = radius / (Math.Abs(local.X) + 0.75f * Math.Abs(local.Y));
                        }
                        int clearGap = 0;
                        for (float distance = Math.Min(boundaries[0], boundaries[1]) + 5f;
                            distance < Math.Max(boundaries[0], boundaries[1]) - 5f; distance++)
                        {
                            Vector2 point = ringOnly.Center + direction * distance;
                            if (combined[(int)MathF.Round(point.Y) * 800 + (int)MathF.Round(point.X)] == background) clearGap++;
                        }
                        widestClearGap = Math.Max(widestClearGap, clearGap);
                    }
                    Check(widestClearGap >= 3, "independently rotating rings retain visible open space at age " + age);
                }
            }
            GameMain.GameViewMatrix.Zoom = new Vector2(1.5f);
            Color[] zoomed = Render(curve, "ZoomedLoop", true);
            Vector2 zoomedPoint = Vector2.Transform(new Vector2(496, 260) + (-0.3f).ToRotationVector2() * 64f,
                GameMain.GameViewMatrix.TransformationMatrix);
            Check(zoomed[(int)MathF.Round(zoomedPoint.Y) * 800 + (int)MathF.Round(zoomedPoint.X)].R > background.R + 20,
                "ribbon follows the game's camera zoom");
            GameMain.GameViewMatrix.Zoom = Vector2.One;

            var empty = new Projectile { Center = new Vector2(700, 250), oldPos = new Vector2[100] };
            Check(Render(empty, "EmptyTrail", true)[250 * 800 + 699] == background,
                "uninitialized history does not draw a streak to world origin");
            straight.oldPos[0] -= new Vector2(1000, 0);
            Check(Render(straight, "TeleportedTrail", true)[250 * 800 + 650] == background,
                "teleport discontinuities do not produce a long connecting streak");
        }
        finally
        {
            HookEndpointManager.Remove(light, ignoreLight);
            HookEndpointManager.Remove(lightRgb, ignoreLightRgb);
            HookEndpointManager.Remove(newDust, createDust);
            if (timeField == null) HookEndpointManager.Remove(timeGetter, readTime);
        }
    }

}
