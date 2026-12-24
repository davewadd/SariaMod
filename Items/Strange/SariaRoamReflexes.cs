using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    internal enum RoamEscapeKind : byte { Run, Hop, Jump, DoubleJump, Drop, Fly }

    /// <summary>One thing she could do right now to get out of the way.</summary>
    internal readonly struct RoamEscape
    {
        internal readonly RoamEscapeKind Kind;
        internal readonly sbyte X, FlyY;

        internal RoamEscape(RoamEscapeKind kind, int x, int flyY = 0) { Kind = kind; X = (sbyte)x; FlyY = (sbyte)flyY; }

        internal bool Is(in RoamEscape other) => Kind == other.Kind && X == other.X && FlyY == other.FlyY;
    }

    /// <summary>
    /// Her reflexes. When something she has noticed is about to hit her, or the ground is gone, she plays a handful of moves
    /// ahead with her real physics, takes the one that turns out best, and looks again a few ticks later.
    /// Nothing here knows about certain enemies or attacks: a shot, a charging boss and a lava pit are all just places not to be.
    /// </summary>
    internal sealed class SariaRoamReflexes
    {
        // A walker is only dodged in the last moment. Making room for it early is what her wish to get away is for.
        private const int LooksAhead = 48, LooksAheadWalkers = 22, ThinksAgain = 4, MostHazards = 16;
        // From here on she gets hit whatever she does. Then only a much better way makes her change her mind.
        private const float Hopeless = 380f, WorthTurning = 150f;
        private const uint TurnMemory = 240;
        // A near miss is no reason to move.
        private const float Safe = 24f;

        private struct Hazard
        {
            internal Vector2 At, Speed, Pull;
            internal float HalfWidth, HalfHeight;
            internal int Matters;
        }

        private static readonly RoamEscape[] OnFoot =
        {
            new(RoamEscapeKind.Run, 0), new(RoamEscapeKind.Run, -1), new(RoamEscapeKind.Run, 1),
            new(RoamEscapeKind.Hop, 0), new(RoamEscapeKind.Hop, -1), new(RoamEscapeKind.Hop, 1),
            new(RoamEscapeKind.Jump, 0), new(RoamEscapeKind.Jump, -1), new(RoamEscapeKind.Jump, 1),
            new(RoamEscapeKind.DoubleJump, 0), new(RoamEscapeKind.DoubleJump, -1), new(RoamEscapeKind.DoubleJump, 1),
            new(RoamEscapeKind.Drop, 0),
        };
        private static readonly RoamEscape[] ByFlying =
        {
            new(RoamEscapeKind.Fly, -1, -1), new(RoamEscapeKind.Fly, 1, -1), new(RoamEscapeKind.Fly, 0, -1),
            new(RoamEscapeKind.Fly, -1), new(RoamEscapeKind.Fly, 1), new(RoamEscapeKind.Fly, 0), new(RoamEscapeKind.Fly, -1, 1), new(RoamEscapeKind.Fly, 1, 1),
        };

        private readonly SariaRoamTiles tiles = new SariaRoamTiles();
        private readonly Hazard[] hazards = new Hazard[MostHazards];
        private int count, ticks, held;
        private uint nextLook, lastWayAt, turnedAt;
        private int lastWay, heading, turns;
        private RoamEscape chosen;
        private bool pressedAgain;

        /// <summary>She is getting out of the way right now, everything else waits.</summary>
        internal bool Active { get; private set; }

        /// <summary>Something fast was in reach when she last looked.</summary>
        internal bool SeesOneComing => count > 0;

        /// <summary>She got out of the way through the air and is still up there.</summary>
        internal bool EndedFlying { get; private set; }

        internal void Rest() => Active = false;

        /// <param name="wanted">The keys she would press if nothing were wrong.</param>
        /// <param name="shotsBounceOff">Her barrier throws the next shot back, she lets it come.</param>
        /// <param name="hands">What she is in the middle of. A way that was checked is trusted, its jumps over lava are meant.</param>
        internal bool Update(uint now, SariaRoamSenses senses, in RoamBody body, in RoamLegs legs, in RoamButtons wanted, SariaRoamHands hands, bool mayFly,
            bool shotsBounceOff, Vector2 owner, out RoamButtons keys)
        {
            keys = default;
            if (!Active || now >= nextLook)
            {
                bool onPlan = hands.IsOnPlan(body);
                Collect(now, senses, body, shotsBounceOff);
                bool falls = !onPlan && (!body.Footed || Math.Abs(body.SpeedX) > 1f);
                if (!Active && count == 0 && !falls) return false;
                tiles.Begin(body.Column, body.Row, false);
                if (!Active)
                {
                    // Nothing happens if she just goes on, or lets go of the keys on her way down or before an edge.
                    var asPlanned = new RoamEscape(wanted.Flying ? RoamEscapeKind.Fly : RoamEscapeKind.Run, wanted.X, wanted.FlyY);
                    if (Judge(asPlanned, body, legs, body.X, 0, onPlan, Safe, true, hands.Leaping ? hands : null) < Safe) return false;
                    if ((!body.Footed || count == 0) && !wanted.Flying && Judge(new RoamEscape(RoamEscapeKind.Run, 0), body, legs, body.X, 0, onPlan, Safe, true) < Safe) return false;
                }
                else if (ticks >= 8 && (body.Footed || chosen.Kind == RoamEscapeKind.Fly) && IsOver(body, legs)) return false;
                Choose(now, hands, body, legs, wanted, mayFly, owner);
                nextLook = now + ThinksAgain;
            }
            keys = Press(body, legs);
            if (keys.X != 0) { lastWay = keys.X; lastWayAt = now; }
            ticks++;
            return true;
        }

        // Nothing is coming any more: on her feet she goes back to what she wanted, in the air she goes on flying to a place to land.
        private bool IsOver(in RoamBody body, in RoamLegs legs)
        {
            EndedFlying = !body.Footed;
            var still = new RoamEscape(EndedFlying ? RoamEscapeKind.Fly : RoamEscapeKind.Run, 0);
            if (Judge(still, body, legs, body.X, 0, false, Safe, true) >= Safe) return false;
            Active = false;
            return true;
        }

        private void Collect(uint now, SariaRoamSenses senses, in RoamBody body, bool shotsBounceOff)
        {
            count = 0;
            var middle = new Vector2(body.X, body.Feet - 20f);
            foreach (ref readonly RoamSighting sighting in senses.Known)
            {
                if (sighting.Kind != RoamSight.Threat || !sighting.Noticed || !sighting.Visible) continue;
                NPC npc = Main.npc[sighting.Npc];
                // Walkers stay on the ground, everything else keeps its line.
                Vector2 speed = npc.noGravity ? npc.velocity : new Vector2(npc.velocity.X, 0f);
                bool charges = sighting.LastFast != 0 && now - sighting.LastFast < 90;
                Add(middle, npc.Center, speed, default, npc.width * 0.5f + 5f, npc.height * 0.5f + 5f, charges ? LooksAhead : LooksAheadWalkers);
            }
            if (shotsBounceOff) return;
            foreach (ref readonly RoamShot shot in senses.Shots)
            {
                if (!shot.Noticed) continue;
                Projectile projectile = Main.projectile[shot.Index];
                Add(middle, projectile.Center, projectile.velocity, shot.Pull, projectile.width * 0.5f + 8f, projectile.height * 0.5f + 8f, LooksAhead);
            }
        }

        private void Add(Vector2 middle, Vector2 at, Vector2 speed, Vector2 pull, float halfWidth, float halfHeight, int matters)
        {
            if (count >= MostHazards) return;
            Vector2 away = at - middle;
            float reach = (speed.Length() + 6f) * matters + halfWidth + halfHeight;
            if (away.LengthSquared() > reach * reach) return;
            hazards[count++] = new Hazard { At = at, Speed = speed, Pull = pull, HalfWidth = halfWidth + RoamFlight.HalfWidth, HalfHeight = halfHeight + RoamFlight.BodyHeight * 0.5f, Matters = matters };
        }

        private void Choose(uint now, SariaRoamHands hands, in RoamBody body, in RoamLegs legs, in RoamButtons wanted, bool mayFly, Vector2 owner)
        {
            if (!Active) heading = hands.HasRoute ? hands.Heading(body) : wanted.X;
            RoamEscape best = chosen;
            float asBefore = float.MaxValue;
            // What she is doing already gets the benefit of the doubt, so she does not twitch.
            if (Active) asBefore = Judge(chosen, body, legs, owner.X, ticks, false, float.MaxValue);
            float least = Active ? asBefore - 14f : float.MaxValue;
            void Try(in RoamEscape escape, in RoamBody body, in RoamLegs legs, in RoamButtons wanted, uint now)
            {
                float effort = escape.Kind switch
                {
                    RoamEscapeKind.Run => escape.X == 0 ? 0f : 4f, RoamEscapeKind.Hop => 10f, RoamEscapeKind.Jump => 14f,
                    RoamEscapeKind.DoubleJump => 26f, RoamEscapeKind.Drop => 12f, _ => 70f,
                };
                // She still wants to get somewhere: over it is better than waiting in front of it, and that is better than back.
                if (heading != 0 && escape.X != heading) effort += escape.X == 0 ? 16f : 24f;
                // Nobody dances on the spot: once she goes one way it takes a reason to turn around.
                if (escape.X != 0 && escape.X == -lastWay && now - lastWayAt < 40) effort += 22f;
                if (effort >= least) return;
                float cost = effort + Judge(escape, body, legs, owner.X, 0, false, least - effort);
                if (cost >= least) return;
                least = cost;
                best = escape;
            }
            foreach (ref readonly RoamEscape escape in OnFoot.AsSpan())
            {
                bool jumps = escape.Kind is RoamEscapeKind.Hop or RoamEscapeKind.Jump or RoamEscapeKind.DoubleJump;
                if (jumps && body.JumpsLeft < (escape.Kind == RoamEscapeKind.DoubleJump ? 2 : 1)) continue;
                if (escape.Kind == RoamEscapeKind.Drop && !(body.Grounded && tiles.IsOnlyTop(body.Column, body.Row))) continue;
                Try(escape, body, legs, wanted, now);
            }
            if (mayFly && least > 70f) foreach (ref readonly RoamEscape escape in ByFlying.AsSpan()) Try(escape, body, legs, wanted, now);

            if (Active && best.Is(chosen)) return;
            // Only able to walk and cornered, everything is about as bad. Running to and fro does not help then, she sees it through.
            bool onlyWalks = legs.MostJumps == 0;
            if (onlyWalks && Active && least > Hopeless && best.X != chosen.X && asBefore - least < WorthTurning) return;
            if (onlyWalks && TurnsInVain(now, best)) return;
            chosen = best;
            Active = true;
            // The key has to come up before it can go down again.
            ticks = body.JumpHeld && HoldOf(best.Kind, legs) > 0 ? -1 : 0;
            held = 0;
            pressedAgain = false;
        }

        // On foot there is no getting away from something as fast as she is. After two turns she stops trying to and fro.
        private bool TurnsInVain(uint now, in RoamEscape next)
        {
            if (!Active || next.Kind != RoamEscapeKind.Run || next.X == 0 || next.X != -lastWay) return false;
            if (now - turnedAt > TurnMemory) turns = 0;
            if (turns >= 2) return true;
            turns++;
            turnedAt = now;
            return false;
        }

        // How bad the next moments get if she does this. Hits that come later count less, by then she looks again.
        private float Judge(in RoamEscape escape, in RoamBody body, in RoamLegs legs, float home, int since, bool trustsGround, float limit, bool soon = false, SariaRoamHands steers = null)
        {
            var flight = new RoamFlight(tiles, legs, body);
            float cost = 0f;
            uint hit = 0;
            int hold = HoldOf(escape.Kind, legs) - since;
            bool again = escape.Kind == RoamEscapeKind.DoubleJump && !(since > 0 && pressedAgain);
            bool fresh = since == 0 && hold > 0;
            for (int tick = 1; tick <= LooksAhead; tick++)
            {
                bool press = fresh && tick == 1;
                if (again && !press && hold < tick && flight.SpeedY >= -legs.Gravity) { press = true; again = false; hold = tick + legs.HoldTicks; }
                int way = steers == null ? escape.X : flight.Grounded ? 0 : steers.SteersFrom(flight.X, flight.SpeedX, legs);
                flight.Step(way, press, tick <= hold, escape.Kind == RoamEscapeKind.Drop && since + tick < 9, escape.Kind == RoamEscapeKind.Fly, escape.FlyY);
                float later = 1f - tick / (LooksAhead + 14f);
                if (!trustsGround && flight.InHarm) cost += hit >> 31 != 0 ? 30f : 420f * later;
                if (!trustsGround && flight.InHarm) hit |= 1u << 31;
                for (int i = 0; i < count; i++)
                {
                    ref readonly Hazard hazard = ref hazards[i];
                    if (tick > (soon ? hazard.Matters : LooksAhead)) continue;
                    float x = Math.Abs(hazard.At.X + (hazard.Speed.X + hazard.Pull.X * 0.5f * tick) * tick - flight.X) - hazard.HalfWidth;
                    if (x > 12f) continue;
                    float y = Math.Abs(hazard.At.Y + (hazard.Speed.Y + hazard.Pull.Y * 0.5f * tick) * tick - (flight.Feet - 20f)) - hazard.HalfHeight;
                    if (y > 12f) continue;
                    if (x > 0f || y > 0f) { cost += 1.5f * later; continue; }
                    // Hardly less for a later one: being hit half a second later is no way out. Right through the middle is worse than the edge.
                    float deep = Math.Min(-x / hazard.HalfWidth, -y / hazard.HalfHeight);
                    cost += (hit >> i & 1) == 0 ? 600f - 200f * (1f - later) : (4f + 26f * deep) * later;
                    hit |= 1u << i;
                }
                if (cost >= limit) return cost;
            }
            if (trustsGround) return cost;
            if (!flight.Grounded && escape.Kind != RoamEscapeKind.Fly && !flight.HasGroundBelow(26)) cost += 160f;
            for (int i = 0; i < count; i++)
                if ((hit >> i & 1) == 0 && IsStillInItsLine(hazards[i], flight.X, flight.Feet - 20f)) cost += 130f;
            // With it still at her heels in the end she has won nothing.
            for (int i = 0; i < count; i++)
                if (hazards[i].Matters == LooksAheadWalkers && Math.Abs(hazards[i].At.X + hazards[i].Speed.X * LooksAhead - flight.X) < hazards[i].HalfWidth + 24f) cost += 16f;
            // Getting further away counts. Being far away already is no danger.
            float apart = Math.Abs(flight.X - home) / 16f, near = Math.Max(9f, Math.Abs(body.X - home) / 16f);
            return apart > near ? cost + (apart - near) * (apart > 15f ? 9f : 4f) : cost;
        }

        // She ran ahead of it instead of getting out of its way: it is still behind her and still aimed at her.
        private static bool IsStillInItsLine(in Hazard hazard, float x, float y)
        {
            float speed = hazard.Speed.Length();
            if (hazard.Matters != LooksAhead || speed < 4f || hazard.Pull != default) return false;
            Vector2 along = hazard.Speed / speed, away = new Vector2(x, y) - hazard.At;
            if (Vector2.Dot(away, along) < speed * LooksAhead) return false;
            float beside = Math.Abs(away.X * along.Y - away.Y * along.X);
            return beside < Math.Abs(along.Y) * hazard.HalfWidth + Math.Abs(along.X) * hazard.HalfHeight + 8f;
        }

        private static int HoldOf(RoamEscapeKind kind, in RoamLegs legs) =>
            kind == RoamEscapeKind.Hop ? 5 : kind is RoamEscapeKind.Jump or RoamEscapeKind.DoubleJump ? legs.HoldTicks : 0;

        private RoamButtons Press(in RoamBody body, in RoamLegs legs)
        {
            var keys = new RoamButtons { X = chosen.X };
            switch (chosen.Kind)
            {
                case RoamEscapeKind.Fly:
                    keys.Flying = true;
                    keys.FlyY = chosen.FlyY;
                    break;
                case RoamEscapeKind.Drop:
                    keys.Down = ticks < 9;
                    break;
                case RoamEscapeKind.Hop or RoamEscapeKind.Jump or RoamEscapeKind.DoubleJump:
                    int hold = HoldOf(chosen.Kind, legs);
                    if (chosen.Kind == RoamEscapeKind.DoubleJump && !pressedAgain && ticks > hold && body.SpeedY >= -legs.Gravity) { pressedAgain = true; held = ticks + legs.HoldTicks; }
                    keys.Jump = ticks >= 0 && (ticks < hold || ticks < held);
                    break;
            }
            return keys;
        }
    }
}
