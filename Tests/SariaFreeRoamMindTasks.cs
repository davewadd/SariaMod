using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

// Her behaviour with her mind switched on: how she keeps her owner company, gets through houses, caves and water,
// and what she stays away from. What she does alone, in danger and in special states is in SariaFreeRoamLifeTasks.cs.
internal static partial class SariaFreeRoamRuntimeTests
{
    private static readonly Type OrderType = Inside("SariaRoamOrder");
    private static Player followed;
    private static bool enemyInAim, thinkingPaused;
    private static Vector2 enemyAim;

    private static void RunMindTasks()
    {
        if (Wants("company")) Company();
        if (Wants("follow")) FollowTheCourse();
        if (Wants("house")) Houses();
        if (Wants("cave")) Caves();
        if (Wants("water")) Waters();
        if (Wants("hazard")) Hazards();
        if (Only.Contains("cost")) Costs();
        if (Wants("senses")) SensesTasks();
        if (Wants("danger")) Danger();
        if (Wants("bullets") || Wants("boss") || Wants("ruin") || Wants("gauntlet")) Extreme();
        if (Wants("alone")) Alone();
        if (Wants("state")) States();
        if (Wants("network")) Network();
    }

    // --- One tick of her, in the order Saria.AI has ---

    private static void Order(string order) => Call(saria, "SetRoamOrder", Enum.Parse(OrderType, order));
    private static object Mind => Get<object>(saria, "roamMind");
    private static string Wish => Mind == null ? "none" : Get<object>(Mind, "Wish").ToString();
    private static bool Footed => Get<bool>(Call(saria, "ReadRoamBody"), "Footed");
    private static int KeyX => Get<int>(Get<object>(saria, "roamKeys"), "X");

    private static void Live()
    {
        NextTick();
        Call(saria, "UpdateFreeRoam", player, followed, fairy, true, thinkingPaused, enemyInAim, enemyAim);
        MoveBody();
    }

    // With ROAM_DUMP=<folder> every tick and the world around it are written down, to draw her way afterwards.
    private static readonly string Dump = Environment.GetEnvironmentVariable("ROAM_DUMP");
    private static readonly System.Text.StringBuilder dumped = new();
    private static void DumpTick() => dumped.Append(FormattableString.Invariant($"{Feet.X:F0} {Feet.Y:F0} {followed.Center.X:F0} {followed.Center.Y + 21f:F0} {Wish} {(Get<bool>(Get<object>(saria, "roamKeys"), "Flying") ? 1 : 0)} {body.spriteDirection}\n"));

    // Everything of a tick after her mind has decided.
    private static void MoveBody()
    {
        if (Dump != null) DumpTick();
        // What Saria.AI makes of her states before she moves.
        bool blocked = (bool)Call(saria, "IsKeyMovementBlocked");
        bool still = Math.Abs(body.velocity.X) < 0.5f && Math.Abs(body.velocity.Y) < 0.5f;
        bool rests = Get<int>(saria, "MoveTimer") >= 275 && Math.Abs(body.velocity.X) <= 0.5f && Vector2.Distance(body.Center, followed.Center) <= 180f && !enemyInAim;
        saria.CanMove = blocked || rests ? 0 : 1;
        if (thinkingPaused) { body.velocity = Vector2.Zero; return; }
        Call(saria, "ApplyFreeRoamMovement", player, fairy, true);
        Call(saria, "UpdateTraversalDoors");
        Call(saria, "TickUniversalDirectionFlipCooldown");
        Set(saria, "MoveTimer", still ? Math.Min(4999, Get<int>(saria, "MoveTimer") + 2) : 0);
        if (Get<int>(saria, "MoveTimer") == 0) saria.Sleep = false;
    }

    // --- Her owner, with plain player movement ---

    private static int ownerHold;
    private static Point OwnerAt => new Point((int)MathF.Floor((player.Center.X + 8f) / 16f), (int)MathF.Floor((player.Bottom.Y + 0.6f) / 16f));
    private static void PutOwner(int x, int y) { player.position = new Vector2(x * 16f - 10f, y * 16f - 42f); player.velocity = Vector2.Zero; ownerHold = 0; }
    private static bool OwnerStands => player.velocity.Y == 0f && Collision.SolidCollision(player.position + new Vector2(0f, 42f), 20, 4, true);

