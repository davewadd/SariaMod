using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaPathfinderRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    public static int Main()
    {
        const string install = @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + message);
        checks++;
    }

    private static void World()
    {
        GameMain.maxTilesX = 384; GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)384, (ushort)256 }, null);
        GameMain.tileSolid[TileID.Stone] = true;
        GameMain.tileSolid[TileID.Platforms] = true;
        GameMain.tileSolidTop[TileID.Platforms] = true;
        GameMain.tileSolid[TileID.ClosedDoor] = true;
    }

    private static void Block(int x, int y, ushort type = TileID.Stone)
    {
        Tile tile = GameMain.tile[x, y]; tile.HasTile = true; tile.TileType = type;
    }

    private static int checks;

    private static void Equal(Vector2 start, Vector2 goal, float allowance = 150, bool secondForm = false,
        int width = 2, int height = 3)
    {
        var expected = SariaPathfinderReference.FindPath(start, goal, width, height, allowance, secondForm);
        var actual = SariaPathfinder.FindPath(start, goal, width, height, allowance, secondForm);
        Check(expected == null ? actual == null : actual != null && expected.SequenceEqual(actual),
            $"backup 31 route start={start} goal={goal} allowance={allowance} waterForm={secondForm} "
                + $"expectedNodes={expected?.Count ?? -1} actualNodes={actual?.Count ?? -1}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        World();
        for (int i = 0; i < 12; i++)
        {
            Equal(new(400, 600), new(400 + i * 90, 600 + i * 11), 150);
            Equal(new(400, 600), new(400 + i * 90, 600 + i * 11), 20);
        }
        for (int x = 10; x < 350; x++) Block(x, 100);
        for (int y = 50; y < 100; y++) Block(80, y);
        foreach (float allowance in new[] { 40f, 150f, 450f })
        {
            Equal(new(600, 1560), new(2200, 1560), allowance);
            Equal(new(2200, 1560), new(600, 1560), allowance);
        }
        var random = new Random(15);
        for (int fixture = 0; fixture < 12; fixture++)
        {
            World();
            for (int i = 0; i < 500; i++)
            {
                int x = random.Next(12, 170), y = random.Next(15, 130);
                Block(x, y, i % 4 == 0 ? TileID.Platforms : TileID.Stone);
                Tile tile = GameMain.tile[x, y]; tile.IsActuated = i % 11 == 0;
            }
            Equal(new(400, 600), new(1800, 1100));
            Equal(new(1800, 1100), new(400, 600));
        }
        foreach (byte amount in new byte[] { 1, 80, 180, 255 })
        foreach (int type in new[] { LiquidID.Water, LiquidID.Lava, LiquidID.Honey })
        {
            World();
            for (int x = 20; x < 130; x++)
            for (int y = 75; y < 100; y++)
            {
                Tile tile = GameMain.tile[x, y]; tile.LiquidAmount = y == 75 ? amount : (byte)255; tile.LiquidType = type;
            }
            foreach (bool waterForm in new[] { false, true }) Equal(new(400, 1150), new(2000, 1150), 150, waterForm);
        }
        World();
        Equal(new(0, 0), new(500, 500));
        Equal(new(600, 600), new(600, 600));
        Equal(new(400, 600), new(700, 600), width: 0, height: 0);
        var retained = SariaPathfinder.FindPath(new(400, 600), new(700, 600), 2, 3, 150);
        var copy = retained.ToArray();
        Equal(new(800, 800), new(1400, 900));
        Check(retained.SequenceEqual(copy), "later searches cannot mutate a returned route");
        for (int y = 0; y < GameMain.maxTilesY; y++) Block(80, y);
        Equal(new(400, 600), new(1900, 900));
        Console.WriteLine($"PASS: {checks} pathfinding comparisons against backup 31.");
    }
}
