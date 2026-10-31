using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using SariaMod.Dusts;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;

internal static class FrostWaveRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Style = typeof(TileGlowManager).Assembly.GetType("SariaMod.TileGlow.FrostWave");
    private static readonly Func<int, int, int, float> Crest = Style.GetMethod("Crest", Hidden).CreateDelegate<Func<int, int, int, float>>();
    private static readonly Func<float, float> Haze = Style.GetMethod("HazeStrength", Hidden).CreateDelegate<Func<float, float>>();
    private static readonly Func<Vector4, float, Vector3> ColorAt = Style.GetMethod("FrostColor", Hidden).CreateDelegate<Func<Vector4, float, Vector3>>();
    private static readonly Type Manager = typeof(TileGlowManager);
    private static readonly MethodInfo Update = Manager.GetMethod("UpdateGlowingTiles", Hidden);
    private static readonly MethodInfo Accent = Manager.GetMethod("SpawnFrostAccent", Hidden);
    private static readonly MethodInfo Shimmer = Manager.GetMethod("SpawnAmbientShimmer", Hidden);
    private static readonly MethodInfo Snowfall = Manager.GetMethod("SpawnTileSnowfall", Hidden);
    private static readonly MethodInfo SnowOrigin = Manager.GetMethod("TryGetSnowOrigin", Hidden);
    private static readonly MethodInfo RefreshCapacity = Manager.Assembly.GetType("SariaMod.VisualDustLimiter")
        .GetMethod("RefreshCapacityCount", Hidden);
    private static readonly MethodInfo ReserveCold = Manager.Assembly.GetType("SariaMod.VisualDustLimiter")
        .GetMethod("TryReserveColdDustSlots", Hidden);
    private static int passed;
    private static int scenarioTick = 10000;
    private static int currentTick;

    private sealed class ParticleRandom : UnifiedRandom
    {
        private readonly double? endpoint;
        internal bool AllowPoolAdmission;
        internal ParticleRandom(double? endpoint = null) : base(7329) { this.endpoint = endpoint; }
        public override int Next(int maximum) => AllowPoolAdmission && maximum > 1 ? 1 : 0;
        public override int Next(int minimum, int maximum) => endpoint.HasValue
            ? minimum + Math.Min(maximum - minimum - 1, (int)((maximum - minimum) * endpoint.Value))
            : base.Next(minimum, maximum);
        public override double NextDouble() => endpoint ?? base.NextDouble();
    }

    private sealed class SmallDustRandom : UnifiedRandom
    {
        internal int ShimmerRoll, ShimmerRolls, CandidateSelections;
        internal SmallDustRandom() : base(7329) { }
        public override int Next(int maximum)
        {
            if (maximum == 2) { ShimmerRolls++; return ShimmerRoll; }
            if (maximum == 5) return Math.Min(CandidateSelections++, 4);
            return 0;
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            Console.WriteLine($"Particle diagnostic: tick={currentTick}, active={Main.dust.Count(d => d?.active == true)}, "
                + $"twinkles={Value("oldSnowSpawns")}, wisps={Value("oldColdSpawns")}, shimmers={Value("shimmerSpawns")}, flakes={Value("tileSnowSpawns")}, "
                + $"noAir={Value("snowNoAir")}, rejected={Value("snowRejected")}, "
                + $"nextAccent={Value("nextFrostAccentTick")}, nextWisp={Value("nextColdWispTick")}, nextShimmer={Value("nextShimmerTick")}, "
                + $"nextSnow={Value("nextTileSnowTick")}, mode={Main.netMode}, dedicated={Main.dedServ}, "
                + $"menu={Main.gameMenu}, paused={Main.gamePaused}, generating={WorldGen.gen}.");
            foreach (Dust dust in Main.dust.Where(d => d?.active == true).Take(4))
                Console.WriteLine($"  dust={dust.dustIndex}, type={dust.type}, position={dust.position}, "
                    + $"velocity={dust.velocity}, scale={dust.scale}, alpha={dust.alpha}, fadeIn={dust.fadeIn}");
            throw new InvalidOperationException("FAIL: " + message);
        }
        passed++;
        Console.WriteLine("PASS: " + message);
    }
    private static void Tick(int tick)
    {
        currentTick = tick;
        typeof(Main).GetField("_gameUpdateCount", Hidden).SetValue(null, (uint)tick);
    }
    private static int Value(string field) => (int)Manager.GetField(field, Hidden).GetValue(null);
    private static IList Visible => (IList)Manager.GetProperty("VisibleTiles", Hidden).GetValue(null);
    private static float Sample(object tile, string field) => (float)tile.GetType().GetField(field).GetValue(tile);

    private static void WaveMath()
    {
        bool bounded = true, smooth = true, traveling = true;
        float minimum = 1f, maximum = 0f;
        for (int x = 0; x < 48; x++)
        for (int y = 0; y < 12; y++)
        for (int t = 0; t < 360; t += 3)
        {
            float c = Crest(x, y, t);
            minimum = Math.Min(minimum, c); maximum = Math.Max(maximum, c);
            bounded &= c >= 0 && c <= 1 && Haze(c) >= 0.23f && Haze(c) <= 0.345001f;
            bounded &= Math.Abs(Haze(c) - MathHelper.Lerp(0.20f, 0.30f, c) * 1.15f) < 0.000001f;
            smooth &= Math.Abs(c - Crest(x, y, t + 1)) < 0.03f;
            traveling &= Math.Abs(c - Crest(x + 6, y, t + 90)) < 0.00001f;
        }
        Assert(bounded && minimum == 0 && maximum == 1, "wave has genuine valleys and white crests with bounded haze");
        Assert(smooth, "traveling crest changes gradually between consecutive ticks");
        Assert(traveling, "white bands travel six tiles in ninety ticks rather than pulsing the whole area together");
        Assert(Math.Abs(Crest(8400, 2400, int.MaxValue - 400) - Crest(8400, 2400, int.MaxValue - 40)) < 0.000001f,
            "periodic phase remains stable after long world uptime");
        Assert(Math.Abs(Haze(0) - 0.23f) < 0.000001f && Math.Abs(Haze(1) - 0.345f) < 0.000001f,
            "overlap-normalized mist has 15 percent stronger bounded valley and crest opacity");
        Vector4 visual = new Vector4(0.7f, 0.85f, 0.9f, 0.9f);
        Vector3 valley = ColorAt(visual, 0), peak = ColorAt(visual, 1);
        Assert(peak.X > valley.X && peak.Y > valley.Y && peak.Z == valley.Z
            && peak.Z - peak.X > 0.19f && peak.Z - peak.Y > 0.08f,
            "haze crest remains visibly blue instead of reaching uniform white");
        Assert(ColorAt(Vector4.Zero, 1) == Vector3.Zero, "wave maximum cannot keep expired or transparent frost visible");
        var drift = Style.GetMethod("HazeDrift", Hidden).CreateDelegate<Func<int, Vector2>>();
        bool boundedDrift = true, smoothDrift = true, periodic = true;
        for (int t = 0; t < 720; t++)
        {
            Vector2 d = drift(t);
            boundedDrift &= Math.Abs(d.X) <= 5 && Math.Abs(d.Y) <= 3;
            smoothDrift &= Vector2.Distance(d, drift(t + 1)) < 0.09f;
            periodic &= Vector2.Distance(d, drift(t + 360)) < 0.00001f;
        }
        Assert(boundedDrift && smoothDrift && periodic, "haze drifts continuously within5by3pixels on the same360tick cycle");
        Assert(Vector2.Distance(drift(0), drift(90)) > 5f, "haze actually moves instead of only changing brightness");
    }

    private static void Solid(int x, int y, bool solid = true)
    {
        Tile tile = Main.tile[x, y];
        tile.HasTile = solid;
        tile.TileType = TileID.Stone;
        tile.IsActuated = false;
        tile.LiquidAmount = 0;
        tile.IsHalfBlock = false;
        tile.Slope = SlopeType.Solid;
    }

    private static void Reset(int capacity = 6000, double? randomEndpoint = null)
    {
        TileGlowManager.ClearAllGlows();
        new SnowfallDustSystem().OnWorldUnload();
        Main.dedServ = Main.gameMenu = Main.gamePaused = false;
        WorldGen.gen = false;
        Main.netMode = NetmodeID.SinglePlayer;
        Main.screenPosition = new Vector2(1200, 1000);
        Main.screenWidth = Main.screenHeight = 1280;
        Main.rand = new ParticleRandom(randomEndpoint);
        Main.tileSolid[TileID.Stone] = true;
        Main.tileSolidTop[TileID.Stone] = false;
        for (int x = 0; x < Main.maxTilesX; x++)
        for (int y = 0; y < Main.maxTilesY; y++) Solid(x, y, false);
        Solid(100, 100);
        for (int i = 0; i < Main.dust.Length; i++) Main.dust[i] = new Dust { dustIndex = i };
        Main.maxDustToDraw = capacity;
        Dust.dCount = 0f;
        RefreshCapacity.Invoke(null, null);
        scenarioTick += 10000; // Do not reuse the shared limiter's previous budget tick.
        Tick(scenarioTick); TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
        Tick(scenarioTick + 100); Update.Invoke(new TileGlowManager(), null);
        Tick(scenarioTick + 106);
    }

    private static void ForceCrest(float value)
    {
        object tile = Visible[0];
        tile.GetType().GetField("PreviousCrest").SetValue(tile, value);
        tile.GetType().GetField("CurrentCrest").SetValue(tile, value);
        Visible[0] = tile;
    }
    private static int CountType(int type)
    {
        int count = 0;
        foreach (Dust dust in Main.dust) if (dust.active && dust.type == type) count++;
        return count;
    }

    private static void SetVisual(Vector4 value, float crest = 0f, int x = 100, int y = 100)
    {
        object tile = Visible[0];
        tile.GetType().GetField("X").SetValue(tile, x);
        tile.GetType().GetField("Y").SetValue(tile, y);
        tile.GetType().GetField("Previous").SetValue(tile, value);
        tile.GetType().GetField("Current").SetValue(tile, value);
        Visible[0] = tile;
        ForceCrest(crest);
    }

    private static void Emit(MethodInfo emitter, int tick)
    {
        Tick(tick);
        emitter.Invoke(null, new object[] { tick });
    }

    private static Dust First<T>() where T : ModDust =>
        Main.dust.FirstOrDefault(d => d.active && d.type == ModContent.DustType<T>());

    private static T State<T>(Dust dust, string field) => (T)dust.customData.GetType().GetField(field, Hidden).GetValue(dust.customData);

    private static bool Origin(int x, int y, out Vector2 position)
    {
        object[] arguments = { x, y, Vector2.Zero };
        bool found = (bool)SnowOrigin.Invoke(null, arguments);
        position = (Vector2)arguments[2];
        return found;
    }

    private static void Sampling()
    {
        Reset();
        object old = Visible[0];
        float priorCrest = Sample(old, "CurrentCrest");
        Tick(scenarioTick + 103); TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
        TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
        Tick(scenarioTick + 106); Update.Invoke(new TileGlowManager(), null);
        Assert(Math.Abs(priorCrest - Sample(Visible[0], "PreviousCrest")) < 0.000001f,
            "cached wave samples join exactly across recharge without resetting world phase");
    }

    private static void OldParticles()
    {
        Reset();
        SetVisual(Vector4.One); // A wave valley must still emit the older particles.
        int snowType = ModContent.DustType<Snow2>(), coldType = ModContent.DustType<Cold4>();
        int start = currentTick;
        for (int elapsed = 0; elapsed < 180; elapsed++)
        {
            Emit(Accent, start + elapsed);
            Emit(Accent, start + elapsed);
            if (elapsed == 2)
                Assert(CountType(snowType) == 1, "a second old twinkle cannot spawn before three ticks");
            if (elapsed == 3)
                Assert(CountType(snowType) == 2, "the next old twinkle can spawn at exactly three ticks");
            if (elapsed == 59)
                Assert(CountType(snowType) == 20 && CountType(coldType) == 2,
                    "valleys emit at most twenty old twinkles and two Cold4 wisps per second despite duplicate calls");
            if (elapsed == 29)
                Assert(CountType(coldType) == 1, "a second full-age Cold4 cannot spawn before thirty ticks");
            if (elapsed == 30)
                Assert(CountType(coldType) == 2, "the next full-age Cold4 can spawn at exactly thirty ticks");
        }
        Assert(CountType(snowType) == 60 && CountType(coldType) == 6,
            "three seconds retain the separate three-tick twinkle and thirty-tick wisp limits");
        Assert(Main.dust.Where(d => d.active && d.type == snowType).All(d => d.noGravity
            && d.velocity == Vector2.Zero && d.fadeIn == 0.5f && d.scale >= 0.44799f && d.scale <= 1.26001f
            && d.position.X >= 1600f && d.position.X < 1616f && d.position.Y >= 1600f && d.position.Y < 1616f),
            "old Snow2 uses stationary tile-local positions, fadeIn 0.5 and the original randomized scale range");
        Dust snow = First<Snow2>();
        Vector2 initialPosition = snow.position;
        ModContent.GetInstance<Snow2>().Update(snow);
        Assert(snow.position == initialPosition && snow.velocity == Vector2.Zero && snow.fadeIn == 0.5f,
            "old twinkles remain stationary through the actual Snow2 update");
        Dust wisp = First<Cold4>();
        Assert(wisp != null && wisp.alpha == 0 && wisp.noGravity && wisp.scale >= 0.79999f && wisp.scale <= 1.20001f
            && wisp.velocity.X >= -0.5f && wisp.velocity.X <= 0.5f && wisp.velocity.Y >= -1f && wisp.velocity.Y <= -0.3f,
            "Cold4 starts at age zero with the original scale and upward velocity, without pre-aging or extra damping");
        var cold = ModContent.GetInstance<Cold4>();
        for (int age = 0; age < 108; age++) cold.Update(wisp);
        Assert(wisp.active && wisp.alpha == 108, "restored Cold4 survives the former 108-tick retirement point");
        for (int age = 108; age < 299; age++) cold.Update(wisp);
        Assert(wisp.active && wisp.alpha == 299, "restored Cold4 retains its full original lifetime through update 299");
        cold.Update(wisp);
        Assert(!wisp.active && wisp.alpha == 300, "restored Cold4 retires on update 300");

        foreach (double endpoint in new[] { 0.0, 0.999999 })
        {
            Reset(randomEndpoint: endpoint);
            SetVisual(Vector4.One);
            Emit(Accent, currentTick);
            snow = First<Snow2>(); wisp = First<Cold4>();
            float expectedSnow = endpoint == 0 ? 0.448f : 1.26f;
            float expectedCold = endpoint == 0 ? 0.8f : 1.2f;
            Assert(snow != null && Math.Abs(snow.scale - expectedSnow) < 0.00001f
                && wisp != null && Math.Abs(wisp.scale - expectedCold) < 0.00001f,
                $"actual allocator preserves old Snow2 and Cold4 scale endpoint {endpoint}");
        }

        Reset(); SetVisual(new Vector4(0.2f, 0.4f, 0.7f, 0.8f));
        Emit(Accent, currentTick);
        Assert(CountType(snowType) == 1 && CountType(coldType) == 0,
            "blue nonwhite ground still twinkles without producing a white-phase Cold4 wisp");
        Reset(); SetVisual(new Vector4(0.29f));
        Emit(Accent, currentTick);
        Assert(CountType(snowType) + CountType(coldType) == 0, "weak terrain does not spawn old particles");

        Reset(); SetVisual(Vector4.One);
        for (int i = 0; i < Main.maxDust; i++) Main.dust[i].active = true;
        RefreshCapacity.Invoke(null, null);
        Emit(Accent, currentTick); Emit(Accent, currentTick);
        Assert(Value("oldSnowSpawns") == 0 && Value("oldColdSpawns") == 0
            && CountType(snowType) + CountType(coldType) == 0 && !Main.dust[Main.maxDust].active,
            "full shared pool rejects duplicate old-particle calls without creating dust or activating the sentinel");
    }

    private static void SmallDustShimmer()
    {
        Reset(); SetVisual(Vector4.One);
        int start = currentTick, shimmerType = ModContent.DustType<IceShimmerDust>();
        for (int elapsed = 0; elapsed < 180; elapsed++)
        {
            Emit(Shimmer, start + elapsed); Emit(Shimmer, start + elapsed);
            if (elapsed == 7)
                Assert(CountType(shimmerType) == 1, "a second shimmer cannot spawn before eight ticks");
            if (elapsed == 8)
                Assert(CountType(shimmerType) == 2, "the next shimmer can spawn at exactly eight ticks");
            if (elapsed == 59)
                Assert(CountType(shimmerType) == 8, "forced-success shimmer rolls emit at most eight per second despite duplicate calls");
        }
        Assert(CountType(shimmerType) == 23 && Value("shimmerSpawns") == 23,
            "three seconds of forced-success shimmers follow the eight-tick global schedule");
        Dust shimmer = First<IceShimmerDust>();
        Assert(shimmer != null && shimmer.noGravity && shimmer.velocity == Vector2.Zero
            && shimmer.alpha == 0 && shimmer.scale >= 0.51999f && shimmer.scale <= 1.20001f
            && shimmer.fadeIn == shimmer.scale, "small shimmer retains its original stationary size and age initialization");
        var behavior = ModContent.GetInstance<IceShimmerDust>();
        for (int age = 0; age < 24; age++) behavior.Update(shimmer);
        Assert(shimmer.active && shimmer.alpha == 24, "small shimmer keeps its existing animation and fade through update 24");
        behavior.Update(shimmer);
        Assert(!shimmer.active, "small shimmer still retires on update 25");

        Reset(); SetVisual(Vector4.One);
        var random = new SmallDustRandom { ShimmerRoll = 1 };
        Main.rand = random;
        start = currentTick;
        Emit(Shimmer, start); Emit(Shimmer, start); Emit(Shimmer, start + 7);
        Console.WriteLine($"Small shimmer roll diagnostic: rejectedRolls={random.ShimmerRolls}, emitted={Value("shimmerSpawns")}.");
        Assert(random.ShimmerRolls == 1 && CountType(shimmerType) == 0 && Value("nextShimmerTick") == start + 8,
            "one of two shimmer roll outcomes rejects the whole interval without duplicate rerolls");
        random.ShimmerRoll = 0;
        Emit(Shimmer, start + 8);
        Assert(CountType(shimmerType) == 1 && Value("shimmerSpawns") == 1,
            "the other shimmer roll outcome admits one particle on the next interval");
    }

    private static void SmallDustObjects()
    {
        foreach (ushort type in new[] { TileID.Tables, TileID.MinecartTrack, TileID.Platforms })
        {
            bool solid = Main.tileSolid[type], solidTop = Main.tileSolidTop[type], important = Main.tileFrameImportant[type];
            try
            {
                Reset();
                Main.tileSolid[type] = type == TileID.Platforms;
                Main.tileSolidTop[type] = type == TileID.Platforms;
                Main.tileFrameImportant[type] = true;
                Tile tile = Main.tile[100, 100]; tile.TileType = type;
                Update.Invoke(new TileGlowManager(), null);
                object cached = Visible[0];
                IList candidates = (IList)Manager.GetField("shimmerTiles", Hidden).GetValue(null);
                Assert((int)cached.GetType().GetField("MaterialShape").GetValue(cached) == -1
                    && !(bool)cached.GetType().GetField("TerrainSurface").GetValue(cached)
                    && candidates.Count == 1 && (int)candidates[0] == 0,
                    $"nonterrain object {type} enters the real exposed particle candidate cache");
                SetVisual(Vector4.One);
                int start = currentTick;
                for (int elapsed = 0; elapsed < 60; elapsed++)
                {
                    Emit(Shimmer, start + elapsed); Emit(Accent, start + elapsed);
                    Emit(Shimmer, start + elapsed); Emit(Accent, start + elapsed);
                }
                Console.WriteLine($"Object particle diagnostic: tileType={type}, Snow2={Value("oldSnowSpawns")}, "
                    + $"Cold4={Value("oldColdSpawns")}, IceShimmer={Value("shimmerSpawns")}.");
                Assert(CountType(ModContent.DustType<Snow2>()) == 20 && CountType(ModContent.DustType<Cold4>()) == 2
                    && CountType(ModContent.DustType<IceShimmerDust>()) == 8,
                    $"nonterrain object {type} actually allocates all three small dust types within their global limits");
                Assert(Main.dust.Where(d => d.active).All(d => d.position.X >= 1600f && d.position.X < 1616f
                    && d.position.Y >= 1600f && d.position.Y < 1616f), $"object {type} emits inside its cached tile coordinates");
            }
            finally
            {
                Main.tileSolid[type] = solid;
                Main.tileSolidTop[type] = solidTop;
                Main.tileFrameImportant[type] = important;
            }
        }
    }

    private static void SmallDustCandidates()
    {
        foreach (MethodInfo emitter in new[] { Accent, Shimmer })
        foreach (int eligibleIndex in new[] { 3, 4 })
        {
            Reset();
            for (int x = 101; x <= 104; x++)
            {
                Solid(x, 100);
                TileGlowManager.ApplyGlowToTile(x, 100, 0, 64);
            }
            Tick(currentTick + 100); Update.Invoke(new TileGlowManager(), null);
            Tick(currentTick + 6);
            Assert(Visible.Count == 5, "bounded particle fixture contains five real cached candidates");
            for (int i = 0; i < Visible.Count; i++)
            {
                object tile = Visible[i];
                Vector4 visual = i == eligibleIndex ? Vector4.One : new Vector4(0.29f);
                tile.GetType().GetField("Previous").SetValue(tile, visual);
                tile.GetType().GetField("Current").SetValue(tile, visual);
                Visible[i] = tile;
            }
            var random = new SmallDustRandom(); Main.rand = random;
            Emit(emitter, currentTick); Emit(emitter, currentTick);
            int expected = eligibleIndex == 3 ? 1 : 0;
            Console.WriteLine($"Candidate diagnostic: emitter={emitter.Name}, eligibleIndex={eligibleIndex}, "
                + $"selections={random.CandidateSelections}, twinkles={Value("oldSnowSpawns")}, shimmers={Value("shimmerSpawns")}.");
            Assert(Value(emitter == Accent ? "oldSnowSpawns" : "shimmerSpawns") == expected,
                $"{emitter.Name} can reach the fourth candidate but cannot emit from a fifth candidate");
            if (eligibleIndex == 4)
                Assert(random.CandidateSelections == 4, $"{emitter.Name} performs exactly four unsuccessful checks despite duplicate calls");
        }

        foreach (string invalid in new[] { "removed", "actuated", "lava" })
        {
            Reset(); SetVisual(Vector4.One);
            Tile tile = Main.tile[100, 100];
            tile.HasTile = invalid != "removed";
            tile.IsActuated = invalid == "actuated";
            tile.LiquidAmount = (byte)(invalid == "lava" ? 255 : 0);
            tile.LiquidType = LiquidID.Lava;
            Emit(Accent, currentTick); Emit(Shimmer, currentTick);
            Assert(Main.dust.All(d => !d.active), $"cached {invalid} candidates cannot allocate small dust before the next cache update");
        }
    }

    private static void SmallDustCapacity()
    {
        foreach (bool coldBudget in new[] { true, false })
        foreach (int available in new[] { 0, 1, 2, 3 })
        {
            Reset(); SetVisual(Vector4.One);
            int occupied = 0;
            if (coldBudget)
            {
                int reserved = Math.Max(1, Main.maxDust / 64) - available;
                Assert((bool)ReserveCold.Invoke(null, new object[] { reserved }), "fixture reserves the existing shared cold budget");
            }
            else
            {
                occupied = Main.maxDust / 2 - available;
                for (int i = 0; i < occupied; i++) { Main.dust[i].active = true; Main.dust[i].type = DustID.Smoke; }
                RefreshCapacity.Invoke(null, null);
            }
            Emit(Shimmer, currentTick); Emit(Accent, currentTick);
            Emit(Shimmer, currentTick); Emit(Accent, currentTick);
            Assert(CountType(ModContent.DustType<IceShimmerDust>()) == (available >= 1 ? 1 : 0)
                && CountType(ModContent.DustType<Snow2>()) == (available >= 2 ? 1 : 0)
                && CountType(ModContent.DustType<Cold4>()) == (available >= 3 ? 1 : 0)
                && Main.dust.Count(d => d.active) == occupied + available && !Main.dust[Main.maxDust].active,
                $"{(coldBudget ? "shared cold budget" : "half-pool cap")} with {available} slots bounds all small dust without duplicate allocations");
            Assert(Value("shimmerSpawns") == (available >= 1 ? 1 : 0)
                && Value("oldSnowSpawns") == (available >= 2 ? 1 : 0)
                && Value("oldColdSpawns") == (available >= 3 ? 1 : 0), "per-type diagnostics count only successfully allocated small dust");
        }
    }

    private static void SnowfallOrigins()
    {
        var offsets = new[] { new Point(0, -1), new Point(-1, 0), new Point(1, 0), new Point(0, 1) };
        string[] names = { "floor", "left wall side", "right wall side", "ceiling" };
        for (int side = 0; side < offsets.Length; side++)
        {
            Reset(); SetVisual(Vector4.One);
            for (int blocked = 0; blocked < offsets.Length; blocked++)
                Solid(100 + offsets[blocked].X, 100 + offsets[blocked].Y, blocked != side);
            Vector2 expected = new Vector2((100 + offsets[side].X) * 16f + 2f, (100 + offsets[side].Y) * 16f + 2f);
            Assert(Origin(100, 100, out Vector2 origin) && origin == expected && !Collision.SolidCollision(origin, 11, 11),
                $"{names[side]} provides an adjacent top-left origin clear for the largest eleven-pixel flake");
            Emit(Snowfall, currentTick); Emit(Snowfall, currentTick);
            Dust flake = First<SnowfallDust>();
            Assert(flake != null && SnowfallDust.CountActiveSlots() == 3 && Value("tileSnowSpawns") == 1
                && !Collision.SolidCollision(flake.position, State<int>(flake, "CollisionSize"), State<int>(flake, "CollisionSize")),
                $"{names[side]} actually emits one collision-clear three-slot flake despite duplicate calls");
            Vector2 delta = flake.position - expected;
            Assert(delta.X * delta.X / 1600f + delta.Y * delta.Y / 64f <= 1.0001f
                && Collision.CanHitLine(expected, State<int>(flake, "CollisionSize"), State<int>(flake, "CollisionSize"),
                    flake.position, State<int>(flake, "CollisionSize"), State<int>(flake, "CollisionSize")),
                $"{names[side]} snowfall stays within the connected forty-pixel local spread");
        }

        Reset(); SetVisual(Vector4.One);
        foreach (Point offset in offsets) Solid(100 + offset.X, 100 + offset.Y);
        Assert(!Origin(100, 100, out _), "all four solid adjacent cells reject a snowfall origin");
        Emit(Snowfall, currentTick); Emit(Snowfall, currentTick);
        Assert(SnowfallDust.CountActiveSlots() == 0 && Value("snowNoAir") == 4 && Value("tileSnowSpawns") == 0,
            "sealed terrain performs at most four candidate attempts and duplicate calls add no searches or dust");

        Reset(); SetVisual(Vector4.One);
        foreach (Point offset in offsets)
        {
            Tile liquid = Main.tile[100 + offset.X, 100 + offset.Y]; liquid.LiquidAmount = 255;
        }
        Assert(!Origin(100, 100, out _), "liquid-filled neighbors cannot be used as snowfall source air");

        Reset();
        foreach (Point offset in offsets) Solid(100 + offset.X, 100 + offset.Y);
        Tile half = Main.tile[100, 99]; half.IsHalfBlock = true;
        Assert(!Origin(100, 100, out _), "a half-block air gap that cannot fit an eleven-pixel flake is rejected");

        foreach (Point edge in new[] { new Point(0, 100), new Point(Main.maxTilesX - 1, 100),
            new Point(100, 0), new Point(100, Main.maxTilesY - 1), new Point(0, 0),
            new Point(Main.maxTilesX - 1, Main.maxTilesY - 1) })
        {
            Reset(); Solid(edge.X, edge.Y); SetVisual(Vector4.One, x: edge.X, y: edge.Y);
            Assert(!Origin(edge.X, edge.Y, out _), $"world border {edge} rejects out-of-bounds source air");
            Emit(Snowfall, currentTick);
            Assert(SnowfallDust.CountActiveSlots() == 0, $"world border {edge} allocates no snowfall");
        }
        Reset(); Solid(2, 2);
        Assert(Origin(2, 2, out Vector2 inside) && inside == new Vector2(50f, 34f)
            && inside.X >= 32f && inside.Y >= 32f, "near-border origin skips unsafe top and left neighbors for valid inward air");
    }

    private static void SnowfallLifetimeAndBudget()
    {
        Reset(); SetVisual(Vector4.One);
        Emit(Snowfall, currentTick);
        Dust flake = First<SnowfallDust>();
        Assert(flake != null && SnowfallDust.CountActiveSlots() == 3
            && CountType(ModContent.DustType<SnowfallDust>()) == 1
            && Main.dust.Count(d => d.active && d != flake && ReferenceEquals(d.customData, flake.customData)) == 2,
            "terrain snowfall allocates one owner and two real reservation slots with shared ownership");
        Assert(flake.alpha == 255 && flake.GetAlpha(Color.White) == Color.Transparent
            && flake.velocity.Y >= -14f && flake.velocity.Y <= -8f
            && Main.dust.Where(d => d.active && d != flake).All(d => d.scale == 0f && d.GetAlpha(Color.White) == Color.Transparent),
            "terrain snowfall begins with hidden upward launch and invisible reservations");
        bool stayedHidden = true, movedUp = false, visibleFall = false;
        int start = currentTick;
        for (int elapsed = 1; elapsed <= 180 && flake.active; elapsed++)
        {
            float previousY = flake.position.Y;
            Tick(start + elapsed);
            Dust.UpdateDust();
            movedUp |= flake.position.Y < previousY;
            if (!flake.active) break;
            if (!State<bool>(flake, "Descending"))
                stayedHidden &= flake.alpha == 255 && flake.GetAlpha(Color.White) == Color.Transparent;
            if (flake.position.Y > previousY + 0.001f && flake.GetAlpha(Color.White).A > 0)
            {
                visibleFall = true;
                break;
            }
        }
        if (!visibleFall)
            Console.WriteLine($"Snowfall motion diagnostic: active={flake.active}, position={flake.position}, velocity={flake.velocity}, "
                + $"alpha={flake.alpha}, state={(flake.customData == null ? "released" : "owned")}.");
        Assert(movedUp && stayedHidden && visibleFall && SnowfallDust.CountActiveSlots() == 3,
            "actual Dust.UpdateDust keeps terrain snow hidden during ascent and reveals its downward movement");

        Reset(); SetVisual(Vector4.One);
        start = currentTick;
        for (int elapsed = 0; elapsed < 60; elapsed++)
        {
            Emit(Snowfall, start + elapsed); Emit(Snowfall, start + elapsed);
        }
        Assert(CountType(ModContent.DustType<SnowfallDust>()) == 4 && SnowfallDust.CountActiveSlots() == 12,
            "terrain snow emits at most four three-slot flakes per second despite duplicate calls");

        foreach (int occupied in new[] { 17, 18, 20 })
        {
            Reset(capacity: 30); SetVisual(Vector4.One);
            // Terraria randomly rejects allocations above half of maxDustToDraw.
            // Force the accepted branch to isolate our atomic two-thirds boundary.
            Main.rand = new ParticleRandom { AllowPoolAdmission = true };
            for (int i = 0; i < occupied; i++) { Main.dust[i].active = true; Main.dust[i].type = DustID.Smoke; }
            RefreshCapacity.Invoke(null, null);
            int admitted = occupied == 17 ? 1 : 0;
            Emit(Snowfall, currentTick); Emit(Snowfall, currentTick);
            Assert(SnowfallDust.SpawnLimit == 20 && SnowfallDust.CountActiveSlots() == occupied + 3 * admitted
                && CountType(ModContent.DustType<SnowfallDust>()) == admitted
                && Value("tileSnowSpawns") == admitted && Value("snowRejected") == 1 - admitted,
                $"terrain emitter with {occupied} occupied slots honors atomic three-slot admission at the two-thirds cap");
            if (admitted == 1)
            {
                Dust existing = First<SnowfallDust>();
                Emit(Snowfall, currentTick + 15);
                Assert(existing.active && SnowfallDust.CountActiveSlots() == 20 && Value("snowRejected") == 1,
                    "later terrain snowfall is rejected at capacity without retiring the existing flake");
            }
        }
    }

    private static void PausesAndCleanup()
    {
        foreach (string mode in new[] { "menu", "paused", "dedicated", "server", "worldgen" })
        {
            Reset(); SetVisual(Vector4.One);
            Main.gameMenu = mode == "menu";
            Main.gamePaused = mode == "paused";
            Main.dedServ = mode == "dedicated";
            Main.netMode = mode == "server" ? NetmodeID.Server : NetmodeID.SinglePlayer;
            WorldGen.gen = mode == "worldgen";
            Emit(Accent, currentTick); Emit(Shimmer, currentTick); Emit(Snowfall, currentTick);
            Emit(Accent, currentTick); Emit(Shimmer, currentTick); Emit(Snowfall, currentTick);
            Assert(SnowfallDust.CountActiveSlots() == 0 && Value("oldSnowSpawns") == 0
                && Value("oldColdSpawns") == 0 && Value("shimmerSpawns") == 0 && Value("tileSnowSpawns") == 0,
                $"{mode} skips terrain twinkles, wisps, shimmers and snowfall");
            Assert(Value("nextFrostAccentTick") == 0 && Value("nextColdWispTick") == 0
                && Value("nextShimmerTick") == 0 && Value("nextTileSnowTick") == 0,
                $"{mode} leaves particle schedules untouched so normal play can resume immediately");
        }
        Reset(); SetVisual(Vector4.One);
        Emit(Accent, currentTick); Emit(Shimmer, currentTick); Emit(Snowfall, currentTick);
        Assert(Value("oldSnowSpawns") == 1 && Value("oldColdSpawns") == 1
            && Value("shimmerSpawns") == 1 && Value("tileSnowSpawns") == 1,
            "normal play resumes all four terrain particle types after skipped contexts");
        TileGlowManager.ClearAllGlows();
        Assert(Value("nextFrostAccentTick") == 0 && Value("nextColdWispTick") == 0 && Value("nextTileSnowTick") == 0
            && Value("nextShimmerTick") == 0 && Value("shimmerSpawns") == 0
            && Value("oldSnowSpawns") == 0 && Value("oldColdSpawns") == 0 && Value("tileSnowSpawns") == 0
            && Value("snowNoAir") == 0 && Value("snowRejected") == 0,
            "world cleanup resets every terrain particle schedule and diagnostic count");
    }

    public static void Run()
    {
        try
        {
            WaveMath();
            Sampling();
            OldParticles();
            SmallDustShimmer();
            SmallDustObjects();
            SmallDustCandidates();
            SmallDustCapacity();
            SnowfallOrigins();
            SnowfallLifetimeAndBudget();
            PausesAndCleanup();
            Console.WriteLine($"Completed {passed} moving-frost wave and terrain-particle checks.");
        }
        finally
        {
            Main.dedServ = Main.gameMenu = Main.gamePaused = WorldGen.gen = false;
            Main.netMode = NetmodeID.SinglePlayer;
            Main.maxDustToDraw = 6000;
            TileGlowManager.ClearAllGlows();
            new SnowfallDustSystem().OnWorldUnload();
        }
    }
}