    /// <summary>Her owner presses keys: a direction, jump, down. The speed is what their boots allow.</summary>
    private static void OwnerKeys(int x, bool jump = false, bool down = false, float speed = 3f)
    {
        Vector2 v = player.velocity;
        if (x == 0) v.X = Math.Abs(v.X) <= 0.2f ? 0f : v.X - Math.Sign(v.X) * 0.2f;
        else if (v.X * x < speed) v.X = Math.Min(speed, v.X * x + (v.X * x < 0f ? 0.28f : v.X * x < 3f ? 0.08f : 0.016f)) * x;   // boots take their time
        else v.X = Math.Max(speed, v.X * x - 0.2f) * x;
        if (jump && OwnerStands) { v.Y = -5.01f; ownerHold = 15; }
        else if (jump && ownerHold > 0) { v.Y = -5.01f; ownerHold--; }
        else ownerHold = 0;
        v.Y = Math.Min(10f, v.Y + 0.4f);
        Vector2 position = player.position;
        float stepSpeed = 0f, offset = 0f;
        if (!down) Collision.StepUp(ref position, ref v, 20, 42, ref stepSpeed, ref offset);
        v = Collision.TileCollision(position, v, 20, 42, down, down);
        Vector4 slope = Collision.SlopeCollision(position + v, v, 20, 42, 0f, down);
        player.position = new Vector2(slope.X, slope.Y);
        player.velocity = new Vector2(slope.Z, slope.W);
        if (x != 0) player.direction = x;
    }

    private static void OwnerFlies(Vector2 speed)
    {
        player.velocity = speed;
        player.position += speed;
        if (speed.X != 0f) player.direction = Math.Sign(speed.X);
    }

    // --- What a person watching her would notice ---

    private sealed class Watch
    {
        internal int Ticks, Faces, QuickFaces, Starts, QuickStarts, Turns, QuickTurns, InBlocks, Flying, Jumps, Still, LongestStill, TouchTicks, LongestAway;
        internal float Farthest, Nearest = float.MaxValue, PastOwner;
        private int face = body.spriteDirection, faceAt = -999, moveAt = -999, way, wayAt = -999, away;
        private bool moving, jumped;
        internal float AwayRange = 14f * 16f;

        internal void See()
        {
            Ticks++;
            allTicks++;
            if (InTiles && Trace) Console.WriteLine($"    in tiles {Ticks} {Describe()} feet {Feet.X:F1}:{Feet.Y:F1}");
            if (Trace && body.spriteDirection != face)
                Console.WriteLine($"    look {Ticks} now {body.spriteDirection} key {KeyX} facing {(Mind == null ? null : Get<int?>(Mind, "Facing"))} speed {body.velocity.X:F2} {Wish} move {Get<int>(Get<object>(Get<object>(Mind, "travel"), "hands"), "index")}/{Get<int>(Get<object>(Get<object>(Mind, "travel"), "hands"), "count")}");
            if (body.spriteDirection != face) { Faces++; if (Ticks - faceAt < 24) { QuickFaces++; Twitch("face"); } faceAt = Ticks; face = body.spriteDirection; }
            // A jump, a drop or a flight explains a stop before it. Without one, a quick change on level ground is a jerk.
            if (!Footed || Get<bool>(Get<object>(saria, "roamKeys"), "Flying")) { airAt = Ticks; doubtful.Clear(); if (InShaft()) shaftTurns.Clear(); }
            while (doubtful.Count > 0 && Ticks - doubtful.Peek() > 30) { doubtful.Dequeue(); QuickStarts++; Twitch("start"); }
            while (shaftTurns.Count > 0 && Ticks - shaftTurns.Peek() > 30) { shaftTurns.Dequeue(); QuickTurns++; Twitch("turn"); }
            bool moves = Math.Abs(body.velocity.X) > (moving ? 0.3f : 0.9f);
            if (moves != moving) { Starts++; if (Ticks - moveAt < 20 && airAt < moveAt && OnLevelGround()) doubtful.Enqueue(Ticks); moveAt = Ticks; moving = moves; }
            int goes = Math.Abs(body.velocity.X) > 0.8f ? Math.Sign(body.velocity.X) : 0;
            if (goes != 0 && goes != way)
            {
                if (way != 0) { Turns++; if (Ticks - wayAt < 45 && !(airAt >= wayAt && InShaft())) shaftTurns.Enqueue(Ticks); }
                way = goes;
                wayAt = Ticks;
            }
            if (InTiles) InBlocks++;
            object keys = Get<object>(saria, "roamKeys");
            if (Get<bool>(keys, "Flying")) Flying++;
            bool jump = Get<bool>(keys, "Jump");
            if (jump && !jumped) Jumps++;
            jumped = jump;
            if (body.velocity.LengthSquared() < 0.04f) { Still++; run++; LongestStill = Math.Max(LongestStill, run); } else run = 0;
            bool teleports = Get<int>(saria, "_inWallTeleportTimer") > 0;
            if (teleports && !teleported) Teleports++;
            teleported = teleports;
            float distance = Vector2.Distance(Middle, followed.Center);
            if (distance > AwayRange) CountLostTime(teleports);
            Farthest = Math.Max(Farthest, distance);
            Nearest = Math.Min(Nearest, distance);
            away = distance > AwayRange ? away + 1 : 0;
            LongestAway = Math.Max(LongestAway, away);
        }
        // How calm she is over all tasks together, and what she is busy with when she is not.
        internal static long allTicks;
        internal static readonly Dictionary<string, int> twitches = new();
        private static void Twitch(string kind)
        {
            string what = $"{kind} {Wish}{(Mind != null && Get<bool>(Get<object>(Mind, "reflexes"), "Active") ? " dodging" : "")} {group}";
            twitches[what] = twitches.GetValueOrDefault(what) + 1;
        }

