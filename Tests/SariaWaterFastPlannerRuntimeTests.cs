using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static Type WaterPlanner => typeof(Saria).Assembly.GetType("SariaMod.Items.Sapphire.SariaWaterShotPlanner", true);

    // The DEBUG switch (Performance/Calls/PsychicPelletFastMode.cs); returns its previous state.
    private static bool SetWaterDebug(bool enabled)
    {
        Type mode = typeof(Saria).Assembly.GetType("SariaMod.Diagnostics.PsychicPelletFastMode", true);
        bool previous = (bool)mode.GetProperty("Enabled", All).GetValue(null);
        if (previous != enabled) mode.GetMethod("Toggle", All).Invoke(null, null);
        return previous;
    }

    private static object PlanWith(bool debug, Vector2 origin, bool ease = true, bool tileSiblings = true)
    {
        object[] args = debug ? new object[] { origin, origin, 108, 1f, ease, tileSiblings, null }
            : new object[] { origin, origin, 108, 1f, null };
        bool saved = SetWaterDebug(false);
        try { WaterPlanner.GetMethod(debug ? "TryPlanFast" : "TryPlan", All).Invoke(null, args); }
        finally { SetWaterDebug(saved); }
        return args[^1];
    }

    private static bool SamePlan(object a, object b)
        => Get<Vector2>(a, "Destination") == Get<Vector2>(b, "Destination")
            && Get<Vector2>(a, "BurstCenter") == Get<Vector2>(b, "BurstCenter")
            && Get<int>(a, "UsefulHits") == Get<int>(b, "UsefulHits") && Get<int>(a, "DirectHits") == Get<int>(b, "DirectHits")
            && Get<int>(a, "BurstTick") == Get<int>(b, "BurstTick") && Get<bool>(a, "TileImpact") == Get<bool>(b, "TileImpact");

    private static string PlanText(object plan)
        => $"dest={Get<Vector2>(plan, "Destination")} burst={Get<Vector2>(plan, "BurstCenter")} useful={Get<int>(plan, "UsefulHits")} "
            + $"direct={Get<int>(plan, "DirectHits")} tick={Get<int>(plan, "BurstTick")} tile={Get<bool>(plan, "TileImpact")}";

    private static void CheckWaterFastPlanner()
    {
        bool savedDebug = SetWaterDebug(false);
        bool savedDedicated = GameMain.dedServ;
        GameMain.dedServ = true;
        try
        {
            CheckFastPlannerMatchesOld();
            CheckFastPlannerCrowdCost();
            CheckFastPlannerDenseCrowdCost();
            CheckPlannedBallEasing();
            CheckTileSiblingChoice();
        }
        finally
        {
            GameMain.dedServ = savedDedicated;
            SetWaterDebug(savedDebug);
            ResetTiles(); ClearAimEnemies();
        }
    }

    // With the slowdown and tile choice off, the cheap planner must pick exactly
    // what the old planner picks, in scenes of walls, flyers, walkers, frozen
    // and far enemies.
    private static void CheckFastPlannerMatchesOld()
    {
        var random = new Random(20261102);
        int scenes = 0, valid = 0, mismatches = 0;
        for (int scene = 0; scene < 300; scene++)
        {
            ResetTiles(); ClearAimEnemies();
            for (int wall = random.Next(0, 4); wall > 0; wall--)
            {
                int fixedAt = 100 + random.Next(-25, 26), from = 100 + random.Next(-30, 0), to = 100 + random.Next(2, 30);
                bool vertical = random.Next(2) == 0;
                for (int i = from; i <= to; i++) { if (vertical) Tile(fixedAt, i); else Tile(i, fixedAt); }
            }
            Vector2 origin = new Vector2(1600 + random.Next(-40, 41), 1600 + random.Next(-40, 41));
            int npcs = random.Next(0, 40);
            for (int i = 0; i < npcs; i++)
            {
                Vector2 center = origin + new Vector2(random.Next(-1500, 1501), random.Next(-1000, 1001));
                Vector2 velocity = random.Next(4) == 0 ? Vector2.Zero
                    : new Vector2((float)random.NextDouble() * 8f - 4f, (float)random.NextDouble() * 8f - 4f);
                NPC npc = AimEnemy(i, center, velocity, random.Next(6) == 0);
                npc.noTileCollide = random.Next(2) == 0;
                npc.width = random.Next(16, 61); npc.height = random.Next(16, 61);
                npc.Center = center;
            }
            object old = PlanWith(false, origin);
            object fast = PlanWith(true, origin, false, false);
            scenes++;
            if (Get<int>(old, "UsefulHits") > 0) valid++;
            if (SamePlan(old, fast)) continue;
            mismatches++;
            if (mismatches <= 5) Console.WriteLine($"Water planner mismatch scene={scene}: old {PlanText(old)} | fast {PlanText(fast)}");
        }
        Console.WriteLine($"Water planner equivalence: scenes={scenes}, validShots={valid}, mismatches={mismatches}");
        Check(valid > 100 && mismatches == 0,
            "with the slowdown and tile choice off, the cheap water planner picks exactly the old planner's shot");
    }

    // A crowd like the stress test: 200 walking and flying enemies around Saria.
    private static void CheckFastPlannerCrowdCost()
    {
        ResetTiles(); ClearAimEnemies();
        for (int x = 30; x < 220; x++) Tile(x, 104);
        var random = new Random(1102);
        Vector2 origin = new Vector2(1600, 1580);
        for (int i = 0; i < GameMain.maxNPCs; i++)
        {
            Vector2 center = new Vector2(1600 + random.Next(-1100, 1101), 1640 - random.Next(0, 500));
            NPC npc = AimEnemy(i, center, new Vector2((float)random.NextDouble() * 4f - 2f, (float)random.NextDouble() * 2f - 1f));
            npc.noTileCollide = i % 3 == 0;
        }
        object old = PlanWith(false, origin), fast = PlanWith(true, origin, false, false);
        Check(SamePlan(old, fast), "in a 200 enemy crowd the cheap planner still picks the old planner's shot: " + PlanText(fast));
        double Time(bool debug)
        {
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 10; i++) PlanWith(debug, origin);
            return watch.Elapsed.TotalMilliseconds / 10d;
        }
        Time(false); Time(true);
        double oldMs = Time(false), fastMs = Time(true);
        double Phase(Action action)
        {
            action();
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 10; i++) action();
            return watch.Elapsed.TotalMilliseconds / 10d;
        }
        MethodInfo collect = WaterPlanner.GetMethod("CollectTargets", All), forecast = WaterPlanner.GetMethod("Forecast", All);
        void Collect() => collect.Invoke(null, new object[] { origin, origin, 106, 133, 1f });
        double collectMs = Phase(Collect);
        double forecastMs = Phase(() =>
        {
            Collect();
            int count = (int)WaterPlanner.GetField("fastCount", All).GetValue(null);
            for (int t = 0; t < count; t++) forecast.Invoke(null, new object[] { t, 133 });
        });
        double noSiblingMs = Phase(() => PlanWith(true, origin, true, false));
        Console.WriteLine($"Water planner crowd phases: collect={collectMs:0.00} ms, collect+forecast all={forecastMs:0.00} ms, plan without wall siblings={noSiblingMs:0.00} ms");
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        PlanWith(true, origin);
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Console.WriteLine($"Water planner crowd cost: old={oldMs:0.00} ms, fast={fastMs:0.00} ms per plan, fast allocated={allocated} bytes");
        // Measured about 4.4 times cheaper; the margin keeps timing noise from failing it.
        Check(fastMs * 3d < oldMs, $"the cheap planner costs under a third of the old one in a crowd ({fastMs:0.00} against {oldMs:0.00} ms)");
        Check(allocated < 4096, "the cheap planner reuses its buffers instead of allocating per plan");
    }

    // The Nov 3 fight: 200 enemies packed within 700 px of Saria, a third of
    // them fast flyers, over a floor with a few pillars. The recording showed 7
    // to 12 ms per plan there with DEBUG on.
    private static void CheckFastPlannerDenseCrowdCost()
    {
        CheckFastPlannerDenseCrowdCost(false, false);
        CheckFastPlannerDenseCrowdCost(true, false);
        CheckFastPlannerDenseCrowdCost(true, true);
    }

    // hover: Saria floats 450 px above the crowd, so every ball crosses open
    // air for most of its flight before anything can touch it.
    private static void CheckFastPlannerDenseCrowdCost(bool cave, bool hover)
    {
        ResetTiles(); ClearAimEnemies();
        Vector2 origin = new Vector2(1600, hover ? 1050 : 1500);
        if (cave)
        {
            // Solid rock with an irregular chamber carved around Saria, like a cave fight.
            for (int x = 30; x < 220; x++)
                for (int y = 40; y < 140; y++)
                {
                    Vector2 world = new Vector2(x * 16 + 8, y * 16 + 8);
                    float wobble = 1f + 0.18f * MathF.Sin(x * 0.37f) * MathF.Cos(y * 0.29f);
                    float dx = (world.X - 1600f) / 760f, dy = (world.Y - (hover ? 1300f : 1500f)) / 420f;
                    if (dx * dx + dy * dy > wobble) Tile(x, y);
                }
        }
        else
        {
            for (int x = 30; x < 220; x++) Tile(x, 104);
            for (int pillar = 70; pillar <= 130; pillar += 20)
                for (int y = 90; y < 104; y++) Tile(pillar, y);
        }
        var random = new Random(1103);
        Vector2 crowd = new Vector2(1600, 1500);
        for (int i = 0; i < GameMain.maxNPCs; i++)
        {
            float angle = (float)random.NextDouble() * MathHelper.TwoPi, distance = 60f + (float)random.NextDouble() * 640f;
            Vector2 center = crowd + angle.ToRotationVector2() * distance;
            if (hover) center.Y = 1500f + (float)random.NextDouble() * 160f;
            bool flyer = i % 3 == 0;
            if (!flyer && !cave) center.Y = Math.Min(center.Y, 1640f);
            float speed = flyer ? 4f + (float)random.NextDouble() * 4f : 1f + (float)random.NextDouble() * 2f;
            Vector2 velocity = (origin - center).SafeNormalize(Vector2.UnitX) * speed;
            if (!flyer) velocity.Y = (float)random.NextDouble() * 2f - 1f;
            NPC npc = AimEnemy(i, center, velocity);
            npc.noTileCollide = flyer;
            npc.width = flyer ? 30 : 20; npc.height = flyer ? 30 : 44;
            npc.Center = center;
        }
        object old = PlanWith(false, origin), fast = PlanWith(true, origin, false, false);
        Check(SamePlan(old, fast), "in the packed crowd the cheap planner still picks the old planner's shot: " + PlanText(fast));
        double Time(Action action)
        {
            action(); action();
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 10; i++) action();
            return watch.Elapsed.TotalMilliseconds / 10d;
        }
        MethodInfo collect = WaterPlanner.GetMethod("CollectTargets", All), forecast = WaterPlanner.GetMethod("Forecast", All);
        void Collect() => collect.Invoke(null, new object[] { origin, origin, 106, 133, 1f });
        double forecastMs = Time(() =>
        {
            Collect();
            int count = (int)WaterPlanner.GetField("fastCount", All).GetValue(null);
            for (int t = 0; t < count; t++) forecast.Invoke(null, new object[] { t, 133 });
        });
        double oldMs = Time(() => PlanWith(false, origin)), fastMs = Time(() => PlanWith(true, origin));
        FieldInfo gridMinimum = WaterPlanner.GetField("GridMinimumNear", All);
        object savedMinimum = gridMinimum.GetValue(null);
        gridMinimum.SetValue(null, int.MaxValue);
        double loopMs;
        try { loopMs = Time(() => PlanWith(true, origin)); }
        finally { gridMinimum.SetValue(null, savedMinimum); }
        int candidates = (int)WaterPlanner.GetField("fastCandidateCount", All).GetValue(null);
        string scene = "packed crowd" + (cave ? " in a cave" : "") + (hover ? ", Saria hovering above" : "");
        Console.WriteLine($"Water planner {scene}: old={oldMs:0.00} ms, fast={fastMs:0.00} ms per plan (plain loop {loopMs:0.00} ms), forecast all={forecastMs:0.00} ms, candidates={candidates}, {PlanText(fast)}");
        Check(fastMs < 4d, $"a plan in the {scene} stays under 4 ms ({fastMs:0.00} ms)");
    }

    // A planned ball slows into its stop point with DEBUG on, stops dead with
    // it off, keeps the choice over the network, and lands where the planner said.
    private static void CheckPlannedBallEasing()
    {
        ResetTiles(); ClearAimEnemies();
        Vector2 origin = new Vector2(1600, 1600), destination = origin + new Vector2(300, -40);
        float[] Fly(bool debug, out Vector2 stop, out int ticks)
        {
            bool saved = SetWaterDebug(debug);
            try
            {
                IceImbuedWaterBall ball = PlannedBall();
                ball.Projectile.width = ball.Projectile.height = 88;
                ball.Projectile.Center = origin;
                Call(ball, "SetPlannedDestination", destination);
                Set(ball, "sariaManaged", true);
                Set(ball, "releaseCommitted", true);
                Set(ball, "lifecycleInitialized", true);
                var speeds = new System.Collections.Generic.List<float>();
                for (ticks = 0; ticks < 106; ticks++)
                {
                    Call(ball, "UpdatePlannedDestination");
                    if (ball.Projectile.velocity == Vector2.Zero) break;
                    speeds.Add(ball.Projectile.velocity.Length());
                    ball.Projectile.position += ball.Projectile.velocity;
                }
                stop = ball.Projectile.Center;
                return speeds.ToArray();
            }
            finally { SetWaterDebug(saved); }
        }
        float[] eased = Fly(true, out Vector2 easedStop, out int easedTicks);
        float[] sudden = Fly(false, out Vector2 suddenStop, out int suddenTicks);
        bool slowing = eased.Length > 8;
        for (int i = eased.Length - 8; slowing && i < eased.Length; i++) slowing = eased[i] < eased[i - 1] + 0.0001f;
        Console.WriteLine($"Water ball arrival: eased last speeds={string.Join(",", Array.ConvertAll(eased[^Math.Min(8, eased.Length)..], s => s.ToString("0.00")))} ticks={easedTicks}, sudden ticks={suddenTicks}");
        Check(slowing && eased[^1] < 1.5f && Vector2.Distance(easedStop, destination) < 0.01f && easedTicks > suddenTicks,
            "with DEBUG on a planned water ball slows into its stop point and still stops exactly there");
        float releaseSpeed = (float)typeof(IceImbuedWaterBall).GetField("ReleaseSpeed", All).GetRawConstantValue();
        Check(Math.Abs(sudden[^2] - releaseSpeed) < 0.001f && Vector2.Distance(suddenStop, destination) < 0.01f,
            "with DEBUG off it keeps the old full speed stop");

        bool savedSync = SetWaterDebug(true);
        try
        {
            IceImbuedWaterBall sender = PlannedBall();
            Call(sender, "SetPlannedDestination", destination);
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) Call(sender, "SendPlannedShot", writer);
            stream.Position = 0;
            SetWaterDebug(false);
            IceImbuedWaterBall receiver = PlannedBall();
            using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true)) Call(receiver, "ReceivePlannedShot", reader);
            Check(Get<bool>(receiver, "plannedEase") && stream.Position == stream.Length,
                "the slowdown chosen at release reaches other players even when their DEBUG is off");
        }
        finally { SetWaterDebug(savedSync); }

        // The planner flies the eased ball: a parked plan stops where it was predicted.
        // (Slot 0 stays chilled from CheckNewTargetAndVisualRules, so these use others.)
        AimEnemy(5, origin + new Vector2(-500, 0), new Vector2(2, 0));
        AimEnemy(6, origin + new Vector2(500, 0), new Vector2(-2, 0));
        object plan = PlanWith(true, origin);
        Vector2 planned = Get<Vector2>(plan, "Destination");
        destination = planned;
        Fly(true, out Vector2 actual, out _);
        Check(Get<int>(plan, "UsefulHits") == 2 && !Get<bool>(plan, "TileImpact")
            && Vector2.Distance(actual, Get<Vector2>(plan, "BurstCenter")) < 0.01f,
            "the planner's predicted stop matches the eased ball's real stop: " + PlanText(plan));
        ClearAimEnemies();
    }

    // A ball that would park in the air right in front of a wall flies into the
    // wall instead when that still hits as many enemies, and keeps parking when
    // the earlier burst would miss.
    private static void CheckTileSiblingChoice()
    {
        ResetTiles(); ClearAimEnemies();
        for (int y = 80; y < 121; y++) Tile(118, y);
        Vector2 origin = new Vector2(1600, 1600), parked = new Vector2(1850, 1600);
        MethodInfo collect = WaterPlanner.GetMethod("CollectTargets", All);
        MethodInfo evaluate = WaterPlanner.GetMethod("EvaluateCandidatesFast", All);
        object Choose(bool tileSiblings)
        {
            collect.Invoke(null, new object[] { origin, origin, 106, 133, 1f });
            ((Vector2[])WaterPlanner.GetField("fastCandidates", All).GetValue(null))[0] = parked;
            WaterPlanner.GetField("fastCandidateCount", All).SetValue(null, 1);
            object best = Activator.CreateInstance(WaterPlanner.GetNestedType("Shot", All));
            object[] args = { origin, 1f, 106, 27, false, true, tileSiblings, best };
            evaluate.Invoke(null, args);
            return args[^1];
        }
        AimEnemy(5, new Vector2(1700, 1450), Vector2.Zero);
        object stay = Choose(false), wall = Choose(true);
        Console.WriteLine($"Water tile choice: parked {PlanText(stay)} | with wall {PlanText(wall)}");
        Check(!Get<bool>(stay, "TileImpact") && Get<int>(stay, "UsefulHits") == 1
            && Get<bool>(wall, "TileImpact") && Get<int>(wall, "UsefulHits") == 1
            && Get<int>(wall, "BurstTick") < Get<int>(stay, "BurstTick") - 40,
            "a ball that would wait in front of a wall flies into it and bursts much sooner, hitting the same enemy");

        ClearAimEnemies();
        // About 440 px from the wall burst at its tick, about 200 px from the parked burst.
        AimEnemy(5, new Vector2(1800, 860), new Vector2(0, 4));
        object late = Choose(true);
        Check(!Get<bool>(late, "TileImpact") && Get<int>(late, "UsefulHits") == 1,
            "it keeps waiting when only the later burst reaches the incoming enemy: " + PlanText(late));
        ClearAimEnemies();
    }
}
