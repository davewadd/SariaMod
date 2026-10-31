using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

// Retains the old terrain kernel and transfer order as an independent reference.
// Compare exact floats, paired exposure dates, dictionary admission and order.
internal static class HeatArtworkPreparationRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Heat = typeof(TileHeatManager), Frost = typeof(TileGlowManager);
    private static readonly Type ExposureType = Heat.GetNestedType("ArtworkExposure", All);
    private static int checks;
    private readonly record struct Exposure(int Tick, float Strength, int NewestTick, float NewestStrength)
    {
        internal float After(int frost) => Math.Max(frost == int.MinValue || Tick > frost ? Strength : 0f,
            frost == int.MinValue || NewestTick > frost ? NewestStrength : 0f);
        internal Exposure Add(float value, int tick) => new(
            Strength <= 0f || value >= Strength ? tick : Tick,
            Strength <= 0f || value >= Strength ? value : Strength,
            NewestStrength <= 0f || tick > NewestTick ? tick : NewestTick,
            NewestStrength <= 0f || tick > NewestTick ? value : tick == NewestTick ? Math.Max(NewestStrength, value) : NewestStrength);
    }
    private static IDictionary Map(Type type, string name) => (IDictionary)type.GetField(name, All).GetValue(null);
    private static IDictionary Map(string name) => Map(Heat, name);
    private static object Call(string name, params object[] args) => Heat.GetMethod(name, All).Invoke(null, args);
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static Exposure Read(object value) => new(Field<int>(value, "Tick"), Field<float>(value, "Strength"),
        Field<int>(value, "NewestTick"), Field<float>(value, "NewestStrength"));
    private static object Box(Exposure value)
    {
        object result = Activator.CreateInstance(ExposureType);
        ExposureType.GetField("Tick", All).SetValue(result, value.Tick);
        ExposureType.GetField("Strength", All).SetValue(result, value.Strength);
        ExposureType.GetField("NewestTick", All).SetValue(result, value.NewestTick);
        ExposureType.GetField("NewestStrength", All).SetValue(result, value.NewestStrength);
        return result;
    }
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: artwork preparation: " + message);
        checks++;
    }
    private static float LegacyFalloff(float distance)
    {
        float t = MathHelper.Clamp(distance / 144f, 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }

    internal static void Run()
    {
        checks = 0;
        using var saved = new TileThermalFixtureState();
        var tiles = GameMain.tile; var projectiles = GameMain.projectile; var sections = GameMain.sectionManager;
        int width = GameMain.maxTilesX, height = GameMain.maxTilesY, mode = GameMain.netMode;
        bool server = GameMain.dedServ, menu = GameMain.gameMenu;
        object tick = typeof(GameMain).GetField("_gameUpdateCount", All).GetValue(null);
        bool[] solid = (bool[])GameMain.tileSolid.Clone(), top = (bool[])GameMain.tileSolidTop.Clone(), important = (bool[])GameMain.tileFrameImportant.Clone();
        try
        {
            GameMain.maxTilesX = GameMain.maxTilesY = 256;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1]; GameMain.sectionManager = null;
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.dedServ = GameMain.gameMenu = false;
            typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, 1000u);
            GameMain.tileSolid[TileID.Stone] = true;
            GameMain.tileSolidTop[TileID.Stone] = GameMain.tileFrameImportant[TileID.Stone] = false;
            GameMain.tileSolid[TileID.Platforms] = GameMain.tileSolidTop[TileID.Platforms] = true;
            GameMain.tileFrameImportant[TileID.Plants] = true;
            CheckKernel();
            CheckField(false, -3, -3, 63, 65);
            CheckField(false, 0, 0, 255, 255);
            CheckField(true, 0, 0, 255, 255);
            CheckTransfer();
            Console.WriteLine($"Completed {checks} exact artwork-kernel, field and coating-transfer checks.");
        }
        finally
        {
            GameMain.tile = tiles; GameMain.projectile = projectiles; GameMain.sectionManager = sections;
            GameMain.maxTilesX = width; GameMain.maxTilesY = height; GameMain.netMode = mode;
            GameMain.dedServ = server; GameMain.gameMenu = menu;
            typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, tick);
            Array.Copy(solid, GameMain.tileSolid, solid.Length); Array.Copy(top, GameMain.tileSolidTop, top.Length);
            Array.Copy(important, GameMain.tileFrameImportant, important.Length);
        }
    }

    private static void CheckKernel()
    {
        var kernel = ((int x, int y, float falloff)[])Heat.GetField("heatArtworkTerrainKernel", All).GetValue(null);
        Check(kernel.Length == 81, "all 81 offsets, including zero-weight corners, remain present");
        int index = 0;
        for (int dy = -4; dy <= 4; dy++)
        for (int dx = -4; dx <= 4; dx++)
        {
            var sample = kernel[index++];
            float expected = LegacyFalloff(MathF.Sqrt(dx * dx + dy * dy) * 32);
            Check(sample.x == dx && sample.y == dy && BitConverter.SingleToInt32Bits(sample.falloff) == BitConverter.SingleToInt32Bits(expected),
                "kernel keeps original row order and exact float at " + dx + "," + dy);
        }
    }

    private static void CheckField(bool saturated, int minX, int minY, int maxX, int maxY)
    {
        Call("ClearHeatArtworkField"); Map("heatArtworkHistory").Clear();
        var seeds = (Dictionary<(int x, int y), float>)Map("heatArtworkSeeds");
        var pairedSeeds = new Dictionary<(int x, int y), Exposure>();
        var random = new Random(91019);
        int count = saturated ? 1800 : 60;
        for (int i = 0; i < count; i++)
        {
            var key = saturated ? (i % 100, i / 100 * 4) : (random.Next(-4, 132), random.Next(-4, 132));
            float strength = i % 11 == 0 ? 1f / 255f : (float)random.NextDouble();
            var value = new Exposure(200 + i % 3 * 100, strength, 650 + i % 4, strength * 0.4f);
            seeds[key] = strength; pairedSeeds[key] = value; Map("heatArtworkSeedTicks")[key] = Box(value);
        }
        // History is admitted before terrain, including pairs with different ages.
        var history = new Dictionary<(int x, int y), Exposure>();
        for (int i = 0; i < 30; i++)
        {
            var key = (i, 12);
            var value = new Exposure(0, 0.6f, 800, 0.25f);
            history[key] = value; Map("heatArtworkHistory")[key] = Box(value);
        }
        var values = new Dictionary<(int x, int y), float>();
        var exposures = new Dictionary<(int x, int y), Exposure>();
        int left = minX / 2, top = minY / 2, right = maxX / 2, bottom = maxY / 2;
        foreach (var entry in history)
        {
            if (entry.Key.x < left || entry.Key.x > right || entry.Key.y < top || entry.Key.y > bottom) continue;
            Add(entry.Key, entry.Value.Strength * HistoryFade(1000 - entry.Value.Tick), entry.Value.Tick, values, exposures);
            Add(entry.Key, entry.Value.NewestStrength * HistoryFade(1000 - entry.Value.NewestTick), entry.Value.NewestTick, values, exposures);
        }
        foreach (var seed in seeds)
        for (int dy = -4; dy <= 4; dy++)
        for (int dx = -4; dx <= 4; dx++)
        {
            int x = seed.Key.x + dx, y = seed.Key.y + dy;
            if (x < left || x > right || y < top || y > bottom) continue;
            float distance = MathF.Sqrt(dx * dx + dy * dy) * 32;
            Exposure pair = pairedSeeds[seed.Key];
            float falloff = LegacyFalloff(distance);
            Add((x, y), pair.Strength * falloff, pair.Tick, values, exposures);
            Add((x, y), pair.NewestStrength * falloff, pair.NewestTick, values, exposures);
        }
        Call("BuildHeatArtworkField", minX, minY, maxX, maxY);
        Check(FloatEntries(Map("heatArtworkCurrent")).SequenceEqual(FloatEntries(values)), "field exact values and admission order match legacy, saturated=" + saturated);
        var actual = Entries(Map("heatArtworkTicks")).Select(e => (((int, int))e.Key, Read(e.Value)));
        Check(actual.SequenceEqual(exposures.Select(e => (e.Key, e.Value))), "strongest/newest exposure pairs retain exact values, dates and order");
        Check(Entries(Map("heatArtworkSeedTicks")).All(e => Read(e.Value) == pairedSeeds[((int, int))e.Key]), "field construction leaves paired seed metadata unchanged");
        if (saturated) Check(values.Count == 4096, "fixture exercises the artwork admission cap");
    }

    private static float HistoryFade(int age)
    {
        float t = MathHelper.Clamp((age - 1200 * 0.75f) / (1200 * 0.25f), 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }
    private static void Add((int x, int y) key, float value, int stamp, Dictionary<(int x, int y), float> values,
        Dictionary<(int x, int y), Exposure> exposures)
    {
        if (value <= 1f / 255f) return;
        if (values.TryGetValue(key, out float old)) values[key] = Math.Max(old, value);
        else if (values.Count < 4096) values.Add(key, value);
        if (values.ContainsKey(key)) exposures[key] = exposures.GetValueOrDefault(key).Add(value, stamp);
    }
    private static IEnumerable<DictionaryEntry> Entries(IDictionary map)
    {
        foreach (DictionaryEntry entry in map) yield return entry;
    }
    private static IEnumerable<((int, int) key, int bits)> FloatEntries(IDictionary map) => Entries(map)
        .Select(e => (((int, int))e.Key, BitConverter.SingleToInt32Bits((float)e.Value)));

    private static void CheckTransfer()
    {
        if (Map("buriedDepthCache") == null)
            Heat.GetField("buriedDepthCache", All).SetValue(null, new Dictionary<(int x, int y), int>());
        // The last capped field covers a broad mix of accepted and rejected cells.
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
        {
            Tile tile = GameMain.tile[x, y]; tile.ClearEverything();
            int kind = (x + y * 3) % 6;
            tile.HasTile = kind != 0;
            tile.TileType = kind == 1 ? TileID.Plants : kind == 2 ? TileID.Platforms : TileID.Stone;
            tile.IsActuated = kind == 3; tile.WallType = WallID.Stone;
        }
        // Use actual geometry: production burial depth is always 0, 1 or 2.
        var depthSampler = Heat.GetMethod("GetBuriedDepth", All).CreateDelegate<Func<int, int, int>>();
        Map("buriedDepthCache").Clear();
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
            Map("buriedDepthCache")[(x, y)] = depthSampler(x, y);
        // Distinct foreground and wall attack dates must remain independent.
        Type frostState = Frost.GetNestedType("ArtworkFrostState", All);
        for (int y = 0; y < 160; y++)
        for (int x = 0; x < 220; x++)
        {
            if ((x + y) % 7 != 0) continue;
            object foreground = Activator.CreateInstance(frostState), wall = Activator.CreateInstance(frostState);
            frostState.GetField("Tick", All).SetValue(foreground, (x % 3) * 400);
            frostState.GetField("Expiry", All).SetValue(foreground, 3000);
            frostState.GetField("Tick", All).SetValue(wall, 900);
            frostState.GetField("Expiry", All).SetValue(wall, 3000);
            Map(Frost, "artworkFrostHistory")[(x, y, false)] = foreground;
            Map(Frost, "artworkFrostHistory")[(x, y, true)] = wall;
        }
        Map("heatedTiles")[(15, 15)] = new TileHeatData(500, 1200, 0f, 64f) { Intensity = 0.7f, Owner = 2, Damage = 80 };
        Map(Frost, "glowingTiles")[(16, 15)] = new TileGlowData(600, 3000, 0f, 64f);
        Type wallType = Frost.GetNestedType("WallGlowState", All);
        object liveWall = Activator.CreateInstance(wallType);
        wallType.GetField("WallType", All).SetValue(liveWall, (ushort)WallID.Stone);
        wallType.GetField("Glow", All).SetValue(liveWall, new TileGlowData(700, 3000, 0f, 64f));
        wallType.GetField("DrawCrest", All).SetValue(liveWall, 0.4f);
        Map(Frost, "wallGlows")[(16, 15)] = liveWall;
        var mechanicalHeat = Snapshot(Map("heatedTiles")); var mechanicalFrost = Snapshot(Map(Frost, "glowingTiles"));
        var wallState = Snapshot(Map(Frost, "wallGlows")); var historyState = Snapshot(Map(Frost, "artworkFrostHistory"));
        CheckTransferCase(false, false);
        CheckTransferCase(true, false);
        CheckTransferCase(false, true);
        Check(Snapshot(Map("heatedTiles")).SequenceEqual(mechanicalHeat) && Snapshot(Map(Frost, "glowingTiles")).SequenceEqual(mechanicalFrost),
            "transfer preserves exact heat damage, owners, lifetimes and live frost state");
        Check(Snapshot(Map(Frost, "wallGlows")).SequenceEqual(wallState) && Snapshot(Map(Frost, "artworkFrostHistory")).SequenceEqual(historyState),
            "transfer preserves independent wall and foreground frost history without authoring suppression");
    }

    private static void CheckTransferCase(bool saturated, bool unloaded)
    {
        int savedMode = GameMain.netMode;
        var savedSections = GameMain.sectionManager;
        try
        {
            GameMain.netMode = unloaded ? NetmodeID.MultiplayerClient : NetmodeID.SinglePlayer;
            Map("heatVisualCurrent").Clear();
            var expected = new Dictionary<(int x, int y), float>();
            if (saturated)
                for (int i = 0; i < 4090; i++) { var key = (i % 256, 230 + i / 256); expected[key] = 0f; Map("heatVisualCurrent")[key] = 0f; }
            GameMain.sectionManager = unloaded ? new WorldSections(2, 2) : null;
            var exposure = Entries(Map("heatArtworkTicks")).ToDictionary(e => ((int, int))e.Key, e => Read(e.Value));
            var canDraw = Heat.GetMethod("CanDrawHeatAt", All).CreateDelegate<Func<int, int, bool>>();
            var material = Heat.GetMethod("IsHeatMaterialTile", All).CreateDelegate<Func<Tile, bool>>();
            var depth = Heat.GetMethod("GetCachedBuriedDepth", All).CreateDelegate<Func<int, int, int>>();
            var frost = Frost.GetMethod("GetArtworkFrostTick", All).CreateDelegate<Func<int, int, bool, int>>();
            foreach (DictionaryEntry entry in Map("heatArtworkCurrent"))
            for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                var node = ((int x, int y))entry.Key;
                int x = node.x * 2 + dx, y = node.y * 2 + dy;
                if (x < 3 || x > 221 || y < 5 || y > 159 || !canDraw(x, y)) continue;
                float value = Layer(exposure, x, y, frost(x, y, false));
                if (!material(GameMain.tile[x, y]) || depth(x, y) >= 3) continue;
                if (value <= 1f / 255f) continue;
                AddVisual(expected, x, y, value * 0.55f);
            }
            Call("TransferHeatArtwork", 3, 5, 221, 159);
            Check(FloatEntries(Map("heatVisualCurrent")).SequenceEqual(FloatEntries(expected)),
                "legacy coating transfer matches exact values, support ring and order, cap=" + saturated + ", unloaded=" + unloaded);
            Check(expected.Count <= 4096, "transfer never exceeds its original material sample cap");
            if (!saturated && !unloaded) Check(expected.Count > 0, "mixed-geometry fixture admits real terrain coatings");
            if (unloaded) Check(expected.Count == 0, "unloaded terrain rejects every coating");
        }
        finally
        {
            GameMain.netMode = savedMode;
            GameMain.sectionManager = savedSections;
        }
    }
    private static object[] Snapshot(IDictionary map) => Entries(map).Select(e => (object)(e.Key, e.Value)).ToArray();
    private static float Layer(Dictionary<(int, int), Exposure> field, int tileX, int tileY, int frost)
    {
        float px = (tileX + 0.5f) * 0.5f - 0.5f, py = (tileY + 0.5f) * 0.5f - 0.5f;
        int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py);
        return MathHelper.Lerp(MathHelper.Lerp(field.GetValueOrDefault((x, y)).After(frost), field.GetValueOrDefault((x + 1, y)).After(frost), px - x),
            MathHelper.Lerp(field.GetValueOrDefault((x, y + 1)).After(frost), field.GetValueOrDefault((x + 1, y + 1)).After(frost), px - x), py - y);
    }
    private static void AddVisual(Dictionary<(int x, int y), float> field, int x, int y, float value)
    {
        var key = (x, y);
        if (field.TryGetValue(key, out float old) && old > 0f) { field[key] = Math.Max(old, value); return; }
        if (value <= 0f) return;
        int needed = 0;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
            if (Inside(x + dx, y + dy) && !field.ContainsKey((x + dx, y + dy))) needed++;
        if (field.Count + needed > 4096) return;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
            if (Inside(x + dx, y + dy)) field.TryAdd((x + dx, y + dy), 0f);
        field[key] = value;
    }
    private static bool Inside(int x, int y) => x >= 0 && y >= 0 && x < GameMain.maxTilesX && y < GameMain.maxTilesY;
}
