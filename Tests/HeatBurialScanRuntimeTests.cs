using System;
using System.Diagnostics;
using System.Reflection;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Compare against the original overlapping-neighborhood scan, independently of
// the optimized implementation. No draw cache, engine hook or GPU is involved.
internal static class HeatBurialScanRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Func<int, int, int> Depth = typeof(TileHeatManager)
        .GetMethod("GetBuriedDepth", All).CreateDelegate<Func<int, int, int>>();
    private static int checks;

    internal static void Run()
    {
        checks = 0;
        Tilemap savedTiles = Main.tile;
        int savedWidth = Main.maxTilesX, savedHeight = Main.maxTilesY;
        int[] types = { TileID.Stone, TileID.Platforms, TileID.Plants, TileID.Trees, TileID.Dirt };
        var flags = new (bool solid, bool top, bool framed, bool platform)[types.Length];
        for (int i = 0; i < types.Length; i++)
        {
            int type = types[i];
            flags[i] = (Main.tileSolid[type], Main.tileSolidTop[type], Main.tileFrameImportant[type], TileID.Sets.Platforms[type]);
            Main.tileSolid[type] = type != TileID.Plants;
            Main.tileSolidTop[type] = type == TileID.Dirt;
            Main.tileFrameImportant[type] = type == TileID.Trees;
            TileID.Sets.Platforms[type] = type == TileID.Platforms;
        }
        try
        {
            ExhaustiveNeighborhoods();
            EdgesAndGeometry();
            Benchmark();
        }
        finally
        {
            Main.tile = savedTiles; Main.maxTilesX = savedWidth; Main.maxTilesY = savedHeight;
            for (int i = 0; i < types.Length; i++)
            {
                int type = types[i];
                Main.tileSolid[type] = flags[i].solid;
                Main.tileSolidTop[type] = flags[i].top;
                Main.tileFrameImportant[type] = flags[i].framed;
                TileID.Sets.Platforms[type] = flags[i].platform;
            }
        }
        Console.WriteLine($"Completed {checks} exact heat burial scan, geometry, edge and allocation checks.");
    }

    private static void World(int width, int height)
    {
        Main.maxTilesX = width; Main.maxTilesY = height;
        Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)width, (ushort)height }, null);
        for (int x = 0; x < width; x++)
        for (int y = 0; y < height; y++) Set(x, y, 1);
    }

    private static void Set(int x, int y, int kind)
    {
        Tile tile = Main.tile[x, y];
        tile.ClearEverything(); tile.HasTile = kind != 0; tile.TileType = TileID.Stone;
        if (kind == 2) tile.IsActuated = true;
        else if (kind >= 3 && kind <= 6) tile.Slope = (SlopeType)(kind - 2);
        else if (kind == 7) tile.IsHalfBlock = true;
        else if (kind == 8) tile.TileType = TileID.Platforms;
        else if (kind == 9) tile.TileType = TileID.Plants;
        else if (kind == 10) tile.TileType = TileID.Trees;
        else if (kind == 11) tile.TileType = TileID.Dirt;
        else if (kind == 12) tile.LiquidAmount = 255;
    }

    private static bool Occludes(int x, int y)
    {
        Tile tile = Main.tile[x, y];
        return tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType]
            && !Main.tileSolidTop[tile.TileType] && !Main.tileFrameImportant[tile.TileType]
            && !TileID.Sets.Platforms[tile.TileType] && !tile.IsHalfBlock && tile.Slope == SlopeType.Solid;
    }

    private static bool LegacyExposed(int x, int y)
    {
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        {
            if (dx == 0 && dy == 0) continue;
            int nx = unchecked(x + dx), ny = unchecked(y + dy);
            if (nx < 0 || nx >= Main.maxTilesX || ny < 0 || ny >= Main.maxTilesY) continue;
            if (!Occludes(nx, ny)) return true;
        }
        return false;
    }

    private static int LegacyDepth(int x, int y)
    {
        if (LegacyExposed(x, y)) return 0;
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        {
            if (dx == 0 && dy == 0) continue;
            int nx = unchecked(x + dx), ny = unchecked(y + dy);
            if (nx < 0 || nx >= Main.maxTilesX || ny < 0 || ny >= Main.maxTilesY) continue;
            if (Occludes(nx, ny) && LegacyExposed(nx, ny)) return 1;
        }
        return 2;
    }

    private static void Compare(int x, int y)
    {
        int expected = LegacyDepth(x, y), actual = Depth(x, y);
        if (actual != expected)
            throw new InvalidOperationException($"FAIL: heat burial at {x},{y} in {Main.maxTilesX}x{Main.maxTilesY}: expected {expected}, got {actual}.");
        checks++;
    }

    private static void ExhaustiveNeighborhoods()
    {
        World(7, 7);
        var outer = new (int x, int y)[16];
        int count = 0;
        for (int dx = -2; dx <= 2; dx++)
        for (int dy = -2; dy <= 2; dy++)
            if (Math.Abs(dx) == 2 || Math.Abs(dy) == 2) outer[count++] = (3 + dx, 3 + dy);

        // Any air in the inner eight exits immediately. Test every inner mask,
        // with every possible single outer opening and no outer opening.
        for (int inner = 0; inner < 512; inner++)
        {
            int bit = 0;
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++) Set(3 + dx, 3 + dy, (inner >> bit++) & 1);
            Compare(3, 3);
            foreach (var point in outer)
            {
                Set(point.x, point.y, 0); Compare(3, 3); Set(point.x, point.y, 1);
            }
        }

        // The remaining path has all eight immediate neighbors solid. Cover
        // all 65536 outer masks with both possible center classifications.
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++) Set(3 + dx, 3 + dy, 1);
        for (int mask = 0; mask < 65536; mask++)
        {
            for (int i = 0; i < outer.Length; i++) Set(outer[i].x, outer[i].y, (mask >> i) & 1);
            Set(3, 3, 0); Compare(3, 3);
            Set(3, 3, 1); Compare(3, 3);
        }
    }

    private static void EdgesAndGeometry()
    {
        var random = new Random(920263);
        int[] sizes = { 1, 2, 3, 5, 9 };
        foreach (int width in sizes)
        foreach (int height in sizes)
        {
            World(width, height);
            for (int sample = 0; sample < 48; sample++)
            {
                for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                    Set(x, y, sample < 2 ? sample : random.Next(4) == 0 ? random.Next(13) : 1);
                for (int x = -2; x <= width + 1; x++)
                for (int y = -2; y <= height + 1; y++) Compare(x, y);
                Compare(int.MinValue, 0); Compare(int.MaxValue, 0);
                Compare(0, int.MinValue); Compare(0, int.MaxValue);
            }
        }

        // Isolate every classification at all inner and outer positions. A
        // liquid-filled full block remains occluding, matching the original.
        World(7, 7);
        for (int kind = 0; kind <= 12; kind++)
        for (int dx = -2; dx <= 2; dx++)
        for (int dy = -2; dy <= 2; dy++)
        {
            Set(3 + dx, 3 + dy, kind); Compare(3, 3); Set(3 + dx, 3 + dy, 1);
        }
    }

    private static void Benchmark()
    {
        World(68, 68);
        int expected = 0, actual = 0;
        for (int warm = 0; warm < 3; warm++)
        for (int x = 2; x < 66; x++)
        for (int y = 2; y < 66; y++) { expected += LegacyDepth(x, y); actual += Depth(x, y); }
        long start = Stopwatch.GetTimestamp();
        for (int pass = 0; pass < 24; pass++)
        for (int x = 2; x < 66; x++)
        for (int y = 2; y < 66; y++) expected += LegacyDepth(x, y);
        double legacy = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency / 24d;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        start = Stopwatch.GetTimestamp();
        for (int pass = 0; pass < 24; pass++)
        for (int x = 2; x < 66; x++)
        for (int y = 2; y < 66; y++) actual += Depth(x, y);
        double optimized = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency / 24d;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (actual != expected || allocated != 0)
            throw new InvalidOperationException("FAIL: heat burial benchmark changed values or allocated after warmup.");
        checks++;
        Console.WriteLine($"Heat burial fixture: 4096 deep tiles, legacy={legacy:F3} ms, optimized={optimized:F3} ms, warmBytes={allocated}.");
    }
}
