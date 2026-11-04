using System;
using System.Collections;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using SariaMod.TileGlow;
using Terraria;
using Terraria.Graphics;
using Terraria.ID;
using MonoMod.RuntimeDetour.HookGen;
using System.Linq.Expressions;
using SariaMod.Performance;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private static void TileVisualRules()
    {
        Type type = typeof(PsychicFieldTileVisuals);
        var update = (Action)type.GetMethod("UpdateSamples", All).CreateDelegate(typeof(Action));
        var strength = (Func<int, int, float>)type.GetMethod("StrengthAt", All).CreateDelegate(typeof(Func<int, int, float>));
        var clear = (Action)type.GetMethod("Clear", All).CreateDelegate(typeof(Action));
        var tilemap = GameMain.tile; var view = GameMain.GameViewMatrix;
        int width = GameMain.maxTilesX, height = GameMain.maxTilesY;
        bool dedicated = GameMain.dedServ;
        try
        {
            Reset(); GameMain.dedServ = GameMain.gameMenu = false;
            GameMain.maxTilesX = GameMain.maxTilesY = 512;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)512, (ushort)512 }, null);
            GameMain.GameViewMatrix = new SpriteViewMatrix(null);
            GameMain.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 1920, 1080));
            GameMain.screenWidth = 1920; GameMain.screenHeight = 1080;
            GameMain.screenPosition = new Vector2(3000, 2600);
            GameMain.tileSolid[TileID.Stone] = true;
            GameMain.tileSolidTop[TileID.Stone] = GameMain.tileFrameImportant[TileID.Stone] = false;
            for (int x = 100; x < 450; x++)
            for (int y = 200; y < 400; y++)
            { Tile tile = GameMain.tile[x, y]; tile.HasTile = true; tile.TileType = TileID.Stone; }
            int frostBefore = TileGlowManager.GetGlowingTileCount();
            var heat = (IDictionary)typeof(TileHeatManager).GetField("heatedTiles", All).GetValue(null);
            int heatBefore = heat?.Count ?? 0;
            var field = NewField(0, new Vector2(4008, 3000));
            for (int i = 0; i < 24; i++) { Step(); update(); }
            Check(Math.Abs(strength(250, 200) - 1) < .001f, "pink admits frost surface tiles");
            var lighting = new Terraria.DataStructures.TileDrawInfo { tileLight = new Color(20, 30, 40, 150) };
            new IceTileLighting().DrawEffects(250, 200, TileID.Stone, null, ref lighting);
            Check(lighting.tileLight.R > 20 && lighting.tileLight.B > 40 && lighting.tileLight.A == 150,
                "pink native lighting remains present with no retained heat or frost");
            Check(Math.Abs(strength(250, 201) - .55f) < .001f && Math.Abs(strength(250, 202) - .18f) < .001f,
                "pink follows the existing frost depth falloff");
            Check(strength(250, 203) == 0 && strength(310, 200) == 0, "pink excludes deep and outside tiles");
            Type settingsType = Authority.Assembly.GetType("SariaMod.Netcode.PsychicFieldTestSettings", true);
            object Settings(byte tileEffects) => Activator.CreateInstance(settingsType, All, null,
                new object[] { (byte)0, (ushort)1, (byte)0, 1UL, tileEffects }, null);
            Call(typeof(PsychicFieldProjectile), field, "InstallTest", Settings(1));
            Step(); update();
            Check(strength(250, 200) == 0, "a test barrier with its psychic tiles off tints nothing");
            Call(typeof(PsychicFieldProjectile), field, "InstallTest", Settings(5));
            for (int i = 0; i < 24; i++) { Step(); update(); }
            Check(Math.Abs(strength(250, 200) - 1) < .001f, "turning the psychic tiles back on restores the tint");
            Call(typeof(PsychicFieldProjectile), field, "InstallTest", Activator.CreateInstance(settingsType));
            PsychicSpriteRules(update, field, Settings);
            Check(TileGlowManager.GetGlowingTileCount() == frostBefore && (heat?.Count ?? 0) == heatBefore,
                "pink sampling never creates or changes thermal tiles");
            Tile probe = GameMain.tile[250, 200]; probe.IsActuated = true;
            Check(strength(250, 200) == 0, "actuated tile stops tinting immediately");
            probe.IsActuated = false;
            AuthorityCall("MoveField", field.Projectile, new Vector2(7000, 1000));
            Check(strength(250, 200) == 0, "moving field removes stale pink before the next sample");
            Reset(); clear();
            Vector2 center = new(4008, 3208);
            for (int i = 0; i < 6; i++) NewField(i % 3, center + (i * MathHelper.TwoPi / 6).ToRotationVector2() * 1000);
            GameMain.tile[250, 199].ClearEverything();
            for (int i = 0; i < 24; i++) { Step(); update(); }
            Check((bool)Call(typeof(PsychicFieldSystem), null, "ContainsActiveCoverage", center), "hexagon fixture has a qualifying central gap");
            Check(strength(250, 200) > .9f, "pink includes filled gaps beyond individual circle bounding boxes");
            Reset(); clear();
            for (int i = 0; i < 12; i++) NewField(i / 3 % 3, new Vector2(2500 + i % 3 * 900, 2500 + i / 3 * 900));
            GameMain.GameViewMatrix.Zoom = new Vector2(.3f);
            for (int i = 0; i < 120; i++) { Step(); update(); }
            bool probeDepth = Environment.GetEnvironmentVariable("SARIA_TILE_PROBE") == "1";
            long depthTicks = 0, depthCalls = 0, eligibilityTicks = 0, eligibilityCalls = 0, coverageTicks = 0, coverageCalls = 0;
            var depthMethod = typeof(TileGlowManager).GetMethod("GetBuriedDepth", All);
            var eligibilityMethod = typeof(TileGlowManager).GetMethod("EligibleTile", All);
            var coverageMethod = typeof(PsychicFieldSystem).GetMethod("ContainsActiveCoverage", All);
            Func<Func<int, int, int>, int, int, int> depthProbe = (orig, x, y) =>
            { long started = Stopwatch.GetTimestamp(); int result = orig(x, y); depthTicks += Stopwatch.GetTimestamp() - started; depthCalls++; return result; };
            Func<Func<int, int, bool>, int, int, bool> eligibilityProbe = (orig, x, y) =>
            { long started = Stopwatch.GetTimestamp(); bool result = orig(x, y); eligibilityTicks += Stopwatch.GetTimestamp() - started; eligibilityCalls++; return result; };
            Func<Func<Vector2, bool>, Vector2, bool> coverageProbe = (orig, position) =>
            { long started = Stopwatch.GetTimestamp(); bool result = orig(position); coverageTicks += Stopwatch.GetTimestamp() - started; coverageCalls++; return result; };
            if (probeDepth)
            { HookEndpointManager.Add(depthMethod, depthProbe); HookEndpointManager.Add(eligibilityMethod, eligibilityProbe); HookEndpointManager.Add(coverageMethod, coverageProbe); }
            long bytes = 0, elapsed = 0;
            try
            {
            for (int i = 0; i < 300; i++)
            {
                Step(); long before = GC.GetAllocatedBytesForCurrentThread(), started = Stopwatch.GetTimestamp();
                update(); elapsed += Stopwatch.GetTimestamp() - started; bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            }
            finally
            {
                if (probeDepth)
                { HookEndpointManager.Remove(depthMethod, depthProbe); HookEndpointManager.Remove(eligibilityMethod, eligibilityProbe); HookEndpointManager.Remove(coverageMethod, coverageProbe); }
            }
            if (probeDepth)
            {
                Console.WriteLine($"Tile probe per update: depth calls={depthCalls / 300d:F1}, ms={depthTicks * 1000d / Stopwatch.Frequency / 300:F4}; eligibility calls={eligibilityCalls / 300d:F1}, ms={eligibilityTicks * 1000d / Stopwatch.Frequency / 300:F4}; gap coverage calls={coverageCalls / 300d:F1}, ms={coverageTicks * 1000d / Stopwatch.Frequency / 300:F4}");
                Array phaseMaps = (Array)type.GetField("samples", All).GetValue(null);
                foreach (IDictionary map in phaseMaps) Console.WriteLine($"Tile cache: {map.Count} entries, comparer={map.GetType().GetProperty("Comparer").GetValue(map).GetType().Name}");
                foreach (IList list in (Array)type.GetField("drawing", All).GetValue(null)) Console.WriteLine($"Tile paint list: {list.Count}");
            }
            Check(bytes == 0, "twelve-field tile sampling has no warm allocations");
            Console.WriteLine($"Twelve-field tile sampling zoom0.3: {elapsed * 1000d / Stopwatch.Frequency / 300:F4}ms/update, allocation={bytes}");
            DenseStrengthRules(type);
            clear(); Check(strength(250, 200) == 0, "world reset clears pink and thermal visual attenuation");
            ThermalIdleRules();
        }
        finally
        {
            clear(); Reset(); GameMain.tile = tilemap; GameMain.GameViewMatrix = view;
            GameMain.maxTilesX = width; GameMain.maxTilesY = height; GameMain.dedServ = dedicated;
        }
    }

    // With DEBUG on the psychic tiles coat what fire and ice coat: everything
    // that is not terrain surface, the native special draws, and the walls.
    private static void PsychicSpriteRules(Action update, PsychicFieldProjectile field, Func<byte, object> settings)
    {
        Type type = typeof(PsychicFieldTileVisuals), renderer = typeof(IceObjectSpriteRenderer);
        Type mode = type.Assembly.GetType("SariaMod.Diagnostics.PsychicPelletFastMode", true);
        bool saved = (bool)mode.GetProperty("Enabled", All).GetValue(null);
        void Debug(bool on) { if ((bool)mode.GetProperty("Enabled", All).GetValue(null) != on) mode.GetMethod("Toggle", All).Invoke(null, null); }
        float Object(int x, int y) => (float)Call(type, null, "ObjectOpacityAt", x, y);
        float Wall(int x, int y) => (float)Call(type, null, "WallOpacityAt", x, y);
        void PrepareWalls() => Call(type, null, "PrepareWallCoverage");
        var contextField = renderer.GetField("context", All);
        Type contextType = contextField.FieldType;
        float At(int x, int y) { Call(renderer, null, "ForgetReusedTile"); return Get<float>(Call(renderer, null, "At", null, x, y), "PsychicOpacity"); }
        void PlaceTile(int x, int y, ushort tileType) { Tile tile = GameMain.tile[x, y]; tile.ClearEverything(); tile.HasTile = true; tile.TileType = tileType; }
        void WallCell(int x, int y) { Tile tile = GameMain.tile[x, y]; tile.WallType = WallID.Stone; }
        bool platformSolid = GameMain.tileSolid[TileID.Platforms], platformTop = GameMain.tileSolidTop[TileID.Platforms],
            platformFrame = GameMain.tileFrameImportant[TileID.Platforms];
        try
        {
            Debug(true);
            GameMain.tileSolid[TileID.Platforms] = GameMain.tileSolidTop[TileID.Platforms] = GameMain.tileFrameImportant[TileID.Platforms] = true;
            PlaceTile(250, 195, TileID.Torches); PlaceTile(251, 195, TileID.Platforms); PlaceTile(252, 195, TileID.Trees);
            for (int i = 0; i < 24; i++) { Step(); update(); }
            const float objectStrength = .76f, wallStrength = .58f;
            Check(Math.Abs(Object(250, 195) - objectStrength) < .001f, "a psychic barrier coats an object tile at heat's object strength");
            Check(Math.Abs(Object(251, 195) - objectStrength) < .001f, "a psychic barrier coats platforms");
            Check(Math.Abs(Object(252, 195) - objectStrength) < .001f, "a psychic barrier coats tree tiles");
            Check(Object(250, 200) == 0f, "terrain surface keeps its own material and gets no second coat");
            Check(Object(250, 190) == 0f, "air gets no coat");
            PlaceTile(330, 195, TileID.Torches);
            for (int i = 0; i < 12; i++) { Step(); update(); }
            Check(Object(330, 195) == 0f, "an object outside the barrier gets no coat");
            Check(Math.Abs(At(250, 195) - objectStrength) < .001f && At(250, 200) == 0f,
                "the native tile draw carries the psychic coat for objects only");
            object query = Activator.CreateInstance(contextType);
            contextType.GetField("QueryCoordinates", All).SetValue(query, true);
            object savedContext = contextField.GetValue(null);
            contextField.SetValue(null, query);
            Call(renderer, null, "Query", 252, 195);
            Check(Math.Abs(Get<float>(contextField.GetValue(null), "PsychicOpacity") - objectStrength) < .001f,
                "native special draws such as trees, grass and vines carry the psychic coat");
            Call(renderer, null, "Query", 250, 190);
            Check(Get<float>(contextField.GetValue(null), "PsychicOpacity") == 0f, "the next special draw outside the coat clears it");
            contextField.SetValue(null, savedContext);
            WallCell(255, 190); WallCell(250, 205); WallCell(310, 190);
            PrepareWalls();
            Check(Math.Abs(Wall(255, 190) - wallStrength) < .001f, "a wall behind nothing is coated at heat's wall strength");
            Check(Wall(250, 205) == 0f, "a wall hidden behind solid terrain is not coated");
            Check(Wall(310, 190) == 0f, "a wall outside the barrier is not coated");
            Check(Wall(256, 190) == 0f, "a cell without a wall is not coated");
            Check(Math.Abs(Get<float>(Call(renderer, null, "WallAt", null, 255, 190), "PsychicOpacity") - wallStrength) < .001f,
                "the native wall draw carries the psychic coat");
            Call(typeof(PsychicFieldProjectile), field, "InstallTest", settings(1));
            for (int i = 0; i < 12; i++) { Step(); update(); }
            PrepareWalls();
            Check(Object(250, 195) == 0f && Wall(255, 190) == 0f, "with the psychic box off a barrier coats no objects or walls");
            Call(typeof(PsychicFieldProjectile), field, "InstallTest", settings(4));
            for (int i = 0; i < 24; i++) { Step(); update(); }
            PrepareWalls();
            Check(Math.Abs(Object(250, 195) - objectStrength) < .001f && Math.Abs(Wall(255, 190) - wallStrength) < .001f,
                "turning the psychic box back on restores both coats");
            Debug(false);
            Check(At(250, 195) == 0f, "with DEBUG off the native tile draw has no psychic coat");
            contextField.SetValue(null, query);
            Call(renderer, null, "Query", 252, 195);
            Check(Get<float>(contextField.GetValue(null), "PsychicOpacity") == 0f, "with DEBUG off special draws have no psychic coat");
            contextField.SetValue(null, savedContext);
            PrepareWalls();
            Check(Get<float>(Call(renderer, null, "WallAt", null, 255, 190), "PsychicOpacity") == 0f, "with DEBUG off walls have no psychic coat");
            Debug(true);
        }
        finally
        {
            Debug(saved);
            GameMain.tileSolid[TileID.Platforms] = platformSolid; GameMain.tileSolidTop[TileID.Platforms] = platformTop;
            GameMain.tileFrameImportant[TileID.Platforms] = platformFrame;
            foreach (var (x, y) in new[] { (250, 195), (251, 195), (252, 195), (330, 195), (255, 190), (310, 190) }) GameMain.tile[x, y].ClearEverything();
            Tile restored = GameMain.tile[250, 205]; restored.WallType = 0;
            Call(typeof(PsychicFieldProjectile), field, "InstallTest",
                Activator.CreateInstance(Authority.Assembly.GetType("SariaMod.Netcode.PsychicFieldTestSettings", true)));
            Call(type, null, "PrepareWallCoverage");
        }
    }

    // DEBUG prepares the tile material from a dense strength array; every
    // cell's coverage grid must equal the dictionary path's, bit for bit.
    private static void DenseStrengthRules(Type type)
    {
        Type mode = type.Assembly.GetType("SariaMod.Diagnostics.PsychicPelletFastMode", true);
        bool saved = (bool)mode.GetProperty("Enabled", All).GetValue(null);
        var prepare = type.GetMethod("PrepareMaterial", All);
        var cells = (IList)type.GetField("materialCells", All).GetValue(null);
        var legacyGrid = type.GetMethod("MaterialGrid", All);
        var denseGrid = type.GetMethod("MaterialGridFromStrengths", All);
        var fill = type.GetMethod("FillStrengthGrid", All);
        try
        {
            if (!saved) mode.GetMethod("Toggle", All).Invoke(null, null);
            double Time(bool dense)
            {
                if ((bool)mode.GetProperty("Enabled", All).GetValue(null) != dense) mode.GetMethod("Toggle", All).Invoke(null, null);
                prepare.Invoke(null, new object[] { 16 });
                long started = Stopwatch.GetTimestamp();
                for (int i = 0; i < 20; i++) prepare.Invoke(null, new object[] { 16 });
                return (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency / 20;
            }
            double denseMs = Time(true);
            int count = cells.Count;
            Check(count > 500, $"dense preparation keeps the twelve-field cells ({count})");
            var denseCoverage = new object[count];
            for (int i = 0; i < count; i++) denseCoverage[i] = Get<object>(cells[i], "Coverage");
            double legacyMs = Time(false);
            Check(cells.Count == count, "both preparations keep the same cells");
            bool same = true;
            for (int i = 0; i < count && same; i++)
            {
                object legacy = Get<object>(cells[i], "Coverage"), dense = denseCoverage[i];
                same = Get<float>(legacy, "Center").Equals(Get<float>(dense, "Center"))
                    && Get<Vector4>(legacy, "Edges").Equals(Get<Vector4>(dense, "Edges"))
                    && Get<Vector4>(legacy, "Corners").Equals(Get<Vector4>(dense, "Corners"));
            }
            Check(same, "the dense strength array gives every cell the same coverage grid as the dictionary path");
            Console.WriteLine($"Psychic tile preparation, twelve fields zoom0.3: dictionary={legacyMs:F3}ms, dense={denseMs:F3}ms per prepare, cells={count}");
        }
        finally
        {
            if ((bool)mode.GetProperty("Enabled", All).GetValue(null) != saved) mode.GetMethod("Toggle", All).Invoke(null, null);
            cells.Clear();
        }
    }

    private delegate bool ThermalLookup(int x, int y, out float opacity);
    private static void ThermalIdleRules()
    {
        Type glow = typeof(TileGlowManager), heat = typeof(TileHeatManager), renderer = typeof(IceObjectSpriteRenderer);
        var previous = (IDictionary)heat.GetField("heatArtworkPrevious", All).GetValue(null);
        var current = (IDictionary)heat.GetField("heatArtworkCurrent", All).GetValue(null);
        Check(previous.Count == 0 && current.Count == 0, "idle coating fixture has no retained heat artwork");
        previous.Add((10, 10), 1f);
        Check((bool)heat.GetProperty("HasRetainedArtwork", All).GetValue(null), "previous-only heat artwork keeps fading coatings eligible");
        previous.Clear();
        var contextField = renderer.GetField("context", All); object saved = contextField.GetValue(null);
        object context = Activator.CreateInstance(contextField.FieldType);
        contextField.FieldType.GetField("QueryCoordinates", All).SetValue(context, true);
        contextField.FieldType.GetField("Opacity", All).SetValue(context, 1f);
        contextField.FieldType.GetField("HeatOpacity", All).SetValue(context, 1f);
        contextField.SetValue(null, context);
        try
        {
            Call(renderer, null, "Query", 250, 200);
            context = contextField.GetValue(null);
            Check((float)contextField.FieldType.GetField("Opacity", All).GetValue(context) == 0f
                && (float)contextField.FieldType.GetField("HeatOpacity", All).GetValue(context) == 0f,
                "empty retained maps clear a formerly coated nested query context");
        }
        finally { contextField.SetValue(null, saved); }
        var frostLookup = (ThermalLookup)glow.GetMethod("TryGetObjectFrost", All).CreateDelegate(typeof(ThermalLookup));
        var heatLookup = (ThermalLookup)heat.GetMethod("TryGetObjectHeat", All).CreateDelegate(typeof(ThermalLookup));
        Action fast = Expression.Lambda<Action>(Expression.Block(
            Expression.Call(renderer.GetMethod("At", All), Expression.Constant(null, typeof(SpriteBatch)), Expression.Constant(250), Expression.Constant(200)),
            Expression.Empty())).Compile();
        Action baseline = () => { using var timing = PerformanceProfiler.Measure(PerformanceCategory.ThermalSpriteCoating); frostLookup(250, 200, out _); heatLookup(250, 200, out _); };
        var initialized = typeof(PerformanceProfiler).GetField("_initialized", All); object wasInitialized = initialized.GetValue(null);
        initialized.SetValue(null, true);
        try
        {
            for (int i = 0; i < 10000; i++) { fast(); baseline(); }
            double Measure(Action action)
            {
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < 250000; i++) action();
                return (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            }
            Console.WriteLine($"Empty coating callbacks,250000calls, profiler enabled: previous lookup path={Measure(baseline):F3}ms, fast path={Measure(fast):F3}ms (component only)");
        }
        finally { initialized.SetValue(null, wasInitialized); }
    }
}
