using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Pure palette, shared-edge interpolation, occupancy and native-frame guards.
// No game launch, shader creation or graphics-device dependency.
internal static class HeatMoltenTerrainRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Manager = typeof(TileHeatManager);
    private delegate Color SampleColors(ReadOnlySpan<Color> colors, int x, int y);
    private static int checks;
    private static T Function<T>(string name) where T : Delegate => Manager.GetMethod(name, All).CreateDelegate<T>();
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: restored molten terrain: " + message);
        checks++;
    }

    public static void Run()
    {
        checks = 0;
        CheckPalette();
        CheckGeometry();
        CheckSharedEdges();
        CheckLifecycleAndFrames();
        CheckCompiledPassOrder();
        Console.WriteLine($"Completed {checks} restored molten terrain palette, native-detail, geometry and lifecycle checks (no GPU).");
    }

    private static void CheckPalette()
    {
        var foundation = Function<Func<float, Color>>("MoltenTerrainFoundation");
        var relief = Function<Func<float, Color>>("MoltenTerrainRelief");
        var emission = Function<Func<float, float, float, int, Color>>("MoltenTerrainEmission");
        var pigment = Function<Func<float, float, float, int, Color>>("MoltenTerrainPigment");
        var strength = Function<Func<float, float>>("GetMoltenVisualStrength");
        var originalBody = Function<Func<float, Color>>("GetMoltenBodyColor");
        Color shadow = (Color)Manager.GetField("MoltenShadowRed", All).GetValue(null);
        Color body = (Color)Manager.GetField("MoltenBodyRed", All).GetValue(null);
        Check(shadow == new Color(68, 3, 2) && body == new Color(168, 12, 4),
            "foundation reuses the original dark-crimson endpoints");
        bool sameFoundation = true, sameRelief = true, bounded = true;
        for (int i = 0; i <= 100; i++)
        {
            float coverage = i / 100f;
            float intensity = MathHelper.Clamp(coverage / 0.80f, 0f, 1f);
            float hot = strength(intensity);
            Color expected = Color.Lerp(shadow, body, hot) * ((0.24f + hot * 0.42f) * coverage);
            sameFoundation &= foundation(coverage) == expected;
            expected = originalBody(intensity) * ((0.30f + hot * 0.62f) * coverage); expected.A = 0;
            sameRelief &= relief(coverage) == expected;
            Color tint = foundation(coverage), red = pigment(coverage, 1600f, 1800f, 700);
            bounded &= tint.R <= tint.A && tint.G <= tint.A && tint.B <= tint.A
                && red.A == tint.A && red.R >= red.G && red.G >= red.B;
        }
        Check(sameFoundation, "foundation follows the original strength-dependent palette and opacity");
        Check(sameRelief, "native detail uses original body red and additive alpha, not generated grain");
        Check(bounded, "foundation remains premultiplied and emission never adds another opaque layer");
        Check(foundation(0f) == Color.Transparent && relief(0f) == Color.Transparent
            && emission(0f, 0f, 0f, 0) == Color.Transparent && pigment(0f, 0f, 0f, 0) == Color.Transparent,
            "all terrain layers fade completely at zero shared coverage");
        Check(foundation(float.NaN) == Color.Transparent && relief(float.PositiveInfinity) == Color.Transparent
            && emission(1f, float.NaN, 0f, 0) == Color.Transparent && foundation(-1f) == Color.Transparent
            && foundation(2f) == foundation(1f), "invalid inputs cannot create unbounded molten color");
        int min = 255, max = 0; bool smooth = true; Color previous = emission(0.8f, 1600f, 1800f, 0);
        for (int tick = 0; tick <= 3600; tick++)
        {
            Color color = emission(0.8f, 1600f, 1800f, tick);
            min = Math.Min(min, color.R); max = Math.Max(max, color.R);
            smooth &= Math.Abs(color.R - previous.R) <= 3 && color.A == 0;
            previous = color;
        }
        Console.WriteLine($"Heat molten terrain diagnostic: animated red contribution={min}..{max}, full-core foundation={foundation(0.8f)}, relief={relief(0.8f)}.");
        Check(max > min && max < 85 && min >= 50, "restrained animated fill retains molten motion without bright opaque grain");
        Check(smooth, "pulse and clipped highlights move smoothly without discrete animation-frame jumps");
    }

    private static List<MethodBase> Calls(MethodBase method)
    {
        object[] args = { method, 1024 * 1024 };
        return (List<MethodBase>)typeof(IceFrostProducerRuntimeTests).GetMethod("References", All).Invoke(null, args);
    }

    private static void CheckCompiledPassOrder()
    {
        var calls = Calls(typeof(HeatEnvironmentRenderer).GetMethod("PostDrawTiles", All));
        string[] passes = calls.Where(m => m.DeclaringType == typeof(Terraria.Graphics.TileBatch)
                && (m.Name == "Begin" || m.Name == "End")
                || m.DeclaringType == Manager && (m.Name == "DrawMoltenTerrain" || m.Name == "DrawMoltenTerrainRelief"))
            .Select(m => m.Name).ToArray();
        Check(passes.SequenceEqual(new[] { "Begin", "DrawMoltenTerrain", "End", "Begin", "DrawMoltenTerrainRelief", "End" }),
            "compiled renderer completes foundation batch before opening the native-relief batch");
        var submissions = Calls(Manager.GetMethod("DrawMoltenTerrainPass", All));
        Check(submissions.Count(m => (m.DeclaringType == typeof(Terraria.Graphics.TileBatch)
                || m.DeclaringType == typeof(TileMaterialBatch)) && m.Name == "Draw") == 1,
            "each compiled pass has one geometry submission path, not alternating pixel/native draws");
        Check(Calls(Manager.GetMethod("DrawMoltenTerrain", All)).Any(m => m.Name == "DrawMoltenTerrainPass")
            && Calls(Manager.GetMethod("DrawMoltenTerrainRelief", All)).Any(m => m.Name == "DrawMoltenTerrainPass"),
            "separate passes reuse the same clipping and shared-vertex geometry implementation");
    }

    private static void CheckGeometry()
    {
        var shapes = (Rectangle[][])Manager.GetField("moltenTerrainRuns", All).GetValue(null);
        Type geometry = Manager.Assembly.GetType("SariaMod.TileGlow.IceFrostMaterial", true);
        var contains = geometry.GetMethod("Contains", All).CreateDelegate<Func<int, int, int, bool>>();
        Check(shapes.Length == 6 && shapes[0].Length == 4 && shapes[5].Length == 2,
            "full and half tiles use only their four or two occupied shared-grid quads");
        for (int shape = 0; shape < shapes.Length; shape++)
        {
            int[] pixels = new int[256]; bool clipped = true;
            foreach (Rectangle run in shapes[shape])
            {
                clipped &= run.Left >= 0 && run.Top >= 0 && run.Right <= 16 && run.Bottom <= 16
                    && run.Width > 0 && run.Height > 0 && run.Left / 8 == (run.Right - 1) / 8
                    && run.Top / 8 == (run.Bottom - 1) / 8;
                for (int y = run.Top; y < run.Bottom; y++)
                for (int x = run.Left; x < run.Right; x++) pixels[y * 16 + x]++;
            }
            bool exact = true;
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++) exact &= pixels[y * 16 + x] == (contains(shape, x, y) ? 1 : 0);
            Check(exact && clipped, "shape " + shape + " follows native occupancy exactly, without gaps or double-painted pixels");
            Check(shapes[shape].Length <= 12, "shape " + shape + " retains a fixed small submission bound");
        }
    }

    private static void CheckSharedEdges()
    {
        var sample = Function<SampleColors>("SampleMoltenTerrainColor");
        var pigment = Function<Func<float, float, float, int, Color>>("MoltenTerrainPigment");
        var relief = Function<Func<float, Color>>("MoltenTerrainRelief");
        Color[] a = new Color[9], b = new Color[9], ar = new Color[9], br = new Color[9];
        for (int y = 0; y < 3; y++)
        for (int x = 0; x < 3; x++)
        {
            float ca = 0.7f - x * 0.05f - y * 0.025f, cb = 0.7f - (x + 2) * 0.05f - y * 0.025f;
            a[y * 3 + x] = pigment(ca, 1600 + x * 8, 1800 + y * 8, 800);
            b[y * 3 + x] = pigment(cb, 1616 + x * 8, 1800 + y * 8, 800);
            ar[y * 3 + x] = relief(ca); br[y * 3 + x] = relief(cb);
        }
        bool joined = true;
        for (int y = 0; y <= 16; y++) joined &= sample(a, 16, y) == sample(b, 0, y)
            && sample(ar, 16, y) == sample(br, 0, y);
        Check(joined, "neighbor foundation, pulse and native-relief colors agree at every shared edge point");
        Check(sample(a, 0, 0) == a[0] && sample(a, 8, 8) == a[4] && sample(a, 16, 16) == a[8],
            "interpolation retains exact corner and center anchors");
        Array.Clear(a, 0, a.Length); a[3] = Color.Red; a[4] = Color.Red;
        Check(sample(a, 16, 8) == Color.Transparent && sample(a, 12, 8).R > 0
            && sample(a, 12, 8).R < sample(a, 8, 8).R,
            "support-cell border tapers continuously to transparency instead of a contour floor");
    }

    private static void CheckLifecycleAndFrames()
    {
        var fits = Function<Func<int, int, int, int, bool>>("MoltenTerrainFrameFits");
        Check(fits(16, 32, 32, 48) && !fits(17, 32, 32, 48) && !fits(16, 33, 32, 48),
            "native frame permits exact texture bounds but never samples beyond them");
        Check(!fits(-1, 0, 32, 32) && !fits(0, -1, 32, 32) && !fits(0, 0, 15, 32)
            && !fits(int.MaxValue, 0, 32, 32), "invalid native frames cannot overflow or become texture guesses");
        using var state = new TileThermalFixtureState();
        var savedTile = Main.tile; var savedSections = Main.sectionManager;
        int width = Main.maxTilesX, height = Main.maxTilesY, mode = Main.netMode;
        bool server = Main.dedServ, menu = Main.gameMenu;
        bool solid = Main.tileSolid[TileID.Stone], top = Main.tileSolidTop[TileID.Stone], important = Main.tileFrameImportant[TileID.Stone];
        var allowed = Function<Func<int, int, bool>>("CanDrawMoltenTerrainCell");
        var draw = Function<Action<Terraria.Graphics.TileBatch>>("DrawMoltenTerrain");
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            Main.dedServ = Main.gameMenu = false; Main.netMode = NetmodeID.MultiplayerClient; Main.sectionManager = null;
            Main.tileSolid[TileID.Stone] = true; Main.tileSolidTop[TileID.Stone] = Main.tileFrameImportant[TileID.Stone] = false;
            Tile tile = Main.tile[100, 100]; tile.HasTile = true; tile.TileType = TileID.Stone;
            Check(allowed(100, 100) && !allowed(-1, 100) && !allowed(256, 100) && !allowed(101, 100),
                "live terrain validation rejects missing tiles and out-of-world cached cells");
            tile.IsActuated = true; Check(!allowed(100, 100), "actuated tiles cannot retain stale molten geometry"); tile.IsActuated = false;
            Main.tileFrameImportant[TileID.Stone] = true;
            Check(!allowed(100, 100), "object sprites stay with the modern native artwork pass");
            Main.tileFrameImportant[TileID.Stone] = false; Main.sectionManager = new WorldSections(2, 2);
            Check(!allowed(100, 100), "unloaded multiplayer sections cannot redraw stale native frames");
            Main.sectionManager = null; Main.dedServ = true;
            draw(null); new HeatEnvironmentRenderer().PostDrawTiles();
            Check(!allowed(100, 100), "dedicated server exits before texture or graphics access");
            Main.dedServ = false; Main.gameMenu = true; draw(null); new HeatEnvironmentRenderer().PostDrawTiles();
            Check(!allowed(100, 100), "menu rendering exits before texture or graphics access");
            bool ownsTexture = false;
            foreach (FieldInfo field in typeof(HeatEnvironmentRenderer).GetFields(All | BindingFlags.DeclaredOnly))
                ownsTexture |= typeof(Texture2D).IsAssignableFrom(field.FieldType);
            new HeatEnvironmentRenderer().Unload();
            Check(!ownsTexture, "renderer no longer allocates or owns the generated grain texture");
        }
        finally
        {
            Main.tile = savedTile; Main.sectionManager = savedSections; Main.maxTilesX = width; Main.maxTilesY = height;
            Main.netMode = mode; Main.dedServ = server; Main.gameMenu = menu;
            Main.tileSolid[TileID.Stone] = solid; Main.tileSolidTop[TileID.Stone] = top; Main.tileFrameImportant[TileID.Stone] = important;
        }
    }
}