        internal int Teleports;
        private bool teleported;
        private readonly Dictionary<string, int> lostTime = new();

        // What she does while she is far from her owner: that is where the time goes.
        private void CountLostTime(bool teleports)
        {
            object travel = Mind == null ? null : Get<object>(Mind, "travel");
            bool still = body.velocity.LengthSquared() < 0.1f, route = travel != null && Get<bool>(Get<object>(travel, "hands"), "HasRoute");
            string what = teleports ? "teleporting" : Get<bool>(Get<object>(saria, "roamKeys"), "Flying") ? still ? "hanging in the air" : "flying"
                : !still ? Footed ? "walking" : "jumping or falling" : route ? "standing with a route" : travel != null && Get<bool>(travel, "Planning") ? "planning" : travel != null && Get<bool>(travel, "Arrived") ? "arrived too early" : "standing without a route";
            what = Wish + " " + what;
            lostTime[what] = lostTime.GetValueOrDefault(what) + 1;
        }
        internal string LostTime => string.Join(", ", lostTime.OrderByDescending(p => p.Value).Take(6).Select(p => $"{p.Value} {p.Key}"));

        private int run, airAt = -999;
        private readonly Queue<int> doubtful = new(), shaftTurns = new();

        private static bool OnLevelGround()
        {
            Point at = At;
            for (int x = at.X - 3; x <= at.X + 2; x++)
                if (!Holds(x, at.Y) || Holds(x, at.Y - 1)) return false;
            return true;
        }

        // Walls on both sides with at most four tiles between them.
        private static bool InShaft()
        {
            int open = 0;
            for (int x = At.X; x < At.X + 5 && !IsWall(x, At.Y - 2); x++) open++;
            for (int x = At.X - 1; x > At.X - 6 && !IsWall(x, At.Y - 2); x--) open++;
            return open <= 4;
        }

        public override string ToString() => $"farthest {Farthest / 16f:F1} tiles, longest away {LongestAway} ticks, {Starts} starts and stops ({QuickStarts} quick), {Turns} turns ({QuickTurns} quick), {Faces} looks the other way ({QuickFaces} quick), {Jumps} jumps, {Flying} flying, {InBlocks} in tiles, {Teleports} teleports, {Wish} {Describe()}, owner at {OwnerPlaceText}{(LongestAway > 60 ? "; while away: " + LostTime : "")}";
    }

    private static string OwnerPlaceText => $"{followed.Center.X / 16f:F0},{(followed.Center.Y + 21f) / 16f:F0}";
    private static Vector2 Middle => new Vector2(Feet.X, Feet.Y - 21f);
    private static float Apart => Vector2.Distance(Middle, followed.Center) / 16f;

