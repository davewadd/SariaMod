using System;
using System.Collections;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using SariaMod.TileGlow;
using Terraria;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;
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
            DensePreparationRules(type);
            clear(); Check(strength(250, 200) == 0, "world reset clears pink and thermal visual attenuation");
            ThermalIdleRules();
            TileAreaRules(update, strength);
        }
        finally
        {
            clear(); Reset(); GameMain.tile = tilemap; GameMain.GameViewMatrix = view;
            GameMain.maxTilesX = width; GameMain.maxTilesY = height; GameMain.dedServ = dedicated;
        }
    }

    // The Testing Staff's "Tile effect area": no projectile, each use of the staff
    // turns it on or off, and it applies the ticked effects past the screen.
    private static void TileAreaRules(Action update, Func<int, int, float> strength)
    {
        Type area = typeof(TestingStaffTileArea);
        var effects = area.GetField("TileEffects", All);
        byte savedEffects = (byte)effects.GetValue(null);
        bool IsOn() => (bool)area.GetProperty("IsOn", All).GetValue(null);
        void Tick() { Step(); Call(area, null, "Update"); }
        var heatField = typeof(TileHeatManager).GetField("heatedTiles", All);
        object savedHeat = heatField.GetValue(null);
        var heat = (IDictionary)Activator.CreateInstance(heatField.FieldType);
        heatField.SetValue(null, heat);
        var frost = (IDictionary)typeof(TileGlowManager).GetField("glowingTiles", All).GetValue(null);
        var walls = (IDictionary)typeof(TileGlowManager).GetField("wallGlows", All).GetValue(null);
        Player player = GameMain.player[0];
        Vector2 savedCenter = player.Center, savedZoom = GameMain.GameViewMatrix.Zoom;
        Item held = player.HeldItem; int savedType = held.type;
        var staff = new TestingStaff();
        void Use()
        {
            // The floating on and off text needs loaded fonts, except on a server.
            GameMain.netMode = NetmodeID.Server;
            staff.Shoot(player, null, Vector2.Zero, Vector2.Zero, 0, 100, 0f);
            GameMain.netMode = NetmodeID.SinglePlayer;
        }
        void Clear() { heat.Clear(); frost.Clear(); walls.Clear(); }
        try
        {
            Reset(); GameMain.GameViewMatrix.Zoom = Vector2.One;
            player.Center = new Vector2(4008, 3100);
            // Area: 960 + 320 by 540 + 320 pixels out from the player, so tiles 170 to 330 by 140 to 247.
            const int Left = 170, Right = 330, Top = 140, Bottom = 247, StoneRows = Bottom - 200 + 1, Columns = Right - Left + 1;
            held.type = 990;
            typeof(ModItem).GetProperty("Entity", All).SetValue(staff, held); typeof(Item).GetProperty("ModItem", All).SetValue(held, staff); Register(staff);
            int index = (int)typeof(TestingStaffUISystem).GetField("TileAreaIndex", All).GetValue(null);
            Check(TestingStaffUISystem.GetProjectileName(index) == "Tile effect area", "the staff lists the tile effect area");
            Check((int)Call(typeof(TestingStaffUISystem), null, "GetMenuProjectileIndex", TestingStaffUISystem.ProjectileOptionCount - 1) == index,
                "the tile effect area is the last menu row, leaving saved selections alone");
            staff.SelectedProjectileIndex = index;
            held.autoReuse = true; staff.CanUseItem(player);
            Check(!held.autoReuse, "holding the button down cannot flip the area back and forth");

            // The panel: its own checkboxes, not the barriers'.
            Rectangle main = new(100, 100, 300, 300);
            Rectangle bounds = (Rectangle)Call(typeof(TestingStaffUIPanel), null, "GetFieldOptionsBounds", main);
            Check(bounds.Height == 95, "selecting the area shows its panel");
            var barrierField = area.Assembly.GetType("SariaMod.Items.Strange.TestingStaffFieldOptions", true).GetField("TileEffects", All);
            byte barrierEffects = (byte)barrierField.GetValue(null);
            effects.SetValue(null, (byte)4);
            Call(typeof(TestingStaffUIPanel), null, "HandleTileAreaOptions", bounds, new Point(bounds.X + 12, bounds.Y + 30));
            Check((byte)effects.GetValue(null) == 5 && (byte)barrierField.GetValue(null) == barrierEffects,
                "a checkbox changes the area's effects and leaves the barriers' alone");

            // Fire only.
            int projectiles() => GameMain.projectile.Count(p => p.active);
            effects.SetValue(null, (byte)1); Clear();
            int before = projectiles();
            Check(!IsOn(), "the area starts off");
            Use();
            Check(IsOn() && projectiles() == before, "using the staff turns the area on without spawning a projectile");
            int mostInOneTick = 0, stamped = 0;
            for (int i = 0; i < 15; i++) { Tick(); mostInOneTick = Math.Max(mostInOneTick, heat.Count - stamped); stamped = heat.Count; }
            Console.WriteLine($"Tile effect area, fire: {heat.Count} tiles heated in 15 ticks, at most {mostInOneTick} in one tick");
            Check(heat.Count == StoneRows * Columns, $"fire reaches every terrain tile in the area in fifteen ticks ({heat.Count} of {StoneRows * Columns})");
            Check(heat.Contains((Left, 200)) && heat.Contains((Right, Bottom)) && !heat.Contains((Left - 1, 200)) && !heat.Contains((Right + 1, 200)) && !heat.Contains((250, Bottom + 1)),
                "fire stops at the edges of the area");
            Check(mostInOneTick <= StoneRows * Columns / 5, "the refresh is spread over the fifteen ticks, not one frame");
            TileHeatData hot = (TileHeatData)heat[(250, 200)];
            Check(hot.Owner == 0 && hot.Damage == TestingStaffUISystem.SelectedDamage && hot.Duration == TileHeatManager.DefaultHeatDuration,
                "fire uses the player, the staff's damage and the normal heat duration");
            Check(frost.Count == 0 && walls.Count == 0, "the fire box alone adds no frost");
            int startTick = hot.StartTick;
            for (int i = 0; i < 15; i++) Tick();
            Check(((TileHeatData)heat[(250, 200)]).StartTick > startTick, "tiles keep being refreshed while it is on");
            Step(); update();
            Check(strength(250, 200) == 0, "the fire box alone adds no psychic tint");
            Use();
            Check(!IsOn(), "using the staff again turns it off");
            startTick = ((TileHeatData)heat[(250, 200)]).StartTick;
            for (int i = 0; i < 15; i++) Tick();
            Check(((TileHeatData)heat[(250, 200)]).StartTick == startTick && heat.Count == StoneRows * Columns, "turned off, it stops refreshing and fire fades normally");

            // Ice only, with a wall further out than one frost application can reach.
            Clear(); effects.SetValue(null, (byte)2);
            Tile farWall = GameMain.tile[175, 190]; farWall.WallType = WallID.Stone;
            Use();
            for (int i = 0; i < 15; i++) Tick();
            Console.WriteLine($"Tile effect area, ice: {frost.Count} tiles and {walls.Count} walls frosted");
            Check(frost.Contains((250, 200)) && frost.Contains((Left, 200)) && frost.Contains((Right, 200)) && !frost.Contains((Left - 1, 200)),
                "frost covers the surface across the whole area and stops at its edges");
            Check(!frost.Contains((250, 240)), "frost still skips buried tiles");
            Check(walls.Contains((175, 190)), "frost reaches walls past its usual radius");
            TileGlowData cold = (TileGlowData)frost[(250, 200)];
            Check(cold.MaxRadius == 1024f && Math.Abs(cold.NormalizedDistance - 108f / MathF.Sqrt(1280f * 1280f + 860f * 860f)) < .001f,
                "frost keeps a radius join snapshots accept and the tile's share of the area");
            Check(heat.Count == 0, "the ice box alone adds no heat");
            Use();
            Clear();

            // Psychic only, tinting past a barrier's radius.
            effects.SetValue(null, (byte)4);
            Tile torch = GameMain.tile[300, 195]; torch.HasTile = true; torch.TileType = TileID.Torches;
            Use();
            Tick(); update();
            for (int i = 0; i < 24; i++) { Tick(); update(); }
            Check(Math.Abs(strength(250, 200) - 1) < .001f && Math.Abs(strength(300, 200) - 1) < .001f && Math.Abs(strength(195, 200) - 1) < .001f,
                "psychic tints across the view with no barrier placed");
            Check(heat.Count == 0 && frost.Count == 0, "the psychic box alone adds no heat or frost");
            Check((float)Call(typeof(PsychicFieldTileVisuals), null, "ObjectOpacityAt", 300, 195) > 0f, "psychic coats objects in the area");
            Tile nearWall = GameMain.tile[200, 190]; nearWall.WallType = WallID.Stone;
            Call(typeof(PsychicFieldTileVisuals), null, "PrepareWallCoverage");
            Check((float)Call(typeof(PsychicFieldTileVisuals), null, "WallOpacityAt", 200, 190) > 0f, "psychic coats walls in the area");
            Check((float)Call(typeof(PsychicFieldTileVisuals), null, "WallOpacityAt", 169, 190) == 0f, "psychic stops at the edge of the area");
            player.dead = true; Tick();
            Check(strength(250, 200) == 0, "the tint stops while the player is dead");
            player.dead = false; Tick();
            Check(strength(250, 200) > 0f, "the tint comes back on respawn");
            Use();
            Check(strength(250, 200) == 0, "turning it off removes the psychic tint at once");
            Step(); update();
            Check(!(bool)typeof(PsychicFieldTileVisuals).GetProperty("HasRetainedVisuals", All).GetValue(null), "with no barrier and the area off the psychic tiles fully stop");

            // Worst case for one tick, both thermal effects over solid ground.
            effects.SetValue(null, (byte)3);
            player.Center = new Vector2(4008, 4800); Clear();
            Use();
            for (int i = 0; i < 30; i++) Tick();
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < 150; i++) Tick();
            Console.WriteLine($"Tile effect area over solid ground, fire and ice: {(Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency / 150:F3}ms per tick to refresh one band");
            Use();
            Call(area, null, "Reset");
            Check(!IsOn(), "a world change turns it off");
        }
        finally
        {
            Clear();
            Call(area, null, "Reset");
            effects.SetValue(null, savedEffects); heatField.SetValue(null, savedHeat);
            player.Center = savedCenter; GameMain.GameViewMatrix.Zoom = savedZoom;
            typeof(Item).GetProperty("ModItem", All).SetValue(held, null); held.type = savedType;
            GameMain.dedServ = false; player.dead = false;
            foreach (var (x, y) in new[] { (175, 190), (200, 190), (300, 195) }) GameMain.tile[x, y].ClearEverything();
        }
    }

    // The psychic tiles coat what fire and ice coat: everything that is not
    // terrain surface, the native special draws, and the walls.
    private static void PsychicSpriteRules(Action update, PsychicFieldProjectile field, Func<byte, object> settings)
    {
        Type type = typeof(PsychicFieldTileVisuals), renderer = typeof(IceObjectSpriteRenderer);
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
        }
        finally
        {
            GameMain.tileSolid[TileID.Platforms] = platformSolid; GameMain.tileSolidTop[TileID.Platforms] = platformTop;
            GameMain.tileFrameImportant[TileID.Platforms] = platformFrame;
            foreach (var (x, y) in new[] { (250, 195), (251, 195), (252, 195), (330, 195), (255, 190), (310, 190) }) GameMain.tile[x, y].ClearEverything();
            Tile restored = GameMain.tile[250, 205]; restored.WallType = 0;
            Call(typeof(PsychicFieldProjectile), field, "InstallTest",
                Activator.CreateInstance(Authority.Assembly.GetType("SariaMod.Netcode.PsychicFieldTestSettings", true)));
            Call(type, null, "PrepareWallCoverage");
        }
    }

    // The tile material is prepared from a dense strength array filled once per
    // prepare. Every cell's coverage grid must equal what the nine dictionary
    // lookups give, bit for bit (the path the array replaced on 2026-11-04).
    private static void DensePreparationRules(Type type)
    {
        var prepare = type.GetMethod("PrepareMaterial", All);
        var cells = (IList)type.GetField("materialCells", All).GetValue(null);
        var strength = (Func<int, int, float>)type.GetMethod("StrengthAt", All).CreateDelegate(typeof(Func<int, int, float>));
        try
        {
            prepare.Invoke(null, new object[] { 16 });
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < 20; i++) prepare.Invoke(null, new object[] { 16 });
            double denseMs = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency / 20;
            int count = cells.Count;
            Check(count > 500, $"dense preparation keeps the twelve-field cells ({count})");
            bool same = true;
            for (int i = 0; i < count && same; i++)
            {
                int x = Get<int>(cells[i], "X"), y = Get<int>(cells[i], "Y");
                object dense = Get<object>(cells[i], "Coverage");
                float c = strength(x, y), l = strength(x - 1, y), r = strength(x + 1, y), t = strength(x, y - 1), b = strength(x, y + 1);
                same = Get<float>(dense, "Center").Equals(c * .8f)
                    && Get<Vector4>(dense, "Edges").Equals(new Vector4(c + l, c + r, c + t, c + b) * .4f)
                    && Get<Vector4>(dense, "Corners").Equals(new Vector4(c + l + t + strength(x - 1, y - 1),
                        c + r + t + strength(x + 1, y - 1), c + l + b + strength(x - 1, y + 1), c + r + b + strength(x + 1, y + 1)) * .2f);
            }
            Check(same, "the dense strength array gives every cell the same coverage grid as nine dictionary lookups");
            Console.WriteLine($"Psychic tile preparation, twelve fields zoom0.3: {denseMs:F3}ms per prepare, cells={count}");
            ThermalTakeoverRules(type, prepare, cells, strength);
        }
        finally { cells.Clear(); }
    }

    // DEBUG (PsychicFieldTileVisuals.ThermalTakeover): where fire shows, the psychic
    // surface steps aside and the fire turns slightly pink instead. The dense
    // strength copy the tile redraw reads gives StrengthAt's values.
    private static void ThermalTakeoverRules(Type type, MethodInfo prepare, IList cells, Func<int, int, float> strength)
    {
        Type mode = type.Assembly.GetType("SariaMod.Diagnostics.PsychicPelletFastMode", true);
        bool saved = (bool)mode.GetProperty("Enabled", All).GetValue(null);
        if (!saved) mode.GetMethod("Toggle", All).Invoke(null, null);
        Type heat = typeof(TileHeatManager);
        FieldInfo shownArea = heat.GetField("heatShownArea", All), shownCells = heat.GetField("heatShownCells", All);
        object oldArea = shownArea.GetValue(null), oldCells = shownCells.GetValue(null);
        try
        {
            prepare.Invoke(null, new object[] { 16 });
            var fast = (Func<int, int, float>)type.GetMethod("FastStrengthAt", All).CreateDelegate(typeof(Func<int, int, float>));
            bool same = true;
            int hotX = 0, hotY = 0;
            foreach (object cell in cells)
            {
                int x = Get<int>(cell, "X"), y = Get<int>(cell, "Y");
                same &= fast(x, y) == strength(x, y);
                if (strength(x, y) > .5f) { hotX = x; hotY = y; }
            }
            Check(same && hotX != 0, "the tile redraw's dense psychic strengths equal StrengthAt");
            // Fire on one strong psychic tile.
            Array walk = Array.CreateInstance(shownCells.FieldType.GetElementType(), 1);
            object hot = walk.GetValue(0);
            hot.GetType().GetField("Strength", All).SetValue(hot, 1f);
            walk.SetValue(hot, 0);
            shownCells.SetValue(null, walk); shownArea.SetValue(null, new Rectangle(hotX, hotY, 1, 1));
            prepare.Invoke(null, new object[] { 16 });
            bool skipped = true, neighbor = false;
            foreach (object cell in cells)
            {
                int x = Get<int>(cell, "X"), y = Get<int>(cell, "Y");
                skipped &= x != hotX || y != hotY;
                neighbor |= Math.Abs(x - hotX) + Math.Abs(y - hotY) == 1;
            }
            float pink = (float)type.GetMethod("ThermalPink", All).Invoke(null, new object[] { hotX, hotY });
            Check(skipped && neighbor && Math.Abs(pink - strength(hotX, hotY) * .35f) < 1e-6f,
                "fire takes over a psychic tile, which keeps its neighbors, and the fire turns pink by the psychic strength");
            Color turned = (Color)type.GetMethod("PinkTurn", All).Invoke(null, new object[] { new Color(200, 40, 10, 255), .35f });
            Check(turned.R == 200 && turned.B > 10 && turned.B < 100, $"the pink turn is slight ({turned})");
        }
        finally
        {
            shownArea.SetValue(null, oldArea); shownCells.SetValue(null, oldCells);
            if (!saved) mode.GetMethod("Toggle", All).Invoke(null, null);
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
