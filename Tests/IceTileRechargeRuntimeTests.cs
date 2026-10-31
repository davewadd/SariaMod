using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Exercises the compiled glow manager with the installed engine's in-memory tiles.
internal static class IceTileRechargeRuntimeTests
{
    private const BindingFlags StaticPrivate = BindingFlags.Static | BindingFlags.NonPublic;
    private static readonly Vector2 Center = new Vector2(100 * 16 + 8, 100 * 16 + 8);
    private static int passed;

    private static Dictionary<(int x, int y), TileGlowData> Tiles =>
        (Dictionary<(int x, int y), TileGlowData>)typeof(TileGlowManager)
            .GetField("glowingTiles", StaticPrivate).GetValue(null);

    private static void SetTick(int tick) => typeof(Main)
        .GetField("_gameUpdateCount", StaticPrivate).SetValue(null, (uint)tick);

    private static void Reset()
    {
        TileGlowManager.ClearAllGlows();
        Main.netMode = NetmodeID.SinglePlayer;
        Main.dedServ = false;
        for (int x = 0; x < Main.maxTilesX; x++)
        for (int y = 0; y < Main.maxTilesY; y++)
        {
            Tile tile = Main.tile[x, y];
            tile.HasTile = false;
            tile.IsActuated = false;
            tile.LiquidAmount = 0;
        }
        Solid(100, 100);
        SetTick(1000);
    }