    /// <summary>Lets both live for some time. The script moves her owner or whatever else there is.</summary>
    private static Watch Run(int ticks, Action<int> script = null, Action<int> after = null)
    {
        var watch = new Watch();
        for (int tick = 0; tick < ticks; tick++)
        {
            script?.Invoke(tick);
            Live();
            watch.See();
            after?.Invoke(tick);
            Follow(tick);
        }
        return watch;
    }

    private static void Follow(int tick)
    {
        if (!Trace || tick % TraceEvery != 0) return;
        Console.WriteLine($"    {tick} {Wish} {Describe()} feet {Feet.X:F0}:{Feet.Y:F0} keys {KeyX} owner {OwnerPlaceText} speed {followed.velocity.X:F1}:{followed.velocity.Y:F1} to {Get<object>(Get<object>(Mind, "travel"), "place")} {(Get<bool>(Get<object>(Mind, "travel"), "arrived") ? "arrived" : "")}{(Get<bool>(Get<object>(Mind, "travel"), "Blocked") ? "blocked" : "")} {(Footed ? "" : "no footing")} {(Get<bool>(Get<object>(saria, "roamKeys"), "Flying") ? "flying" : "")} failures {Get<int>(Get<object>(Mind, "travel"), "failures")} move {Get<int>(Get<object>(Get<object>(Mind, "travel"), "hands"), "index")}/{Get<int>(Get<object>(Get<object>(Mind, "travel"), "hands"), "count")} {(Get<bool>(saria, "_waterSurfaceHeld") ? "surface" : "")}");
    }

    /// <summary>Until she has come to them and stood there for a moment. After a while of nothing going on she looks around on her own, which is another matter.</summary>
    private static Watch RunUntilNear(int limit, Action<int> script, Action<int> after = null)
    {
        int near = 0, until = limit;
        var watch = new Watch();
        for (int tick = 0; tick < until; tick++)
        {
            script(tick);
            Live();
            watch.See();
            after?.Invoke(tick);
            Follow(tick);
            near = tick > 30 && Apart < 7f && body.velocity.LengthSquared() < 0.05f && followed.velocity.LengthSquared() < 0.01f ? near + 1 : 0;
            if (near >= 50) break;
        }
        return watch;
    }

    private static int leaderWaited;

    /// <summary>Her owner goes to a place along a way a player can take, through the air where they would jump or climb.</summary>
    private static Action<int> Lead(Point to, float speed = 3f, float waitsAt = 0f)
    {
        leaderWaited = 0;
        List<Vector2> route = SariaPathfinder.FindPath(player.Center, new Vector2(to.X * 16f, to.Y * 16f - 24f), 2, 3, 400, true)
            ?? throw new InvalidOperationException($"no way for her owner from {OwnerAt} to {to}");
        int step = 0;
        return _ =>
        {
            if (waitsAt > 0f && Apart > waitsAt) { leaderWaited++; player.velocity = Vector2.Zero; return; }
            Vector2 at = player.Center;
            // Never further than their speed in one tick.
            for (float left = speed; left > 0.01f && step < route.Count;)
            {
                Vector2 next = route[step] + new Vector2(0f, 3f);
                float gap = Vector2.Distance(at, next);
                if (gap <= left) { at = next; step++; left -= gap; }
                else { at += Vector2.Normalize(next - at) * left; left = 0f; }
            }
            player.velocity = at - player.Center;
            if (Math.Abs(player.velocity.X) > 0.1f) player.direction = Math.Sign(player.velocity.X);
            player.Center = at;
        };
    }

    private static string Fail(string what, object watch) => $"{what}; {watch}";

    /// <summary>What is wrong with how she moves, whatever she wanted.</summary>
    private static string Clumsy(Watch watch, int quickTurns = 0, int quickFaces = 0, int quickStarts = 1)
    {
        if (watch.InBlocks > 0) return Fail("was inside tiles", watch);
        // Every task that asks this has a way she can walk, jump or fly.
        if (watch.Teleports > 0) return Fail("teleported where there was a way", watch);
        if (watch.QuickFaces > quickFaces) return Fail("flipped her direction twice within 0.4 seconds", watch);
        if (watch.QuickTurns > quickTurns) return Fail("ran one way and back again at once", watch);
        if (watch.QuickStarts > quickStarts + watch.Ticks / 600) return Fail("moves in jerks", watch);
        return null;
    }

