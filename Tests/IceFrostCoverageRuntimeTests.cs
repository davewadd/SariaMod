using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using MonoMod.RuntimeDetour.HookGen;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using Terraria.UI;

internal static class IceFrostCoverageRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Manager = typeof(TileGlowManager);
    private static readonly Type Wave = Manager.Assembly.GetType("SariaMod.TileGlow.FrostWave");
    private static readonly Func<int, int, float> Density = Wave.GetMethod("HazeDensity", Hidden).CreateDelegate<Func<int, int, float>>();
    private static int passed;
    private static readonly List<(Vector2 Position, Vector2 Size, Color Color, byte Effects)> draws = new();
    private delegate void PushRecorder(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects);
    private static void RecordPush(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
        => draws.Add((new Vector2(dx, dy), new Vector2(dw, dh), color, effects));
    private static T Get<T>(object value, string field) => (T)value.GetType().GetField(field, Hidden).GetValue(value);
    private static IList Visible => (IList)Manager.GetProperty("VisibleTiles", Hidden).GetValue(null);
    private static IList Fog => (IList)Manager.GetProperty("FogSources", Hidden).GetValue(null);
    private static IList PreviousFog => (IList)Manager.GetProperty("PreviousFogSources", Hidden).GetValue(null);
    private static void Tick(int tick) => typeof(Main).GetField("_gameUpdateCount", Hidden).SetValue(null, (uint)tick);
    private static void Sample(int tick)
    {
        Tick(tick); Manager.GetField("nextDiagnosticTick", Hidden).SetValue(null, int.MaxValue);
        Manager.GetMethod("UpdateGlowingTiles", Hidden).Invoke(new TileGlowManager(), null);
    }
    private static void Assert(bool ok, string text)
    {
        if (!ok) throw new InvalidOperationException("FAIL: frost coverage: " + text);
        passed++; Console.WriteLine("PASS: frost coverage: " + text);
    }
    private static object Cached(int x, int y) => Visible.Cast<object>().FirstOrDefault(t => Get<int>(t, "X") == x && Get<int>(t, "Y") == y);
    private static float Vertex(object tile, string which, int x, int y)
    {
        object grid = Get<object>(tile, which);
        return (float)grid.GetType().GetMethod("At", new[] { typeof(int), typeof(int) }).Invoke(grid, new object[] { x, y });
    }
    private static void Reset()
    {
        TileGlowManager.ClearAllGlows(); Tick(1000);
        Main.dedServ = Main.gameMenu = Main.gamePaused = Main.mapFullscreen = false;
        Main.screenPosition = new Vector2(1200, 1200); Main.screenWidth = Main.screenHeight = 1280;
        Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        Main.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 1280, 1280));
        Main.tileSolid[TileID.Stone] = true; Main.tileSolidTop[TileID.Stone] = Main.tileFrameImportant[TileID.Stone] = false;
        for (int x = 0; x < Main.maxTilesX; x++) for (int y = 0; y < Main.maxTilesY; y++)
        { Tile tile = Main.tile[x, y]; tile.ClearEverything(); }
    }
    private static void Put(int x, int y, ushort type = TileID.Stone)
    { Tile tile = Main.tile[x, y]; tile.HasTile = true; tile.TileType = type; }
    private static void Apply(int x, int y) => TileGlowManager.ApplyGlowToTile(x, y, 0, 64);

    private static void WetTiles()
    {
        Reset(); Put(100, 100, TileID.MinecartTrack);
        Tile tile = Main.tile[100, 100]; tile.LiquidAmount = 255; tile.LiquidType = LiquidID.Water;
        Apply(100, 100); Sample(1100); Tick(1106);
        object[] query = { 100, 100, 0f };
        Assert(TileGlowManager.GetGlowingTileCount() == 1 && (bool)Manager.GetMethod("TryGetObjectFrost", Hidden).Invoke(null, query)
            && (float)query[2] > 0, "a track already underwater admits native sprite frost");
        tile.LiquidAmount = 0; Sample(1112); tile.LiquidAmount = 160; Sample(1118);
        Assert(TileGlowManager.GetGlowingTileCount() == 1 && Cached(100, 100) != null, "draining and flooding retain the chilled track state");
        tile.LiquidType = LiquidID.Honey; Sample(1124);
        Assert(TileGlowManager.GetGlowingTileCount() == 0, "honey does not become water eligibility");
        tile.HasTile = false; tile.LiquidType = LiquidID.Water; Apply(100, 100);
        Assert(TileGlowManager.GetGlowingTileCount() == 0, "water alone does not acquire foreground frost state");
    }

    private static void TransitionControls()
    {
        Reset(); Put(100, 100); Put(101, 100); Apply(100, 100); Sample(1100); Sample(1106);
        Put(101, 100, TileID.Tables); Sample(1112);
        Put(101, 100); Sample(1118);
        Console.WriteLine($"Diagnostic: fringe excluded-restored shared PreviousMaterial: source={Vertex(Cached(100, 100), "PreviousMaterial", 2, 1):F6}, fringe={Vertex(Cached(101, 100), "PreviousMaterial", 0, 1):F6}.");
        for (int step = 0; step <= 6; step++)
        {
            object direct = Cached(100, 100), fringe = Cached(101, 100);
            float directEdge = MathHelper.Lerp(Vertex(direct, "PreviousMaterial", 2, 1), Vertex(direct, "CurrentMaterial", 2, 1), step / 6f);
            float fringeEdge = MathHelper.Lerp(Vertex(fringe, "PreviousMaterial", 0, 1), Vertex(fringe, "CurrentMaterial", 0, 1), step / 6f);
            Assert(directEdge == fringeEdge, "excluded-restored fringe preserves shared edge at step " + step);
        }
        Reset(); Put(100, 100); Put(101, 100); Apply(100, 100); Sample(1100); Sample(1106);
        float strength = Get<Vector4>(Cached(101, 100), "Current").W;
        float material = Vertex(Cached(101, 100), "CurrentMaterial", 1, 1);
        Main.tile[100, 100].ClearEverything(); Sample(1112);
        object retiring = Cached(101, 100);
        Console.WriteLine($"Diagnostic: fringe source removal: prior={strength:F6}, retirementPresent={retiring != null}.");
        Assert(retiring != null && Get<Vector4>(retiring, "Previous").W == strength
            && Get<Vector4>(retiring, "Current").W == 0 && Vertex(retiring, "PreviousMaterial", 1, 1) == material,
            "source removal keeps a previous-to-zero fringe material sample");
        Sample(1118); Assert(Cached(101, 100) == null, "zeroed retirement does not occupy fringe budget");

        Reset(); Put(100, 100); Put(101, 100); Apply(100, 100); Sample(1100); Sample(1106);
        strength = Get<Vector4>(Cached(101, 100), "Current").W;
        for (int x = 96; x <= 106; x++) for (int y = 95; y <= 105; y++) Put(x, y);
        Sample(1110); retiring = Cached(101, 100);
        Assert(retiring != null && Get<int>(retiring, "Depth") >= 3 && Get<Vector4>(retiring, "Current").W == 0
            && Get<Vector4>(retiring, "Previous").W == strength,
            "burial retains retirement but a nearby source cannot revive the buried fringe");

        Reset(); Put(100, 100); Apply(100, 100); Sample(1100); Sample(1106);
        float weight = Get<float>(Fog[0], "Weight");
        Vector4 oldColor = Get<Vector4>(Fog[0], "Color");
        Tick(1112);
        var beforeAdmission = CaptureMist();
        Put(104, 100); Apply(104, 100); Sample(1112);
        var afterAdmission = CaptureMist();
        Console.WriteLine($"Diagnostic: fog neighbor admission: priorWeight={weight:F6}, newWeight={Get<float>(Fog[0], "Weight"):F6}, admittedPrevious={Get<Vector4>(Cached(104, 100), "Previous").W:F6}.");
        Assert(PreviousFog.Count == 1 && Get<float>(PreviousFog[0], "Weight") == weight
            && Get<Vector4>(PreviousFog[0], "Color") == oldColor,
            "new zero-strength neighbor cannot alter old fog positions, color or normalization");
        Assert(beforeAdmission.SequenceEqual(afterAdmission) && beforeAdmission.Length > 0,
            "actual mist commands are continuous across zero-strength neighbor admission");
        for (int step = 0; step <= 6; step++)
        {
            float blend = step / 6f;
            float oldAlpha = PreviousFog.Cast<object>().Sum(f => Get<Vector4>(f, "Color").W);
            float newAlpha = Fog.Cast<object>().Sum(f => Get<Vector4>(f, "Color").W);
            Assert(oldAlpha * (1 - blend) + newAlpha * blend <= 0.483001f,
                "whole-field crossfade preserves overlap bound at step " + step);
        }
        Main.tile[100, 100].ClearEverything(); Main.tile[104, 100].ClearEverything(); Sample(1118);
        Assert(Fog.Count == 0 && PreviousFog.Count == 2, "last fog sources retain one final field fade");
        var layers = new List<GameInterfaceLayer>(); new IceTileSpriteRenderer().ModifyInterfaceLayers(layers);
        Assert(layers.Any(l => l.Name == "SariaMod: Frost Mist"), "mist layer survives while only previous field remains");
        Assert(CaptureMist().Length > 0, "actual mist callback draws the last field without visible terrain entries");
        Sample(1124); Assert(PreviousFog.Count == 0, "retired fog snapshots release on next interval");
        Assert(CaptureMist().Length == 0, "actual mist callback stops after final field retirement");
        Put(100, 100); Apply(100, 100); Sample(1130); Sample(1200);
        Assert(PreviousFog.Count == 0, "cache gaps do not reuse stale fog snapshots");
    }

    private static (Vector2 Position, Vector2 Size, Color Color, byte Effects)[] CaptureMist()
    {
        T Fake<T>() where T : class { var value = (T)FormatterServices.GetUninitializedObject(typeof(T)); GC.SuppressFinalize(value); return value; }
        var texture = Fake<Texture2D>(); var batch = Fake<SpriteBatch>();
        typeof(Texture2D).GetField("<Width>k__BackingField", Hidden).SetValue(texture, 64);
        typeof(Texture2D).GetField("<Height>k__BackingField", Hidden).SetValue(texture, 64);
        typeof(SpriteBatch).GetField("beginCalled", Hidden).SetValue(batch, true);
        SpriteBatch previous = Main.spriteBatch;
        var renderer = new IceTileSpriteRenderer();
        var kernel = typeof(IceTileSpriteRenderer).GetField("kernelTexture", Hidden);
        kernel.SetValue(renderer, texture);
        MethodInfo push = typeof(SpriteBatch).GetMethod("PushSprite", Hidden);
        PushRecorder record = RecordPush;
        HookEndpointManager.Add(push, record);
        try
        {
            Main.spriteBatch = batch; draws.Clear();
            typeof(IceTileSpriteRenderer).GetMethod("DrawMist", Hidden).Invoke(renderer, null);
            return draws.ToArray();
        }
        finally { Main.spriteBatch = previous; kernel.SetValue(renderer, null); HookEndpointManager.Remove(push, record); draws.Clear(); }
    }

    private static void Fringe()
    {
        Reset(); Put(100, 100); Put(101, 100); Put(102, 100); Put(100, 101, TileID.MinecartTrack);
        Apply(100, 100); Sample(1100); Sample(1106);
        object source = Cached(100, 100), edge = Cached(101, 100), sprite = Cached(100, 101);
        Assert(edge != null && sprite != null && Get<bool>(edge, "Fringe") && Get<bool>(sprite, "Fringe")
            && Cached(102, 100) == null && TileGlowManager.GetGlowingTileCount() == 1, "one display-only ring reaches adjacent terrain/artwork without spreading or owning lifetime");
        Assert(Get<Vector4>(edge, "Current").W <= Get<Vector4>(source, "Current").W * 0.240001f,
            "neighbor strength is capped at24percent of its direct source");
        Assert(Vertex(source, "CurrentMaterial", 2, 1) == Vertex(edge, "CurrentMaterial", 0, 1), "source and fringe share the exact boundary opacity");
        int candidates = ((IList)Manager.GetField("shimmerTiles", Hidden).GetValue(null)).Count;
        Assert(candidates == 1 && Fog.Count == 1, "fringe owns no snow/dust or fog sources");
        float oldEdge = Vertex(edge, "CurrentMaterial", 0, 1);
        Tick(1109); Apply(101, 100); Sample(1112);
        edge = Cached(101, 100);
        Assert(!Get<bool>(edge, "Fringe") && Math.Abs(Vertex(edge, "PreviousMaterial", 0, 1) - oldEdge) < 0.000001f,
            "a direct hit promotes fringe while retaining its last displayed material grid");
        Assert(Vertex(Cached(100, 100), "PreviousMaterial", 2, 1) == Vertex(edge, "PreviousMaterial", 0, 1),
            "promotion preserves the shared previous boundary too");
        Main.screenPosition = Vector2.Zero; Main.screenWidth = Main.screenHeight = 16; Sample(1118);
        Main.screenPosition = new Vector2(1200); Main.screenWidth = Main.screenHeight = 1280; Sample(1124);
        Assert(Vertex(Cached(101, 100), "PreviousMaterial", 0, 1) == 0f,
            "camera re-entry does not resurrect stale fringe or direct material history");
        Sample(2700);
        Assert(Visible.Count == 0 && TileGlowManager.GetGlowingTileCount() == 0, "expiry leaves no independent fringe lifetime");

        Reset();
        for (int x = 90; x < 111; x++) for (int y = 100; y < 111; y++) Put(x, y);
        Apply(100, 102); Sample(1100);
        Assert(Cached(100, 103) == null, "outward feathering never admits a fourth buried layer");
    }

    private static void Mist()
    {
        Reset();
        for (int x = 70; x < 130; x++)
        { Put(x, 100); Put(x, 101); Put(x, 102); Apply(x, 100); }
        Sample(1100); Sample(1106);
        Assert(Fog.Count > 0 && Fog.Count <= 512, "mist uses a bounded cached puff list");
        bool outward = true, weights = true;
        foreach (object fog in Fog)
        {
            object tile = Visible[Get<int>(fog, "TileIndex")];
            Vector2 center = new Vector2(Get<int>(tile, "X") * 16 + 8, Get<int>(tile, "Y") * 16 + 8);
            Vector2 position = Get<Vector2>(fog, "Position");
            outward &= position.Y <= center.Y && Vector2.Distance(position, center) <= 12.00001f;
            weights &= Get<float>(fog, "Weight") > 0 && Get<float>(fog, "Weight") <= 1;
        }
        Assert(outward && weights, "fog sources move out of the lit solid body toward exposed air");
        float maximum = 0;
        for (int y = 1540; y < 1660; y += 3)
        for (int x = 1120; x < 2120; x += 3)
        {
            float sum = 0;
            foreach (object fog in Fog)
            {
                Vector2 d = new Vector2(x, y) - Get<Vector2>(fog, "Position");
                float radiusSquared = d.LengthSquared() / (48 * 48f);
                float q = Math.Max(0, 1 - radiusSquared * radiusSquared);
                sum += q * q * q * Get<float>(fog, "Weight") * 0.345f
                    * Density(Get<int>(fog, "X"), Get<int>(fog, "Y"));
            }
            maximum = Math.Max(maximum, sum);
        }
        Assert(maximum > 0.035f && maximum <= 0.483001f, "mixed96px puff overlap stays below the48.3percent proven bound");
        var pixel = typeof(IceTileSpriteRenderer).GetMethod("MistPixel", Hidden).CreateDelegate<Func<int, int, Color>>();
        bool emptyEdge = true, premultiplied = true; var values = new HashSet<uint>();
        for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
        {
            Color c = pixel(x, y); values.Add(c.PackedValue);
            if (x == 0 || y == 0 || x == 63 || y == 63) emptyEdge &= c == Color.Transparent;
            premultiplied &= c.R <= c.A && c.G <= c.A && c.B <= c.A;
        }
        Assert(emptyEdge && premultiplied && values.Count > 100, "mist has textured wisps/crystals inside a fully transparent smooth outer border");
        var layers = new List<GameInterfaceLayer>(); new IceTileSpriteRenderer().ModifyInterfaceLayers(layers);
        Assert(layers.Count > 0 && layers[0].Name == "SariaMod: Frost Mist" && layers[0].ScaleType == InterfaceScaleType.Game,
            "mist is registered in the after-world Game-scaled layer, before UI");
        Main.mapFullscreen = true; layers.Clear(); new IceTileSpriteRenderer().ModifyInterfaceLayers(layers);
        Assert(layers.Count == 0, "fullscreen map does not receive world mist"); Main.mapFullscreen = false;
        MistDraw();
        Console.WriteLine($"Diagnostic: mist sources={Fog.Count}, sampled peak opacity={maximum:F4}, immutable texture colors={values.Count}.");
    }

    private static void MistDraw()
    {
        T Fake<T>() where T : class { var value = (T)FormatterServices.GetUninitializedObject(typeof(T)); GC.SuppressFinalize(value); return value; }
        var texture = Fake<Texture2D>(); var batch = Fake<SpriteBatch>();
        typeof(Texture2D).GetField("<Width>k__BackingField", Hidden).SetValue(texture, 64);
        typeof(Texture2D).GetField("<Height>k__BackingField", Hidden).SetValue(texture, 64);
        typeof(SpriteBatch).GetField("beginCalled", Hidden).SetValue(batch, true);
        SpriteBatch previous = Main.spriteBatch;
        var renderer = new IceTileSpriteRenderer();
        FieldInfo kernel = typeof(IceTileSpriteRenderer).GetField("kernelTexture", Hidden);
        kernel.SetValue(renderer, texture);
        MethodInfo push = typeof(SpriteBatch).GetMethod("PushSprite", Hidden);
        PushRecorder record = RecordPush;
        HookEndpointManager.Add(push, record);
        try
        {
            Main.spriteBatch = batch; Main.screenPosition += new Vector2(0.375f, 0.625f);
            foreach (SpriteEffects effect in new[] { SpriteEffects.None, SpriteEffects.FlipVertically })
            {
                Main.GameViewMatrix.Effects = effect; draws.Clear();
                bool result = (bool)typeof(IceTileSpriteRenderer).GetMethod("DrawMist", Hidden).Invoke(renderer, null);
                Assert(result && draws.Count == Fog.Count && draws.All(d => d.Size == new Vector2(96)
                    && d.Color.A > 0 && d.Color.R <= d.Color.A && d.Color.G <= d.Color.A && d.Color.B <= d.Color.A),
                    "actual mist callback submits one visible96px premultiplied puff per source, flip=" + effect);
                Vector2 drift = (Vector2)Manager.Assembly.GetType("SariaMod.TileGlow.FrostWave")
                    .GetMethod("HazeDrift", Hidden).Invoke(null, new object[] { (int)Main.GameUpdateCount });
                Vector2 expected = Vector2.Transform(Get<Vector2>(Fog[0], "Position") - Main.screenPosition + drift,
                    Main.GameViewMatrix.EffectMatrix);
                Assert(draws[0].Position == expected && draws[0].Effects == (byte)effect,
                    "mist uses fractional camera position and world flip while the layer owns zoom");
            }
            Main.mapFullscreen = true; draws.Clear();
            typeof(IceTileSpriteRenderer).GetMethod("DrawMist", Hidden).Invoke(renderer, null);
            Assert(draws.Count == 0, "actual mist draw callback also suppresses fullscreen maps");
        }
        finally
        {
            Main.spriteBatch = previous; Main.mapFullscreen = false; Main.GameViewMatrix.Effects = SpriteEffects.None;
            kernel.SetValue(renderer, null); HookEndpointManager.Remove(push, record); draws.Clear();
        }
    }

    private static void BroaderCoverageAndBoundary()
    {
        float previous = 1f;
        foreach (float distance in new[] { 0f, 50f, 75f, 80f, 87.5f, 95f, 99.9f, 100f, 110f })
        {
            var data = new TileGlowData(1000, 1500, distance, 100f);
            Vector4 result = data.AdvanceVisual(1200, 0);
            float normalized = Math.Min(1f, distance / 100f);
            float t = Math.Clamp((normalized - .75f) / .25f, 0f, 1f);
            float expected = (1f - .3f * normalized) * (1f - 3f*t*t + 2f*t*t*t)
                * (1f - MathF.Exp(-60f / 12f));
            Assert(Math.Abs(result.W - expected) < 0.000001f && result.W <= previous,
                "unchanged strong core and smooth monotonic outer taper at distance " + distance);
            previous = result.W;
        }
        var softEdge = new TileGlowData(1000, 1500, 95f, 100f);
        Vector4 before = softEdge.AdvanceVisual(1100, 0);
        var recharged = new TileGlowData(1100, 1500, 0f, 100f);
        recharged.ContinueVisualFrom(softEdge, 1100, 0);
        Assert(recharged.AdvanceVisual(1100, 0) == before && recharged.AdvanceVisual(1101, 0).W > before.W,
            "a fresh core hit smoothly recharges the soft outer edge without an instant jump");

        foreach (float distance in new[] { 0f, 80f, 95f, 100f })
        {
            Reset(); Put(100, 100, TileID.Tables); Main.tile[100, 100].WallType = 1;
            TileGlowManager.ApplyGlowToTile(100, 100, distance, 100f); Sample(1100); Sample(1106);
            var wallSamples = (IDictionary)Manager.GetField("visibleWallGlows", Hidden).GetValue(null);
            Assert(Math.Abs(Get<float>(wallSamples[(100, 100)], "CurrentStrength") - Get<Vector4>(Cached(100, 100), "Current").W) < .000001f,
                "foreground art and hammerable walls share radial and temporal strength at distance " + distance);
        }

        Reset(); Main.tile[100, 100].WallType = 1; Apply(100, 100); Sample(1100); Sample(1106);
        Assert(Visible.Count == 0 && Fog.Count == 1 && Get<int>(Fog[0], "TileIndex") == -1
            && Get<Vector4>(Fog[0], "Color").W > 0 && CaptureMist().Length == 1,
            "wall-only cold areas produce visible self-contained fog without foreground indices");
        Assert(((IList)Manager.GetField("shimmerTiles", Hidden).GetValue(null)).Count == 0,
            "wall mist adds no dust or snowfall emitter candidates");
        Reset(); Put(100, 100, TileID.Tables); Apply(100, 100); Sample(1100); Sample(1106);
        Assert(Fog.Count == 1 && CaptureMist().Length == 1, "exposed placed artwork now contributes round mist");

        Reset();
        for (int x = 80; x < 112; x++) for (int y = 80; y < 104; y++)
        { Main.tile[x, y].WallType = 1; Apply(x, y); }
        Sample(1100); Sample(1106);
        var bins = new HashSet<(int, int)>();
        bool complete = true;
        foreach (object source in Fog)
        {
            int x = Get<int>(source, "X"), y = Get<int>(source, "Y");
            bins.Add((x >> 2, y >> 2));
            int overlaps = Fog.Cast<object>().Count(other => Vector2.DistanceSquared(Get<Vector2>(source, "Position"),
                Get<Vector2>(other, "Position")) <= 96f * 96f);
            complete &= Math.Abs(Get<float>(source, "Weight") - 1f / overlaps) < .000001f;
        }
        Assert(Fog.Count == 48 && bins.Count == 48, "shared four-by-four bins cover a wall field evenly without per-wall puffs");
        Assert(complete, "bounded25-bin neighbor search matches all-pairs96px overlap counts");
        var haze = Wave.GetMethod("HazeStrength", Hidden).CreateDelegate<Func<float, float>>();
        var colorAt = Wave.GetMethod("FrostColor", Hidden).CreateDelegate<Func<Vector4, float, Vector3>>();
        var wallFogSamples = (IDictionary)Manager.GetField("visibleWallGlows", Hidden).GetValue(null);
        bool colorsMatch = true; int dense = 0, normal = 0;
        foreach (object source in Fog)
        {
            int x = Get<int>(source, "X"), y = Get<int>(source, "Y");
            object wall = wallFogSamples[(x, y)];
            float strength = Get<float>(wall, "CurrentStrength"), crest = Get<float>(wall, "CurrentCrest");
            float density = Density(x, y);
            if (density == 1f) normal++; else dense++;
            Vector4 expected = new Vector4(colorAt(new Vector4(strength), crest), strength)
                * (haze(crest) * density) * Get<float>(source, "Weight");
            colorsMatch &= Vector4.Distance(expected, Get<Vector4>(source, "Color")) < .000001f;
        }
        Assert(colorsMatch && normal > 0 && dense > 0, "actual cached puffs mix unchanged baseline and 40percent denser spots without extra sources");
        var pixel = typeof(IceTileSpriteRenderer).GetMethod("MistPixel", Hidden).CreateDelegate<Func<int, int, Color>>();
        Assert(pixel(48, 31).A > 90 && pixel(63, 31) == Color.Transparent,
            "broader mist fill remains visible away from its center and retains a transparent boundary");
    }

    private static void StableMistDensity()
    {
        bool bounded = true, stableBin = true; int dense = 0, normal = 0;
        for (int x = -128; x < 128; x += 4)
        for (int y = -128; y < 128; y += 4)
        {
            float density = Density(x, y);
            bounded &= density == 1f || density == 1.4f;
            if (density == 1f) normal++; else dense++;
            for (int dx = 0; dx < 4; dx++)
            for (int dy = 0; dy < 4; dy++) stableBin &= Density(x + dx, y + dy) == density;
        }
        Assert(bounded && dense > 819 && dense < 1229 && normal > dense,
            "about one quarter of world bins are denser and the majority keep exact current fog strength");
        Assert(stableBin, "representative changes within a bin cannot flicker between normal and heavy mist");
        Console.WriteLine($"Diagnostic: fog density bins normal={normal}, heavier={dense}, max opacity bound=0.483.");
    }

    public static void Run()
    {
        passed = 0;
        if (Environment.GetEnvironmentVariable("SARIA_FROST_APPEARANCE_BASELINE") == "1")
        {
            var edge = new TileGlowData(1000, 1500, 99.9f, 100f);
            Console.WriteLine($"Diagnostic: old radial edge at99.9percent={edge.AdvanceVisual(1200, 0).W:F6}.");
            Reset(); Main.tile[100, 100].WallType = 1; Apply(100, 100); Sample(1100); Sample(1106);
            Console.WriteLine($"Diagnostic: background-wall-only fog sources={Fog.Count}, visibleWalls={Manager.GetProperty("WallVisibleCount", Hidden).GetValue(null)}.");
            Reset(); Put(100, 100, TileID.Tables); Apply(100, 100); Sample(1100); Sample(1106);
            Console.WriteLine($"Diagnostic: exposed furniture-only fog sources={Fog.Count}, visibleForeground={Visible.Count}.");
            TileGlowManager.ClearAllGlows();
            return;
        }
        try { TransitionControls(); WetTiles(); Fringe(); StableMistDensity(); Mist(); BroaderCoverageAndBoundary(); Console.WriteLine($"Completed {passed} water/fringe/mist checks (no GPU rendering)."); }
        finally { TileGlowManager.ClearAllGlows(); Main.mapFullscreen = false; }
    }
}