    private static void Solid(int x, int y)
    {
        Tile tile = Main.tile[x, y];
        tile.HasTile = true;
        tile.TileType = TileID.Stone;
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + name);
        passed++;
        Console.WriteLine("PASS: " + name);
    }

    private static Color ColorAt(TileGlowData data, int tick) =>
        TileGlowManager.GetGlowColor(data.GetColorProgress(tick), data.NormalizedDistance);

    private static Color Peak(TileGlowData data) => Color.Lerp(Color.White,
        new Color(80, 160, 255), data.NormalizedDistance * data.NormalizedDistance);

    internal static void Run()
    {
        Reset();
        TileGlowManager.ApplyGlowInRadius(Center, 64f);
        SetTick(2400);
        TileGlowData before = Tiles[(100, 100)];
        TileGlowManager.ApplyGlowInRadius(Center, 64f);
        TileGlowData after = Tiles[(100, 100)];
        Console.WriteLine($"Tile recharge diagnostic: beforeStart={before.StartTick}, "
            + $"afterStart={after.StartTick}, now=2400, progress={after.GetProgress(2400):0.000}, "
            + $"distance={after.DistanceFromCenter}, radius={after.MaxRadius}.");
        Assert(after.StartTick == 2400 && after.GetProgress(2400) == 0f,
            "same-center radius hit recharges a nearly faded tile");
        Assert(ColorAt(after, 2400) == Peak(after), "recharge resets the target peak for the visual smoother");
        Assert(!after.IsExpired(3900) && after.IsExpired(3901),
            "recharged tile keeps the full duration after its latest hit");

        SetTick(2450);
        TileGlowManager.ApplyGlowInRadius(Center + new Vector2(48f, 0f), 96f, 1800);
        after = Tiles[(100, 100)];
        Assert(after.StartTick == 2450 && after.Duration == 1800,
            "farther radius hit renews both start and requested duration");
        Assert(after.DistanceFromCenter == 48f && after.MaxRadius == 96f
            && after.NormalizedDistance == 0.5f && ColorAt(after, 2450) == Peak(after),
            "recharge uses the latest footprint instead of the old attack outline");

        Reset();
        Solid(108, 100);
        TileGlowManager.ApplyGlowInRadius(Center, 64f);
        SetTick(2400);
        TileGlowManager.ApplyGlowInRadius(Center + new Vector2(64f, 0f), 80f);
        TileGlowData overlap = Tiles[(100, 100)];
        TileGlowData newTile = Tiles[(108, 100)];
        Assert(overlap.StartTick == newTile.StartTick && overlap.NormalizedDistance == newTile.NormalizedDistance,
            "new footprint gives equally distant old and new tiles matching lifetime and strength");
        Assert(ColorAt(overlap, 2550) == ColorAt(newTile, 2550),
            "overlap no longer leaves the old tile faded beside an equally distant new tile");

        Reset();
        TileGlowManager.ApplyGlowToTile(100, 100, 16f, 64f);
        SetTick(2400);
        TileGlowManager.ApplyGlowToTile(100, 100, 16f, 64f);
        Assert(Tiles[(100, 100)].StartTick == 2400,
            "single-tile sync path recharges an equal-distance hit");
        SetTick(2410);
        TileGlowManager.ApplyGlowToTile(100, 100, 48f, 96f, 2100);
        after = Tiles[(100, 100)];
        Assert(after.StartTick == 2410 && after.Duration == 2100 && after.NormalizedDistance == 0.5f
            && ColorAt(after, 2410) == Peak(after),
            "single-tile sync path also accepts farther hits and changed radius/duration");

        foreach (float distance in new[] { 0f, 32f, 64f })
        {
            Reset();
            TileGlowManager.ApplyGlowToTile(100, 100, distance, 64f);
            TileGlowData untouched = Tiles[(100, 100)];
            bool unchanged = true;
            for (int elapsed = 0; elapsed <= 1500; elapsed++)
            {
                unchanged &= ColorAt(untouched, 1000 + elapsed)
                    == TileGlowManager.GetGlowColor(untouched.GetProgress(1000 + elapsed), untouched.NormalizedDistance);
            }
            Assert(unchanged, $"untouched tile retains exact original colors throughout lifetime at distance {distance}");

            for (int tick = 1010; tick <= 1200; tick += 10)
            {
                SetTick(tick);
                TileGlowManager.ApplyGlowToTile(100, 100, distance, 64f);
            }
            TileGlowData sustained = Tiles[(100, 100)];
            Assert(sustained.StartTick == 1200 && ColorAt(sustained, 1200) == Peak(sustained),
                $"ten-tick attack cadence completes the first ramp without flicker at distance {distance}");
            Assert(sustained.GetProgress(2400) == 0.8f && ColorAt(sustained, 2400)
                == TileGlowManager.GetGlowColor(0.8f, sustained.NormalizedDistance),
                $"normal fading resumes after refreshes stop at distance {distance}");
            Assert(!sustained.IsExpired(2700) && sustained.IsExpired(2701),
                $"expiry follows the last refresh at distance {distance}");
        }

        Reset();
        TileGlowManager.ApplyGlowToTile(100, 100, 64f, 64f);
        SetTick(1025);
        Assert(ColorAt(Tiles[(100, 100)], 1025) == Peak(Tiles[(100, 100)]),
            "edge ramp is complete before changing its footprint");
        TileGlowManager.ApplyGlowToTile(100, 100, 0f, 128f, 3000);
        after = Tiles[(100, 100)];
        Assert(ColorAt(after, 1025) == Color.White && after.StartTick == 1025 && after.Duration == 3000,
            "completed edge ramp stays complete under a longer center hit");

        Reset();
        TileGlowManager.ApplyGlowToTile(100, 100, 0f, 64f);
        SetTick(1040);
        TileGlowManager.ApplyGlowToTile(100, 100, 128f, 128f, 3000);
        after = Tiles[(100, 100)];
        Assert(after.GetColorProgress(1040) > 0f && ColorAt(after, 1040) != Peak(after),
            "center-to-edge refresh during intro preserves partial brightening");
        Assert(ColorAt(after, 1120) == Peak(after),
            "changed radius and duration do not stretch the original intro");

        Reset();
        TileGlowManager.ApplyGlowInRadius(Center, 64f);
        SetTick(2600);
        TileGlowManager.ApplyGlowInRadius(Center, 64f);
        after = Tiles[(100, 100)];
        Assert(after.StartTick == 2600 && after.GetColorProgress(2600) == 0f,
            "expired entry awaiting cleanup starts a new intro rather than keeping old state");
        SetTick(4101);
        new TileGlowManager().PreUpdatePlayers();
        Assert(TileGlowManager.GetGlowingTileCount() == 0, "normal update removes the refreshed entry after expiry");
        TileGlowManager.ApplyGlowToTile(100, 100, 0f, 64f);
        Assert(Tiles[(100, 100)].StartTick == 4101 && Tiles[(100, 100)].GetColorProgress(4101) == 0f,
            "reapplication after cleanup also starts as a new tile");

        Reset();
        Solid(110, 100);
        TileGlowManager.ApplyGlowToTile(110, 100, 0f, 64f);
        TileGlowManager.ApplyGlowToTile(100, 100, 0f, 64f);
        SetTick(2400);
        TileGlowManager.ApplyGlowInRadius(Center, 64f);
        Assert(Tiles[(110, 100)].StartTick == 1000,
            "tiles outside the new attack keep their own existing lifetime");
        Tile centerTile = Main.tile[100, 100];
        centerTile.LiquidAmount = 100;
        centerTile.LiquidType = Terraria.ID.LiquidID.Lava;
        SetTick(2410);
        TileGlowManager.ApplyGlowInRadius(Center, 64f);
        TileGlowManager.ApplyGlowToTile(100, 100, 0f, 64f);
        Assert(Tiles[(100, 100)].StartTick == 2400, "lava tiles remain excluded from both refresh paths");
        centerTile.LiquidAmount = 0;
        centerTile.IsActuated = true;
        TileGlowManager.ApplyGlowInRadius(Center, 64f);
        TileGlowManager.ApplyGlowToTile(100, 100, 0f, 64f);
        Assert(Tiles[(100, 100)].StartTick == 2400, "actuated tiles remain excluded from both refresh paths");
        centerTile.IsActuated = false;
        centerTile.HasTile = false;
        TileGlowManager.ApplyGlowInRadius(Center, 64f);
        TileGlowManager.ApplyGlowToTile(100, 100, 0f, 64f);
        Assert(Tiles[(100, 100)].StartTick == 2400, "empty tiles remain excluded from both refresh paths");

        Reset();
        Main.netMode = NetmodeID.MultiplayerClient;
        TileGlowManager.ApplyGlowInRadius(Center, 64f);
        SetTick(2400);
        TileGlowManager.ApplyGlowToTile(100, 100, 0f, 64f);
        Assert(Tiles[(100, 100)].StartTick == 2400, "client-local and sync application share the recharge policy");
        new TileGlowManager().OnWorldUnload();
        Assert(TileGlowManager.GetGlowingTileCount() == 0, "world unload still clears all glow state");
        Main.netMode = NetmodeID.SinglePlayer;
        Console.WriteLine($"Completed {passed} ice-tile recharge checks.");
    }
}