    private static bool Holds(int x, int y) => GameMain.tile[x, y] is { HasTile: true } tile && (GameMain.tileSolid[tile.TileType] || GameMain.tileSolidTop[tile.TileType]);
    private static bool IsWall(int x, int y) => Holds(x, y) && !GameMain.tileSolidTop[GameMain.tile[x, y].TileType];

    /// <summary>Stands well: on her feet, not on an edge, not with her nose to a wall.</summary>
    private static string StandsBadly()
    {
        if (!Footed) return "does not stand on anything";
        Point at = At;
        bool Ground(int x) => Holds(x, at.Y) || Holds(x, at.Y + 1) || Holds(x, at.Y - 1);
        if (!Ground(at.X - 1) || !Ground(at.X)) return $"stands on an edge at {at.X},{at.Y}";
        return IsWall(at.X - 2, at.Y - 2) || IsWall(at.X + 1, at.Y - 2) ? $"stands right against a wall at {at.X},{at.Y}" : null;
    }

    private static void Flat(int width = 400, int floor = 100)
    {
        NewWorld(width, 200);
        Block(5, floor, width - 5, 195);
    }

    private static void Together(int sariaX, int ownerX, int y, int form = 0, string order = "WithOwner", int facing = 1)
    {
        NewSaria(new Point(sariaX, y), form, facing);
        followed = player;
        enemyInAim = thinkingPaused = false;
        player.selectedItem = 0;
        PutOwner(ownerX, y);
        GameMain.dayTime = true;
        Order(order);
    }

    // --- Company ---

