using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq.Expressions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Performance;
using SariaMod.TileGlow;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private const int ThermalLeft = 100, ThermalTop = 100, ThermalColumns = 144, ThermalRows = 87;
    private static readonly List<float> thermalCapture = new();
    private static readonly List<uint> thermalLight = new();
    private static bool capturingThermal;
    private static Func<float> thermalOpacity, thermalHeatOpacity;
    private static readonly IceTileLighting thermalLighting = new();

    // Replays the thermal hooks native drawing runs for one foreground tile
    // rebuild of a 1920x1009 view: TileLoader.PreDraw, DrawSingleTile (with
    // GlobalTile.DrawEffects inside) and TileLoader.PostDraw for every tile.
    private static void ThermalTileDrawRules()
    {
        Type glow = typeof(TileGlowManager), heat = typeof(TileHeatManager), renderer = typeof(IceObjectSpriteRenderer);
        var fastMode = typeof(PerformanceProfiler).Assembly.GetType("SariaMod.Diagnostics.PsychicPelletFastMode", true).GetProperty("Enabled", All);
        var visibleTiles = (IList)glow.GetField("visibleTiles", All).GetValue(null);
        var visibleIndices = (IDictionary)glow.GetField("visibleTileIndices", All).GetValue(null);
        var artwork = (IDictionary)heat.GetField("heatArtworkCurrent", All).GetValue(null);
        var artworkTicks = (IDictionary)heat.GetField("heatArtworkTicks", All).GetValue(null);
        var profilerReady = typeof(PerformanceProfiler).GetField("_initialized", All);
        var counters = (long[])typeof(PerformanceProfiler).GetField("CounterIntervalTotals", All).GetValue(null);
        var tilemap = GameMain.tile;
        int width = GameMain.maxTilesX, height = GameMain.maxTilesY;
        bool dedicated = GameMain.dedServ;
        object wasFast = fastMode.GetValue(null), wasReady = profilerReady.GetValue(null);
        var contextField = renderer.GetField("context", All);
        thermalOpacity = Expression.Lambda<Func<float>>(Expression.Field(Expression.Field(null, contextField), "Opacity")).Compile();
        thermalHeatOpacity = Expression.Lambda<Func<float>>(Expression.Field(Expression.Field(null, contextField), "HeatOpacity")).Compile();

        var pre = (Func<Func<int, int, int, SpriteBatch, bool>, int, int, int, SpriteBatch, bool>)renderer.GetMethod("Pre", All)
            .CreateDelegate(typeof(Func<Func<int, int, int, SpriteBatch, bool>, int, int, int, SpriteBatch, bool>));
        var post = (Action<Action<int, int, int, SpriteBatch>, int, int, int, SpriteBatch>)renderer.GetMethod("Post", All)
            .CreateDelegate(typeof(Action<Action<int, int, int, SpriteBatch>, int, int, int, SpriteBatch>));
        var singleMethod = renderer.GetMethod("Single", All);
        Type singleType = singleMethod.GetParameters()[0].ParameterType;
        Delegate singleOrig = Delegate.CreateDelegate(singleType, typeof(PsychicFieldRuntimeTests).GetMethod(nameof(ThermalSingle), All));
        var tileX = Expression.Parameter(typeof(int)); var tileY = Expression.Parameter(typeof(int));
        var single = Expression.Lambda<Action<int, int>>(Expression.Call(singleMethod, Expression.Constant(singleOrig, singleType),
            Expression.Constant(null, typeof(TileDrawing)), Expression.Default(typeof(TileDrawInfo)), Expression.Constant(true),
            Expression.Constant(0), Expression.Constant(Vector2.Zero), Expression.Constant(Vector2.Zero), tileX, tileY), tileX, tileY).Compile();
        Func<int, int, int, SpriteBatch, bool> preOrig = (x, y, type, batch) => { ThermalRecord(); return true; };
        Action<int, int, int, SpriteBatch> postOrig = (x, y, type, batch) => ThermalRecord();

        void Rebuild()
        {
            for (int y = ThermalTop; y < ThermalTop + ThermalRows; y++)
            for (int x = ThermalLeft; x < ThermalLeft + ThermalColumns; x++)
            {
                int type = GameMain.tile[x, y].TileType;
                pre(preOrig, x, y, type, null);
                single(x, y);
                post(postOrig, x, y, type, null);
            }
        }
        double Time(int repeats)
        {
            for (int i = 0; i < 20; i++) Rebuild();
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < repeats; i++) Rebuild();
            return (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency / repeats;
        }

        try
        {
            Reset(); GameMain.dedServ = GameMain.gameMenu = false;
            GameMain.maxTilesX = GameMain.maxTilesY = 512;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)512, (ushort)512 }, null);
            GameMain.tileSolid[TileID.Stone] = true;
            GameMain.tileSolidTop[TileID.Stone] = GameMain.tileFrameImportant[TileID.Stone] = false;
            // Solid stone with an object tile (torch) every seventh cell.
            for (int y = ThermalTop; y < ThermalTop + ThermalRows; y++)
            for (int x = ThermalLeft; x < ThermalLeft + ThermalColumns; x++)
            {
                Tile tile = GameMain.tile[x, y]; tile.HasTile = true;
                tile.TileType = (x * 3 + y) % 7 == 0 ? TileID.Torches : TileID.Stone;
            }
            for (int i = 0; i < 4; i++) Step();

            Type tileType = glow.GetNestedType("FrostDrawTile", All);
            void AddFrost(int x, int y, float strength)
            {
                object frost = Activator.CreateInstance(tileType);
                bool terrain = GameMain.tile[x, y].TileType == TileID.Stone;
                foreach (string name in new[] { "X", "Y" }) tileType.GetField(name, All).SetValue(frost, name == "X" ? x : y);
                tileType.GetField("Previous", All).SetValue(frost, new Vector4(.4f, .6f, 1f, strength));
                tileType.GetField("Current", All).SetValue(frost, new Vector4(.4f, .6f, 1f, strength));
                tileType.GetField("PreviousCrest", All).SetValue(frost, .5f);
                tileType.GetField("CurrentCrest", All).SetValue(frost, .5f);
                tileType.GetField("MaterialShape", All).SetValue(frost, terrain ? 0 : -1);
                visibleIndices.Add((x, y), visibleTiles.Count);
                visibleTiles.Add(frost);
            }
            Type exposureType = heat.GetNestedType("ArtworkExposure", All);
            void AddHeat(int x, int y, float strength)
            {
                object exposure = Activator.CreateInstance(exposureType);
                exposureType.GetField("Tick", All).SetValue(exposure, (int)GameMain.GameUpdateCount);
                exposureType.GetField("Strength", All).SetValue(exposure, strength);
                exposureType.GetField("NewestTick", All).SetValue(exposure, (int)GameMain.GameUpdateCount);
                exposureType.GetField("NewestStrength", All).SetValue(exposure, strength);
                artworkTicks[(x, y)] = exposure;
                artwork[(x, y)] = strength;
            }
            // About 450 frosted tiles and a heated patch of 2x2 tile nodes,
            // the counts seen in the 2026-11-02 Water recording.
            for (int y = 0; y < 15; y++)
            for (int x = 0; x < 30; x++)
                AddFrost(ThermalLeft + 20 + x, ThermalTop + 30 + y, .3f + (x + y) % 5 * .1f);
            for (int y = 0; y < 20; y++)
            for (int x = 0; x < 25; x++)
                AddHeat((ThermalLeft + 90) / 2 + x, (ThermalTop + 20) / 2 + y, .5f + x % 3 * .2f);
            heat.GetMethod("InvalidateHeatArtworkSamples", All).Invoke(null, null);
            glow.GetMethod("RebuildVisibleGrid", All).Invoke(null, null);
            Check((int)glow.GetField("visibleGridWidth", All).GetValue(null) == 30 && (int)glow.GetField("visibleGridHeight", All).GetValue(null) == 15,
                "the dense frost index spans the visible tiles' bounds");
            Check((bool)glow.GetProperty("HasRetainedTileVisuals", All).GetValue(null)
                && (bool)heat.GetProperty("HasRetainedArtwork", All).GetValue(null), "thermal draw fixture has frost and heat");

            (List<float> Values, List<uint> Light) Capture(bool fast)
            {
                fastMode.SetValue(null, fast);
                thermalCapture.Clear(); thermalLight.Clear(); capturingThermal = true;
                try { Rebuild(); } finally { capturingThermal = false; }
                return (new List<float>(thermalCapture), new List<uint>(thermalLight));
            }
            var legacyValues = Capture(false); var fastValues = Capture(true);
            bool same = legacyValues.Values.Count == fastValues.Values.Count && legacyValues.Light.Count == fastValues.Light.Count;
            int coated = 0, tinted = 0;
            for (int i = 0; same && i < legacyValues.Values.Count; i++)
            {
                same = legacyValues.Values[i].Equals(fastValues.Values[i]);
                if (legacyValues.Values[i] > 1f / 255f) coated++;
            }
            for (int i = 0; same && i < legacyValues.Light.Count; i++)
            {
                same = legacyValues.Light[i] == fastValues.Light[i];
                if (legacyValues.Light[i] != new Color(20, 30, 40, 255).PackedValue) tinted++;
            }
            Check(same, "one lookup per tile gives every native callback the same frost, heat and lighting values");
            Check(coated > 100 && tinted > 300, $"thermal draw fixture coats and tints tiles (coats={coated}, tints={tinted})");

            int tiles = ThermalColumns * ThermalRows;
            long Lookups(bool fast)
            {
                fastMode.SetValue(null, fast);
                long before = counters[(int)PerformanceCounter.ThermalTileLookups];
                Rebuild();
                return counters[(int)PerformanceCounter.ThermalTileLookups] - before;
            }
            Check(Lookups(false) == tiles * 3L, "the original path looks up every tile three times");
            Check(Lookups(true) == tiles, "DEBUG looks up every tile once");

            var results = new List<string>();
            foreach (bool profiling in new[] { true, false })
            {
                profilerReady.SetValue(null, profiling);
                fastMode.SetValue(null, false); double legacy = Time(150);
                fastMode.SetValue(null, true); double fast = Time(150);
                results.Add($"profiler {(profiling ? "on" : "off")}: original={legacy:F3}ms, DEBUG={fast:F3}ms");
            }
            visibleIndices.Clear(); visibleTiles.Clear(); artwork.Clear(); artworkTicks.Clear();
            heat.GetMethod("InvalidateHeatArtworkSamples", All).Invoke(null, null);
            glow.GetMethod("RebuildVisibleGrid", All).Invoke(null, null);
            profilerReady.SetValue(null, true);
            double idle = Time(150);
            Console.WriteLine($"Thermal tile hooks per {tiles}-tile rebuild: {string.Join("; ", results)}; no frost or heat={idle:F3}ms");
        }
        finally
        {
            fastMode.SetValue(null, wasFast); profilerReady.SetValue(null, wasReady);
            visibleIndices.Clear(); visibleTiles.Clear(); artwork.Clear(); artworkTicks.Clear();
            heat.GetMethod("InvalidateHeatArtworkSamples", All).Invoke(null, null);
            glow.GetMethod("RebuildVisibleGrid", All).Invoke(null, null);
            GameMain.tile = tilemap; GameMain.maxTilesX = width; GameMain.maxTilesY = height; GameMain.dedServ = dedicated;
        }
    }

    private static void ThermalRecord()
    {
        if (!capturingThermal) return;
        thermalCapture.Add(thermalOpacity());
        thermalCapture.Add(thermalHeatOpacity());
    }

    private static void ThermalSingle(TileDrawing self, TileDrawInfo data, bool solid, int waterStyle,
        Vector2 screenPosition, Vector2 screenOffset, int x, int y)
    {
        ThermalRecord();
        var info = new TileDrawInfo { tileLight = new Color(20, 30, 40, 255) };
        thermalLighting.DrawEffects(x, y, GameMain.tile[x, y].TileType, null, ref info);
        if (capturingThermal) thermalLight.Add(info.tileLight.PackedValue);
    }
}
