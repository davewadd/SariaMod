using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.SubWorlds;
using Terraria;
using Terraria.ID;
using Terraria.Utilities;
using GameMain = Terraria.Main;

// Her body: can she get to a place with the moves she has, and does she pick the ones a person would?
internal static partial class SariaFreeRoamRuntimeTests
{
    private struct Trip
    {
        internal bool Reached, Blocked;
        internal int Ticks, Jumps, MostJumpsInARow, FlyTicks, InTilesTicks, Turns, Lost, StillTicks, Splans;
        internal float Highest;
        public override string ToString() => $"{(Reached ? "reached" : Blocked ? "gave up" : "not there")} after {Ticks} ticks, {Jumps} jumps (up to {MostJumpsInARow} in a row), {FlyTicks} flying, {Turns} turns, {Lost} lost, {Describe()}";
    }

    private static readonly Type TravelType = Inside("SariaRoamTravel");
    private static object travel;
    private static double planMs, planWorst;
    private static int workBefore;
    private static bool counted;
    private static readonly List<int> planWork = new();
    private static readonly List<double> planTimes = new(400000);
    private static long planTicks;

    /// <summary>Sends her somewhere without a mind of her own, only planner and hands.</summary>
    private static Trip Travel(Point goal, int reach = 1, int limit = 3000, float speed = 0f, bool mayFly = true, bool hurried = true, Action<int> each = null, bool hover = false, bool fly = false)
    {
        var trip = new Trip();
        travel = Activator.CreateInstance(TravelType, true);
        Call(travel, "GoTo", goal, reach, hover, fly);
        Set(saria, "roamOrder", Enum.ToObject(Inside("SariaRoamOrder"), 1));
        object hands = Get<object>(travel, "hands");
        int inARow = 0, wayBefore = 0, seenFailures = 0;
        float start = Feet.Y;
        for (trip.Ticks = 0; trip.Ticks < limit; trip.Ticks++)
        {
            NextTick();
            each?.Invoke(trip.Ticks);
            if (Details && Get<bool>(hands, "HasRoute")) lastMove = DescribeMove(hands);
            object now = Call(saria, "ReadRoamBody"), legs = Call(saria, "ReadRoamLegs", player, fairy);
            var arguments = new object[] { now, legs, speed, hurried, mayFly, Get<bool>(saria, "AvoidsWaterInRoam"), 0f };
            long before = Stopwatch.GetTimestamp();
            object keys = Call(travel, "Update", arguments);
            double ms = (Stopwatch.GetTimestamp() - before) * 1000.0 / Stopwatch.Frequency;
            if (Details && ms > 0.4) Console.WriteLine($"      slow {ms * 1000:F0} us, work {Get<int>(Get<object>(travel, "planner"), "work")}, flying {Get<bool>(Get<object>(travel, "planner"), "flying")}, state {Get<object>(Get<object>(travel, "planner"), "State")}, moves {Get<int>(Get<object>(travel, "planner"), "Count")}, tick {trip.Ticks}");
            planMs += ms; planTicks++;
            if (planTicks > 3000) { planTimes.Add(ms * 1000.0); if (ms > planWorst) planWorst = ms; }
            Set(saria, "roamKeys", keys);
            Set(saria, "roamSpeed", arguments[6]);
            object planner = Get<object>(travel, "planner");
            int work = Get<int>(planner, "work");
            if (work < workBefore || Get<object>(planner, "State").ToString() == "Idle" && workBefore > 0 && !counted) { planWork.Add(Math.Max(work, workBefore)); counted = true; }
            if (work < workBefore || Get<object>(planner, "State").ToString() == "Searching") counted = false;
            workBefore = work;
            bool jumpHeldBefore = Get<bool>(saria, "_linkCableJumpWasHeld");
            Call(saria, "ApplyFreeRoamMovement", player, fairy, true);
            Call(saria, "UpdateTraversalDoors");

            bool footed = Get<bool>(now, "Footed");
            if (footed) inARow = 0;
            if (Get<bool>(keys, "Jump") && !jumpHeldBefore) { trip.Jumps++; trip.MostJumpsInARow = Math.Max(trip.MostJumpsInARow, ++inARow); }
            if (Get<bool>(keys, "Flying")) trip.FlyTicks++;
            int way = Get<int>(keys, "X");
            if (way != 0 && wayBefore != 0 && way != wayBefore) trip.Turns++;
            if (way != 0) wayBefore = way;
            if (InTiles) trip.InTilesTicks++;
            if (body.velocity.LengthSquared() < 0.01f) trip.StillTicks++;
            int failures = Get<int>(travel, "failures");
            if (failures > seenFailures)
            {
                trip.Lost++;
                if (Details) Console.WriteLine($"      lost at tick {trip.Ticks} {Describe()} feet {Feet.X:F0}:{Feet.Y:F0} during {lastMove}");
            }
            seenFailures = failures;
            trip.Highest = Math.Max(trip.Highest, start - Feet.Y);
            if (Trace && trip.Ticks % 10 == 0) Console.WriteLine($"    {trip.Ticks} {Describe()} feet {Feet.X:F0}:{Feet.Y:F0} keys {way}{(Get<bool>(keys, "Jump") ? " jump" : "")}{(Get<bool>(keys, "Down") ? " down" : "")}{(Get<bool>(keys, "Flying") ? " fly " + Get<int>(keys, "FlyY") : "")} {(footed ? "footed" : "air")} move {Get<int>(hands, "index")}/{Get<int>(hands, "count")} plan {Get<object>(Get<object>(travel, "planner"), "State")} lost {failures}");
            if (Get<bool>(travel, "Arrived")) { trip.Reached = true; break; }
            if (Get<bool>(travel, "Blocked")) { trip.Blocked = true; break; }
        }
        return trip;
    }