    private static void Company()
    {
        Begin("company", "Keeping her owner company the way a friend does: near but not glued to them, calm while they stand, no running past and back.");
        foreach (int away in new[] { 12, 25, 60 })
            foreach (int side in new[] { -1, 1 })
                Task($"comes over from {away} tiles on the {(side < 0 ? "left" : "right")} and stays on that side", () =>
                {
                    Flat();
                    Together(200 + side * away, 200, 100, facing: side);
                    Watch coming = RunUntilNear(240 + away * 8, _ => OwnerKeys(0));
                    if (Apart is > 8f or < 1.4f) return Fail($"ended {Apart:F1} tiles away", coming);
                    if (Math.Sign(Feet.X - player.Center.X) != side) return Fail("went past to the other side", coming);
                    return Clumsy(coming) ?? StandsBadly();
                });
        foreach (float speed in new[] { 1.3f, 3f, 5.5f })
            foreach (int way in new[] { 1, -1 })
                Task($"walks along at speed {speed} to the {(way > 0 ? "right" : "left")}", () =>
                {
                    Flat(900);
                    Together(450 - way * 154, 450 - way * 150, 100, facing: way);
                    player.accRunSpeed = Math.Max(3f, speed);
                    float ahead = 0f;
                    Run(90, _ => OwnerKeys(way, speed: speed));
                    Watch watch = Run(600, _ => OwnerKeys(way, speed: speed), _ => ahead = Math.Max(ahead, (Feet.X - player.Center.X) * way));
                    if (watch.Farthest > (10f + speed * 1.2f) * 16f) return Fail("fell behind", watch);
                    if (ahead > 7f * 16f) return Fail($"ran {ahead / 16f:F1} tiles ahead", watch);
                    if (watch.Turns > 0) return Fail("turned around while they walked straight on", watch);
                    if (watch.Starts > 3) return Fail("stopped and started while they walked evenly", watch);
                    return Clumsy(watch);
                });
        foreach (float speed in new[] { 1.3f, 3f, 5.5f })
            Task($"stops when they suddenly stop at speed {speed}", () =>
            {
                Flat(900);
                Together(146, 150, 100);
                player.accRunSpeed = Math.Max(3f, speed);
                Run(400, _ => OwnerKeys(1, speed: speed));
                Watch watch = Run(240, _ => OwnerKeys(0));
                if (Apart is > 8f or < 1.2f) return Fail($"ended {Apart:F1} tiles away", watch);
                if (watch.Turns > 1) return Fail("wavered after they stopped", watch);
                return Clumsy(watch) ?? StandsBadly();
            });
        foreach (int every in new[] { 45, 90, 200 })
            Task($"their turning around every {every / 60f:F1} seconds does not make her zigzag", () =>
            {
                Flat();
                Together(196, 200, 100);
                Run(120, _ => OwnerKeys(0));
                Watch watch = Run(1200, tick => OwnerKeys(tick / every % 2 == 0 ? 1 : -1));
                int theirs = 1200 / every;
                if (watch.Farthest > 13f * 16f) return Fail("fell behind", watch);
                if (watch.Turns > theirs) return Fail($"turned more often than their {theirs} times", watch);
                return Clumsy(watch, 1);
            });
        Task("they shuffle a tile back and forth while building, and she stays put", () =>
        {
            Flat();
            Together(196, 200, 100);
            Run(180, _ => OwnerKeys(0));
            Vector2 before = Feet;
            Watch watch = Run(220, tick => OwnerKeys(tick % 60 < 14 ? 1 : tick % 60 is >= 30 and < 44 ? -1 : 0));
            return Vector2.Distance(before, Feet) > 40f || watch.Starts > 2 ? Fail($"moved {Vector2.Distance(before, Feet):F0} px", watch) : Clumsy(watch);
        });
        Task("they jump on the spot, and she does not hop along", () =>
        {
            Flat();
            Together(196, 200, 100);
            Run(180, _ => OwnerKeys(0));
            Watch watch = Run(220, tick => OwnerKeys(0, tick % 60 < 16));
            return watch.Jumps > 1 || watch.Starts > 2 ? Fail("got restless", watch) : Clumsy(watch);
        });
        Task("they walk through her and a few steps on, and she does not dodge or circle", () =>
        {
            Flat();
            Together(204, 200, 100, facing: -1);
            Run(120, _ => OwnerKeys(0));
            Watch watch = Run(300, tick => OwnerKeys(tick < 60 ? 1 : 0));
            if (watch.Turns > 1) return Fail("turned about", watch);
            return Apart > 8f ? Fail($"ended {Apart:F1} tiles away", watch) : Clumsy(watch) ?? StandsBadly();
        });
        foreach (int width in new[] { 7, 12, 22 })
            Task($"stands with them on a platform of {width} tiles without stepping off its edge", () =>
            {
                Flat(400, 140);
                Platform(200, 199 + width, 100);
                Together(201, 200 + width / 2, 100);
                float lowest = 0f;
                Watch watch = RunUntilNear(300, _ => { OwnerKeys(0); lowest = Math.Max(lowest, Feet.Y); });
                string stands = width >= 12 ? StandsBadly() : Footed ? null : "does not stand";
                Watch later = Run(900, _ => OwnerKeys(0), _ => lowest = Math.Max(lowest, Feet.Y));
                return lowest > 1602f ? Fail("fell off", later) : stands ?? Clumsy(watch) ?? Clumsy(later);
            });
        foreach (int side in new[] { -1, 1 })
        {
            Task($"they stop at a cliff on the {(side < 0 ? "left" : "right")}, and she stays on the safe side", () =>
            {
                NewWorld(400, 200);
                if (side > 0) Block(5, 100, 200, 195); else Block(200, 100, 395, 195);
                Block(5, 160, 395, 195);
                Together(200 - side * 12, 200 - side * 1, 100, facing: side);
                float lowest = 0f;
                Watch watch = RunUntilNear(400, _ => { OwnerKeys(0); lowest = Math.Max(lowest, Feet.Y); });
                return lowest > 1602f ? Fail("stepped off", watch) : Apart > 8f ? Fail("stayed too far away", watch) : Clumsy(watch) ?? StandsBadly();
            });
            Task($"they stop in front of a wall on the {(side < 0 ? "left" : "right")}, and she finds a place beside them", () =>
            {
                Flat();
                if (side > 0) Block(203, 80, 240, 99); else Block(160, 80, 196, 99);
                Together(200 - side * 14, 200, 100, facing: side);
                Watch watch = RunUntilNear(400, _ => OwnerKeys(0));
                return Apart > 8f ? Fail("stayed too far away", watch) : Clumsy(watch) ?? StandsBadly();
            });
        }
        Task("over hills, walking behind them", () =>
        {
            NewWorld(700, 200);
            for (int x = 5; x < 695; x++) Block(x, 100 + (int)MathF.Round(5f * MathF.Sin(x / 11f) + 2f * MathF.Sin(x / 4.3f)), x, 195);
            int floor = 90; while (!GameMain.tile[60, floor].HasTile) floor++;
            Together(57, 60, floor - 1);
            PutSaria(StandNear(56, floor - 2).Value);
            Watch watch = Run(2400, _ => OwnerKeys(1, player.velocity.X == 0f && OwnerStands || ownerHold > 0));
            return watch.Farthest > 16f * 16f ? Fail("fell behind", watch) : watch.Flying > 0 ? Fail("flew over hills she can walk", watch) : watch.Turns > 2 ? Fail("turned back", watch) : Clumsy(watch, 1);
        });
        Task("they fly overhead for a moment, and she waits for them below", () =>
        {
            Flat();
            Together(196, 200, 100);
            Run(120, _ => OwnerKeys(0));
            Watch watch = Run(280, tick => { if (tick < 25) OwnerFlies(new Vector2(0.5f, -5f)); else OwnerKeys(0); });
            return watch.Flying > 0 ? Fail("took off for a short jump of theirs", watch) : Apart > 8f ? Fail("lost touch", watch) : Clumsy(watch);
        });
        Task("they stay up in the air, and she comes up to them", () =>
        {
            Flat(400, 150);
            Together(196, 200, 150);
            Watch watch = Run(900, tick => OwnerFlies(tick < 80 ? new Vector2(0f, -5f) : Vector2.Zero));
            return Apart > 8f ? Fail($"is still {Apart:F1} tiles away", watch) : Clumsy(watch, 1);
        });
        Task("they fly far ahead, and she keeps up", () =>
        {
            Flat(900, 150);
            Together(96, 100, 150);
            Watch watch = Run(1400, tick => { if (tick < 40) OwnerFlies(new Vector2(2f, -6f)); else if (tick < 640) OwnerFlies(new Vector2(4f, 0f)); else OwnerKeys(0); });
            return Apart > 9f ? Fail($"is still {Apart:F1} tiles away", watch) : watch.Farthest > 60f * 16f ? Fail("fell far behind", watch) : Clumsy(watch, 1);
        });
        Task("they fall down a shaft of 45 tiles, and she comes after them", () =>
        {
            Flat();
            Open(206, 100, 211, 145);
            Together(198, 202, 100);
            Watch watch = Run(1500, tick => OwnerKeys(tick is > 60 and < 160 && player.Center.X < 208 * 16 ? 1 : 0));
            return Apart > 8f ? Fail($"is still {Apart:F1} tiles away", watch) : Clumsy(watch, 1);
        });
        Task("they stand on a pillar 28 tiles high, and she joins them", () =>
        {
            Flat(400, 150);
            Block(200, 122, 209, 149);
            Together(185, 204, 122);
            PutSaria(new Point(185, 150));
            Watch watch = Run(1500, _ => OwnerKeys(0));
            return Apart > 8f ? Fail($"is still {Apart:F1} tiles away", watch) : Clumsy(watch, 1);
        });
        Task("she is not in their face: most places she picks are not right in front of them", () =>
        {
            int inFront = 0;
            for (int i = 0; i < 10; i++)
            {
                Flat();
                Together(i % 2 == 0 ? 180 : 220, 200, 100);
                player.direction = i % 2 == 0 ? 1 : -1;
                RunUntilNear(400, _ => OwnerKeys(0));
                if ((Feet.X - player.Center.X) * player.direction > 0 && Apart < 5f) inFront++;
                if (Apart < 1.4f) return $"stood on top of them, {Apart:F1} tiles away";
            }
            return inFront > 3 ? $"stood right in front of them {inFront} of 10 times" : null;
        });
    }

