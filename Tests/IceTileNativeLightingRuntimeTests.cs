using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.TileGlow;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

// Run after IceTileFogRuntimeTests and FrostWaveRuntimeTests in the initialized
// engine harness. These are CPU callback/cache checks, with no GPU submissions.
// Terraria's native 4/9-slice path subsequently blends tileLight 50% with scene
// lighting. Preserving its inputs here does not test that rendered result.
internal static class IceTileNativeLightingRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Static | BindingFlags.Instance;
    private const int SampleTick = 5060;
    private static readonly Type Manager = typeof(TileGlowManager);
    private static readonly MethodInfo Update = Manager.GetMethod("UpdateGlowingTiles", Hidden);
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", Hidden);
    private delegate bool DrawSample(int x, int y, out Vector4 visual, out float crest);
    private static readonly DrawSample Sample = Manager.GetMethod("TryGetDrawSample", Hidden)
        .CreateDelegate<DrawSample>();
    private static readonly Func<int, int, int, bool> Terrain = Manager.GetMethod("IsTerrainSurface", Hidden)
        .CreateDelegate<Func<int, int, int, bool>>();
    private static readonly IceTileLighting LightingCallback = new IceTileLighting();
    private static readonly ushort[] FixtureTypes = {
        TileID.Stone, TileID.MinecartTrack, TileID.Platforms, TileID.Tables, TileID.ClosedDoor
    };
    private static readonly (string Name, ushort Type, SlopeType Slope, bool Half, bool Surface)[] Shapes = {
        ("stone", TileID.Stone, SlopeType.Solid, false, true),
        ("stone slope 1", TileID.Stone, (SlopeType)1, false, true),
        ("stone slope 2", TileID.Stone, (SlopeType)2, false, true),
        ("stone slope 3", TileID.Stone, (SlopeType)3, false, true),
        ("stone slope 4", TileID.Stone, (SlopeType)4, false, true),
        ("stone half block", TileID.Stone, SlopeType.Solid, true, true),
        ("rail", TileID.MinecartTrack, SlopeType.Solid, false, false),
        ("platform", TileID.Platforms, SlopeType.Solid, false, false),
        ("table", TileID.Tables, SlopeType.Solid, false, false),
        ("frame-important solid door", TileID.ClosedDoor, SlopeType.Solid, false, false)
    };
    private static int passed;

    private static IList Visible => (IList)Manager.GetProperty("VisibleTiles", Hidden).GetValue(null);
    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        passed++;
        Console.WriteLine("PASS: " + message);
    }

    private static void Kind(ushort type, bool solid, bool top, bool important, bool notReallySolid)
    {
        Main.tileSolid[type] = solid;
        Main.tileSolidTop[type] = top;
        Main.tileFrameImportant[type] = important;
        TileID.Sets.NotReallySolid[type] = notReallySolid;
    }

    private static void Reset()
    {
        TileGlowManager.ClearAllGlows();
        Main.dedServ = Main.gameMenu = false;
        Main.netMode = NetmodeID.SinglePlayer;
        Main.screenPosition = new Vector2(1200, 1200);
        Main.screenWidth = 1280;
        Main.screenHeight = 720;
        Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        Kind(TileID.Stone, true, false, false, false);
        Kind(TileID.MinecartTrack, false, false, true, true);
        Kind(TileID.Platforms, true, true, true, false);
        Kind(TileID.Tables, false, true, true, false);
        Kind(TileID.ClosedDoor, true, false, true, false);
        // Only this small patch is needed, regardless of world dimensions or
        // terrain left by the earlier fixtures. Tile is a backed value type.
        for (int x = 96; x <= 113; x++)
        for (int y = 96; y <= 104; y++)
        {
            Tile tile = Main.tile[x, y];
            tile.ClearEverything();
        }
        Tick(5000);
    }

    private static Tile PutTile(int x, ushort type, SlopeType slope = SlopeType.Solid, bool half = false)
    {
        Tile tile = Main.tile[x, 100];
        tile.HasTile = true;
        tile.TileType = type;
        tile.TileFrameX = 19;
        tile.TileFrameY = 37;
        tile.Slope = slope;
        tile.IsHalfBlock = half;
        TileGlowManager.ApplyGlowToTile(x, 100, 0, 64);
        return tile;
    }

    private static object Cached(int x)
    {
        foreach (object tile in Visible)
            if ((int)tile.GetType().GetField("X").GetValue(tile) == x
                && (int)tile.GetType().GetField("Y").GetValue(tile) == 100) return tile;
        throw new InvalidOperationException("FAIL: missing cached tile at " + x + ",100");
    }

    private static void SetSamples(Vector4 previous, Vector4 current, float previousCrest, float currentCrest)
    {
        Assert(Visible.Count == 1, "controlled interpolation fixture has exactly one real cached entry");
        object tile = Visible[0];
        Type type = tile.GetType();
        type.GetField("Previous").SetValue(tile, previous);
        type.GetField("Current").SetValue(tile, current);
        type.GetField("PreviousCrest").SetValue(tile, previousCrest);
        type.GetField("CurrentCrest").SetValue(tile, currentCrest);
        Visible[0] = tile;
    }

    private static void SingleTile()
    {
        Reset();
        PutTile(100, TileID.Stone);
        Tick(SampleTick);
        Update.Invoke(new TileGlowManager(), null);
    }

    private static Texture2D TextureMarker()
    {
        // Identity-only sentinels, never accessed as textures or submitted.
        var texture = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
        GC.SuppressFinalize(texture);
        return texture;
    }

    private static TileDrawInfo DrawData(Tile tile, Color ambient, int sliceCount = 9)
    {
        var slices = new Vector3[sliceCount];
        for (int i = 0; i < slices.Length; i++) slices[i] = new Vector3(i + 0.1f, i + 0.2f, i + 0.3f);
        return new TileDrawInfo {
            tileCache = tile, typeCache = tile.TileType,
            tileFrameX = tile.TileFrameX, tileFrameY = tile.TileFrameY,
            drawTexture = TextureMarker(), tileLight = ambient,
            tileTop = -3, tileWidth = 24, tileHeight = 18, halfBrickHeight = tile.IsHalfBlock ? 8 : 0,
            addFrY = 36, addFrX = 18,
            tileSpriteEffect = SpriteEffects.FlipHorizontally | SpriteEffects.FlipVertically,
            glowTexture = TextureMarker(), glowSourceRect = new Rectangle(7, 11, 13, 17),
            glowColor = new Color(23, 45, 67, 89), colorSlices = slices,
            finalColor = new Color(31, 63, 127, 191), colorTint = new Color(17, 37, 57, 77)
        };
    }

    private static object[] TileGeometry(Tile tile) => new object[] {
        tile.HasTile, tile.TileType, tile.TileFrameX, tile.TileFrameY, tile.Slope,
        tile.IsHalfBlock, tile.IsActuated, tile.HasActuator, tile.LiquidAmount,
        tile.TileColor, tile.TileFrameNumber, tile.WallType, tile.WallFrameX, tile.WallFrameY
    };

    private sealed class DrawSnapshot
    {
        private readonly TileDrawInfo original;
        private readonly Dictionary<FieldInfo, object> fields = new();
        private readonly Vector3[] slices;
        private readonly object[] tileGeometry;

        internal DrawSnapshot(TileDrawInfo data)
        {
            original = data;
            foreach (FieldInfo field in typeof(TileDrawInfo).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                fields.Add(field, field.GetValue(data));
            slices = (Vector3[])data.colorSlices.Clone();
            tileGeometry = TileGeometry(data.tileCache);
        }

        internal void Check(TileDrawInfo data, string label, bool includeLight = false)
        {
            Assert(ReferenceEquals(original, data), label + " preserves the native draw-data object");
            foreach (var field in fields)
                if ((includeLight || field.Key.Name != "tileLight") && !Equals(field.Value, field.Key.GetValue(data)))
                    throw new InvalidOperationException("FAIL: " + label + " changed " + field.Key.Name
                        + "; before=" + field.Value + ", after=" + field.Key.GetValue(data));
            for (int i = 0; i < slices.Length; i++)
                if (slices[i] != data.colorSlices[i])
                    throw new InvalidOperationException("FAIL: " + label + " changed colorSlices[" + i + "]");
            object[] after = TileGeometry(data.tileCache);
            for (int i = 0; i < after.Length; i++)
                if (!Equals(tileGeometry[i], after[i]))
                    throw new InvalidOperationException("FAIL: " + label + " changed backed tile geometry at index " + i);
            Assert(true, label + " preserves every other native field, texture identity, slice value and tile shape");
        }
    }

    private static Dictionary<FieldInfo, object> ManagerState()
    {
        var state = new Dictionary<FieldInfo, object>();
        foreach (FieldInfo field in Manager.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            // Successful draws deliberately increment this diagnostic. Visual
            // state, geometry counters and update scheduling must stay read-only.
            if (field.IsLiteral || field.Name == "NativeTintCount") continue;
            object value = field.GetValue(null);
            if (value is IDictionary dictionary) value = new Hashtable(dictionary);
            else if (value is IList list)
            {
                var entries = new object[list.Count];
                list.CopyTo(entries, 0);
                value = entries;
            }
            state.Add(field, value);
        }
        return state;
    }

    private static void CheckManagerState(Dictionary<FieldInfo, object> before, string label)
    {
        foreach (var field in before)
        {
            object current = field.Key.GetValue(null);
            bool same;
            if (field.Value is Hashtable dictionary)
            {
                var after = (IDictionary)current;
                same = dictionary.Count == after.Count;
                foreach (DictionaryEntry entry in dictionary)
                    same &= after.Contains(entry.Key) && Equals(entry.Value, after[entry.Key]);
            }
            else if (field.Value is object[] entries)
            {
                var after = (IList)current;
                same = entries.Length == after.Count;
                for (int i = 0; same && i < entries.Length; i++) same = Equals(entries[i], after[i]);
            }
            else same = Equals(field.Value, current);
            if (!same) throw new InvalidOperationException("FAIL: " + label + " mutated manager field " + field.Key.Name);
        }
        Assert(true, label + " preserves cached samples, private visual state, lifetime, geometry counters and schedulers");
    }

    private static void CachedInterpolation()
    {
        SingleTile();
        // Read an untouched manager-produced sample before using contrasting
        // endpoints to detect wrong tick fractions or a crest held at one end.
        object cached = Cached(100);
        Vector4 realCurrent = (Vector4)cached.GetType().GetField("Current").GetValue(cached);
        Tick(SampleTick + 3);
        Assert(Sample(100, 100, out Vector4 realVisual, out _) && realCurrent.W > 0f
            && Vector4.Distance(realVisual, realCurrent * 0.5f) < 0.000001f,
            "real first-update cache interpolates from transparent at the half-frame tick");

        Vector4 previous = new Vector4(0.1f, 0.2f, 0.3f, 0.25f);
        Vector4 current = new Vector4(0.7f, 0.8f, 0.9f, 0.75f);
        SetSamples(previous, current, 0f, 1f);
        var state = ManagerState();
        // Expected lift amounts are independently fixed for opacity/crest pairs:
        // (.25, 0), (.50, .50), (.75, 1). Outside ticks clamp to the endpoints.
        int[] offsets = { -1, 0, 3, 6, 12 };
        float[] blends = { 0f, 0f, 0.5f, 1f, 1f };
        float[] amounts = { 0.075f, 0.075f, 0.20f, 0.375f, 0.375f };
        Color ambient = new Color(20, 40, 60, 73);
        Color last = ambient;
        for (int i = 0; i < offsets.Length; i++)
        {
            Tick(SampleTick + offsets[i]);
            Assert(Sample(100, 100, out Vector4 visual, out float crest)
                && Vector4.Distance(visual, Vector4.Lerp(previous, current, blends[i])) < 0.000001f
                && Math.Abs(crest - blends[i]) < 0.000001f,
                "cached visual and crest interpolate together at offset " + offsets[i]);
            TileDrawInfo data = DrawData(Main.tile[100, 100], ambient);
            var native = new DrawSnapshot(data);
            LightingCallback.DrawEffects(100, 100, TileID.Stone, null, ref data);
            Color expected = new Color(Vector3.Lerp(ambient.ToVector3(), new Vector3(0.66f, 0.84f, 1f), amounts[i]));
            expected.A = ambient.A;
            Assert(data.tileLight == expected && data.tileLight.R >= last.R && data.tileLight.G >= last.G
                && data.tileLight.B >= last.B, "actual callback follows cached interpolation at offset "
                + offsets[i] + "; expected=" + expected + ", actual=" + data.tileLight);
            native.Check(data, "interpolation offset " + offsets[i]);
            last = data.tileLight;
        }
        CheckManagerState(state, "interpolated callback reads");
    }

    private static void InactiveAndBrightAmbient()
    {
        SingleTile();
        SetSamples(Vector4.One, Vector4.One, 1f, 1f);
        Tick(SampleTick + 3);
        for (int mode = 0; mode < 3; mode++)
        {
            Main.dedServ = mode == 1;
            Main.gameMenu = mode == 2;
            int x = mode == 0 ? 101 : 100;
            string label = mode == 0 ? "outside cached field" : mode == 1 ? "dedicated server" : "game menu";
            var state = ManagerState();
            Assert(!Sample(x, 100, out Vector4 visual, out float crest) && visual == Vector4.Zero && crest == 0f,
                label + " returns a false sample with zero visual and crest outputs");
            TileDrawInfo data = DrawData(Main.tile[100, 100], new Color(21, 43, 65, 87));
            var native = new DrawSnapshot(data);
            LightingCallback.DrawEffects(x, 100, TileID.Stone, null, ref data);
            native.Check(data, label, true);
            CheckManagerState(state, label);
        }
        Main.dedServ = Main.gameMenu = false;
        foreach (float opacity in new[] { 0f, 1f / 255f })
        {
            SetSamples(new Vector4(opacity), new Vector4(opacity), 1f, 1f);
            Assert(!Sample(100, 100, out _, out _), "invisible opacity is rejected: " + opacity);
            TileDrawInfo data = DrawData(Main.tile[100, 100], new Color(17, 29, 41, 0));
            var native = new DrawSnapshot(data);
            LightingCallback.DrawEffects(100, 100, TileID.Stone, null, ref data);
            native.Check(data, "invisible opacity " + opacity, true);
        }

        SetSamples(Vector4.One, Vector4.One, 1f, 1f);
        Color[] ambients = {
            new Color(255, 255, 255, 0), new Color(250, 254, 255, 1),
            new Color(255, 9, 255, 73), new Color(13, 255, 17, 254), new Color(0, 0, 0, 255)
        };
        foreach (Color ambient in ambients)
        {
            TileDrawInfo data = DrawData(Main.tile[100, 100], ambient);
            LightingCallback.DrawEffects(100, 100, TileID.Stone, null, ref data);
            Color light = data.tileLight;
            Assert(light.R >= ambient.R && light.G >= ambient.G && light.B >= ambient.B && light.A == ambient.A,
                "bright or mixed ambient never loses a channel or changes alpha: " + ambient + " -> " + light);
            if (ambient.R >= 250 && ambient.G >= 254 && ambient.B == 255)
                Assert(light == ambient, "ambient already above the frost target stays exactly unchanged");
            else Assert(light != ambient, "active frost still lifts available dark channels");
        }
        TileGlowManager.ClearAllGlows();
        Assert(!Sample(100, 100, out Vector4 cleared, out float clearedCrest)
            && cleared == Vector4.Zero && clearedCrest == 0f, "cleanup removes the cached draw lookup and returns zero outputs");
    }

    private static void TerrainClassificationAndNativeFields()
    {
        Reset();
        for (int i = 0; i < Shapes.Length; i++)
            PutTile(100 + i, Shapes[i].Type, Shapes[i].Slope, Shapes[i].Half);
        Tick(SampleTick);
        Update.Invoke(new TileGlowManager(), null);
        Tick(SampleTick + 6);
        Assert(Visible.Count == Shapes.Length, "all terrain and thin-object fixtures enter the real visible cache");
        var state = ManagerState();
        for (int i = 0; i < Shapes.Length; i++)
        {
            var shape = Shapes[i];
            int x = 100 + i;
            object cached = Cached(x);
            bool surface = (bool)cached.GetType().GetField("TerrainSurface").GetValue(cached);
            Assert(surface == shape.Surface && Terrain(x, 100, 0) == shape.Surface,
                shape.Name + " has the expected manager TerrainSurface classification: " + shape.Surface);
            Assert(Sample(x, 100, out Vector4 visual, out _) && visual.W > 0,
                shape.Name + " retains a native lighting sample regardless of haze eligibility");
            foreach (int sliceCount in new[] { 4, 9 })
            {
                Color ambient = new Color(11, 23, 37, 101);
                TileDrawInfo data = DrawData(Main.tile[x, 100], ambient, sliceCount);
                var native = new DrawSnapshot(data);
                LightingCallback.DrawEffects(x, 100, shape.Type, null, ref data);
                Assert(data.tileLight.R > ambient.R && data.tileLight.G > ambient.G
                    && data.tileLight.B > ambient.B && data.tileLight.A == ambient.A,
                    shape.Name + " callback brightens RGB and preserves alpha with " + sliceCount + " slice inputs");
                native.Check(data, shape.Name + ", " + sliceCount + " slices");
            }
        }
        CheckManagerState(state, "terrain and thin-object callbacks");

        Assert(!Terrain(100, 100, 1) && !Terrain(100, 100, 2) && !Terrain(100, 100, 3),
            "buried stone does not receive a surface haze classification");
        Assert(!Terrain(-1, 100, 0) && !Terrain(Main.maxTilesX, 100, 0)
            && !Terrain(100, -1, 0) && !Terrain(100, Main.maxTilesY, 0), "terrain classification rejects world boundaries");
        Tile tile = Main.tile[100, 100];
        tile.IsActuated = true;
        Assert(!Terrain(100, 100, 0), "actuated terrain is not a haze surface");
        tile.IsActuated = false;
        tile.LiquidAmount = 1;
        tile.LiquidType = Terraria.ID.LiquidID.Water;
        Assert(Terrain(100, 100, 0), "water no longer erases a chilled terrain surface");
        tile.LiquidAmount = 0;
        tile.HasTile = false;
        Assert(!Terrain(100, 100, 0), "empty terrain is not a haze surface");
        tile.HasTile = true;
        // Isolate each metadata gate so the real-object cases cannot pass only
        // because they also happen to be nonsolid or frame-important.
        Kind(TileID.Stone, true, true, false, false);
        Assert(!Terrain(100, 100, 0), "solid-top alone excludes a full-cell haze footprint");
        Kind(TileID.Stone, true, false, true, false);
        Assert(!Terrain(100, 100, 0), "frame-important alone excludes a solid object's haze footprint");
        Kind(TileID.Stone, true, false, false, true);
        Assert(!Terrain(100, 100, 0), "NotReallySolid alone excludes a full-cell haze footprint");
        Kind(TileID.Stone, false, false, false, false);
        Assert(!Terrain(100, 100, 0), "nonsolid alone excludes a full-cell haze footprint");
        Kind(TileID.Stone, true, false, false, false);
    }

    private static void RepeatedReads()
    {
        SingleTile();
        SetSamples(new Vector4(0.25f), new Vector4(0.75f), 0f, 1f);
        Tick(SampleTick + 3);
        for (int phase = 0; phase < 2; phase++)
        {
            // Once cached, even an overdue geometry check and changed live tile
            // belong to the next manager update, never to a drawing callback.
            Tile tile = Main.tile[100, 100];
            if (phase == 1) { tile.HasTile = false; Tick(SampleTick + 40); }
            var state = ManagerState();
            Color ambient = new Color(19, 41, 63, 83);
            TileDrawInfo data = DrawData(tile, ambient);
            var native = new DrawSnapshot(data);
            Color expected = default;
            bool identical = true;
            for (int i = 0; i < 128; i++)
            {
                // Each native draw starts from scene lighting; a tinted output
                // is not fed back as the next call's original ambient value.
                data.tileLight = ambient;
                LightingCallback.DrawEffects(100, 100, TileID.Stone, null, ref data);
                if (i == 0) expected = data.tileLight;
                identical &= data.tileLight == expected;
            }
            Assert(identical && expected.R > ambient.R && expected.G > ambient.G && expected.B > ambient.B
                && expected.A == ambient.A, "128 repeated callbacks use the same cached light, phase=" + phase);
            native.Check(data, "repeated callbacks phase " + phase);
            CheckManagerState(state, "128 repeated callbacks phase " + phase);
        }
    }

    public static void Run()
    {
        passed = 0;
        bool oldServer = Main.dedServ, oldMenu = Main.gameMenu;
        int oldMode = Main.netMode, oldWidth = Main.screenWidth, oldHeight = Main.screenHeight;
        Vector2 oldPosition = Main.screenPosition;
        var oldView = Main.GameViewMatrix;
        object oldTick = Clock.GetValue(null);
        var kinds = new Dictionary<ushort, bool[]>();
        foreach (ushort type in FixtureTypes)
            kinds.Add(type, new[] { Main.tileSolid[type], Main.tileSolidTop[type],
                Main.tileFrameImportant[type], TileID.Sets.NotReallySolid[type] });
        try
        {
            CachedInterpolation();
            InactiveAndBrightAmbient();
            TerrainClassificationAndNativeFields();
            RepeatedReads();
            Console.WriteLine($"Completed {passed} native tile-light callback/cache checks (no GPU rendering).");
        }
        finally
        {
            TileGlowManager.ClearAllGlows();
            foreach (var kind in kinds) Kind(kind.Key, kind.Value[0], kind.Value[1], kind.Value[2], kind.Value[3]);
            Main.dedServ = oldServer;
            Main.gameMenu = oldMenu;
            Main.netMode = oldMode;
            Main.screenWidth = oldWidth;
            Main.screenHeight = oldHeight;
            Main.screenPosition = oldPosition;
            Main.GameViewMatrix = oldView;
            Clock.SetValue(null, oldTick);
        }
    }
}
