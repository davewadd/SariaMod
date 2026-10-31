using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour;
using SariaMod.Dusts;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;

// Uses actual installed Dust.NewDust, Dust.UpdateDust and tile collision.
// Only the deliberate allocation-failure tests detour NewDust.
internal static class SnowfallDustRuntimeTests
{
    private const BindingFlags StaticPrivate = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags InstancePrivate = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int LifetimeCeiling = 1800;
    private static readonly Vector2 Origin = new Vector2(1600f, 1600f);
    private static SnowfallDust snowfall;
    private static SnowfallReservationDust reservation;
    private static readonly Stopwatch Timer = new Stopwatch();
    private static int passed;
    private static int allocationStage;
    private static int failAtStage;

    private sealed class StableRandom : UnifiedRandom
    {
        public StableRandom() : base(7329) { }
        // Keep the normal allocator's high-index random thinning deterministic.
        public override int Next(int maxValue) => Math.Min(1, Math.Max(0, maxValue - 1));
    }

    private delegate int NewDustDelegate(Vector2 position, int width, int height,
        int type, float speedX, float speedY, int alpha, Color color, float scale);

    private static int FailOneAllocation(NewDustDelegate original, Vector2 position, int width, int height,
        int type, float speedX, float speedY, int alpha, Color color, float scale)
    {
        if (++allocationStage == failAtStage) return Main.maxDust;
        return original(position, width, height, type, speedX, speedY, alpha, color, scale);
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + name);
        passed++;
        Console.WriteLine("PASS: " + name);
    }

    private static void Register(ModDust dust)
    {
        int type = (int)typeof(DustLoader).GetMethod("ReserveDustID", StaticPrivate).Invoke(null, null);
        typeof(ModDust).GetProperty("Type").SetValue(dust, type);
        var types = (IList<ModDust>)typeof(DustLoader).GetField("dusts", StaticPrivate).GetValue(null);
        types.Add(dust);
        ContentInstance.Register(dust);
    }

    private static void Reset(int capacity = 6000)
    {
        new SnowfallDustSystem().OnWorldUnload();
        Main.dust = new Dust[Main.maxDust + 1];
        for (int i = 0; i < Main.dust.Length; i++) Main.dust[i] = new Dust { dustIndex = i };
        Main.maxDustToDraw = capacity;
        Main.rand = new StableRandom();
        Main.netMode = NetmodeID.SinglePlayer;
        Main.dedServ = Main.gameMenu = Main.gamePaused = false;
        Main.screenPosition = new Vector2(1200f, 1000f);
        Main.screenWidth = 1200;
        Main.screenHeight = 1200;
        Dust.dCount = 0f;
        for (int x = 0; x < Main.maxTilesX; x++)
        for (int y = 0; y < Main.maxTilesY; y++)
        {
            Tile tile = Main.tile[x, y];
            tile.HasTile = false;
            tile.IsHalfBlock = false;
            tile.Slope = SlopeType.Solid;
        }
        Main.tileSolid[1] = true;
        Main.tileSolid[19] = Main.tileSolidTop[19] = true;
    }

    private static void Row(int y, ushort type = 1, bool half = false, SlopeType slope = SlopeType.Solid)
    {
        for (int x = 0; x < Main.maxTilesX; x++)
        {
            Tile tile = Main.tile[x, y];
            tile.HasTile = true;
            tile.TileType = type;
            tile.TileFrameY = 0;
            tile.IsHalfBlock = half;
            tile.Slope = slope;
        }
    }

    private static void Tick()
    {
        if (Timer.Elapsed.TotalSeconds > 30) throw new TimeoutException("Snowfall checks exceeded 30 seconds.");
        typeof(Main).GetField("_gameUpdateCount", StaticPrivate)
            .SetValue(null, (uint)(Main.GameUpdateCount + 1));
        Dust.UpdateDust();
    }

    private static Dust Spawn()
    {
        if (!SnowfallDust.TrySpawn(Origin, out Dust dust, 0f))
            throw new InvalidOperationException($"Fixture spawn failed: count={SnowfallDust.CountActiveSlots()}, "
                + $"limit={SnowfallDust.SpawnLimit}, gameMenu={Main.gameMenu}.");
        return dust;
    }

    private static void FillOrdinary(int count)
    {
        for (int i = 0; i < count; i++)
            if (Dust.NewDust(Origin, 0, 0, 1) >= Main.maxDustToDraw)
                throw new InvalidOperationException("Ordinary dust fixture allocation failed.");
    }

    private static int GroundTicks(Dust dust) => dust.customData == null ? 0
        : (int)dust.customData.GetType().GetField("GroundTicks", BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(dust.customData);

    private static T State<T>(object state, string field) => (T)state.GetType()
        .GetField(field, InstancePrivate).GetValue(state);

    private static void AdvanceToDescent(Dust dust)
    {
        object state = dust.customData;
        for (int i = 0; i < 180 && dust.active && !State<bool>(state, "Descending"); i++)
        {
            if (dust.GetAlpha(Color.White) != Color.Transparent)
                throw new InvalidOperationException("Snow revealed before actual descent.");
            Tick();
        }
        if (!dust.active || !State<bool>(state, "Descending"))
            throw new InvalidOperationException($"No descent: position={dust.position}, velocity={dust.velocity}, "
                + $"age={State<int>(state, "Age")}, highestY={State<float>(state, "HighestY")}.");
    }

    private static IceBurst CreateBurst()
    {
        var burst = new IceBurst();
        typeof(ModProjectile).GetProperty("Entity", InstancePrivate | BindingFlags.Public)
            .SetValue(burst, new Projectile { active = true, position = Origin, width = 16, height = 16, owner = 0 });
        return burst;
    }

    private static void EmitBurst(IceBurst burst) => typeof(IceBurst)
        .GetMethod("SpawnSnowfallDust", InstancePrivate).Invoke(burst, null);

    private static void IgnoreUnrelatedShimmer(IceBurst burst) { }

    public static void Run()
    {
        Timer.Restart();
        Main.myPlayer = 0;
        Main.player[0] = new Player { active = true };
        snowfall = new SnowfallDust();
        reservation = new SnowfallReservationDust();
        Register(snowfall);
        Register(reservation);
        typeof(DustLoader).GetMethod("ResizeArrays", StaticPrivate).Invoke(null, null);

        Reset();
        Dust a = Spawn(), b = Spawn(), c = Spawn();
        Assert(SnowfallDust.CountActiveSlots() == 9, "three flakes occupy exactly nine real Terraria dust slots");
        Assert(Main.dust.Count(d => d.active && d.type == snowfall.Type) == 3
            && Main.dust.Count(d => d.active && d.type == reservation.Type) == 6,
            "one visible-role dust and two reservation dusts per flake");
        Tick();
        Assert(SnowfallDust.CountActiveSlots() == 9, "normal Dust.UpdateDust retains all nine weighted slots");
        int ordinarySlot = Dust.NewDust(Origin, 0, 0, 1);
        Assert(ordinarySlot == 9, "vanilla allocator skips all nine occupied snowfall slots");
        Assert(Main.dust.Where(d => d.active && d.type == reservation.Type)
            .All(d => d.scale == 0f && d.GetAlpha(Color.White) == Color.Transparent && d.noLightEmittence),
            "reservation dusts have no visible sprite or lighting");
        Assert(a.velocity != b.velocity && a.rotation != b.rotation,
            "spawn-time variation gives independent flake motion");

        Reset(30);
        FillOrdinary(17);
        a = Spawn();
        Assert(SnowfallDust.SpawnLimit == 20 && SnowfallDust.CountActiveSlots() == 20,
            "ordinary dust plus a three-slot flake can reach the two-thirds boundary exactly");
        Assert(!SnowfallDust.TrySpawn(Origin, out _, 0f) && a.active && SnowfallDust.CountActiveSlots() == 20,
            "at the ceiling new flakes stop without deleting existing flakes");
        Reset(30);
        a = Spawn();
        FillOrdinary(16);
        Assert(!SnowfallDust.TrySpawn(Origin, out _, 0f) && SnowfallDust.CountActiveSlots() == 19,
            "same-tick ordinary spawns are counted and a group cannot cross the ceiling");
        Reset(100);
        Assert(SnowfallDust.SpawnLimit == 66, "fractional two-thirds limit rounds down");

        for (int stage = 1; stage <= 3; stage++)
        {
            Reset();
            allocationStage = 0;
            failAtStage = stage;
            Main.dust[Main.maxDust].position = new Vector2(9999f);
            using (var hook = new Hook(typeof(Dust).GetMethod("NewDust"),
                typeof(SnowfallDustRuntimeTests).GetMethod(nameof(FailOneAllocation), StaticPrivate)))
            {
                Assert(!SnowfallDust.TrySpawn(Origin, out _, 0f) && SnowfallDust.CountActiveSlots() == 0,
                    $"allocation failure at stage {stage} rolls back all owned slots");
            }
            Assert(Main.dust[Main.maxDust].position == new Vector2(9999f),
                $"allocation failure at stage {stage} does not mutate the engine sentinel");
        }

        Reset();
        a = Spawn();
        a.active = false;
        b = Spawn(); // Same Dust object/slot, new ownership token.
        Tick();
        Assert(b.active && SnowfallDust.CountActiveSlots() == 3,
            "old group cleanup preserves a reused owner slot and its new flake");
        Reset();
        a = Spawn();
        Main.dust[1].active = false;
        Tick();
        Assert(SnowfallDust.CountActiveSlots() == 0, "loss of a reservation retires the remaining owned group");
        Reset();
        a = Spawn();
        Dust firstReservation = Main.dust[1];
        Main.dust[0] = firstReservation;
        firstReservation.dustIndex = 0;
        Main.dust[1] = a;
        a.dustIndex = 1;
        a.active = false;
        Tick();
        Assert(SnowfallDust.CountActiveSlots() == 0, "reservation-first update order leaves no orphan slots");
        Reset(100);
        FillOrdinary(30);
        a = Spawn();
        Dust r1 = Main.dust[31], r2 = Main.dust[32];
        Main.maxDustToDraw = 32;
        Tick();
        Assert(!a.active && !r1.active && !r2.active, "lowering particle settings releases a cut-off group");
        Reset();
        FillOrdinary(1);
        Dust ordinary = Main.dust[0];
        Spawn();
        new SnowfallDustSystem().OnWorldUnload();
        Assert(ordinary.active && SnowfallDust.CountActiveSlots() == 1,
            "world cleanup releases only snowfall-owned slots");

        Reset();
        Row(96); // Cave roof, bottom at Y=1552.
        Row(104); // Floor at Y=1664.
        a = Spawn();
        Assert(a.GetAlpha(Color.White) == Color.Transparent, "snow is invisible immediately at birth");
        float minimumY = a.position.Y;
        bool descending = false, fading = false, landed = false;
        object caveState = a.customData;
        int caveBaseLifetime = State<int>(caveState, "VisibleLifetime");
        for (int i = 0; i < LifetimeCeiling && a.active; i++)
        {
            float beforeY = a.position.Y;
            Tick();
            minimumY = Math.Min(minimumY, a.position.Y);
            if (a.position.Y > beforeY + 0.001f) descending = true;
            if (!descending && a.active && a.GetAlpha(Color.White) != Color.Transparent)
                throw new InvalidOperationException("Snow revealed before descent.");
            if (a.active && a.GetAlpha(Color.White).A > 0) fading = true;
            if (a.active && GroundTicks(a) > 0)
            {
                landed = true;
                if (a.position.Y > 1660.01f) throw new InvalidOperationException("Snow crossed the cave floor.");
            }
        }
        Assert(minimumY >= 1552f && minimumY < Origin.Y, "hidden ascent stops beneath a low ceiling without tunneling");
        Assert(descending && fading && landed, "ceiling contact transitions into fading descent and floor settling");
        Assert(SnowfallDust.CountActiveSlots() == 0, "settled snow expires and releases all three slots");
        float caveRise = State<float>(caveState, "SpawnY") - State<float>(caveState, "HighestY");
        int caveBonus = State<int>(caveState, "VisibleLifetime") - caveBaseLifetime;
        Assert(caveRise <= 48.01f && caveBonus == (int)MathF.Ceiling(caveRise / State<float>(caveState, "FallSpeed")),
            "low ceiling grants lifetime only for the height actually reached");

        foreach (bool half in new[] { false, true })
        {
            Reset();
            // The return-trip allowance now lets high flakes reach this surface.
            Row(103, half: half, slope: half ? SlopeType.Solid : SlopeType.SlopeDownRight);
            a = Spawn();
            object motionState = a.customData;
            bool settled = false;
            for (int i = 0; i < LifetimeCeiling && a.active; i++)
            {
                Tick();
                if (a.active && GroundTicks(a) > 0) { settled = true; break; }
            }
            if (!settled || a.position.Y >= 1664f)
            {
                Console.WriteLine($"Terrain probe half={half}, active={a.active}, position={a.position}, velocity={a.velocity}");
                foreach (FieldInfo field in motionState.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                    if (field.FieldType.IsPrimitive) Console.WriteLine($"  {field.Name}={field.GetValue(motionState)}");
            }
            Assert(settled && a.position.Y < 1664f, half ? "snow settles on half blocks" : "snow settles on sloped tiles");
        }
        Reset();
        Row(98, 19);
        Row(104);
        a = Spawn();
        minimumY = a.position.Y;
        landed = false;
        for (int i = 0; i < LifetimeCeiling && a.active; i++)
        {
            Tick();
            minimumY = Math.Min(minimumY, a.position.Y);
            if (a.active && GroundTicks(a) > 0) { landed = true; break; }
        }
        Assert(minimumY < 1564f && landed && a.position.Y <= 1564.01f,
            "ascent passes through platforms and descent lands on top");

        Reset();
        for (int y = 0; y < Main.maxTilesY; y++)
        {
            Tile wall = Main.tile[101, y];
            wall.HasTile = true;
            wall.TileType = 1;
        }
        var flakes = new List<Dust>();
        for (int i = 0; i < 25; i++)
            if (SnowfallDust.TrySpawn(Origin, out Dust snow, 64f)) flakes.Add(snow);
        Assert(flakes.Count == 25 && flakes.All(d => d.position.X <= 1612f),
            "spread positions remain in the source room instead of crossing its wall");
        for (int i = 0; i < 80; i++) Tick();
        Assert(flakes.All(d => !d.active || d.position.X <= 1612.01f),
            "hidden and visible sideways drift cannot cross a solid wall");
        Reset();
        Row(100);
        Assert(!SnowfallDust.TrySpawn(Origin, out _, 0f) && SnowfallDust.CountActiveSlots() == 0,
            "origins inside solid tiles do not spawn trapped or out-of-room flakes");
        Reset();
        Main.netMode = NetmodeID.Server;
        Assert(!SnowfallDust.TrySpawn(Origin, out _, 0f) && SnowfallDust.CountActiveSlots() == 0,
            "dedicated-server path allocates no dust");
        Reset();
        a = Spawn();
        for (int i = 0; i < LifetimeCeiling + 1; i++) Tick();
        Assert(SnowfallDust.CountActiveSlots() == 0, "open-air flakes have bounded lifetime even without a floor");

        Reset();
        flakes.Clear();
        for (int i = 0; i < 80; i++) flakes.Add(Spawn());
        Assert(flakes.All(d => State<int>(d.customData, "VisibleLifetime") >= 360
            && State<int>(d.customData, "VisibleLifetime") <= 600),
            "spawned flakes receive base visible lifetimes from 360 through 600 ticks");
        Assert(flakes.All(d => d.velocity.Y >= -14f && d.velocity.Y <= -8f),
            "all flakes use the higher eight-to-fourteen-pixel upward launch range");
        Assert(flakes.Any(d => d.scale >= 1f) && flakes.Any(d => d.scale < 1f)
            && flakes.Count(d => d.scale < 1f) > flakes.Count(d => d.scale >= 1f)
            && flakes.All(d => d.scale >= 0.55f && d.scale <= 1.5f),
            "spawned waves mix occasional larger flakes with mostly small snow");
        Assert(flakes.All(d => State<int>(d.customData, "CollisionSize") >= MathF.Ceiling(7f * d.scale)),
            "each flake's collision footprint covers its scaled sprite");

        float lowerRise = 0f;
        int lowerBonus = 0;
        foreach (float launchY in new[] { -8f, -14f })
        {
            Reset();
            a = Spawn();
            a.velocity = new Vector2(0f, launchY);
            object state = a.customData;
            state.GetType().GetField("FallSpeed", InstancePrivate).SetValue(state, 0.45f);
            // Exercise the longest base lifetime with the slowest supported fall.
            state.GetType().GetField("VisibleLifetime", InstancePrivate).SetValue(state, 600);
            int baseLifetime = State<int>(state, "VisibleLifetime");
            AdvanceToDescent(a);
            float rise = Origin.Y - State<float>(state, "HighestY");
            int visibleLifetime = State<int>(state, "VisibleLifetime");
            int bonus = visibleLifetime - baseLifetime;
            Console.WriteLine($"Height probe launchY={launchY}, rise={rise:F2}, bonus={bonus}, "
                + $"visibleLifetime={visibleLifetime}, age={State<int>(state, "Age")}");
            Assert(rise >= 150f && rise <= 500f && State<int>(state, "Age") < 180,
                $"launch {launchY} reaches its higher apex within the protected setup period");
            Assert(bonus == (int)MathF.Ceiling(rise / 0.45f) && bonus > caveBonus,
                $"launch {launchY} receives one return-trip lifetime allowance based on actual height");
            Assert(visibleLifetime + State<int>(state, "Age") < LifetimeCeiling,
                $"launch {launchY} fits its maximum base lifetime and full height bonus below the hard ceiling");
            if (launchY == -8f) { lowerRise = rise; lowerBonus = bonus; }
            else Assert(rise > lowerRise && bonus > lowerBonus,
                "higher flakes receive more lifetime than lower flakes");
            for (int i = 0; i < LifetimeCeiling && a.active && a.position.Y < Origin.Y; i++) Tick();
            Assert(a.active && a.position.Y >= Origin.Y && a.GetAlpha(Color.White).A == 255,
                $"launch {launchY} remains fully visible when it falls back past its source");
            Assert(State<int>(state, "VisibleLifetime") == visibleLifetime,
                $"launch {launchY} does not refresh its lifetime during descent");
            for (int i = 0; i < LifetimeCeiling && a.active; i++) Tick();
            Assert(!a.active && State<int>(state, "Age") <= LifetimeCeiling && SnowfallDust.CountActiveSlots() == 0,
                $"launch {launchY} still expires and releases its weighted slots within the hard lifetime");
        }

        foreach (int terrain in new[] { 0, 1, 2 })
        {
            Reset();
            Row(96);
            Row(104, half: terrain == 1, slope: terrain == 2 ? SlopeType.SlopeDownRight : SlopeType.Solid);
            a = null;
            for (int i = 0; i < 80; i++)
            {
                Dust candidate = Spawn();
                if (candidate.scale >= 1.2f) { a = candidate; break; }
            }
            if (a == null) throw new InvalidOperationException("Fixture did not produce a large flake.");
            int footprint = State<int>(a.customData, "CollisionSize");
            minimumY = a.position.Y;
            landed = false;
            for (int i = 0; i < LifetimeCeiling && a.active; i++)
            {
                Tick();
                minimumY = Math.Min(minimumY, a.position.Y);
                if (a.active && GroundTicks(a) > 0) { landed = true; break; }
            }
            float surfaceBottom = terrain == 0 ? 1664f : 1680f;
            Assert(landed && minimumY >= 1552f && a.position.Y + footprint <= surfaceBottom + 0.01f,
                $"large-flake footprint respects ceiling and terrain variant {terrain}");
            object settledState = a.customData;
            for (int i = GroundTicks(a); i < 45; i++) Tick();
            Assert(a.active && GroundTicks(a) == 45 && a.GetAlpha(Color.White).A > 0,
                $"large-flake terrain variant {terrain} remains visible after 45 settled ticks");
            for (int i = 45; i < 89; i++) Tick();
            Assert(a.active && GroundTicks(a) == 89,
                $"large-flake terrain variant {terrain} retains its full 90-tick settled fade");
            Tick();
            Assert(!a.active && State<int>(settledState, "GroundTicks") == 90
                && !State<Dust>(settledState, "Reservation1").active
                && !State<Dust>(settledState, "Reservation2").active,
                $"large-flake terrain variant {terrain} releases all three slots at 90 settled ticks");
        }

        Reset();
        IceBurst burst = CreateBurst();
        EmitBurst(burst);
        Assert(Main.dust.Count(d => d.active && d.type == snowfall.Type) == 12
            && SnowfallDust.CountActiveSlots() == 36,
            "IceBurst creates twelve flakes occupying thirty-six real dust slots");
        EmitBurst(burst);
        Assert(SnowfallDust.CountActiveSlots() == 36, "repeated IceBurst visual calls do not duplicate its snow wave");
        Assert(Main.dust.Where(d => d.active && d.type == snowfall.Type)
            .All(d => d.GetAlpha(Color.White) == Color.Transparent && d.velocity.Y <= -8f),
            "IceBurst snow uses the shared hidden higher-launch behavior");
        Reset();
        burst = CreateBurst();
        // Run the real AI initialization without combat/tile glow or the separate shimmer effect.
        typeof(IceBurst).GetField("attackFinished", InstancePrivate).SetValue(burst, true);
        typeof(IceBurst).GetField("visualTailTimeLeft", InstancePrivate).SetValue(burst, 100);
        using (var hook = new Hook(typeof(IceBurst).GetMethod("SpawnIceShimmerDust", InstancePrivate),
            typeof(SnowfallDustRuntimeTests).GetMethod(nameof(IgnoreUnrelatedShimmer), StaticPrivate)))
        {
            burst.AI();
            Assert(SnowfallDust.CountActiveSlots() == 36, "real IceBurst AI initialization reaches the snowfall emitter");
            burst.AI();
            Assert(SnowfallDust.CountActiveSlots() == 36, "later IceBurst AI updates do not repeat the snow wave");
        }
        Reset(30);
        FillOrdinary(14);
        burst = CreateBurst();
        EmitBurst(burst);
        Assert(SnowfallDust.CountActiveSlots() == 20 && Main.dust.Count(d => d.active && d.type == snowfall.Type) == 2,
            "IceBurst's wave stops at the shared two-thirds total dust limit");
        new SnowfallDustSystem().OnWorldUnload();
        EmitBurst(burst);
        Assert(SnowfallDust.CountActiveSlots() == 14, "IceBurst does not retry rejected snow after capacity frees up");
        foreach (bool dedicated in new[] { false, true })
        {
            Reset();
            Main.dedServ = dedicated;
            Main.netMode = dedicated ? NetmodeID.SinglePlayer : NetmodeID.Server;
            EmitBurst(CreateBurst());
            Assert(SnowfallDust.CountActiveSlots() == 0, $"IceBurst allocates no snow on server path dedicated={dedicated}");
        }
        Reset();
        Main.netMode = NetmodeID.MultiplayerClient;
        Main.myPlayer = 1;
        EmitBurst(CreateBurst());
        Assert(SnowfallDust.CountActiveSlots() == 36, "a non-owner multiplayer client also sees its local IceBurst snow wave");
        Reset();
        Main.myPlayer = 0;
        Console.WriteLine($"Completed {passed} snowfall checks in {Timer.Elapsed.TotalSeconds:F2}s.");
    }
}
