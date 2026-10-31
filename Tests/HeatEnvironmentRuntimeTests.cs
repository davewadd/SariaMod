using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

internal static class HeatEnvironmentRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Manager = typeof(TileHeatManager);
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", All);
    private static int checks;
    private static object Call(string name, params object[] args) => Manager.GetMethod(name, All).Invoke(null, args);
    private static IDictionary Map(string name) => (IDictionary)Manager.GetField(name, All).GetValue(null);
    private static T Value<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static float Sample(int x, int y) => (float)Call("SampleHeatVisual", x, y);
    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);
    private static bool Query(string method, int x, int y, out float opacity)
    {
        object[] args = { x, y, 0f };
        bool found = (bool)Call(method, args); opacity = (float)args[2]; return found;
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"FAIL: heat environment: {message}; "
            + $"tick={Main.GameUpdateCount}, heat={Map("heatedTiles").Count}, current={Map("heatVisualCurrent").Count}, previous={Map("heatVisualPrevious").Count}");
        checks++;
    }
    private static void Stone(int x, int y)
    {
        Tile tile = Main.tile[x, y]; tile.HasTile = true; tile.TileType = TileID.Stone;
    }

    public static void Run()
    {
        checks = 0;
        using var state = new TileThermalFixtureState();
        var tiles = Main.tile; var sections = Main.sectionManager;
        int width = Main.maxTilesX, height = Main.maxTilesY, screenWidth = Main.screenWidth, screenHeight = Main.screenHeight, mode = Main.netMode;
        bool server = Main.dedServ, menu = Main.gameMenu;
        object tick = Clock.GetValue(null); Vector2 camera = Main.screenPosition;
        bool solid = Main.tileSolid[TileID.Stone], top = Main.tileSolidTop[TileID.Stone], important = Main.tileFrameImportant[TileID.Stone];
        bool plantImportant = Main.tileFrameImportant[TileID.Plants];
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            Main.sectionManager = null; Main.netMode = NetmodeID.MultiplayerClient; Main.dedServ = Main.gameMenu = false;
            Main.screenWidth = 800; Main.screenHeight = 600; Main.screenPosition = new Vector2(1200f);
            Main.tileSolid[TileID.Stone] = true; Main.tileSolidTop[TileID.Stone] = Main.tileFrameImportant[TileID.Stone] = false;
            Main.tileFrameImportant[TileID.Plants] = true;
            Call("InitializeOptimizedTileHeatRenderer"); Call("ClearOptimizedTileHeatWorldState");
            Stone(100, 100); Stone(100, 101); Stone(103, 100);
            Tile plant = Main.tile[101, 100]; plant.HasTile = true; plant.TileType = TileID.Plants;
            Tile wall = Main.tile[99, 100]; wall.WallType = WallID.Stone;
            Tick(900); TileGlowManager.ApplyGlowToTile(101, 100, 0, 64);
            var frost = (IDictionary)typeof(TileGlowManager).GetField("glowingTiles", All).GetValue(null);
            object coldBefore = frost[(101, 100)];
            Tick(1000); TileHeatManager.ApplyHeatToTile(100, 100, 0, 64, owner: 2, damage: 80);
            object hotBefore = Map("heatedTiles")[(100, 100)];
            for (int i = 0; i < 40; i++) Call("UpdateVisualHeatStates");
            Call("UpdateHeatVisualField"); Tick(1004);
            float cameraSuppression = Value<float>(frost[(101, 100)], "VisualHeatSuppression");
            Check(cameraSuppression == 0f, "multiplayer camera cannot author permanent frost suppression");
            Main.netMode = NetmodeID.SinglePlayer;
            typeof(TileGlowManager).GetMethod("UpdateAuthoritativeArtworkFrost", All).Invoke(null, null);
            Main.netMode = NetmodeID.MultiplayerClient;
            Console.WriteLine($"Heat authority diagnostic: cameraMask={cameraSuppression:R}, authorityMask={Value<float>(frost[(101, 100)], "VisualHeatSuppression"):R}.");
            Console.WriteLine($"Heat field diagnostic: core={Sample(100, 100):R}, rim1={Sample(101, 100):R}, rim2={Sample(102, 100):R}, rim3={Sample(103, 100):R}, cells={Map("heatVisualCurrent").Count}.");
            Check(Sample(100, 100) > 0.75f, "real hot core retains strong red coating");
            Check(Sample(100, 100) > Sample(101, 100) && Sample(101, 100) > Sample(102, 100)
                && Sample(102, 100) > 0f && Sample(103, 100) > 0f && Sample(112, 100) == 0f,
                "core retains its compact falloff while subdued artwork reaches adjacent terrain without self propagation");
            Check(Query("TryGetObjectHeat", 101, 100, out float objectOpacity) && objectOpacity > 0.1f,
                "nearby foliage receives only a cached native sprite coating");
            Check(!Query("TryGetObjectHeat", 100, 100, out _), "ordinary terrain uses the material pass without double coating");
            Check(Query("TryGetWallHeat", 99, 100, out float wallOpacity) && wallOpacity > 0.1f && wallOpacity < objectOpacity,
                "hammerable background wall receives subordinate red coverage");
            Check(!Query("TryGetWallHeat", 98, 100, out _), "empty background does not invent a wall sprite");
            TileGlowData coldAfter = (TileGlowData)frost[(101, 100)];
            object withoutDisplayChange = coldAfter;
            typeof(TileGlowData).GetField("VisualHeatSuppression", All).SetValue(withoutDisplayChange, 0f);
            Check(Map("heatedTiles").Count == 1 && Map("heatedTiles")[(100, 100)].Equals(hotBefore)
                && withoutDisplayChange.Equals(coldBefore), "visual update preserves every frost field except display suppression, and exact heat damage, owner and duration");
            Check(Value<float>(coldAfter, "VisualHeatSuppression") > 0f, "newer decorative heat suppresses only the old frost appearance");
            Check(!TileHeatManager.IsTileHeated(101, 100) && !TileHeatManager.IsTileHeated(99, 100)
                && TileHeatManager.IsTileHeated(100, 100), "coated objects and walls are not gameplay heat or falling-ember sources");
            Check(!(bool)Call("HasExactHeatInArea", new Rectangle(1616, 1600, 16, 16), 0, TileHeatManager.HeatDamageIntensityThreshold),
                "decorative object has no contact heat hitbox");
            Check(Map("heatVisualCurrent").Count <= (int)Manager.GetField("MaximumHeatVisualCells", All).GetRawConstantValue(),
                "field stays within its hard cache bound");

            var field = Map("heatVisualCurrent");
            object a = Call("HeatMaterialGrid", field, 100, 100), b = Call("HeatMaterialGrid", field, 101, 100);
            Vector4 ae = Value<Vector4>(a, "Edges"), be = Value<Vector4>(b, "Edges");
            Vector4 ac = Value<Vector4>(a, "Corners"), bc = Value<Vector4>(b, "Corners");
            Check(Math.Abs(ae.Y - be.X) < 0.000001f && Math.Abs(ac.Y - bc.X) < 0.000001f
                && Math.Abs(ac.W - bc.Z) < 0.000001f, "adjacent tiles use identical edge and corner opacity");
            var supportFixture = new Dictionary<(int x, int y), float> { [(102, 100)] = 0.4f, [(103, 100)] = 0f };
            object ring = Call("HeatMaterialGrid", supportFixture, 103, 100);
            Vector4 ringEdges = Value<Vector4>(ring, "Edges");
            Check(Value<float>(ring, "Center") == 0f && ringEdges.X > 0f && ringEdges.Y == 0f,
                "zero-valued support cell finishes the fade instead of cutting off its shared edge");
            Check((float)Call("HeatFringeWeight", 3, 0) == 0f
                && (float)Call("HeatFringeWeight", 1, 2) == (float)Call("HeatFringeWeight", -2, 1),
                "visual boundary kernel is bounded and rotationally symmetric");
            int previousTick = (int)Manager.GetField("heatVisualTick", All).GetValue(null);
            Tick(1002); Call("UpdateHeatVisualField");
            Check((int)Manager.GetField("heatVisualTick", All).GetValue(null) == previousTick,
                "stationary camera does not rebuild the field every tick");
            Check(Sample(100, 100) > 0f && Sample(100, 100) < (float)field[(100, 100)],
                "render samples interpolate between cached updates");
            Tick(1004); Main.sectionManager = new WorldSections(2, 2);
            Check(!Query("TryGetObjectHeat", 101, 100, out _) && !Query("TryGetWallHeat", 99, 100, out _),
                "unloaded terrain cannot display stale native coatings");
            Main.sectionManager = null;
            Call("CoolByFrost", 100, 100, 1f);
            Check(Map("heatedTiles").Count == 0 && Sample(100, 100) > 0f, "cold removes damage before the normal visual tail finishes");
            for (int i = 0; i < 180; i++) Call("UpdateVisualHeatStates");
            Tick(1200); Call("UpdateHeatVisualField"); Tick(1204);
            Check(!Query("TryGetObjectHeat", 101, 100, out _) && !Query("TryGetWallHeat", 99, 100, out _),
                "objects and walls stop glowing when their real heat source fades");
            Main.dedServ = true; Call("UpdateHeatVisualField");
            Check(Map("heatVisualCurrent").Count == 0 && Map("heatVisualPrevious").Count == 0,
                "dedicated server keeps no decorative field");
            Main.dedServ = false;
            CheckMaterial();
            CheckSaturation();
            Console.WriteLine($"Completed {checks} heat environment material, smoothing and gameplay-isolation checks (no GPU).");
        }
        finally
        {
            Main.tile = tiles; Main.sectionManager = sections; Main.maxTilesX = width; Main.maxTilesY = height;
            Main.screenWidth = screenWidth; Main.screenHeight = screenHeight; Main.screenPosition = camera;
            Main.netMode = mode; Main.dedServ = server; Main.gameMenu = menu; Clock.SetValue(null, tick);
            Main.tileSolid[TileID.Stone] = solid; Main.tileSolidTop[TileID.Stone] = top; Main.tileFrameImportant[TileID.Stone] = important;
            Main.tileFrameImportant[TileID.Plants] = plantImportant;
        }
    }

    private static void CheckMaterial()
    {
        Type material = Manager.Assembly.GetType("SariaMod.TileGlow.HeatEnvironmentMaterial");
        Type geometry = Manager.Assembly.GetType("SariaMod.TileGlow.IceFrostMaterial");
        var pattern = material.GetMethod("Pattern", All).CreateDelegate<Func<int, int, Color>>();
        var contains = geometry.GetMethod("Contains", All).CreateDelegate<Func<int, int, int, bool>>();
        var source = geometry.GetMethod("Source", All).CreateDelegate<Func<int, int, int, Rectangle>>();
        Color[] pixels = (Color[])material.GetMethod("CreatePixels", All).Invoke(null, null);
        int atlasWidth = (int)geometry.GetField("AtlasWidth", All).GetRawConstantValue();
        bool premultiplied = true, red = true; var variations = new HashSet<uint>();
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            Color color = pattern(x, y); variations.Add(color.PackedValue);
            premultiplied &= color.R <= color.A && color.G <= color.A && color.B <= color.A;
            red &= color.R > color.G && color.R > color.B;
        }
        Check(premultiplied && red, "ember pigment remains red and correctly premultiplied");
        Check(variations.Count > 100, "material has surface detail rather than a flat color");
        Check(pattern(63, 17) == pattern(-1, 81) && pattern(64, 64) == pattern(0, 0),
            "world-anchored grain wraps continuously without restarting on each tile");
        for (int shape = 0; shape < 6; shape++)
        {
            Rectangle frame = source(2, 3, shape); bool correct = true;
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                correct &= pixels[(frame.Y + y) * atlasWidth + frame.X + x]
                    == (contains(shape, x, y) ? pattern(32 + x, 48 + y) : Color.Transparent);
            Check(correct, "material follows existing native occupancy shape " + shape);
            Check(pixels[(frame.Y - 1) * atlasWidth + frame.X].A == 0
                && pixels[frame.Y * atlasWidth + frame.X - 1].A == 0, "atlas gutter stays transparent for shape " + shape);
        }
    }

    private static void CheckSaturation()
    {
        Call("ClearHeatVisualField");
        var current = (Dictionary<(int x, int y), float>)Map("heatVisualCurrent");
        var previous = (Dictionary<(int x, int y), float>)Map("heatVisualPrevious");
        var add = Manager.GetMethod("AddHeatVisualSample", All).CreateDelegate<Action<int, int, float>>();
        for (int y = 10; y < 80; y++)
        for (int x = 10; x < 80; x++) add(x, y, 0.8f);
        int cap = (int)Manager.GetField("MaximumHeatVisualCells", All).GetRawConstantValue();
        Check(current.Count > cap - 9 && current.Count <= cap, "saturated admission stays bounded");
        bool completeSupport = true;
        foreach (var entry in current)
        {
            if (entry.Value > 0f)
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    completeSupport &= current.ContainsKey((entry.Key.x + dx, entry.Key.y + dy));
            previous.Add(entry.Key, entry.Value); Stone(entry.Key.x, entry.Key.y);
        }
        Check(completeSupport, "every admitted saturated pigment sample retains its complete taper ring");
        current.Clear();
        for (int y = 150; y < 220; y++)
        for (int x = 150; x < 220; x++) add(x, y, 0.7f);
        foreach (var entry in current) Stone(entry.Key.x, entry.Key.y);
        Call("CacheHeatMaterialCells");
        var cells = (IList)Manager.GetField("heatMaterialCells", All).GetValue(null);
        Check(cells.Count == current.Count + previous.Count && cells.Count <= cap * 2,
            "two saturated disjoint camera fields retain their entire bounded incoming/outgoing union");
        bool retainedTail = false;
        foreach (object cell in cells)
            retainedTail |= Value<float>(Value<object>(cell, "Previous"), "Center") > 0f
                && Value<float>(Value<object>(cell, "Current"), "Center") == 0f;
        Check(retainedTail, "saturated outgoing terrain retains its interpolation tail");
        Call("ClearHeatVisualField");
    }
}
