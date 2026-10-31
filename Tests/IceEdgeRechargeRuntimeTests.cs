using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Actual manager refresh paths, with disposable engine tiles and no GPU or save.
internal static class IceEdgeRechargeRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Manager = typeof(TileGlowManager);
    private static readonly Vector2 Center = new(1608f, 1608f);
    private static int passed;
    private static Dictionary<(int, int), TileGlowData> Tiles =>
        (Dictionary<(int, int), TileGlowData>)Manager.GetField("glowingTiles", Hidden).GetValue(null);
    private static IDictionary Walls => (IDictionary)Manager.GetField("wallGlows", Hidden).GetValue(null);
    private static void Tick(int tick) => typeof(Main).GetField("_gameUpdateCount", Hidden).SetValue(null, (uint)tick);
    private static TileGlowData State(bool wall)
    {
        if (!wall) return Tiles[(100, 100)];
        object state = Walls[(100, 100)];
        return (TileGlowData)state.GetType().GetField("Glow", Hidden).GetValue(state);
    }
    private static T Field<T>(TileGlowData state, string name) =>
        (T)typeof(TileGlowData).GetField(name, Hidden).GetValue(state);
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: edge recharge: " + message);
        passed++;
        Console.WriteLine("PASS: edge recharge: " + message);
    }
    private static void Reset(int kind)
    {
        TileGlowManager.ClearAllGlows(); Main.dedServ = Main.gameMenu = false;
        Main.netMode = NetmodeID.SinglePlayer;
        Main.screenPosition = new Vector2(1200f); Main.screenWidth = 1280; Main.screenHeight = 720;
        Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        Main.tileSolid[TileID.Stone] = true; Main.tileSolid[TileID.Tables] = false;
        for (int x = 0; x < Main.maxTilesX; x++)
        for (int y = 0; y < Main.maxTilesY; y++) Main.tile[x, y].ClearEverything();
        Tile tile = Main.tile[100, 100];
        tile.HasTile = kind != 2;
        tile.TileType = kind == 1 ? TileID.Tables : TileID.Stone;
        tile.WallType = (ushort)(kind == 0 ? 0 : 1);
        Tick(1000);
    }
    private static void Apply(bool radiusPath, float distance, float radius, int duration = 1500)
    {
        if (radiusPath) TileGlowManager.ApplyGlowInRadius(Center + new Vector2(distance, 0f), radius, duration);
        else TileGlowManager.ApplyGlowToTile(100, 100, distance, radius, duration);
    }
    private static void Sample(int tick)
    {
        Tick(tick); Manager.GetMethod("UpdateGlowingTiles", Hidden).Invoke(new TileGlowManager(), null);
    }

    internal static void RunBaseline()
    {
        foreach (bool radiusPath in new[] { false, true })
        foreach (int kind in new[] { 0, 1, 2 })
        {
            Reset(kind); Apply(radiusPath, 0f, 128f); Sample(1100);
            TileGlowData before = State(kind == 2);
            Apply(radiusPath, 240f, 256f, 1800);
            TileGlowData after = State(kind == 2);
            Console.WriteLine($"Edge baseline: radiusPath={radiusPath}, kind={kind}, beforeN={before.NormalizedDistance:R}, "
                + $"afterN={after.NormalizedDistance:R}, beforeW={before.AdvanceVisual(1100, 0).W:R}, "
                + $"after60W={after.AdvanceVisual(1160, 0).W:R}, start={after.StartTick}.");
            Assert(after.NormalizedDistance == 0.9375f && after.StartTick == 1100,
                "compiled baseline reproduces strong-profile loss while still renewing lifetime");
        }
    }

    private static void Case(bool radiusPath, int kind, float oldDistance, int hitTick,
        float incomingDistance, float expectedDistance, float expectedRadius, string name)
    {
        Reset(kind); Apply(radiusPath, oldDistance, 128f); Sample(1100); Tick(hitTick);
        TileGlowData before = State(kind == 2);
        Apply(radiusPath, incomingDistance, 256f, 1800);
        TileGlowData after = State(kind == 2);
        string label = $"{name}, radiusPath={radiusPath}, kind={kind}";
        Console.WriteLine($"Edge diagnostic: {label}, oldN={before.NormalizedDistance:R}, newN={after.NormalizedDistance:R}, "
            + $"start={after.StartTick}, duration={after.Duration}.");
        Assert(after.DistanceFromCenter == expectedDistance && after.MaxRadius == expectedRadius, label + " selects correct strength profile");
        Assert(after.StartTick == hitTick && after.Duration == 1800 && !after.IsExpired(hitTick + 1800)
            && after.IsExpired(hitTick + 1801), label + " always renews requested lifetime");
        if (!before.IsExpired(hitTick))
        {
            Assert(Field<Vector4>(after, "DrawState") == Field<Vector4>(before, "DrawState")
                && Field<int>(after, "DrawTick") == Field<int>(before, "DrawTick")
                && Field<int>(after, "RampUpStartTick") == Field<int>(before, "RampUpStartTick"), label + " preserves sampled display and ramp history");
            Assert(after.AdvanceVisual(hitTick, 0) == before.AdvanceVisual(hitTick, 0), label + " has no instantaneous visual jump");
        }
        else Assert(after.AdvanceVisual(hitTick, 0) == Vector4.Zero, label + " expired entry starts a fresh fade-in");
        if (kind == 1)
        {
            TileGlowData wall = State(true);
            Assert(wall.DistanceFromCenter == after.DistanceFromCenter && wall.MaxRadius == after.MaxRadius
                && wall.StartTick == after.StartTick, label + " artwork and backing wall select identical profiles");
        }
        Apply(radiusPath, incomingDistance, 256f, 1800);
        TileGlowData repeated = State(kind == 2);
        Assert(repeated.DistanceFromCenter == expectedDistance && repeated.MaxRadius == expectedRadius
            && repeated.AdvanceVisual(hitTick, 0) == after.AdvanceVisual(hitTick, 0), label + " same-tick duplicate is stable");
    }

    internal static void Run()
    {
        foreach (bool radiusPath in new[] { false, true })
        foreach (int kind in new[] { 0, 1, 2 })
        {
            Case(radiusPath, kind, 0f, 1100, 240f, 0f, 128f, "strong center resists weak edge");
            Case(radiusPath, kind, 112f, 1100, 240f, 112f, 128f, "strong edge resists weaker edge");
            Case(radiusPath, kind, 120f, 1100, 224f, 224f, 256f, "weak edge accepts stronger edge");
            Case(radiusPath, kind, 112f, 1100, 224f, 112f, 128f, "equal edge recharges retained profile");
            Case(radiusPath, kind, 0f, 2400, 224f, 224f, 256f, "faded center accepts stronger current edge");
            Case(radiusPath, kind, 0f, 2500, 256f, 0f, 128f, "zero-strength tie at exact expiry recharges normally");
            Case(radiusPath, kind, 0f, 2501, 240f, 240f, 256f, "expired center cannot preserve historical peak");
            Case(radiusPath, kind, 0f, 1100, 128f, 128f, 256f, "ordinary core hits keep latest footprint policy");

            Reset(kind); Apply(radiusPath, 240f, 256f); Sample(1100);
            Assert(State(kind == 2).NormalizedDistance == 0.9375f
                && State(kind == 2).AdvanceVisual(1100, 0).W < 0.12f,
                "fresh edge stays soft without stronger existing chill");

            Reset(kind); Apply(radiusPath, 0f, 128f); Sample(1100);
            float startStrength = State(kind == 2).AdvanceVisual(1100, 0).W;
            bool retained = true;
            for (int tick = 1101; tick <= 1161; tick += 10)
            {
                Tick(tick); Apply(radiusPath, 240f, 256f); Apply(radiusPath, 240f, 256f); Sample(tick);
                TileGlowData state = State(kind == 2);
                retained &= state.NormalizedDistance == 0f && state.StartTick == tick
                    && state.AdvanceVisual(tick, 0).W >= startStrength;
            }
            Assert(retained, "sustained weak-edge contact never dims stronger chill on subsequent samples");
        }
        TileGlowManager.ClearAllGlows();
        Console.WriteLine($"Completed {passed} soft-edge recharge checks.");
    }
}