    // --- David's course, walked by a simulated player as in TrainingDimensionSession ---

    private static void FollowTheCourse()
    {
        Begin("follow", "David's course as he uses it: a player walks his way, waits when she is far behind, and she follows with her own mind and rests near them.");
        BuildCourse();
        for (int i = 0; i < Exercises.Count; i++)
        {
            object exercise = Exercises[i];
            if (Get<int>(exercise, "Enemy") != 0) continue;     // these are in the danger group
            if (Environment.GetEnvironmentVariable("ROAM_ONE") is { } one && one != i.ToString()) continue;
            int number = i;
            Task($"{i} {Get<string>(exercise, "Objective")}", () => FollowExercise(exercise, number));
        }
    }

    private static string FollowExercise(object exercise, int number)
    {
        var from = (Vector2)Course.GetMethod("SectionStart", All).Invoke(null, new object[] { number });
        var to = (Vector2)Course.GetMethod("Point", All).Invoke(null, new object[] { Get<int>(exercise, "X"), Get<int>(exercise, "Y") });
        float pace = Get<float>(exercise, "Speed");
        List<Vector2> route = SariaPathfinder.FindPath(from, to, 2, 3, 200, true);
        if (route == null) return "the course has no way for the player there";
        NewSaria(Footing(from), Math.Max(0, Get<int>(exercise, "Form")));
        followed = new Player { width = 20, height = 42, direction = 1, active = true, statLife = 400, statLifeMax2 = 400 };
        Vector2 dot = from;
        followed.Center = dot;
        player.Center = dot;
        enemyInAim = thinkingPaused = false;
        Order("WithOwner");
        int step = Math.Min(1, route.Count - 1), waited = 0, waits = 0, limit = 1500 + (int)(route.Count * 16f / pace * 2.2f);
        Vector2 Nav() => body.Center + new Vector2(0f, 18f);
        var watch = new Watch();
        bool there = false;
        for (int tick = 0; tick < limit && !there; tick++)
        {
            Vector2 before = dot;
            if (Vector2.Distance(Nav(), dot) > 320f) waits++;
            else
            {
                while (step < route.Count && Vector2.Distance(dot, route[step]) <= pace) dot = route[step++];
                if (step < route.Count) dot += Vector2.Normalize(route[step] - dot) * pace;
            }
            followed.velocity = dot - before;
            followed.Center = player.Center = dot;
            if (followed.velocity.X != 0f) followed.direction = Math.Sign(followed.velocity.X);
            Live();
            if (tick > 60) watch.See();     // they start in the same spot, so she first makes room
            if (Trace && tick % TraceEvery == 0) Console.WriteLine($"    {tick} {Wish} {Describe()} keys {KeyX} owner {OwnerPlaceText} to {Get<object>(Get<object>(Mind, "travel"), "place")}");
            there = step >= route.Count && Vector2.Distance(Nav(), dot) <= 120f;
        }
        followed.velocity = Vector2.Zero;
        if (!there) return Fail($"did not get within 120 px, {Vector2.Distance(Nav(), dot):F0} px away, waited for {waits} ticks", watch);
        if (watch.Teleports > 0) return Fail("teleported where there was a way", watch);
        if (waits > 600) return Fail($"kept them waiting for {waits} ticks", watch);
        // Ladders, ledges and doors make anyone hesitate once, so a little more is fine here.
        if (Clumsy(watch, 2, 1, 2) is { } clumsy) return clumsy;

        string objective = Get<string>(exercise, "Objective");
        bool stays = objective.StartsWith("Stay") || objective.StartsWith("Wait") || objective.StartsWith("Wander") || objective.Contains("rest") || objective.Contains("wait") || objective.Contains("settle");
        if (!stays) return null;
        var rest = new Watch();
        int near = 0, ticks = Math.Min(1200, Get<int>(exercise, "Wait"));
        for (int tick = 0; tick < ticks; tick++)
        {
            Live();
            rest.See();
            if (Vector2.Distance(Nav(), dot) <= 200f) near++;
            if (Trace && tick % TraceEvery == 0) Console.WriteLine($"    rest {tick} {Wish} {Describe()} keys {KeyX} to {Get<object>(Get<object>(Mind, "travel"), "place")}");
        }
        waited = ticks;
        if (near < waited * 0.6f) return Fail($"was near them only {near * 100 / waited}% of the wait", rest);
        if (rest.Farthest > 22f * 16f) return Fail("wandered off", rest);
        if (rest.Starts > waited / 90) return Fail("did not come to rest", rest);
        return Clumsy(rest);
    }
}