    private static string lastMove = "";
    private static string DescribeMove(object hands)
    {
        object move = Get<Array>(hands, "moves").GetValue(Get<int>(hands, "index")), leap = Get<object>(move, "Leap");
        return $"{Get<object>(move, "Kind")} {Get<int>(move, "FromX")},{Get<int>(move, "FromY")} to {Get<int>(move, "X")},{Get<int>(move, "Y")}"
            + (Get<object>(move, "Kind").ToString() == "Leap" ? $" way {Get<sbyte>(leap, "Direction")} jumps {Get<byte>(leap, "Jumps")} hold {Get<byte>(leap, "Hold")}{(Get<bool>(leap, "Brakes") ? " brakes" : "")}" : "");
    }

    private static string Judge(in Trip trip)
    {
        if (Details) Console.WriteLine("    " + trip);
        return Verdict(trip);
    }

    private static readonly bool Details = Environment.GetEnvironmentVariable("ROAM_DETAILS") == "1";
    private static string Verdict(in Trip trip) => !trip.Reached ? trip.ToString() : trip.InTilesTicks > 0 ? $"inside tiles for {trip.InTilesTicks} ticks, {trip}"
        : trip.Lost > 2 ? "missed her way too often, " + trip : null;

    private static void RunBodyTasks()
    {
        if (Wants("course")) CourseBody();
        if (Wants("climb")) Climbing();
        if (Wants("gap")) Gaps();
        if (Wants("drop")) Drops();
        if (Wants("flight")) Flights();
        if (planTimes.Count > 0)
        {
            planTimes.Sort();
            planWork.Sort();
            Console.WriteLine($"{planWork.Count} plans, units of work: half below {planWork[planWork.Count / 2]}, 90 % below {planWork[planWork.Count * 9 / 10]}, 98 % below {planWork[planWork.Count * 98 / 100]}, most {planWork[^1]}.");
            double At(double share) => planTimes[(int)((planTimes.Count - 1) * share)];
            Console.WriteLine($"Planning and keys while she is under way, microseconds a tick: average {planTimes.Average():F1}, half below {At(0.5):F1}, 99 % below {At(0.99):F0}, 99.9 % below {At(0.999):F0}, worst {planWorst * 1000:F0} (with the reflection of this test, {GC.CollectionCount(0)} collections).");
        }
    }

    private static IList Exercises => (IList)Mod.GetType("SariaMod.SubWorlds.TrainingDimensionSession", true).GetField("Exercises", All).GetValue(null);
    private static readonly Type Course = Mod.GetType("SariaMod.SubWorlds.TrainingDimensionCourse", true);

    private static void BuildCourse()
    {
        NewWorld((int)Course.GetField("Width", All).GetRawConstantValue(), (int)Course.GetField("Height", All).GetRawConstantValue());
        typeof(WorldGen).GetField("_genRand", All).SetValue(null, new UnifiedRandom(7429103));
        WorldGen.gen = WorldGen.noTileActions = true;
        Course.GetMethod("Build", All).Invoke(null, null);
        WorldGen.gen = WorldGen.noTileActions = false;
    }

