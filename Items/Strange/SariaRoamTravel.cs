using System;
using Microsoft.Xna.Framework;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Takes her to a place. Plans in the background while she already moves, walks and jumps where that works,
    /// uses her powers to fly only where it does not, and says when a place cannot be reached.
    /// </summary>
    internal sealed class SariaRoamTravel
    {
        // Units of planning per tick, measured at well under a tenth of a millisecond.
        internal const int WorkPerTick = 600;
        private const int RetryTicks = 24;
        internal const float StrollSpeed = 1.35f, WalkSpeed = 2.3f;

        private readonly SariaRoamPlanner planner = new SariaRoamPlanner();
        private readonly SariaRoamHands hands = new SariaRoamHands();
        // What was asked for, and the place next to it she can really stand on.
        private Point asked, place;
        private int reach, rest, failures, plansFromHere;
        private Vector2 plannedFrom;
        private Point planStart;
        private bool routeFits, endsInAir, staysUp;
        private Point tookOff;
        // A part of the way on foot is worth it from here on. After a flight she looks for ground again this far on.
        private const int WorthWalking = 9, FliesAtLeast = 7;
        private bool wanted, waitingToTake, mustFly, arrived, hovers, floats, landedAfterFlight;

        internal SariaRoamHands Hands => hands;
        internal SariaRoamPlanner Planner => planner;
        internal Point Place => asked;
        internal bool Wanted => wanted;
        internal bool Arrived => arrived;
        internal bool Blocked { get; private set; }
        internal bool Planning => planner.State == RoamPlanState.Searching;
        internal bool Moving => hands.HasRoute;
        /// <summary>On the way, or about to be. While this is so she does not turn to look at things.</summary>
        internal bool Busy => hands.HasRoute || Planning || waitingToTake || wanted && !arrived && !Blocked;

        /// <summary>Goes to a place. Calling it every tick is fine, only a real change starts a new plan.</summary>
        /// <param name="fly">She takes off right away, over a crowd for example.</param>
        /// <param name="hover">She goes there through the air and stays up, beside an owner who flies.</param>
        internal void GoTo(Point to, int within, bool hover = false, bool fly = false)
        {
            if (wanted && to == asked && within == reach && hover == hovers) return;
            bool near = wanted && hover == hovers && Math.Abs(to.X - asked.X) + Math.Abs(to.Y - asked.Y) <= 1;
            asked = place = to;
            routeFits = false;
            reach = within;
            wanted = true;
            arrived = false;
            if (near && !fly && (hands.HasRoute || waitingToTake || Planning)) return;
            hovers = hover;
            // In the air she stays in the air until she gets there, instead of landing to think again.
            mustFly = hover || fly || floats;
            Blocked = endsInAir = staysUp = false;
            failures = rest = 0;
        }

        internal void Stop()
        {
            wanted = waitingToTake = mustFly = Blocked = arrived = hovers = false;
            planner.Cancel();
            // A jump that has begun is finished, anything else ends here.
            if (!hands.Leaping) hands.Drop();
        }

        /// <summary>She is up in the air by her own powers and goes on from here that way.</summary>
        internal void GoOnFlying()
        {
            floats = mustFly = true;
            routeFits = false;
        }

        internal void Reset()
        {
            Stop();
            hands.Drop();
        }

        /// <param name="wantedSpeed">On the ground. Jumps are always taken at a run.</param>
        internal RoamButtons Update(in RoamBody body, in RoamLegs legs, float wantedSpeed, bool hurried, bool mayFly, bool avoidsWater, out float speed)
        {
            if (!hands.WayHolds(body))
            {
                // The ground is gone or a wall is in the way now: nothing of the old plan counts any more.
                hands.Drop();
                planner.Cancel();
                waitingToTake = false;
                rest = plansFromHere = 0;
            }
            if (hands.IsFlying && !hovers && !staysUp && CanLandHere(body))
            {
                // Over the worst of it: she comes down here and goes on like everybody else.
                hands.Drop();
                planner.Cancel();
                waitingToTake = mustFly = floats = false;
                rest = 0;
                landedAfterFlight = true;
            }
            RoamProgress progress = hands.Update(body, legs, hurried, out RoamButtons keys);
            if (progress == RoamProgress.Lost) { failures++; waitingToTake = false; planner.Cancel(); rest = Math.Min(4 + failures * 6, 40); }
            if (rest > 0) rest--;
            if (wanted) Plan(body, legs, mayFly, avoidsWater);
            // Beside a flying owner she stays up, and she never lets go in mid air just because she has to think again.
            if (hovers && arrived || floats && wanted && !arrived && !Blocked && !hands.HasRoute && !body.Footed && !IsAbovePlace(body)) keys.Flying = true;
            floats = keys.Flying;
            speed = SpeedFor(body, legs, wantedSpeed);
            return keys;
        }

        // Underground the nearest place is often a dead end, under the sky it is on the way.
        private bool IsInTheOpen(Point at)
        {
            for (int up = 4; up <= 16; up++)
                if (planner.Tiles.IsSolid(at.X, at.Y - up)) return false;
            return true;
        }

        private bool CanLandHere(in RoamBody body) => Math.Abs(body.Column - tookOff.X) + Math.Abs(body.Row - tookOff.Y) >= FliesAtLeast
            && Math.Abs(body.Column - place.X) > WorthWalking && planner.Tiles.TryGroundBelow(body.Column, body.Row, 2, out int ground) && planner.Tiles.CanStand(body.Column, ground)
            && IsInTheOpen(new Point(body.Column, ground));

        private bool IsAbovePlace(in RoamBody body) => Math.Abs(body.Column - place.X) <= reach + 1 && place.Y - body.Row is >= -1 and <= 6;

        private static bool IsAt(Point at, Point to, int reach) => Math.Abs(at.X - to.X) <= reach && Math.Abs(at.Y - to.Y) <= Math.Max(1, reach / 2);

        private void Plan(in RoamBody body, in RoamLegs legs, bool mayFly, bool avoidsWater)
        {
            Point from = hands.NextFooting(body);
            if (!hands.Leaping && (body.Footed || hovers) && IsAt(from, place, reach) && !(hands.HasRoute && routeFits))
            {
                // Already there, whatever she was still on the way to.
                hands.Drop();
                planner.Cancel();
                waitingToTake = false;
                arrived = true;
                failures = 0;
                mustFly = hovers;
                return;
            }
            if (hands.Leaping && (Planning || waitingToTake) && from != planStart)
            {
                // She took off while this plan was being made. It would lead her back to where she jumped.
                planner.Cancel();
                waitingToTake = false;
                rest = 0;
            }
            if (planner.State == RoamPlanState.Searching && planner.Advance(WorkPerTick)) waitingToTake = true;
            if (waitingToTake && !Planning) TakePlan(body, mayFly);
            if (hands.HasRoute && routeFits) return;
            if (Planning || waitingToTake || rest > 0) return;

            if (!body.Footed && !hands.Leaping && !hands.IsFlying && (!mustFly || !hovers && IsAbovePlace(body)))
            {
                if (!floats) return;  // falling: first see where she lands
                mustFly = true;
            }
            if (Blocked) return;
            if (failures >= 4) { mustFly = mayFly; Blocked = !mayFly; if (Blocked) return; }
            // Plans that lead nowhere: she gives up on the place instead of thinking about it for ever.
            var at = new Vector2(body.X, body.Feet);
            if (Vector2.DistanceSquared(at, plannedFrom) > 24f * 24f) { plannedFrom = at; plansFromHere = 0; }
            if (++plansFromHere > 12) { Blocked = true; plansFromHere = 0; return; }
            arrived = false;
            // The last walk only led part of the way, and from its end no walk goes on.
            if (endsInAir) { endsInAir = false; mustFly = mayFly; }
            if (mustFly) tookOff = from;
            planStart = from;
            planner.Begin(from, place, reach, legs, mustFly, avoidsWater);
            if (!Planning) waitingToTake = true;
            rest = RetryTicks;
        }

        private void TakePlan(in RoamBody body, bool mayFly)
        {
            // The plan starts where the current jump ends.
            if (hands.Leaping && hands.HasRoute) return;
            waitingToTake = false;
            RoamPlanState outcome = planner.State;
            // A place she cannot stand on exactly, like the middle of a stair, is reached by standing next to it.
            if (outcome == RoamPlanState.Closer && !planner.GoalIsFar && !planner.Flying && IsAt(planner.End, place, 3))
            {
                outcome = RoamPlanState.Found;
                place = planner.End;
            }
            // A flight that ends just above the ground ends on it.
            if (planner.Flying && !hovers && outcome == RoamPlanState.Found && planner.Tiles.TryGroundBelow(planner.End.X, planner.End.Y, 5, out int ground))
                place = new Point(planner.End.X, ground);
            bool partOfTheWay = outcome == RoamPlanState.Closer && !planner.Flying && mayFly && !planner.GoalIsFar && planner.TilesGained >= WorthWalking && IsInTheOpen(planner.End);
            endsInAir = partOfTheWay;
            // She came down to walk, but no walk leads on from here: the rest is flown.
            if (landedAfterFlight && !planner.Flying && !partOfTheWay && outcome != RoamPlanState.Found && !planner.GoalIsFar) staysUp = true;
            if (!planner.Flying) landedAfterFlight = false;
            bool usable = partOfTheWay || outcome == RoamPlanState.Found || outcome == RoamPlanState.Closer && (planner.GoalIsFar || planner.Flying || !mayFly);
            if (usable && planner.Count > 0) { hands.Take(planner); routeFits = true; rest = 0; }
            else if (outcome == RoamPlanState.Found) rest = 0;
            else if (planner.Flying || !mayFly) { Blocked = true; mustFly = false; }
            else { mustFly = true; rest = 0; }
            planner.Cancel();
        }

        // She speeds up for a jump even on a stroll, the way anyone does.
        private float SpeedFor(in RoamBody body, in RoamLegs legs, float wantedSpeed)
        {
            if (hands.IsFlying) return Math.Max(legs.Speed, 4f);
            if (hands.NeedsRun(body)) return legs.Speed;
            return wantedSpeed;
        }
    }
}
