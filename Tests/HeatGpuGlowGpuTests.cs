using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour;
using ReLogic.Content;
using SariaMod.TileGlow;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics;
using Terraria.ID;
using GameMain = Terraria.Main;

// The heat glow drawn by the graphics card (Tiles/TileGlow/HeatMoltenTerrain.Gpu.cs)
// against the CPU glow it replaces, on a real device: the same heated cave drawn
// both ways, compared pixel by pixel, and the buried tiles drawn in Terraria's
// place compared with Terraria's own way of drawing them.
internal static class HeatGpuGlowGpuTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const string Output = "Performance/Temporary/Reports/HeatGpuGlow";
    private const int Width = 1920, Height = 1080;
    private static readonly Type Heat = typeof(TileHeatManager);
    private delegate void CornerColors(int x, int y, out VertexColors colors, float scale);

    public static int Main()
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
        try { Run(native); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        Console.WriteLine("PASS: " + message);
    }

    private static object Call(string name, params object[] args) => Heat.GetMethod(name, All).Invoke(null, args);
    private static void SetField(string name, object value) => Heat.GetField(name, All).SetValue(null, value);
    private static T GetField<T>(string name) => (T)Heat.GetField(name, All).GetValue(null);
    private static void UseGpu(Effect effect, GraphicsDevice device) => Call("UseHeatGpuEffect", effect, device);
    private static void SetTick(uint tick) => typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, tick);

    private static Asset<Texture2D> Asset(Texture2D texture)
    {
        var asset = (Asset<Texture2D>)Activator.CreateInstance(typeof(Asset<Texture2D>), All, null, new object[] { "test" }, null);
        foreach (FieldInfo field in asset.GetType().GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(Texture2D)) field.SetValue(asset, texture);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded")) field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        return asset;
    }

    // A cave floor 40 tiles deep under open air, with a ledge and a pillar, slopes
    // and half tiles on the surfaces: as HeatTerrainDrawBenchmark builds it.
    private static void BuildWorld()
    {
        GameMain.maxTilesX = 420; GameMain.maxTilesY = 300;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)420, (ushort)300 }, null);
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.sectionManager = null;
        GameMain.dedServ = false; GameMain.gameMenu = false;
        foreach (int type in new[] { (int)TileID.Stone, TileID.Dirt })
        {
            GameMain.tileSolid[type] = true; GameMain.tileSolidTop[type] = GameMain.tileFrameImportant[type] = false;
            GameMain.tileFrame[type] = 0; GameMain.tileBlockLight[type] = true;
        }
        var random = new Random(4401);
        for (int x = 10; x < 410; x++)
        for (int y = 0; y < 300; y++)
        {
            bool ground = y >= 150 && !(x % 37 < 3 && y < 156);
            bool pillar = x >= 200 && x < 206 && y >= 110;
            bool ledge = y >= 125 && y < 129 && x >= 120 && x < 180;
            if (!ground && !pillar && !ledge) continue;
            Tile tile = GameMain.tile[x, y];
            tile.HasTile = true; tile.TileType = (ushort)(y % 9 < 6 ? TileID.Stone : TileID.Dirt);
            tile.TileFrameX = (short)(18 * random.Next(12)); tile.TileFrameY = (short)(18 * random.Next(11));
            if (y == 150 || y == 125)
            {
                if (x % 7 == 0) tile.Slope = (SlopeType)(1 + x / 7 % 4);
                else if (x % 11 == 0) tile.IsHalfBlock = true;
            }
        }
    }

    private static int SolidAbove(int x, int y)
    {
        int depth = 0;
        while (depth < 3 && y - depth - 1 >= 0 && GameMain.tile[x, y - depth - 1].HasTile) depth++;
        return depth;
    }

    // One walk's worth of heat over the area: the surface glows, buried tiles less,
    // as HeatVisualStrength fades them, and the route records each tile's depth.
    private static void Walk(Rectangle area, float phase, uint tick, int previousTick)
    {
        SetTick(tick);
        SetField("heatWalkArea", area);
        Call("BeginHeatGlow", area.Width * area.Height);
        var route = new byte[area.Width * area.Height];
        for (int y = area.Top; y < area.Bottom; y++)
        for (int x = area.Left; x < area.Right; x++)
        {
            if (!GameMain.tile[x, y].HasTile || y < 105) continue;
            int depth = SolidAbove(x, y);
            route[(y - area.Top) * area.Width + x - area.Left] = (byte)(depth + 1);
            float wave = 0.35f + 0.55f * (0.5f + 0.5f * MathF.Sin(x * 0.09f + y * 0.05f + phase));
            float strength = wave * (depth >= 2 ? 0.28f : depth == 1 ? 0.62f : 1f);
            Call("StampHeatGlow", x, y, strength);
        }
        SetField("heatRouteMask", route); SetField("heatRouteLeft", area.Left); SetField("heatRouteTop", area.Top);
        SetField("heatRouteWidth", area.Width); SetField("heatRouteHeight", area.Height);
        Call("PublishHeatGlow", (int)tick, previousTick);
        SetField("heatVisualTick", (int)tick);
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
        Console.WriteLine("Compiled mod: " + Heat.Assembly.ManifestModule.ModuleVersionId);
        using var game = new Game();
        using var manager = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = Width, PreferredBackBufferHeight = Height };
        ((IGraphicsDeviceManager)manager).CreateDevice();
        GraphicsDevice device = manager.GraphicsDevice;
        using var target = new RenderTarget2D(device, Width, Height, false, SurfaceFormat.Color, DepthFormat.None);
        using var content = new Microsoft.Xna.Framework.Content.ContentManager(game.Services,
            @"C:\Program Files (x86)\Steam\steamapps\common\Terraria\Content");
        Texture2D pixel = content.Load<Texture2D>("Images/MagicPixel");
        Texture2D stone = content.Load<Texture2D>("Images/Tiles_1"), dirt = content.Load<Texture2D>("Images/Tiles_0");
        TextureAssets.MagicPixel = Asset(pixel);
        TextureAssets.Tile[TileID.Stone] = Asset(stone); TextureAssets.Tile[TileID.Dirt] = Asset(dirt);
        using var effect = new Effect(device, File.ReadAllBytes("Effects/HeatMoltenTerrain.fxb"));
        using var spriteBatch = new SpriteBatch(device);
        var tileBatch = new TileBatch(device);
        GameMain.spriteBatch = spriteBatch; GameMain.tileBatch = tileBatch;
        BuildWorld();
        GameMain.screenWidth = Width; GameMain.screenHeight = Height;
        GameMain.screenPosition = new Vector2(70 * 16, 112 * 16);
        GameMain.GameViewMatrix = new SpriteViewMatrix(device);
        GameMain.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, Width, Height));
        GameMain.drawToScreen = false;
        device.SetRenderTarget(target);
        Check((bool)Heat.Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true).GetProperty("Second", All).GetValue(null),
            "both rounds of the rework are on");

        var area = new Rectangle(70 - 20, 112 - 20, Width / 16 + 40, Height / 16 + 40);
        Walk(area, 1.3f, 50000, int.MinValue);
        Walk(area, 0f, 50008, 50000);
        int cells = ((ICollection)GetField<object>("heatMaterialCells")).Count;
        Console.WriteLine($"Heated material cells: {cells}");
        Check(cells > 5000, "a full screen of heated cave");

        var renderer = new HeatEnvironmentRenderer();
        var cpu = new Color[Width * Height];
        var gpu = new Color[Width * Height];
        var background = new Color(60, 60, 70);
        void Render(bool onGpu, Color[] into)
        {
            UseGpu(onGpu ? effect : null, device);
            device.SetRenderTarget(target);
            device.Clear(background);
            renderer.PostDrawTiles();
            device.SetRenderTarget(null);
            target.GetData(into);
        }

        // Three moments between publishes: the start, partway and nearly the next one.
        foreach (uint offset in new uint[] { 0, 3, 7 })
        {
            SetTick(50008 + offset);
            Render(false, cpu);
            Render(true, gpu);
            long sum = 0; int glowing = 0, far = 0, missing = 0, extra = 0, worst = 0;
            for (int i = 0; i < cpu.Length; i++)
            {
                Color a = cpu[i], b = gpu[i];
                bool aGlows = a != background, bGlows = b != background;
                if (!aGlows && !bGlows) continue;
                glowing++;
                int diff = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
                sum += diff; worst = Math.Max(worst, diff);
                if (diff > 24) far++;
                if (aGlows && !bGlows && Lum(a, background) > 6) missing++;
                if (bGlows && !aGlows && Lum(b, background) > 6) extra++;
            }
            double mean = sum / (double)Math.Max(1, glowing);
            Console.WriteLine($"Tick +{offset}: {glowing} glowing pixels, mean difference {mean:F2} of 255, worst {worst}, "
                + $"over 24: {far * 100.0 / glowing:F2}%, glow only on the CPU: {missing}, only on the card: {extra}");
            Check(glowing > 500000 && mean < 4 && far < glowing / 50 && missing < glowing / 200 && extra < glowing / 200,
                $"tick +{offset}: the card draws the CPU glow, the same within a few shades");
            if (offset == 3) { Save("cpu.png", cpu); Save("gpu.png", gpu); SaveDifference(cpu, gpu); }
        }

        // The cost to the CPU per frame, over 64 frames with a publish every 8.
        double Cost(bool onGpu)
        {
            UseGpu(onGpu ? effect : null, device);
            device.SetRenderTarget(target);
            for (int frame = 0; frame < 16; frame++) { SetTick(50008 + (uint)(frame % 8)); renderer.PostDrawTiles(); }
            var watch = Stopwatch.StartNew();
            for (int frame = 0; frame < 64; frame++)
            {
                SetTick(50008 + (uint)(frame % 8));
                if (onGpu && frame % 8 == 0) SetField("heatGpuBuiltTick", int.MinValue);
                renderer.PostDrawTiles();
            }
            double ms = watch.Elapsed.TotalMilliseconds / 64;
            device.SetRenderTarget(null);
            target.GetData(gpu);
            return ms;
        }
        double cpuCost = Cost(false), gpuCost = Cost(true);
        Console.WriteLine($"Heat glow cost to the CPU per frame, {cells} cells at {Width}x{Height}: CPU glow {cpuCost:F2} ms, "
            + $"graphics card glow {gpuCost:F2} ms (with its rebuild every 8th frame)");
        Check(gpuCost < cpuCost / 3, "the graphics card glow costs the CPU a third or less");
        CheckHeatGpuWaits(device, target, effect, renderer, area, background);
        SetTick(50011);
        UseGpu(effect, device); SaveZoomedIn("zoom-fire-gpu.png", device, target, renderer.PostDrawTiles);
        UseGpu(null, device); SaveZoomedIn("zoom-fire-cpu.png", device, target, renderer.PostDrawTiles);
        UseGpu(effect, device);

        CheckNatives(device, target, effect, spriteBatch, background);
        CheckPsychicSurface(device, target, effect, tileBatch, background);
        UseGpu(null, null);
        CheckHeatCoatPink(device, target, spriteBatch, stone);
        CheckFrostTerrain(device, target, background);
        UseGpu(effect, device);
        Walk(area, 1.3f, 50040, int.MinValue);
        CheckFireSeams(device, renderer);
        TimeHeatGpuBuild(device);
        if (Environment.GetEnvironmentVariable("SARIA_TIME_PUSH") == "1") TimePushHook(device, spriteBatch, stone, target);
    }

    private delegate void PushOrig(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects);
    private delegate void PushHook(PushOrig orig, SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects);

    // Temporary: what a detour on SpriteBatch.PushSprite costs per sprite.
    private static void TimePushHook(GraphicsDevice device, SpriteBatch batch, Texture2D stone, RenderTarget2D target)
    {
        const int Sprites = 120000;
        double Time()
        {
            device.SetRenderTarget(target);
            double best = double.MaxValue;
            for (int round = 0; round < 6; round++)
            {
                var watch = Stopwatch.StartNew();
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
                for (int i = 0; i < Sprites; i++)
                    batch.Draw(stone, new Vector2(i % 1900, i / 1900 % 1000), new Rectangle(18, 18, 16, 16), Color.White);
                batch.End();
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
            }
            device.SetRenderTarget(null);
            return best;
        }
        double plain = Time();
        MethodInfo push = typeof(SpriteBatch).GetMethod("PushSprite", BindingFlags.Instance | BindingFlags.NonPublic);
        double hooked;
        using (new Hook(push, (PushHook)((orig, self, texture, sx, sy, sw, sh, dx, dy, dw, dh, color, ox, oy, sin, cos, depth, effects) =>
            orig(self, texture, sx, sy, sw, sh, dx, dy, dw, dh, color, ox, oy, sin, cos, depth, effects))))
            hooked = Time();
        Console.WriteLine($"{Sprites} sprites through SpriteBatch: {plain:F2} ms plain, {hooked:F2} ms with a forwarding detour on PushSprite "
            + $"({(hooked - plain) * 1e6 / Sprites:F1} ns a sprite)");
    }

    // DEBUG (2026-11-21): a publish that lands on a draw where Terraria redraws its
    // tiles or walls waits up to two frames to be built, showing the last picture
    // as it ended, then carries on from there. Also the build's cost, both ways.
    private static void CheckHeatGpuWaits(GraphicsDevice device, RenderTarget2D target, Effect effect, HeatEnvironmentRenderer renderer, Rectangle area, Color background)
    {
        const ulong never = ulong.MaxValue;
        Type rhythm = Heat.Assembly.GetType("SariaMod.TileGlow.TerrariaRedrawRhythm", true);
        void Rhythm(ulong frame, ulong solid, ulong wall) => rhythm.GetMethod("SetForTest", All).Invoke(null, new object[] { frame, solid, wall });
        // Kept since the 2026-11-21 recordings (ThermalRework.Third); this turns it off to compare.
        Type button = Heat.Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true);
        bool Button() => (bool)button.GetProperty("ThirdEnabled", All).GetValue(null);
        void SetButton(bool on) { if (Button() != on) button.GetMethod("ToggleThird", All).Invoke(null, null); }
        var shown = new Color[Width * Height];
        var expected = new Color[Width * Height];
        void Render(Color[] into)
        {
            device.SetRenderTarget(target); device.Clear(background);
            renderer.PostDrawTiles();
            device.SetRenderTarget(null); target.GetData(into);
        }
        (double mean, int worst) Compare(Color[] a, Color[] b)
        {
            long sum = 0; int worst = 0, count = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == background && b[i] == background) continue;
                int diff = Math.Max(Math.Abs(a[i].R - b[i].R), Math.Max(Math.Abs(a[i].G - b[i].G), Math.Abs(a[i].B - b[i].B)));
                sum += diff; worst = Math.Max(worst, diff); count++;
            }
            return (sum / (double)Math.Max(1, count), worst);
        }
        bool saved = Button();
        try
        {
            SetButton(true); UseGpu(effect, device);
            Rhythm(0, never, never);
            // The publish at 50008 built on time; at 50016 its blend has reached its end.
            SetTick(50016); Render(expected);
            // The next publish comes on a draw that redraws Terraria's solid tiles.
            Walk(area, 2.1f, 50016, 50008);
            Rhythm(10, 10, never); Render(shown);
            var held = Compare(shown, expected);
            Check(GetField<int>("heatGpuBuiltTick") == 50008 && held.worst == 0,
                "DEBUG: a publish on Terraria's tile redraw frame is not built yet, and the last picture stays exactly as it ended");
            Rhythm(11, 10, 11); SetTick(50017); Render(shown);
            Check(GetField<int>("heatGpuBuiltTick") == 50008, "DEBUG: it waits through the wall redraw after it too");
            Rhythm(12, 10, 11); SetTick(50018); Render(shown);
            var carried = Compare(shown, expected);
            Console.WriteLine($"Fire picture after waiting two frames against the last one at its end: mean difference {carried.mean:F2} of 255, worst {carried.worst}");
            Check(GetField<int>("heatGpuBuiltTick") == 50016 && GetField<int>("heatGpuLag") == 2 && carried.mean < 1 && carried.worst <= 8,
                "DEBUG: the next quiet draw builds it two ticks late, carrying on from where the last picture ended");
            // Never more than two frames.
            Walk(area, 2.6f, 50024, 50016);
            Rhythm(20, 20, never); SetTick(50024); Render(shown);
            Rhythm(21, 20, 21); SetTick(50025); Render(shown);
            Rhythm(24, 24, 21); SetTick(50026); Render(shown);
            Check(GetField<int>("heatGpuBuiltTick") == 50024, "DEBUG: after two frames of waiting it builds even on a busy draw");
            // With the button off nothing waits.
            SetButton(false);
            Walk(area, 3.0f, 50032, 50024);
            Rhythm(30, 30, never); SetTick(50032); Render(shown);
            Check(GetField<int>("heatGpuBuiltTick") == 50032 && GetField<int>("heatGpuLag") == 0, "with the button off a publish is built on the draw it lands on");
        }
        finally
        {
            Rhythm(0, never, never);
            SetButton(saved);
            UseGpu(effect, device);
        }
    }

    // The user's screenshot (2026-12-16): fully zoomed in, thin dark lines one per tile row
    // across the deep heated ground. On a view an odd number of pixels tall, the 2x zoom's
    // translation is a half pixel, so screen samples sit exactly on the edges of each tile's
    // frame in its sheet; rounding past an edge reads the transparent gap between frames
    // and the black behind shows. Drawn here on a 1920x1009 view, Terraria's skipped
    // buried tiles left black as in the game.
    private const int OddHeight = 1009;

    private static int CountSeamRows(GraphicsDevice device, Action draw, string save)
    {
        using var odd = new RenderTarget2D(device, Width, OddHeight, false, SurfaceFormat.Color, DepthFormat.None);
        Vector2 zoom = GameMain.GameViewMatrix.Zoom;
        GameMain.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, Width, OddHeight));
        GameMain.GameViewMatrix.Zoom = new Vector2(2f);
        var pixels = new Color[Width * OddHeight];
        try
        {
            device.SetRenderTarget(odd); device.Clear(Color.Black);
            draw();
            device.SetRenderTarget(null); odd.GetData(pixels);
        }
        finally
        {
            GameMain.GameViewMatrix.Zoom = zoom;
            GameMain.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, Width, Height));
        }
        static int Lum(Color c) => (c.R * 2 + c.G * 5 + c.B) / 8;
        int seams = 0;
        for (int y = 1; y < OddHeight - 1; y++)
        {
            int dark = 0;
            for (int x = 0; x < Width; x++)
            {
                int here = Lum(pixels[y * Width + x]), above = Lum(pixels[(y - 1) * Width + x]), below = Lum(pixels[(y + 1) * Width + x]);
                if (above > 12 && below > 12 && here * 2 < Math.Min(above, below)) dark++;
            }
            if (dark > 60) seams++;
        }
        using var picture = new Texture2D(device, Width, OddHeight);
        picture.SetData(pixels);
        using var stream = File.Create(Path.Combine(Output, save));
        picture.SaveAsPng(stream, Width, OddHeight);
        return seams;
    }

    private static void CheckFireSeams(GraphicsDevice device, HeatEnvironmentRenderer renderer)
    {
        var light = new Color(150, 110, 90);
        using var lightFixture = new Hook(typeof(Lighting).GetMethod("GetCornerColors", All),
            (CornerColors)((int x, int y, out VertexColors colors, float scale) => colors = new VertexColors(light)));
        Call("BeginMoltenSolidRebuild"); Call("EndMoltenSolidRebuild");
        SetTick(50043);
        int seams = CountSeamRows(device, () => { Call("DrawHeatGpuNatives"); renderer.PostDrawTiles(); }, "seams-fire.png");
        Console.WriteLine($"Fire fully zoomed in on a 1920x{OddHeight} view: {seams} rows with a dark seam across the heated ground");
        Check(seams == 0, "fully zoomed in on an odd height view, the fire and the buried tiles it draws show no dark seams between tile rows");
    }

    // The fire rebuild's two parts timed alone, the heat texture by 8 px corners and
    // per tile (DEBUG). Last in the run: so many uploads back to back slow the driver
    // for a while, which would show in the timings of the checks after it.
    private static void TimeHeatGpuBuild(GraphicsDevice device)
    {
        MethodInfo corners = Heat.GetMethod("BuildHeatGpuCoverage", All), tiles = Heat.GetMethod("BuildHeatGpuTileCoverage", All);
        MethodInfo quads = Heat.GetMethod("BuildHeatGpuGlow", All);
        object[] args = { device };
        double Time(MethodInfo build)
        {
            for (int i = 0; i < 5; i++) build.Invoke(null, args);
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 40; i++) build.Invoke(null, args);
            return watch.Elapsed.TotalMilliseconds / 40;
        }
        double cornerMs = Time(corners), tileMs = Time(tiles), quadMs = Time(quads);
        int cells = ((ICollection)GetField<object>("heatMaterialCells")).Count;
        Console.WriteLine($"Fire rebuild for {cells} cells: heat texture {cornerMs:F2} ms by corners, {tileMs:F2} ms per tile; quads {quadMs:F2} ms");
        Check(tileMs < cornerMs / 2, "DEBUG: the per tile heat texture costs half or less of the corner one");
    }

    // The psychic surface drawn by the graphics card (PsychicFieldTileVisuals.Gpu.cs,
    // DEBUG button) against the CPU drawing it replaces, from the same prepared tiles:
    // a wave of strengths over the cave surface, every fifth column half taken over.
    private static void CheckPsychicSurface(GraphicsDevice device, RenderTarget2D target, Effect effect, TileBatch tileBatch, Color background)
    {
        Type psychic = typeof(PsychicFieldTileVisuals);
        Type cellType = psychic.GetNestedType("MaterialCell", All);
        Type gridType = Heat.Assembly.GetType("SariaMod.TileGlow.IceFrostMaterial+Grid", true);
        var cells = (IList)psychic.GetField("materialCells", All).GetValue(null);
        UseGpu(effect, device);
        SetTick(51000);
        Rectangle area = new Rectangle(70, 112, Width / 16 + 1, Height / 16 + 1);
        // Every solid tile in view, so the check covers a screen (the game keeps the top three rows).
        float Strength(int x, int y)
        {
            if (!GameMain.tile[x, y].HasTile || y < 105) return 0f;
            int depth = SolidAbove(x, y);
            float wave = 0.4f + 0.6f * (0.5f + 0.5f * MathF.Sin(x * 0.13f + y * 0.07f));
            return wave * (depth >= 2 ? 0.3f : depth == 1 ? 0.55f : 1f);
        }
        cells.Clear();
        for (int y = area.Top; y < area.Bottom; y++)
        for (int x = area.Left; x < area.Right; x++)
        {
            float c = Strength(x, y);
            if (c <= 0f) continue;
            Tile tile = GameMain.tile[x, y];
            float l = Strength(x - 1, y), r = Strength(x + 1, y), t = Strength(x, y - 1), b = Strength(x, y + 1);
            float keep = x % 5 == 0 ? 0.5f : 1f;
            object grid = Activator.CreateInstance(gridType);
            gridType.GetField("Center").SetValue(grid, c * .8f * keep);
            gridType.GetField("Edges").SetValue(grid, new Vector4(c + l, c + r, c + t, c + b) * .4f * keep);
            gridType.GetField("Corners").SetValue(grid, new Vector4(c + l + t + Strength(x - 1, y - 1), c + r + t + Strength(x + 1, y - 1),
                c + l + b + Strength(x - 1, y + 1), c + r + b + Strength(x + 1, y + 1)) * .2f * keep);
            object[] textureArgs = { tile, x, y, null, null };
            bool hasTexture = (bool)Heat.GetMethod("TryGetMoltenTerrainTexture", All).Invoke(null, textureArgs);
            object cell = Activator.CreateInstance(cellType);
            cellType.GetField("X", All).SetValue(cell, x); cellType.GetField("Y", All).SetValue(cell, y);
            cellType.GetField("Shape", All).SetValue(cell, tile.IsHalfBlock ? 5 : (int)tile.Slope);
            cellType.GetField("Coverage", All).SetValue(cell, grid);
            cellType.GetField("Texture", All).SetValue(cell, hasTexture ? textureArgs[3] : null);
            cellType.GetField("Frame", All).SetValue(cell, hasTexture ? textureArgs[4] : default(Rectangle));
            cells.Add(cell);
        }
        Console.WriteLine($"Psychic tiles prepared: {cells.Count}");
        Check(cells.Count > 2000, "a screen of psychic cave surface");

        MethodInfo drawMaterial = psychic.GetMethod("DrawMaterial", All), build = psychic.GetMethod("BuildPsychicGpu", All);
        MethodInfo drawGpu = psychic.GetMethod("TryDrawPsychicGpu", All);
        void Cpu()
        {
            tileBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
            drawMaterial.Invoke(null, new object[] { tileBatch, false, GameMain.screenPosition });
            drawMaterial.Invoke(null, new object[] { tileBatch, true, GameMain.screenPosition });
            tileBatch.End();
        }
        void Valid()
        {
            psychic.GetField("surfaceScreen", All).SetValue(null, GameMain.screenPosition);
            psychic.GetField("surfaceZoom", All).SetValue(null, GameMain.GameViewMatrix.Zoom);
            psychic.GetField("psychicGpuValid", All).SetValue(null, true);
        }
        var cpu = new Color[Width * Height];
        var gpu = new Color[Width * Height];
        device.SetRenderTarget(target); device.Clear(background); Cpu();
        device.SetRenderTarget(null); target.GetData(cpu);
        build.Invoke(null, new object[] { device }); Valid();
        device.SetRenderTarget(target); device.Clear(background);
        bool drawn = (bool)drawGpu.Invoke(null, null);
        device.SetRenderTarget(null); target.GetData(gpu);
        long sum = 0; int covered = 0, far = 0, missing = 0, extra = 0, worst = 0;
        for (int i = 0; i < cpu.Length; i++)
        {
            Color a = cpu[i], b = gpu[i];
            bool aShows = a != background, bShows = b != background;
            if (!aShows && !bShows) continue;
            covered++;
            int diff = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
            sum += diff; worst = Math.Max(worst, diff);
            if (diff > 24) far++;
            if (aShows && !bShows && Lum(a, background) > 6) missing++;
            if (bShows && !aShows && Lum(b, background) > 6) extra++;
        }
        double mean = sum / (double)Math.Max(1, covered);
        Console.WriteLine($"Psychic surface: {covered} pixels, mean difference {mean:F2} of 255, worst {worst}, over 24: {far * 100.0 / Math.Max(1, covered):F2}%, "
            + $"only on the CPU: {missing}, only on the card: {extra}");
        Save("psychic-cpu.png", cpu); Save("psychic-gpu.png", gpu);
        Check(drawn && covered > 400000 && mean < 4 && far < covered / 50 && missing < covered / 200 && extra < covered / 200,
            "the card draws the CPU psychic surface, the same within a few shades");
        SaveZoomedIn("zoom-psychic-gpu.png", device, target, () => { build.Invoke(null, new object[] { device }); Valid(); drawGpu.Invoke(null, null); });
        SaveZoomedIn("zoom-psychic-cpu.png", device, target, Cpu);

        // The cost to the CPU per frame: the CPU drawing on every other frame (into
        // its cached image), against the quads rebuilt every other frame and drawn every frame.
        device.SetRenderTarget(target);
        var watch = Stopwatch.StartNew();
        for (int frame = 0; frame < 60; frame++) if (frame % 2 == 0) Cpu();
        double cpuCost = watch.Elapsed.TotalMilliseconds / 60;
        watch.Restart();
        for (int frame = 0; frame < 60; frame++)
        {
            if (frame % 2 == 0) { build.Invoke(null, new object[] { device }); Valid(); }
            drawGpu.Invoke(null, null);
        }
        double gpuCost = watch.Elapsed.TotalMilliseconds / 60;
        device.SetRenderTarget(null);
        Console.WriteLine($"Psychic surface cost to the CPU per frame, {cells.Count} tiles: CPU drawing {cpuCost:F2} ms, graphics card {gpuCost:F2} ms (the tiles' preparation, the same for both, not included)");
        Check(gpuCost < cpuCost / 2, "the graphics card psychic surface costs the CPU half or less");
        cells.Clear();
        psychic.GetField("psychicGpuValid", All).SetValue(null, false);
    }

    // The frost on terrain drawn by the graphics card (IceTileSpriteRenderer.Gpu.cs,
    // DEBUG button) against the CPU frost it replaces: the same frosted cave, the
    // last two frost pictures blended at three moments between them.
    private static void CheckFrostTerrain(GraphicsDevice device, RenderTarget2D target, Color background)
    {
        Type frost = typeof(TileGlowManager), renderer = typeof(IceTileSpriteRenderer);
        Type button = Heat.Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true);
        bool Button() => (bool)button.GetProperty("ThirdEnabled", All).GetValue(null);
        void SetButton(bool on) { if (Button() != on) button.GetMethod("ToggleThird", All).Invoke(null, null); }
        using var effect = new Effect(device, File.ReadAllBytes("Effects/IceFrostTerrain.fxb"));
        // The CPU side gets the device too, for its frost texture; no effect turns the card path off.
        void UseFrostGpu(bool on) => renderer.GetMethod("UseFrostGpuEffect", All).Invoke(null, new object[] { on ? effect : null, device });
        bool saved = Button();
        try
        {
            TileGlowManager.ClearAllGlows();
            var manager = new TileGlowManager();
            MethodInfo rebuild = frost.GetMethod("UpdateGlowingTiles", All);
            // Frost only lies on tiles within two of open air, so the ground gets
            // pockets every five tiles to give it a full screen of surfaces.
            for (int x = 72; x < 190; x += 5)
            for (int y = 154; y < 184; y += 5)
            for (int dx = 0; dx < 2; dx++)
            for (int dy = 0; dy < 2; dy++) GameMain.tile[x + dx, y + dy].ClearEverything();
            SetTick(60000);
            TileGlowManager.ApplyGlowInRadius(new Vector2(130 * 16, 164 * 16), 760f, 100000);
            TileGlowManager.ApplyGlowInRadius(new Vector2(185 * 16, 126 * 16), 300f, 100000);
            // Two pictures 6 ticks apart while the frost is still brightening, so the
            // previous and current pictures differ.
            SetTick(60006); rebuild.Invoke(manager, null);
            SetTick(60012); rebuild.Invoke(manager, null);
            var tiles = (IList)frost.GetProperty("VisibleTiles", All).GetValue(null);
            Console.WriteLine($"Frosted tiles in the picture: {tiles.Count}");
            Check(tiles.Count > 2500, "a screen of frosted cave");

            var draw = new IceTileSpriteRenderer();
            var cpu = new Color[target.Width * target.Height];
            var gpu = new Color[target.Width * target.Height];
            void Render(bool onGpu, Color[] into)
            {
                SetButton(onGpu); UseFrostGpu(onGpu);
                device.SetRenderTarget(target);
                device.Clear(background);
                draw.PostDrawTiles();
                device.SetRenderTarget(null);
                target.GetData(into);
            }
            foreach (uint offset in new uint[] { 0, 3, 5 })
            {
                SetTick(60012 + offset);
                Render(false, cpu);
                Render(true, gpu);
                long sum = 0; int frosted = 0, worst = 0, missing = 0, extra = 0;
                for (int i = 0; i < cpu.Length; i++)
                {
                    Color a = cpu[i], b = gpu[i];
                    bool aFrost = a != background, bFrost = b != background;
                    if (!aFrost && !bFrost) continue;
                    frosted++;
                    int diff = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
                    sum += diff; worst = Math.Max(worst, diff);
                    if (aFrost && !bFrost && Lum(a, background) > 3) missing++;
                    if (bFrost && !aFrost && Lum(b, background) > 3) extra++;
                }
                double mean = sum / (double)Math.Max(1, frosted);
                Console.WriteLine($"Frost tick +{offset}: {frosted} frosted pixels, mean difference {mean:F2} of 255, worst {worst}, "
                    + $"frost only on the CPU: {missing}, only on the card: {extra}");
                Check(frosted > 400000 && mean < 1.5 && worst <= 8 && missing < frosted / 500 && extra < frosted / 500,
                    $"frost tick +{offset}: the card draws the CPU frost, the same within a shade or two");
                if (offset == 3) { Save("frost-cpu.png", cpu); Save("frost-gpu.png", gpu); }
            }
            SaveZoomedIn("zoom-frost-gpu.png", device, target, () => { SetButton(true); UseFrostGpu(true); draw.PostDrawTiles(); });
            SaveZoomedIn("zoom-frost-cpu.png", device, target, () => { SetButton(false); UseFrostGpu(false); draw.PostDrawTiles(); });

            // The cost to the CPU per frame, over 60 frames with a new picture every 6.
            FieldInfo built = renderer.GetField("frostGpuBuiltVersion", All);
            double Cost(bool onGpu)
            {
                SetButton(onGpu); UseFrostGpu(onGpu);
                device.SetRenderTarget(target);
                for (int frame = 0; frame < 12; frame++) { SetTick(60012 + (uint)(frame % 6)); draw.PostDrawTiles(); }
                var watch = Stopwatch.StartNew();
                for (int frame = 0; frame < 60; frame++)
                {
                    SetTick(60012 + (uint)(frame % 6));
                    if (onGpu && frame % 6 == 0) built.SetValue(null, int.MinValue);
                    draw.PostDrawTiles();
                }
                double ms = watch.Elapsed.TotalMilliseconds / 60;
                device.SetRenderTarget(null);
                target.GetData(gpu);
                return ms;
            }
            double cpuCost = Cost(false), gpuCost = Cost(true);
            Console.WriteLine($"Frost cost to the CPU per frame, {tiles.Count} frosted tiles at {Width}x{Height}: CPU frost {cpuCost:F2} ms, "
                + $"graphics card frost {gpuCost:F2} ms (with its rebuild every 6th frame)");
            Check(gpuCost < cpuCost / 2, "the graphics card frost costs the CPU half or less");
        }
        finally
        {
            renderer.GetMethod("UseFrostGpuEffect", All).Invoke(null, new object[] { null, null });
            SetButton(saved);
            TileGlowManager.ClearAllGlows();
        }
    }

    // A heat coat under psychic carries its pink as blue below alpha
    // (IceObjectSpriteRenderer.ThermalCoat); the coat shader turns it pink.
    private static void CheckHeatCoatPink(GraphicsDevice device, RenderTarget2D target, SpriteBatch batch, Texture2D stone)
    {
        using var shader = new Effect(device, File.ReadAllBytes("Effects/IceObjectFrost.fxb"));
        Type math = Heat.Assembly.GetType("SariaMod.TileGlow.IceObjectFrostMath", true);
        shader.Parameters["MatrixTransform"].SetValue((Matrix)math.GetMethod("Projection", All).Invoke(null, new object[] { Matrix.Identity, target.Width, target.Height }));
        var coat = Heat.Assembly.GetType("SariaMod.TileGlow.IceObjectSpriteRenderer", true).GetMethod("ThermalCoat", All);
        Color Coat(float pink) => (Color)coat.Invoke(null, new object[] { true, .8f, pink });
        var pixels = new Color[target.Width * target.Height];
        device.SetRenderTarget(target); device.Clear(Color.Black);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, shader, Matrix.Identity);
        var frame = new Rectangle(18, 18, 16, 16);
        batch.Draw(stone, new Vector2(100, 100), frame, Color.White * .8f, 0f, Vector2.Zero, 8f, SpriteEffects.None, -3.4f);
        batch.Draw(stone, new Vector2(300, 100), frame, Coat(0f), 0f, Vector2.Zero, 8f, SpriteEffects.None, -3.4f);
        batch.Draw(stone, new Vector2(500, 100), frame, Coat(.3f), 0f, Vector2.Zero, 8f, SpriteEffects.None, -3.4f);
        batch.End();
        device.SetRenderTarget(null); target.GetData(pixels);
        Vector3 Block(int x)
        {
            Vector3 sum = Vector3.Zero;
            for (int y = 100; y < 228; y++) for (int px = x; px < x + 128; px++) { Color c = pixels[y * target.Width + px]; sum += new Vector3(c.R, c.G, c.B); }
            return sum / (128 * 128);
        }
        Vector3 white = Block(100), plain = Block(300), pink = Block(500);
        Console.WriteLine($"Heat coat on stone: before {white}, plain {plain}, pink turn .3 {pink}");
        Check(white == plain, "a heat coat with no pink draws exactly as before");
        Check(Math.Abs(pink.X - plain.X) < 2 && pink.Z > plain.Z + 15 && pink.Y > plain.Y, "a heat coat under psychic turns pink in the shader");
    }

    private static int Lum(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

    // Buried tiles: what Terraria skips is exactly what is drawn in its place, and
    // drawn as Terraria draws a one piece tile in that light.
    private static void CheckNatives(GraphicsDevice device, RenderTarget2D target, Effect effect, SpriteBatch batch, Color background)
    {
        var light = new Color(200, 120, 90);
        using var lightFixture = new Hook(typeof(Lighting).GetMethod("GetCornerColors", All),
            (CornerColors)((int x, int y, out VertexColors colors, float scale) => colors = new VertexColors(light)));
        UseGpu(effect, device);
        Call("BeginMoltenSolidRebuild");
        var skips = (Func<int, int, bool>)Delegate.CreateDelegate(typeof(Func<int, int, bool>), Heat.GetMethod("SkipsNativeTile", All));
        Rectangle area = GetField<Rectangle>("heatWalkArea");
        var skipped = new List<Point>();
        for (int y = area.Top; y < area.Bottom; y++)
        for (int x = area.Left; x < area.Right; x++)
            if (skips(x, y)) skipped.Add(new Point(x, y));
        int count = GetField<int>("moltenNativeCount");
        bool buriedOnly = skipped.All(p => SolidAbove(p.X, p.Y) >= 2 && !GameMain.tile[p.X, p.Y].IsHalfBlock && GameMain.tile[p.X, p.Y].Slope == SlopeType.Solid);
        Console.WriteLine($"Buried heated tiles Terraria skips and the card draws: {count}");
        Check(count > 2000 && skipped.Count == count && buriedOnly, "Terraria skips exactly the buried plain tiles the card draws");
        Call("EndMoltenSolidRebuild");
        Check(!skips(skipped[0].X, skipped[0].Y), "nothing is skipped outside Terraria's redraw");

        var drawn = new Color[target.Width * target.Height];
        var reference = new Color[target.Width * target.Height];
        device.SetRenderTarget(target); device.Clear(background);
        Call("DrawHeatGpuNatives");
        device.SetRenderTarget(null); target.GetData(drawn);
        device.SetRenderTarget(target); device.Clear(background);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
            RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
        foreach (Point p in skipped)
        {
            Tile tile = GameMain.tile[p.X, p.Y];
            batch.Draw(TextureAssets.Tile[tile.TileType].Value, new Vector2(p.X * 16, p.Y * 16) - GameMain.screenPosition,
                new Rectangle(tile.TileFrameX, tile.TileFrameY, 16, 16), light);
        }
        batch.End();
        device.SetRenderTarget(null); target.GetData(reference);
        int worst = 0, covered = 0;
        for (int i = 0; i < drawn.Length; i++)
        {
            int diff = Math.Max(Math.Abs(drawn[i].R - reference[i].R), Math.Max(Math.Abs(drawn[i].G - reference[i].G), Math.Abs(drawn[i].B - reference[i].B)));
            worst = Math.Max(worst, diff);
            if (reference[i] != background) covered++;
        }
        Console.WriteLine($"Buried tiles drawn by the card against SpriteBatch: {covered} pixels, worst difference {worst}");
        Check(covered > 100000 && worst <= 2, "the card draws a buried tile exactly as a one piece tile in its light");

        Type rework = Heat.Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true);
        rework.GetMethod("ToggleSecond", All).Invoke(null, null);
        Call("BeginMoltenSolidRebuild"); Call("EndMoltenSolidRebuild");
        bool offSkips = (bool)Heat.GetProperty("HasMoltenSkip", All).GetValue(null);
        rework.GetMethod("ToggleSecond", All).Invoke(null, null);
        Check(!offSkips, "with the second round off Terraria's next redraw skips nothing");
        ((IList)GetField<object>("heatMaterialCells")).Clear();
        Call("BeginMoltenSolidRebuild"); Call("EndMoltenSolidRebuild");
        Check(!(bool)Heat.GetProperty("HasMoltenSkip", All).GetValue(null), "with the heat gone Terraria's next redraw skips nothing");
    }

    // Fully zoomed in (2x), as the user saw it: the terrain drawn the way Terraria
    // draws its tile image, then the effect on top. Saved for a look, not compared.
    private static void SaveZoomedIn(string name, GraphicsDevice device, RenderTarget2D target, Action overlay)
    {
        Vector2 zoom = GameMain.GameViewMatrix.Zoom;
        GameMain.GameViewMatrix.Zoom = new Vector2(2f);
        try
        {
            device.SetRenderTarget(target);
            device.Clear(new Color(18, 16, 24));
            var batch = GameMain.spriteBatch;
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
            int left = (int)(GameMain.screenPosition.X / 16) - 1, top = (int)(GameMain.screenPosition.Y / 16) - 1;
            for (int y = top; y < top + Height / 16 + 3; y++)
            for (int x = left; x < left + Width / 16 + 3; x++)
            {
                Tile tile = GameMain.tile[x, y];
                if (!tile.HasTile) continue;
                batch.Draw(TextureAssets.Tile[tile.TileType].Value, new Vector2(x * 16, y * 16) - GameMain.screenPosition,
                    new Rectangle(tile.TileFrameX, tile.TileFrameY, 16, 16), new Color(150, 140, 135));
            }
            batch.End();
            overlay();
            device.SetRenderTarget(null);
            var pixels = new Color[Width * Height];
            target.GetData(pixels);
            Save(name, pixels);
        }
        finally { GameMain.GameViewMatrix.Zoom = zoom; }
    }

    private static void Save(string name, Color[] pixels)
    {
        using var texture = new Texture2D(GameMain.spriteBatch.GraphicsDevice, Width, Height);
        texture.SetData(pixels);
        using var stream = File.Create(Path.Combine(Output, name));
        texture.SaveAsPng(stream, Width, Height);
    }

    private static void SaveDifference(Color[] a, Color[] b)
    {
        var diff = new Color[a.Length];
        for (int i = 0; i < a.Length; i++)
        {
            int d = Math.Min(255, 8 * Math.Max(Math.Abs(a[i].R - b[i].R), Math.Max(Math.Abs(a[i].G - b[i].G), Math.Abs(a[i].B - b[i].B))));
            diff[i] = new Color(d, d, d);
        }
        Save("difference-x8.png", diff);
    }
}