    // The course names places by the tile a player's middle is in.
    private static Point Footing(Vector2 middle)
    {
        int x = (int)MathF.Floor((middle.X + 8f) / 16f), y = (int)(middle.Y / 16f) + 1;
        object tiles = Activator.CreateInstance(Inside("SariaRoamTiles"), true);
        Call(tiles, "Begin", x, y, false);
        for (int off = 0; off <= 3; off++)
            foreach (int side in new[] { off, -off })
            {
                var arguments = new object[] { x + side, y, 14, 0 };
                if ((bool)Call(tiles, "TryGround", arguments)) return new Point(x + side, (int)arguments[3]);
            }
        return new Point(x, y);
    }

    private static bool HasFooting(Point place)
    {
        object tiles = Activator.CreateInstance(Inside("SariaRoamTiles"), true);
        Call(tiles, "Begin", place.X, place.Y, false);
        return (bool)Call(tiles, "CanStay", place.X, place.Y);
    }

    private static string Picture(int left, int top, int right, int bottom, params Point[] marks)
    {
        var text = new System.Text.StringBuilder();
        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                int mark = Array.IndexOf(marks, new Point(x, y));
                Tile tile = GameMain.tile[x, y];
                text.Append(mark >= 0 ? (char)('A' + mark) : tile.HasTile && GameMain.tileSolidTop[tile.TileType] ? '-'
                    : tile.HasTile && GameMain.tileSolid[tile.TileType] ? tile.TileType == TileID.ClosedDoor ? 'D' : tile.BlockType == BlockType.Solid ? '#' : '/' : tile.LiquidAmount > 60 ? '~' : '.');
            }
            text.AppendLine($"  {y}");
        }
        return text.ToString();
    }

    private static void CourseBody()
    {
        Begin("course", "David's training course: the way to every one of its places, with her own legs or powers.");
        BuildCourse();
        for (int i = 0; i < Exercises.Count; i++)
        {
            if (Environment.GetEnvironmentVariable("ROAM_ONE") is { } one && one != i.ToString()) continue;
            object exercise = Exercises[i];
            int form = Get<int>(exercise, "Form");
            var from = (Vector2)Course.GetMethod("SectionStart", All).Invoke(null, new object[] { i });
            var to = (Vector2)Course.GetMethod("Point", All).Invoke(null, new object[] { Get<int>(exercise, "X"), Get<int>(exercise, "Y") });
            Point start = Footing(from), goal = Footing(to);
            Task($"{i} {Get<string>(exercise, "Objective")}", () =>
            {
                NewSaria(start, Math.Max(form, 0));
                // One of his points hangs in the open air, where his simulated player flies past.
                Trip trip = Travel(goal, 1, 6000, hover: !HasFooting(goal));
                if (Details && !trip.Reached || Trace) Console.WriteLine(Picture(Math.Min(start.X, goal.X) - 8, Math.Min(start.Y, goal.Y) - 14, Math.Max(start.X, goal.X) + 8, Math.Max(start.Y, goal.Y) + 9, start, goal));
                if (Details) Console.WriteLine($"    {i}: {start.X},{start.Y} to {goal.X},{goal.Y}");
                return Judge(trip);
            });
        }
    }

    private static void Climbing()
    {
        Begin("climb", "Walls from one to twenty tiles, both ways: a step is walked, a low wall takes one jump, a high one several, and only what no jump reaches is flown.");
        for (int height = 1; height <= 20; height++)
            foreach (int way in new[] { 1, -1 })
                Task($"{height} tiles {(way > 0 ? "right" : "left")}", () =>
                {
                    NewWorld(200, 160);
                    Block(5, 120, 195, 158);
                    if (way > 0) Block(100, 120 - height, 195, 119); else Block(5, 120 - height, 99, 119);
                    NewSaria(new Point(100 - way * 14, 120), 0, way);
                    Trip trip = Travel(new Point(100 + way * 6, 120 - height));
                    if (Judge(trip) is { } problem) return problem;
                    int needed = height <= 1 ? 0 : height <= 5 ? 1 : height <= 11 ? 2 : 3;
                    if (height <= 16 && trip.FlyTicks > 0) return "flew where a jump is enough, " + trip;
                    if (trip.MostJumpsInARow > needed) return $"took {trip.MostJumpsInARow} jumps where {needed} are enough, {trip}";
                    return null;
                });
    }

    private static void Gaps()
    {
        Begin("gap", "Pits from two to forty tiles wide: she jumps across what she can, lands with room to spare and does not fall in.");
        for (int width = 2; width <= 40; width += width < 20 ? 1 : 4)
            foreach (int way in new[] { 1, -1 })
                Task($"{width} tiles {(way > 0 ? "right" : "left")}", () =>
                {
                    NewWorld(260, 160);
                    Block(5, 80, 255, 158);
                    Open(130 - width / 2, 80, 130 - width / 2 + width - 1, 150);
                    NewSaria(new Point(130 - way * (width / 2 + 16), 80), 0, way);
                    float lowest = 0f;
                    Trip trip = Travel(new Point(130 + way * (width / 2 + 9), 80), 1, 3000, 0f, true, true, _ => lowest = Math.Max(lowest, Feet.Y));
                    if (Judge(trip) is { } problem) return problem;
                    if (lowest > 80 * 16 + 40) return $"dropped {lowest - 80 * 16:F0} px into it, {trip}";
                    if (width <= 18 && trip.FlyTicks > 0) return "flew where a jump is enough, " + trip;
                    return trip.MostJumpsInARow > (width <= 7 ? 1 : width <= 13 ? 2 : 3) ? "too many jumps, " + trip : null;
                });
    }

    private static void Drops()
    {
        Begin("drop", "Ledges from two to forty tiles high: she steps off and lands instead of floating down or looking for another way.");
        for (int height = 2; height <= 40; height += height < 12 ? 1 : 7)
            foreach (int way in new[] { 1, -1 })
                Task($"{height} tiles {(way > 0 ? "right" : "left")}", () =>
                {
                    NewWorld(200, 160);
                    Block(5, 120, 195, 158);
                    if (way > 0) Block(5, 120 - height, 100, 119); else Block(100, 120 - height, 195, 119);
                    NewSaria(new Point(100 - way * 9, 120 - height), 0, way);
                    Trip trip = Travel(new Point(100 + way * 12, 120));
                    return Judge(trip) ?? (trip.FlyTicks > 0 || trip.Jumps > 0 ? "did more than step off, " + trip : null);
                });
    }

    private static void Flights()
    {
        Begin("flight", "One flight is planned once, also when it ends a little above the ground. In the real game she hung in the air and planned the same way again every tick.");
        for (int above = 0; above <= 5; above++)
            foreach (int wall in new[] { 0, 4 })
                Task($"to a place {above} tiles above the ground{(wall > 0 ? ", over a wall" : "")}", () =>
                {
                    NewWorld(200, 160);
                    Block(5, 100, 195, 158);
                    if (wall > 0) Block(97, 100 - wall, 98, 99);
                    NewSaria(new Point(90, 100));
                    int plans = 0;
                    Trip trip = Travel(new Point(108, 100 - above), 1, 600, each: _ => plans = Math.Max(plans, Get<int>(travel, "plansFromHere")), fly: true);
                    return Judge(trip) ?? (plans > 3 ? $"planned {plans} times on the same spot, {trip}" : null);
                });

        // On a hilltop of the real game her owner's pace changed twice around her take-off. She landed on top, went all the way back down and jumped again.
        int[] hilltop = { 90, 90, 90, 90, 90, 91, 91, 91, 92, 92, 92, 92, 93, 93, 93, 94, 95, 95, 96, 96, 97, 98, 99, 99, 102, 102, 104, 106 };
        int TakeOff(int changeAt, out float back)
        {
            NewWorld(400, 200);
            Block(5, 93, 200, 195);
            for (int i = 0; i < hilltop.Length; i++) Block(201 + i, hilltop[i], 201 + i, 195);
            Block(201 + hilltop.Length, 108, 390, 195);
            NewSaria(new Point(184, 93));
            int takeOff = -1;
            float highest = 0f, furthestBack = 0f;
            Trip trip = Travel(new Point(219, 95), 1, 700, each: tick =>
            {
                if (takeOff < 0 && Get<bool>(Get<object>(travel, "hands"), "Leaping")) takeOff = tick;
                if (tick == changeAt) Call(travel, "GoTo", new Point(204, 90), 1, false, false);
                if (tick == changeAt + 12) Call(travel, "GoTo", new Point(217, 94), 1, false, false);
                if (Feet.X < 197 * 16) return;
                highest = Math.Max(highest, Feet.X);
                furthestBack = Math.Max(furthestBack, highest - Feet.X);
            });
            back = furthestBack;
            return trip.Reached ? takeOff : -2;
        }
        Task("a new goal in the moment she takes off never leads her back to where she took off", () =>
        {
            int takeOff = TakeOff(-1, out _);
            if (takeOff < 0) return "did not get up the hill";
            string backs = "";
            for (int change = takeOff - 12; change <= takeOff + 20; change++)
            {
                if (TakeOff(change, out float back) == -2) return $"did not arrive with a new goal {change - takeOff} ticks after taking off";
                if (back > 24f) backs += $" {change - takeOff}:{back:F0}px";
            }
            return backs == "" ? null : "went back with a new goal at" + backs;
        });
    }
}
