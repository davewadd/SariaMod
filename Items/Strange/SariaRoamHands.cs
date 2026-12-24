using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    /// <summary>The keys Saria holds this tick, the same ones a player has.</summary>
    internal struct RoamButtons
    {
        internal int X;         // -1 left, 1 right
        internal bool Down, Jump;
        internal int FlyY;      // only while flying: -1 up, 1 down
        internal bool Flying;   // she carries herself with her powers instead of falling
        internal bool Any => X != 0 || Down || Jump || FlyY != 0;
    }

    /// <summary>What her hands need to know about her own body.</summary>
    internal readonly struct RoamBody
    {
        internal readonly float X, Feet, SpeedX, SpeedY;
        internal readonly bool Grounded, Swimming;
        /// <summary>Jumps she still has before she has to touch the ground, and whether the key is still down from the last one.</summary>
        internal readonly int JumpsLeft;
        internal readonly bool JumpHeld;

        internal RoamBody(float x, float feet, Vector2 velocity, bool grounded, bool swimming, int jumpsLeft, bool jumpHeld)
        {
            X = x; Feet = feet; SpeedX = velocity.X; SpeedY = velocity.Y; Grounded = grounded; Swimming = swimming;
            JumpsLeft = jumpsLeft; JumpHeld = jumpHeld;
        }

        internal bool Footed => Grounded || Swimming;
        internal int Column => (int)MathF.Floor((X + 8f) / 16f);
        internal int Row => (int)MathF.Floor((Feet + 0.6f) / 16f);
    }

    internal enum RoamProgress : byte { Resting, Moving, Arrived, Lost }

    /// <summary>
    /// Follows a route by pressing keys, with a person's timing: keys stay down for a few ticks, she takes
    /// off a little early instead of on the last pixel, looks before a big jump, and steers in the air
    /// toward the place she wants to land on.
    /// </summary>
    internal sealed class SariaRoamHands
    {
        private const int StuckTicks = 45, ThinkTwiceTicks = 28;
        private const float StuckDistance = 10f;
        private static readonly int[] NearestFirst = { 0, -1, 1 };

        private RoamMove[] moves = new RoamMove[32];
        private int count, index;
        private bool leaping;
        private int leapTicks, jumpsDone, keyTicks, keyRest;
        private float takeOffEarly;
        private int pause, lookedBeforeMove = -1, turnRest, lastDirection, sinceTurn;
        private int stuckTicks, offRouteTicks;
        private Vector2 stuckFrom;
        private int hopTicks;
        private bool hopping;

        internal bool HasRoute => index < count;
        internal bool Leaping => leaping;
        internal bool IsFlying => HasRoute && moves[index].Kind == RoamMoveKind.Fly;
        internal bool Looking => pause > 0;
        internal ref readonly RoamMove Current => ref moves[index];

        /// <summary>
        /// What she does right now was thought through: she walks her route, or a leap is still on its way up.
        /// On the way down it has to come out right by itself, and falling off something is never part of a plan.
        /// </summary>
        internal bool IsOnPlan(in RoamBody body) => HasRoute && (body.Footed || leaping && (body.SpeedY < 0f || jumpsDone < moves[index].Leap.Jumps) || IsFlying);

        /// <summary>The side her route leads to in the end.</summary>
        internal int Heading(in RoamBody body) => Math.Sign(moves[count - 1].X - body.Column);

        /// <summary>The place her next plan starts from: where this leap comes down, or where she stands.</summary>
        internal Point NextFooting(in RoamBody body) => leaping && HasRoute
            ? new Point(moves[index].X, moves[index].Y) : new Point(body.Column, body.Row);

        /// <summary>A jump is under way or its run-up has begun.</summary>
        internal bool NeedsRun(in RoamBody body)
        {
            if (!HasRoute) return false;
            if (leaping || moves[index].Kind == RoamMoveKind.Leap) return true;
            return index + 1 < count && moves[index + 1].Kind == RoamMoveKind.Leap && moves[index + 1].Leap.Jumps > 0
                && Math.Abs(moves[index].WorldX - body.X) < 80f;
        }

        internal void Drop()
        {
            count = index = 0;
            leaping = false;
            pause = hopTicks = 0;
        }

        internal void Take(SariaRoamPlanner plan)
        {
            if (moves.Length < plan.Count) Array.Resize(ref moves, plan.Count);
            for (int i = 0; i < plan.Count; i++) moves[i] = plan[i];
            count = plan.Count;
            index = 0;
            leaping = false;
            lookedBeforeMove = -1;
            stuckTicks = offRouteTicks = 0;
            stuckFrom = Vector2.Zero;
            PrepareMove();
        }

        /// <summary>A small jump without a route: over something that comes at her, or out of joy.</summary>
        internal void Hop(int ticks)
        {
            hopTicks = Math.Max(hopTicks, ticks);
            hopping = true;
        }

        /// <summary>
        /// The way in front of her is still there. Blocks get dug away and put down while she is moving, so she looks
        /// at the next few steps, and at the place she is going to land on, instead of trusting her plan.
        /// </summary>
        internal bool WayHolds(in RoamBody body)
        {
            if (!HasRoute) return true;
            ref readonly RoamMove move = ref moves[index];
            if (move.Kind == RoamMoveKind.Fly) return true;
            if (move.Kind == RoamMoveKind.Leap) return HoldsAt(move.X, move.Y, 1) || Math.Abs(move.X - body.Column) > 40;
            if (!body.Grounded) return true;
            int way = Math.Sign(move.X - body.Column), row = body.Row;
            int steps = Math.Min(Math.Abs(move.X - body.Column), 3 + (int)(Math.Abs(body.SpeedX) * 1.5f));
            for (int step = 1; step <= steps; step++)
            {
                int x = body.Column + way * step;
                // The same steps the planner knows: level, one up, one down.
                int ground = int.MinValue;
                foreach (int off in NearestFirst)
                    if (CanBeAt(x, row + off)) { ground = row + off; break; }
                if (ground == int.MinValue) return false;
                row = ground;
            }
            return true;
        }

        private static bool HoldsAt(int x, int y, int about)
        {
            for (int row = y - about; row <= y + about; row++)
                if (IsGround(x, row) || IsGround(x - 1, row)) return true;
            return (SariaRoamTiles.Read(x, y - 1) & RoamTile.Water) != 0;
        }

        private static bool CanBeAt(int x, int y)
        {
            for (int row = y - SariaRoamTiles.BodyRows; row < y; row++)
                if (IsWall(x - 1, row) || IsWall(x, row)) return false;
            return IsGround(x - 1, y) || IsGround(x, y) || (SariaRoamTiles.Read(x, y - 1) & RoamTile.Water) != 0;
        }

        private static bool IsGround(int x, int y) => (SariaRoamTiles.Read(x, y) & (RoamTile.Solid | RoamTile.Top)) != 0;
        private static bool IsWall(int x, int y) => (SariaRoamTiles.Read(x, y) & RoamTile.Solid) != 0;

        /// <summary>She stands still on purpose, so she is not stuck.</summary>
        internal void StandsOnPurpose() => stuckTicks = 0;

        private void PrepareMove()
        {
            leapTicks = jumpsDone = keyTicks = keyRest = 0;
            takeOffEarly = Main.rand.NextFloat(7f);
        }

        private void NextMove()
        {
            index++;
            leaping = false;
            offRouteTicks = 0;
            PrepareMove();
        }

        /// <param name="speed">The speed she wants on the ground. Hurrying leaves the looking out.</param>
        internal RoamProgress Update(in RoamBody body, in RoamLegs legs, bool hurried, out RoamButtons keys)
        {
            keys = default;
            if (hopTicks > 0) { hopTicks--; keys.Jump = true; }
            else if (body.Footed) hopping = false;
            if (!HasRoute) return RoamProgress.Resting;
            if (pause > 0)
            {
                pause--;
                stuckTicks = 0;
                return RoamProgress.Moving;
            }

            ref readonly RoamMove move = ref moves[index];
            bool well = move.Kind switch
            {
                RoamMoveKind.Fly => Fly(body, move, ref keys),
                RoamMoveKind.Leap => Leap(body, legs, hurried, move, ref keys),
                _ => Walk(body, legs, hurried, move, ref keys),
            };
            Unhurry(body, hurried, ref keys);
            if (!well || IsStuck(body, keys)) { Drop(); return RoamProgress.Lost; }
            return HasRoute ? RoamProgress.Moving : RoamProgress.Arrived;
        }

        // Nobody goes from one arrow key to the other without a short moment in between.
        private void Unhurry(in RoamBody body, bool hurried, ref RoamButtons keys)
        {
            sinceTurn++;
            if (turnRest > 0) { turnRest--; keys.X = 0; return; }
            if (keys.X == 0) return;
            if (lastDirection == -keys.X && body.Footed && !leaping)
            {
                // Turned around only just now: she stops and thinks for a moment instead of going to and fro.
                int wait = !hurried && sinceTurn < ThinkTwiceTicks ? ThinkTwiceTicks - sinceTurn : Math.Abs(body.SpeedX) > 0.5f ? 3 : 0;
                if (wait > 0) { turnRest = wait; keys.X = 0; stuckTicks = 0; lastDirection = 0; return; }
            }
            if (lastDirection != keys.X) sinceTurn = 0;
            lastDirection = keys.X;
        }

        private bool IsStuck(in RoamBody body, in RoamButtons keys)
        {
            var at = new Vector2(body.X, body.Feet);
            if (Vector2.DistanceSquared(at, stuckFrom) > StuckDistance * StuckDistance) { stuckFrom = at; stuckTicks = 0; return false; }
            return ++stuckTicks > StuckTicks;
        }

        private static float BrakingDistance(float speed, in RoamLegs legs) => speed * speed / (2f * legs.Slowdown);

        private bool Walk(in RoamBody body, in RoamLegs legs, bool hurried, in RoamMove move, ref RoamButtons keys)
        {
            float ahead = move.WorldX - body.X;
            int way = Math.Sign(move.X - move.FromX);
            bool last = index == count - 1;
            RoamMove next = last ? default : moves[index + 1];
            bool runsOn = !last && next.Kind == RoamMoveKind.Leap && next.Leap.Direction == way;

            if (!body.Footed)
            {
                // Slopes and steps lift her off for a moment. Longer than that and she has left the route.
                if (!hopping && ++offRouteTicks > 26) return false;
                keys.X = runsOn || Math.Abs(ahead) > BrakingDistance(body.SpeedX, legs) + 6f ? Math.Sign(ahead) : 0;
                return true;
            }
            offRouteTicks = 0;
            int highest = Math.Min(move.FromY, move.Y), lowest = Math.Max(move.FromY, move.Y);
            if (body.Row < highest - 3 - Math.Abs(move.X - move.FromX) || body.Row > lowest + 3 + Math.Abs(move.X - move.FromX)) return false;

            if (runsOn)
            {
                if (next.Leap.Jumps > 0 && !hurried && LooksFirst(body, next, Math.Abs(ahead))) return true;
                float reach = next.Leap.Jumps > 0 ? takeOffEarly : 0f;
                if (ahead * way <= reach) { NextMove(); return Leap(body, legs, hurried, moves[index], ref keys); }
                keys.X = way;
                return true;
            }
            // Stops at the place, or slows down for a turn or a jump from standing.
            float stop = BrakingDistance(body.SpeedX, legs);
            bool nears = body.SpeedX * ahead > 0f && Math.Abs(ahead) <= stop + 1f;
            if (Math.Abs(ahead) <= (last ? 6f : 4f) || (last && nears && Math.Abs(ahead) < 12f))
            {
                if (Math.Abs(body.SpeedX) < 1.2f) NextMove();
                return true;
            }
            if (!nears) keys.X = Math.Sign(ahead);
            return true;
        }

        // Before a wide gap or a high ledge she stops a few steps early and looks at it.
        private bool LooksFirst(in RoamBody body, in RoamMove leap, float distance)
        {
            if (lookedBeforeMove == index) return false;
            bool big = leap.Leap.Jumps > 1 || Math.Abs(leap.X - leap.FromX) > 6 || leap.Y - leap.FromY > 9;
            if (!big) { lookedBeforeMove = index; return false; }
            if (distance > 74f || distance < 44f) return false;
            lookedBeforeMove = index;
            pause = Main.rand.Next(14, 30);
            return true;
        }

        private bool Leap(in RoamBody body, in RoamLegs legs, bool hurried, in RoamMove move, ref RoamButtons keys)
        {
            RoamLeap leap = move.Leap;
            float ahead = move.WorldX - body.X;
            if (!leaping)
            {
                if (!body.Footed) return ++offRouteTicks < 20;
                if (leap.Direction == 0 || Math.Sign(body.SpeedX) == -leap.Direction)
                {
                    // A leap from standing starts still, in the right place.
                    float off = move.FromX * 16f - body.X;
                    if (Math.Abs(off) > 5f && BrakingDistance(body.SpeedX, legs) < Math.Abs(off)) keys.X = Math.Sign(off);
                    if (Math.Abs(off) > 6f || Math.Abs(body.SpeedX) > 0.6f) return ++offRouteTicks < 90;
                }
                if (!hurried && lookedBeforeMove != index && leap.Direction == 0) { lookedBeforeMove = index; pause = Main.rand.Next(5, 13); return true; }
                leaping = true;
            }

            leapTicks++;
            bool landed = leapTicks > 4 && body.Footed && body.SpeedY >= 0f
                && (leap.Jumps > 0 || leap.Direction == 0 || body.Row != move.FromY || leapTicks > 60);
            if (landed && (leap.Jumps > 0 || body.Row != move.FromY || Math.Abs(ahead) < 24f))
            {
                float past = -ahead * leap.Direction;
                bool there = Math.Abs(body.Row - move.Y) <= 1 && (Math.Abs(ahead) <= 26f || past > 0f && past <= RunsOn(leap) + 20f);
                if (!there) return false;
                NextMove();
                return true;
            }
            if (leapTicks > 460) return false;

            if (leap.Direction == 0 && leap.Jumps == 0) keys.Down = body.Feet < move.FromY * 16f + 17f;
            PressJump(body, legs, leap, ref keys);
            keys.X = SteerInAir(body, legs, leap, ahead + leap.Direction * RunsOn(leap));
            return true;
        }

        // She lands running when the way goes on in the same direction, so any place along the next stretch will do.
        private float RunsOn(in RoamLeap leap)
        {
            if (leap.Direction == 0 || index + 1 >= count || moves[index + 1].Kind != RoamMoveKind.Walk) return 0f;
            int onward = (moves[index + 1].X - moves[index].X) * leap.Direction;
            return Math.Clamp(onward * 16f - 16f, 0f, 80f);
        }

        private void PressJump(in RoamBody body, in RoamLegs legs, in RoamLeap leap, ref RoamButtons keys)
        {
            if (keyTicks > 0) { keyTicks--; keys.Jump = true; if (keyTicks == 0) keyRest = 1; return; }
            if (keyRest > 0) { keyRest--; return; }
            if (jumpsDone >= leap.Jumps || (jumpsDone > 0 && body.SpeedY < -legs.Gravity * 1.1f)) return;
            jumpsDone++;
            bool lastJump = jumpsDone == leap.Jumps;
            int longest = body.Swimming ? legs.HoldTicks * 2 : legs.HoldTicks;
            keyTicks = lastJump ? Math.Min((int)leap.Hold, longest) : longest;
            keys.Jump = true;
        }

        private static int SteerInAir(in RoamBody body, in RoamLegs legs, in RoamLeap leap, float ahead) => SteerInAir(body.SpeedX, legs, leap, ahead);

        private static int SteerInAir(float speedX, in RoamLegs legs, in RoamLeap leap, float ahead)
        {
            if (leap.Direction == 0) return Math.Abs(ahead) > 5f && Math.Abs(speedX) < 1f ? Math.Sign(ahead) : 0;
            float along = ahead * leap.Direction, speed = speedX * leap.Direction;
            if (along < -13f && speed > -0.6f) return -leap.Direction;
            if (speed > 0f && along <= BrakingDistance(speed, legs)) return along < BrakingDistance(speed, legs) * 0.6f ? -leap.Direction : 0;
            return along > 2f ? leap.Direction : 0;
        }

        /// <summary>The way she will steer from there to come down where this leap is meant to end. Only while she leaps.</summary>
        internal int SteersFrom(float x, float speedX, in RoamLegs legs)
        {
            ref readonly RoamMove move = ref moves[index];
            return SteerInAir(speedX, legs, move.Leap, move.WorldX - x + move.Leap.Direction * RunsOn(move.Leap));
        }

        private bool Fly(in RoamBody body, in RoamMove move, ref RoamButtons keys)
        {
            keys.Flying = true;
            // A little above the row, or the corner of the floor beside her would hold her back.
            float x = move.WorldX - body.X, y = move.WorldFeet - 5f - body.Feet;
            bool last = index == count - 1;
            float close = last ? 7f : 13f;
            if (Math.Abs(x) <= close && Math.Abs(y) <= close)
            {
                NextMove();
                keys.Flying = HasRoute && moves[index].Kind == RoamMoveKind.Fly;
                return true;
            }
            keys.X = FlyKey(x, body.SpeedX, 5f);
            keys.FlyY = FlyKey(y, body.SpeedY, 2.5f);
            return true;
        }

        private static int FlyKey(float ahead, float speed, float close)
        {
            if (Math.Abs(ahead) < close) return 0;
            // Lets go early enough to glide in.
            if (speed * ahead > 0f && speed * speed / 0.4f >= Math.Abs(ahead)) return 0;
            return Math.Sign(ahead);
        }
    }
}
