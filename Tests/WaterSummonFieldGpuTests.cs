using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

internal static class WaterSummonFieldGpuLoader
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
        try { Run(native, args.Length == 2 && args[0] == "--package" ? args[1] : null, args.Contains("--inspect-water")); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string native, string package, bool inspectWater)
    {
        NativeLibrary.SetDllImportResolver(typeof(Game).Assembly, (name, assembly, search) =>
        {
            string path = Path.Combine(native, Path.GetFileNameWithoutExtension(name) + ".dll");
            return File.Exists(path) ? NativeLibrary.Load(path) : IntPtr.Zero;
        });
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        if (package != null) WaterSummonFieldGpuTests.VerifyPackedShader(package);
        else WaterSummonFieldGpuTests.Run(inspectWater);
    }
}

internal static partial class WaterSummonFieldGpuTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private delegate void DrawSurface(SpriteBatch batch, Effect effect, Texture2D water, Texture2D caustic, Texture2D body,
        Vector2 center, float radius, ulong tick, bool foreground, float opacity, Vector4[] ripples, Terraria.Projectile source);
    private static int checks;
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + label);
        checks++;
        Console.WriteLine("PASS: " + label);
    }

    private static void CheckChargeBoundary(Func<float, ulong, Color[]> capture, Vector2 center)
    {
        Type geometry = typeof(SariaMod.Items.Sapphire.WaterSummon).Assembly
            .GetType("SariaMod.Items.Sapphire.WaterSummonPulseVisuals", true);
        var surface = (Func<float, float, ulong, float>)geometry.GetMethod("FieldSurfaceRadius", All)
            .CreateDelegate(typeof(Func<float, float, ulong, float>));
        var visualRadius = (Func<float, float>)geometry.GetMethod("FieldVisualRadius", All)
            .CreateDelegate(typeof(Func<float, float>));
        float radius = visualRadius(304f);
        foreach (ulong tick in new ulong[] { 0, 60, 180 })
        {
            Color[] before = capture(304f, tick), after = capture(radius, tick);
            int addedPixels = after.Where((p, i) => p.A > 5 && before[i].A == 0).Count();
            int inside = 0, outside = 0;
            for (int i = 0; i < 64; i++)
            {
                float angle = MathHelper.TwoPi * i / 64f;
                float boundary = surface(radius, angle, tick);
                foreach (float offset in new[] { -3f, 2.5f })
                {
                    Vector2 point = center + angle.ToRotationVector2() * (boundary + offset);
                    byte alpha = after[(int)Math.Round(point.Y) * 800 + (int)Math.Round(point.X)].A;
                    if (offset < 0f && alpha > 0) inside++;
                    if (offset > 0f && alpha > 0) outside++;
                }
            }
            Console.WriteLine($"Charge contour GPU: tick={tick}, added edge pixels={addedPixels}, inside={inside}, outside={outside}.");
            Check(radius == 306f && addedPixels > 1000 && inside == 64 && outside == 0,
                "two-pixel visual extension and charge contour agree with the compiled water edge, tick=" + tick);
        }
    }

    private static double PatternCorrelation(Color[] pixels, Vector2 center, int dx, int dy)
    {
        double sumA = 0, sumB = 0, sumAA = 0, sumBB = 0, sumAB = 0;
        int count = 0;
        for (int y = 100; y < 520; y++)
        for (int x = 180; x < 620; x++)
        {
            int otherX = x + dx, otherY = y + dy;
            if (otherX < 0 || otherX >= 800 || otherY < 0 || otherY >= 640
                || Vector2.DistanceSquared(new Vector2(x, y), center) > 210f * 210f
                || Vector2.DistanceSquared(new Vector2(otherX, otherY), center) > 210f * 210f) continue;
            double a = pixels[y * 800 + x].R, b = pixels[otherY * 800 + otherX].R;
            sumA += a; sumB += b; sumAA += a * a; sumBB += b * b; sumAB += a * b;
            count++;
        }
        return (sumAB - sumA * sumB / count)
            / Math.Sqrt((sumAA - sumA * sumA / count) * (sumBB - sumB * sumB / count));
    }

    internal static void VerifyPackedShader(string path)
    {
        Type packageType = typeof(Terraria.Main).Assembly.GetType("Terraria.ModLoader.Core.TmodFile", true);
        object package = Activator.CreateInstance(packageType, All, null, new object[] { path, null, null }, null);
        using var opened = (IDisposable)packageType.GetMethod("Open", All).Invoke(package, null);
        byte[] compiled = (byte[])packageType.GetMethod("GetBytes", All, null, new[] { typeof(string) }, null)
            .Invoke(package, new object[] { "Effects/WaterSummonField.xnb" });
        Check(compiled != null && compiled.SequenceEqual(File.ReadAllBytes("Effects/WaterSummonField.xnb")),
            "packaged shader is byte-for-byte identical to the XNB rendered by the GPU checks");
    }

    public static void Run(bool inspectWater = false)
    {
        // FNA creates this window hidden. Never call Run/RunOneFrame, which would show it.
        using var game = new Game();
        using var manager = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = 800, PreferredBackBufferHeight = 640 };
        ((IGraphicsDeviceManager)manager).CreateDevice();
        GraphicsDevice device = manager.GraphicsDevice;
        using var batch = new SpriteBatch(device);
        using var content = new ContentManager(game.Services, @"C:\Program Files (x86)\Steam\steamapps\common\Terraria\Content");
        Texture2D nativeWater = content.Load<Texture2D>("Images/Misc/water_0");
        Type textures = typeof(SariaMod.Items.Sapphire.WaterSummonFieldTextures);
        Texture2D water = (Texture2D)textures.GetMethod("GetWaterTexture", All).Invoke(null, new object[] { nativeWater });
        using var file = File.OpenRead("Items/Sapphire/CausticWater.png");
        using var caustic = Texture2D.FromStream(device, file);
        using var bodyFile = File.OpenRead("Items/Sapphire/WaterBall.png");
        using var bodyTexture = Texture2D.FromStream(device, bodyFile);
        using var modContent = new ContentManager(game.Services, Path.GetFullPath("."));
        Effect effect = modContent.Load<Effect>(Environment.GetEnvironmentVariable("WATER_FIELD_PROBE") ?? "Effects/WaterSummonField");
        var draw = (DrawSurface)typeof(SariaMod.Items.Sapphire.WaterSummonFieldRenderer).GetMethod("DrawSurface", All).CreateDelegate(typeof(DrawSurface));
        using var target = new RenderTarget2D(device, 800, 640, false, SurfaceFormat.Color, DepthFormat.None);
        using var pixel = new Texture2D(device, 1, 1);
        pixel.SetData(new[] { Color.White });
        if (!inspectWater) CheckChargeCoreFormation(device, batch, bodyTexture, pixel);
        string output = "Performance/Temporary/Reports/WaterFieldLiquidBlending";
        Directory.CreateDirectory(output);
        Vector2 center = new Vector2(400, 310);
        if (inspectWater)
        {
            device.SetRenderTarget(target);
            device.Clear(new Color(65, 65, 75));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            int[] rows = { 0, 1280, 48, 640 };
            for (int i = 0; i < rows.Length; i++)
            {
                batch.Draw(nativeWater, new Rectangle(40 + i * 180, 40, 128, 128), new Rectangle(16, rows[i], 16, 16), Color.White);
                batch.Draw(water, new Rectangle(40 + i * 180, 200, 128, 128), new Rectangle(16, rows[i], 16, 16), Color.White);
            }
            batch.End();
            device.SetRenderTarget(null);
            using var inspection = File.Create(Path.Combine(output, "NativeWaterEdges.png"));
            target.SaveAsPng(inspection, 800, 640);
            var nativePixels = new Color[nativeWater.Width * nativeWater.Height];
            nativeWater.GetData(nativePixels);
            foreach (int row in rows)
                Console.WriteLine($"Native water atlas row {row}: " + string.Join(";", Enumerable.Range(0, 16).Select(y => nativePixels[(row + y) * nativeWater.Width + 23].ToString())));
            return;
        }

        Color[] Capture(ulong tick, bool foreground, bool scene, float radius = 250f, float opacity = 1f,
            Vector4[] ripples = null, Texture2D suppliedWater = null, Texture2D suppliedBody = null, Terraria.Projectile source = null)
        {
            device.SetRenderTarget(target);
            device.Clear(scene ? new Color(92, 131, 187) : Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            if (scene)
            {
                draw(batch, effect, suppliedWater ?? water, caustic, bodyTexture, center, radius, tick, false, opacity, ripples, source);
                for (int y = 385; y < 640; y += 32)
                for (int x = 0; x < 800; x += 32)
                    batch.Draw(pixel, new Rectangle(x + 1, y + 1, 30, 30), new Color(75 + (x / 32 % 3) * 7, 72, 82));
            }
            draw(batch, effect, suppliedWater ?? water, caustic, suppliedBody ?? bodyTexture, center, radius, tick, foreground, opacity, ripples, source);
            if (scene) batch.Draw(pixel, new Rectangle(34, 28, 12, 12), Color.Red);
            batch.End();
            device.SetRenderTarget(null);
            var colors = new Color[800 * 640];
            target.GetData(colors);
            if (!scene && foreground && tick == 0 && opacity == 1f && ripples == null && suppliedWater == null && radius == 250f)
            {
                using var diagnostic = File.Create(Path.Combine(output, "SurfaceDiagnostic.png"));
                target.SaveAsPng(diagnostic, 800, 640);
            }
            if (scene)
            {
                using var png = File.Create(Path.Combine(output, "WaterField-T" + tick + ".png"));
                target.SaveAsPng(png, 800, 640);
                Check(colors[32 * 800 + 38].R == 255 && colors[32 * 800 + 38].G == 0,
                    "restores the caller's SpriteBatch shader and state after field drawing, tick=" + tick);
            }
            return colors;
        }

        var startupWatch = System.Diagnostics.Stopwatch.StartNew();
        Color[] coldBody = Capture(0, false, false);
        double coldMs = startupWatch.Elapsed.TotalMilliseconds;
        startupWatch.Restart();
        typeof(SariaMod.Items.Sapphire.WaterSummonFieldRenderer).GetMethod("WarmGraphics", All)
            .Invoke(null, new object[] { device, effect, water, caustic, bodyTexture });
        double prepareMs = startupWatch.Elapsed.TotalMilliseconds;
        startupWatch.Restart();
        Color[] body = Capture(0, false, false);
        double warmMs = startupWatch.Elapsed.TotalMilliseconds;
        Console.WriteLine($"Startup GPU diagnostic: cold field pass={coldMs:F2} ms; hidden preparation={prepareMs:F2} ms; warm field pass={warmMs:F2} ms (including readback).");
        Check(coldBody.SequenceEqual(body), "graphics preparation preserves the field output pixel for pixel");
        using var darkBody = new Texture2D(device, 1, 1);
        darkBody.SetData(new[] { new Color(6, 126, 144) });
        foreach (ulong time in new ulong[] { 0, 60, 180, 359, 360 })
            Console.WriteLine($"Body sampler diagnostic: tick={time}, realPeak={Capture(time, false, false).Max(p => p.A)}, solidDarkPeak={Capture(time, false, false, suppliedBody: darkBody).Max(p => p.A)}");
        Check(body[310 * 800 + 400].A >= 49, "native GPU body pass has visible constant interior coverage");
        Check(Enumerable.Range(355, 90).All(x => Math.Abs(body[310 * 800 + x].A - body[310 * 800 + 400].A) <= 1),
            "clear inner water coverage stays continuous across former tile boundaries");
        int bodyCoverage = Enumerable.Range(0, body.Length).Count(i => {
            float distance = Vector2.Distance(new Vector2(i % 800, i / 800), center);
            return distance > 110f && distance < 215f && body[i].A > 90;
        });
        Console.WriteLine("Deep body diagnostic: strong coverage=" + bodyCoverage + ", peak alpha=" + body.Max(pixel => pixel.A));
        Capture(0, true, true);
        Check(bodyCoverage > 2500, "deep-blue water-ball patches fill a broad outer body rather than a narrow rim");
        Color[] front = Capture(0, true, false);
        CheckChargeBoundary((radius, tick) => Capture(tick, true, false, radius: radius), center);
        double rowRepeat = PatternCorrelation(front, center, 68, 0);
        double staggerRepeat = PatternCorrelation(front, center, 34, 68);
        double columnRepeat = PatternCorrelation(front, center, 0, 136);
        Console.WriteLine($"Caustic repetition diagnostic: row={rowRepeat:F3}, stagger={staggerRepeat:F3}, column={columnRepeat:F3}");
        Check(Math.Max(rowRepeat, Math.Max(staggerRepeat, columnRepeat)) < 0.35,
            "caustic placement does not repeat the rejected visible tile rows");
        Check(PatternCorrelation(front, center, 76, 0) < 0.35 && PatternCorrelation(front, center, 0, 76) < 0.35,
            "internal neighbor lookup boundaries do not introduce replacement tile rows");
        Check(front[310 * 800 + 400].A >= 42, "foreground water tint remains visible independently of atlas transparency");
        Console.WriteLine($"GPU clipping diagnostic: right={front[310 * 800 + 650].A}, firstInsideTop={front[60 * 800 + 400].A}, outsideTop={front[59 * 800 + 400].A}, corner={front[100 * 800 + 600].A}");
        Check(front[310 * 800 + 650].A == 0 && front[59 * 800 + 400].A == 0 && front[100 * 800 + 600].A == 0,
            "compiled shader clips outside the circular field without square corners");
        int maximumEdgeAlpha = Enumerable.Range(636, 13).Max(x => (int)front[310 * 800 + x].A);
        Console.WriteLine("GPU diagnostic: center alpha=" + front[310 * 800 + 400].A + ", edge maximum=" + maximumEdgeAlpha);
        Console.WriteLine("GPU right-edge alpha=" + string.Join(",", Enumerable.Range(625, 27).Select(x => front[310 * 800 + x].A)));
        Check(maximumEdgeAlpha >= 80, "field rim is clearly stronger than the interior tint before the final edge fade");
        Color rimPixel = Enumerable.Range(631, 19).Select(x => front[310 * 800 + x]).OrderByDescending(c => c.A).First();
        Console.WriteLine("GPU white rim sample=" + rimPixel);
        Check(rimPixel.A >= 170 && rimPixel.R > rimPixel.B * 0.7f,
            "moving rim is bright white with a blue tint rather than a cyan outline");
        using var flattenedEdge = new Texture2D(device, water.Width, water.Height);
        var edgePixels = new Color[water.Width * water.Height];
        water.GetData(edgePixels);
        Color interior = edgePixels[48 * water.Width + 23];
        for (int y = 0; y < 16; y++)
        for (int x = 16; x < 32; x++) edgePixels[y * water.Width + x] = interior;
        flattenedEdge.SetData(edgePixels);
        Color[] withoutEdgeSprite = Capture(0, true, false, suppliedWater: flattenedEdge);
        int edgeChanged = 0, innerChanged = 0;
        for (int i = 0; i < front.Length; i++)
        {
            if (front[i] == withoutEdgeSprite[i]) continue;
            float distance = Vector2.Distance(new Vector2(i % 800, i / 800), center);
            if (distance > 228f && distance < 250f) edgeChanged++;
            if (distance < 220f) innerChanged++;
        }
        Console.WriteLine($"Native edge sprite diagnostic: changed border pixels={edgeChanged}, changed inner pixels={innerChanged}");
        Check(edgeChanged > 1000 && innerChanged == 0,
            "boundary appearance comes from Terraria's authored liquid-edge texels while the interior remains independent");
        Color[] moved = Capture(72, true, false);
        int changed = front.Zip(moved).Count(pair => Math.Abs(pair.First.R - pair.Second.R) + Math.Abs(pair.First.G - pair.Second.G) > 8);
        Console.WriteLine("GPU diagnostic: changed pixels after one complete caustic animation cycle=" + changed);
        Check(changed > 1000, "caustic layout travels even after its nine-frame animation cycle returns");
        long forwardError = 0, reverseError = 0;
        for (int y = 160; y < 460; y++)
        for (int x = 250; x < 550; x++)
        {
            int red = front[y * 800 + x].R;
            forwardError += Math.Abs(red - moved[(y + 7) * 800 + x - 10].R);
            reverseError += Math.Abs(red - moved[(y - 7) * 800 + x + 10].R);
        }
        Console.WriteLine($"Caustic flow diagnostic: expected-direction error={forwardError}, opposite-direction error={reverseError}");
        Check(forwardError < reverseError * 0.8,
            "main caustics travel together in the intended direction across the field");
        Color[] nextBody = Capture(10, false, false);
        Check(body.Zip(nextBody).Count(p => p.First.R != p.Second.R || p.First.G != p.Second.G) > 1000,
            "native-sized water detail rustles without relying on caustics");
        int smallestBlueCoverage = int.MaxValue;
        int largestBodyStep = 0;
        foreach (ulong tick in new ulong[] { 59, 119, 179, 239, 299, 359, 419, 479, 539, 599, 659, 719 })
        {
            Color[] before = Capture(tick, false, false), after = Capture(tick + 1, false, false);
            int coverage = 0;
            for (int y = 100; y < 520; y++)
            for (int x = 190; x < 610; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), center);
                if (distance < 110f || distance > 215f) continue;
                int i = y * 800 + x;
                if (after[i].A > 80) coverage++;
                largestBodyStep = Math.Max(largestBodyStep, Math.Abs(before[i].A - after[i].A));
            }
            smallestBlueCoverage = Math.Min(smallestBlueCoverage, coverage);
        }
        Console.WriteLine($"Body transition diagnostic: minimum broad blue coverage={smallestBlueCoverage}, largest adjacent-frame alpha step={largestBodyStep}");
        Check(smallestBlueCoverage > 2500 && largestBodyStep < 30,
            "overlapping back visuals stay present and crossfade smoothly through animation and expansion wraps");
        int largestCausticStep = 0;
        Color[] previousFront = front;
        for (ulong tick = 1; tick <= 16; tick++)
        {
            Color[] nextFront = Capture(tick, true, false);
            for (int y = 160; y < 460; y++)
            for (int x = 250; x < 550; x++)
                largestCausticStep = Math.Max(largestCausticStep, Math.Abs(nextFront[y * 800 + x].R - previousFront[y * 800 + x].R));
            previousFront = nextFront;
        }
        Console.WriteLine("Caustic transition diagnostic: largest adjacent-frame red step=" + largestCausticStep);
        Check(largestCausticStep < 75, "caustic artwork blends between frames instead of switching on or off abruptly");
        var trackedMin = Enumerable.Repeat(255, 225).ToArray();
        var trackedMax = new int[225];
        for (ulong tick = 0; tick <= 432; tick += 18)
        {
            Color[] flowingFront = Capture(tick, true, false);
            for (int i = 0; i < 225; i++)
            {
                int x = 310 + (i % 15) * 12 - (int)Math.Round(tick * 8.0 / 60.0);
                int y = 220 + (i / 15) * 12 + (int)Math.Round(tick * 6.0 / 60.0);
                int red = flowingFront[y * 800 + x].R;
                trackedMin[i] = Math.Min(trackedMin[i], red);
                trackedMax[i] = Math.Max(trackedMax[i], red);
            }
        }
        int fadingPoints = Enumerable.Range(0, 225).Count(i => trackedMax[i] > 50 && trackedMin[i] < 10);
        Console.WriteLine("Caustic fade diagnostic: tracked flowing points with bright and quiet phases=" + fadingPoints);
        Check(fadingPoints >= 12, "moving caustics take turns fading away and returning while the water tint remains");
        var impulse = new Vector4[8];
        impulse[0] = new Vector4(0f, 32f, 4f, 0f);
        Color[] crossing = Capture(0, true, false, ripples: impulse);
        Check(Enumerable.Range(630, 20).Any(x => crossing[310 * 800 + x] != front[310 * 800 + x])
            && Enumerable.Range(151, 20).All(x => crossing[310 * 800 + x] == front[310 * 800 + x]),
            "entry wave changes only its nearby edge and leaves the opposite side steady");
        impulse[0].W = 48f;
        Check(Capture(0, true, false, ripples: impulse).SequenceEqual(front),
            "local ripple settles completely without shifting the whole water body");
        Color[] expired = Capture(0, true, false, 250f, 0f);
        Check(expired.All(color => color.A == 0), "expiration opacity fades the whole compiled water surface");
        Color[] cloud = Capture(159, true, false, 500f);
        Check(cloud[310 * 800 + 400].A >= 42 && cloud[0].A == 0,
            "thousand-pixel field keeps foreground coverage and circular clipping on the final native water frame");
        Color[] enlargedCloud = Capture(159, true, false, 576f);
        Check(enlargedCloud[310 * 800 + 400].A >= 42 && enlargedCloud[0].A >= 42,
            "expanded thundercloud field covers its full bubble envelope even beyond the viewport");
        Capture(0, true, true, 304f);
        Capture(72, true, true, 304f);
        Capture(144, true, true, 304f);
        Capture(24, true, true, 304f);
        Capture(180, true, true, 304f);
        Capture(359, true, true, 304f);
        Capture(360, true, true, 304f);
        CheckLiquidBlending(device, center, (tick, foreground, source) => Capture(tick, foreground, false, source: source),
            pixels => { using var png = File.Create(Path.Combine(output, "MergedWater.png"));
                using var texture = new Texture2D(device, 800, 640); texture.SetData(pixels); texture.SaveAsPng(png, 800, 640); });
        CheckNativeSurfaceGpu(device, batch, nativeWater, target,
            (source, foreground) => draw(batch, effect, water, caustic, bodyTexture, center, 250f, 0, foreground, 1f, null, source));
        CheckAccentLightsGpu(device, center, (source, opacity) => Capture(0, true, false, opacity: opacity, source: source),
            (source, tick) => Capture(tick, true, true, source: source));
        CheckInnerAuroraGpu(device, effect, caustic, center,
            (tick, foreground) => Capture(tick, foreground, false));
        CheckNativeRippleGpu(device, manager, batch, content, target);
        Console.WriteLine($"Passed {checks} compiled GPU water-field checks. Mod MVID={typeof(SariaMod.Items.Sapphire.WaterSummonFieldRenderer).Module.ModuleVersionId}");
    }

    private static void CheckLiquidBlending(GraphicsDevice device, Vector2 center,
        Func<ulong, bool, Terraria.Projectile, Color[]> capture, Action<Color[]> save)
    {
        Terraria.Main.maxTilesX = Terraria.Main.maxTilesY = 128;
        Terraria.Main.tile = (Terraria.Tilemap)Activator.CreateInstance(typeof(Terraria.Tilemap), All, null,
            new object[] { (ushort)128, (ushort)128 }, null);
        Terraria.Main.projectile = new Terraria.Projectile[Terraria.Main.maxProjectiles];
        Terraria.Projectile Field() => new Terraria.Projectile { active = true, Center = center, scale = 250f / 28f };
        void Pool(int type, int top = 20, byte amount = 255)
        {
            for (int y = 0; y < 128; y++)
            for (int x = 0; x < 128; x++)
            {
                Terraria.Tile tile = Terraria.Main.tile[x, y];
                tile.LiquidType = type;
                tile.LiquidAmount = y < top ? (byte)0 : y == top ? amount : (byte)255;
            }
        }
        int CountChanges(Color[] a, Color[] b, int minY, int maxY) => Enumerable.Range(minY * 800, (maxY - minY) * 800)
            .Count(i => a[i] != b[i]);
        Color[] dry = capture(0, true, null);
        Pool(Terraria.ID.LiquidID.Water);
        Terraria.Projectile source = Field();
        Color[] merged = capture(0, true, source);
        save(merged);
        Check(CountChanges(dry, merged, 60, 280) == 0, "native water overlap leaves the entire exposed upper field unchanged");
        Check(CountChanges(dry, merged, 350, 560) > 30000, "submerged water body and caustics blend locally across the lower field");
        int beforeRim = 0, afterRim = 0;
        for (int y = 350; y < 560; y++)
        for (int x = 150; x < 650; x++)
        {
            float distance = Vector2.Distance(new Vector2(x, y), center);
            if (distance < 237 || distance > 247) continue;
            beforeRim += dry[y * 800 + x].A;
            afterRim += merged[y * 800 + x].A;
        }
        Console.WriteLine($"Liquid join diagnostic: exposed changes={CountChanges(dry, merged, 60, 280)}, submerged rim alpha={afterRim}/{beforeRim}");
        Check(afterRim < beforeRim / 8, "submerged native-water rim and halo disappear without a replacement hard circle");
        Color[] backDry = capture(0, false, null), backWet = capture(0, false, source);
        Check(CountChanges(backDry, backWet, 60, 280) == 0 && CountChanges(backDry, backWet, 350, 550) > 20000,
            "both blue body layers share the same local liquid boundary");
        Check(merged[400 * 800 + 400].A > 10 && merged[400 * 800 + 400].A < dry[400 * 800 + 400].A,
            "joined field keeps a visible magical water tint instead of becoming invisible");

        Type overlap = typeof(SariaMod.Items.Sapphire.WaterSummonFieldOverlap);
        MethodInfo getMask = overlap.GetMethod("GetMask", All);
        Texture2D Mask(Terraria.Projectile p, ulong tick, out Vector4 uv)
        {
            object[] args = { device, p, 250f, tick, null };
            var texture = (Texture2D)getMask.Invoke(null, args);
            uv = (Vector4)args[4]; return texture;
        }
        Texture2D same = Mask(source, 0, out Vector4 mapping);
        Check(ReferenceEquals(same, Mask(source, 0, out _)), "back and foreground share one cached overlap texture per field and frame");
        Color[] map = new Color[same.Width * same.Height]; same.GetData(map);
        int column = same.Width / 2;
        byte[] vertical = Enumerable.Range(0, same.Height).Select(y => map[y * same.Width + column].R).ToArray();
        Check(vertical.Zip(vertical.Skip(1)).All(pair => pair.First <= pair.Second)
            && vertical.Count(v => v > 0 && v < 245) >= 4, "pool join is a smooth monotonic transition spanning several cells, without tile stripes");

        Pool(Terraria.ID.LiquidID.Water, 20, 32);
        Color[] shallow = capture(0, true, Field());
        Check(!shallow.SequenceEqual(merged), "partial liquid height moves the blend boundary instead of masking the whole tile");
        Pool(Terraria.ID.LiquidID.Honey);
        Check(capture(0, true, Field()).SequenceEqual(merged), "native honey uses the same extinguishing-liquid visual join");
        Pool(Terraria.ID.LiquidID.Lava);
        Check(capture(0, true, Field()).SequenceEqual(dry), "lava never hides the water-field edge");
        Pool(Terraria.ID.LiquidID.Water, 0);
        Color[] submerged = capture(0, true, Field());
        Check(submerged[310 * 800 + 400].A > 10 && submerged.Max(p => p.A) > 40,
            "fully submerged field retains animated water and caustics");
        for (int y = 0; y < 128; y++)
        for (int x = 0; x < 128; x++) Terraria.Main.tile[x, y].LiquidAmount = 0;
        Color[] fading = capture(1, true, source);
        Color[] fullyDry = capture(40, true, source), referenceDry = capture(40, true, null);
        Check(!fading.SequenceEqual(capture(1, true, null)) && fullyDry.SequenceEqual(referenceDry),
            "liquid removal fades the join away and restores the original rim completely");
        Check(Terraria.Main.tile[20, 20].LiquidAmount == 0 && !Terraria.Main.tile[20, 20].HasTile,
            "visual overlap does not create or alter world tiles");
        Pool(Terraria.ID.LiquidID.Water, 0);
        for (int y = 0; y < 128; y++)
        for (int x = 20; x < 30; x++) Terraria.Main.tile[x, y].LiquidAmount = 0;
        Color[] separated = capture(0, true, Field());
        Check(Enumerable.Range(370, 60).All(x => separated[75 * 800 + x] == dry[75 * 800 + x])
            && separated[310 * 800 + 641].A < dry[310 * 800 + 641].A / 4,
            "separate pools hide only their own rim sections and preserve the exposed gap between them");

        for (int y = 0; y < 128; y++)
        for (int x = 0; x < 128; x++) Terraria.Main.tile[x, y].LiquidAmount = 0;
        var ball = new SariaMod.Items.Sapphire.WaterBall();
        var other = new Terraria.Projectile { active = true, whoAmI = 1, scale = 5f, Center = center + new Vector2(240, 0) };
        typeof(Terraria.ModLoader.ModProjectile).GetProperty("Entity", All).SetValue(ball, other);
        typeof(Terraria.Projectile).GetProperty("ModProjectile", All).SetValue(other, ball);
        Terraria.Main.projectile[1] = other;
        MethodInfo invalidate = typeof(SariaMod.Items.Sapphire.WaterBallLiquidSystem).GetMethod("Invalidate", All);
        invalidate.Invoke(null, null);
        Color[] joinedBall = capture(0, true, Field());
        Check(joinedBall[310 * 800 + 641].A < dry[310 * 800 + 641].A / 4
            && CountChanges(joinedBall, dry, 60, 145) == 0, "another active water ball merges at its curved contact without masking distant edges");
        Color[] self = capture(0, true, other);
        Check(self.SequenceEqual(dry), "field excludes its own water volume from the overlap mask");
        other.active = false;
        Check(capture(0, true, Field()).SequenceEqual(dry), "inactive neighboring balls cannot leave a stale liquid join");
        source.active = false;
        new SariaMod.Items.Sapphire.WaterSummonFieldOverlap().PostUpdateEverything();
        typeof(Terraria.Main).GetMethod("ConsumeAllMainThreadActions", All).Invoke(null, null);
        Check(same.IsDisposed, "removed field releases its overlap texture instead of retaining a foreground resource");
        new SariaMod.Items.Sapphire.WaterSummonFieldOverlap().OnWorldUnload();
        typeof(Terraria.Main).GetMethod("ConsumeAllMainThreadActions", All).Invoke(null, null);
    }
}
