using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    // Where she goes: a good place beside her owner, away from an enemy, under a roof, or to something worth a look.
    internal sealed partial class SariaRoamMind
    {
        private struct Memory { internal Point Place; internal uint Until; }

        private const int LookTicksShort = 260, LookTicksLong = 460;
        private const uint BoredTicks = 60 * 60 * 5, KnownPlaceTicks = 60 * 60 * 4;

        private bool hasPlace;
        private uint arrivedAt;
        private Point coverPlace;
        private bool coverKnown;

        private readonly Memory[] seenThings = new Memory[32];
        private readonly Memory[] seenPlaces = new Memory[40];
        private int nextSeenThing, nextSeenPlace, exploreWay;
        private uint pauseThere;

        private Point thingPlace, thingAt;
        private float thingInterest;
        private short visitedNpc = -1;
        private uint lookUntil, visitEnds;

        private static int Column(float x) => (int)MathF.Floor((x + 8f) / 16f);
        private static int Row(float feet) => (int)MathF.Floor((feet + 0.6f) / 16f);
        private static bool IsRemembered(Memory[] memories, Point place, uint now)
        {
            foreach (Memory memory in memories)
                if (memory.Until > now && memory.Place == place) return true;
            return false;
        }

        /// <summary>The middle of a free place next to a player, for her teleports.</summary>
        internal static Vector2 PlaceBeside(Player player)
        {
            var origin = new Point((int)(player.Center.X / 16f) - 1 - player.direction * 3, (int)(player.Center.Y / 16f) - 1);
            Point open = SariaPathfinder.FootprintFits(origin.X, origin.Y, 2, 3) ? origin : SariaPathfinder.NudgeTowardTarget(origin, 2, 3, player.Center);
            return open.X == int.MinValue ? player.Center : new Vector2(open.X + 1f, open.Y + 1.5f) * 16f;
        }

        private bool TryPlaceNear(Vector2 center, int reachDown, out Point place)
        {
            int x = Column(center.X), y = Row(center.Y + 21f);
            for (int off = 0; off <= 6; off++)
                for (int side = off == 0 ? 1 : -1; side <= 1; side += 2)
                    if (scout.TryGround(x + off * side, y, reachDown, out int ground)) { place = new Point(x + off * side, ground); return true; }
            place = default;
            return false;
        }

        // --- Beside her owner ---

        private void ScoutAroundOwner() => scout.Begin((body.Column + ownerFooting.X) / 2, (body.Row + ownerFooting.Y) / 2, saria.AvoidsWaterInRoam);

        private bool TryOwnerGround(out Point ground)
        {
            if (scout.TryGround(ownerFooting.X, ownerFooting.Y, 4, out int y) && !IsTooWet(ownerFooting.X, y)) { ground = new Point(ownerFooting.X, y); return true; }
            // The nearest place to stand, a shore for example.
            for (int off = 1; off <= 30; off++)
                for (int side = -1; side <= 1; side += 2)
                    if (scout.TryGround(ownerFooting.X + off * side, ownerFooting.Y - 3, 9, out y) && !IsTooWet(ownerFooting.X + off * side, y))
                    { ground = new Point(ownerFooting.X + off * side, y); return true; }
            ground = default;
            return false;
        }

        private bool IsTooWet(int x, int y) => scout.AvoidsWater && scout.IsWater(x, y - 1);

        private bool walksAlong;
        private uint choseAt;
        private Point lastPlaceByOwner;

        /// <summary>The column she comes to a stop in if she lets go of the keys now.</summary>
        private int StopColumn => Column(body.X + Math.Sign(body.SpeedX) * body.SpeedX * body.SpeedX / (2f * legs.Slowdown));

        // They stand: a comfortable place a few steps from them.
        private void ChoosePlaceByOwner()
        {
            // On stairs and in shafts their place changes with every step. What she set out for is still on the way.
            if (hasPlace && !walksAlong && travel.Busy && now - choseAt < 50
                && Vector2.DistanceSquared(new Vector2(travel.Place.X * 16f, travel.Place.Y * 16f - 21f), OwnerPlace) < 240f * 240f) return;
            walksAlong = false;
            ScoutAroundOwner();
            if (!TryOwnerGround(out Point ground)) return;
            float best = float.MinValue, here = float.MinValue;
            Point bestPlace = ground, herePlace = default;
            for (int way = -1; way <= 1; way += 2)
            {
                (int x, int y) = (ground.X, ground.Y);
                for (int steps = 1; steps <= 9; steps++)
                {
                    // One step at a time, so it is the same room. Off a table is fine too.
                    if (!scout.TryStep(x, y, way, out int next)
                        && !(scout.IsFurniture(x, y) && scout.Fits(x + way, y) && scout.TryGround(x + way, y, 3, out next))) break;
                    x += way;
                    y = next;
                    float score = RatePlaceByOwner(x, y, steps, way);
                    if (x == StopColumn && Math.Abs(y - body.Row) <= 1) { here = score; herePlace = new Point(x, y); }
                    if (score <= best) continue;
                    best = score;
                    bestPlace = new Point(x, y);
                }
            }
            // Nobody takes two steps back to stand a little better. Where she comes to a stop is fine unless it is bad.
            if (here > best - 3.5f) bestPlace = herePlace;
            lastPlaceByOwner = bestPlace;
            Go(bestPlace, 1, false);
        }

        // They walk: the goal lies well ahead on their way, so she never has to stop for it. Her pace does the rest.
        private void ChoosePlaceAlong(int way)
        {
            int left = hasPlace && walksAlong && travel.Wanted ? (travel.Place.X - body.Column) * way : 0;
            // The faster they go the further ahead she aims, or she would brake for every goal.
            float fast = Math.Abs(body.SpeedX);
            if (left > 4f + fast * 1.4f || now % 6 != 0 && hasPlace && walksAlong) return;
            int lead = 9 + (int)(fast * 2.5f);
            ScoutAroundOwner();
            if (!TryOwnerGround(out Point ground)) return;
            (int x, int y) = (ground.X, ground.Y);
            for (int steps = 0; steps < lead && scout.TryStep(x, y, way, out int next) && !IsTooWet(x + way, next); steps++) { x += way; y = next; }
            // She is further on than where their way ends for now: she waits there.
            if (hasPlace && walksAlong && (x - travel.Place.X) * way <= 0 && Math.Abs(y - travel.Place.Y) <= 2) return;
            walksAlong = true;
            Go(new Point(x, y), 1, false);
        }

        // They fly: she stays up beside them.
        private void ChoosePlaceInAir()
        {
            walksAlong = false;
            float level = farFromShore ? (ownerFooting.Y - SariaRoamTiles.BodyRows - 1) * 16f : OwnerPlace.Y + 21f;
            if (!body.Footed && Math.Abs(OwnerPlace.X - body.X) < 80f && Math.Abs(level - body.Feet) < 56f)
            {
                // Near enough up here, she just floats along.
                if (!hasPlace || travel.Busy) Go(new Point(body.Column, body.Row), 2, true);
                return;
            }
            ScoutAroundOwner();
            int x = Column(OwnerPlace.X + ownerPace.X * 12f), y = Row(farFromShore ? level : level + ownerPace.Y * 8f), side = body.X < OwnerPlace.X ? -1 : 1;
            for (int off = 3; off >= 0; off--)
            {
                if (!scout.Fits(x + side * off, y)) continue;
                var place = new Point(x + side * off, y);
                if (hasPlace && travel.Wanted && Math.Abs(place.X - travel.Place.X) <= 2 && Math.Abs(place.Y - travel.Place.Y) <= 2) return;
                Go(place, 1, true);
                return;
            }
        }

        private void Go(Point place, int within, bool fly)
        {
            if (!hasPlace || place != travel.Place) choseAt = now;
            hasPlace = true;
            travel.GoTo(place, within, fly, crowdAhead && Wish == RoamWish.KeepUp && OwnerTilesAway > 10f);
        }

        // Two people do not stand inside each other.
        private bool IsOnOwner(int x, int y) => Math.Abs(x * 16f - OwnerPlace.X) < 40f && Math.Abs(y * 16f - OwnerPlace.Y - 21f) < 48f;

        // The same things a person weighs when standing with a friend.
        private float RatePlaceByOwner(int x, int y, int steps, int way)
        {
            float score = -Math.Abs(steps - nature.Company);
            if (steps < 3) score -= steps == 2 ? 2f : 6f;                           // close only where there is no more room
            if (Math.Sign(body.X - OwnerPlace.X) == way) score += 3f;                // not past them to the other side
            if (followed.direction != way) score += 0.6f;                           // not right in front of them
            if (!scout.TryStep(x, y, way, out _)) score -= scout.Fits(x + way, y) ? 3f : 1.5f;  // no edges, no corners
            if (!scout.CanStand(x, y)) score -= 5f;                                 // rather dry
            else if (!scout.Holds(x - 1, y) || !scout.Holds(x, y)) score -= 2f;
            if (scout.Unpleasant(x, y) > 0f) score -= 8f;
            if (hasPlace && x == travel.Place.X && y == travel.Place.Y) score += 1.5f;  // no changing her mind over nothing
            float threat = senses.ThreatTilesFrom(new Vector2(x * 16f, y * 16f - 20f));
            if (threat < nature.Caution) score -= (nature.Caution - threat) * 1.4f;
            return score;
        }

        // --- Away from an enemy ---

        private void ChoosePlaceAway(Vector2 threat)
        {
            var bestPlace = new Point(body.Column, body.Row);
            // Somewhere else has to be clearly better than here, or she runs to and fro in a corner.
            float best = Math.Min(Vector2.Distance(Chest, threat) / 16f, nature.Caution + 7f) + 1.5f;
            if (!scout.CanStay(bestPlace.X, bestPlace.Y) && !scout.TryGround(bestPlace.X, bestPlace.Y, 12, out bestPlace.Y)) return;
            int startX = bestPlace.X, startY = bestPlace.Y;
            for (int way = -1; way <= 1; way += 2)
            {
                int x = startX, y = startY;
                for (int steps = 1; steps <= 18; steps++)
                {
                    if (!scout.TryStep(x, y, way, out int next))
                    {
                        // A drop she can take is also a way out.
                        if (!scout.Fits(x + way * 2, y) || !scout.TryGround(x + way * 2, y, 12, out next)) break;
                        x += way;
                    }
                    x += way;
                    y = next;
                    var place = new Vector2(x * 16f, y * 16f - 20f);
                    float gap = Vector2.Distance(place, threat) / 16f;
                    // Past the enemy only if there is nothing behind her.
                    bool past = Math.Sign(threat.X - body.X) == way;
                    float score = Math.Min(gap, nature.Caution + 7f) - steps * 0.12f - (past ? 5f : 0f);
                    float fromOwner = Vector2.Distance(place, OwnerPlace) / 16f;
                    if (guards || saria.IsWounded) score -= Vector2.Distance(place, home) / 16f * 0.3f;
                    if (!onHerOwn) score -= fromOwner * 0.3f + Math.Max(0f, fromOwner - 11f) * 1.5f;
                    if (canFight && !Collision.CanHitLine(place, 1, 1, fightAim, 1, 1)) score -= 3f;
                    if (scout.Unpleasant(x, y) > 0f) score -= 6f;
                    if (IsOnOwner(x, y)) score -= 3f;
                    if (score <= best) continue;
                    best = score;
                    bestPlace = new Point(x, y);
                }
            }
            Go(bestPlace, 1, false);
        }

        // --- Out of the rain ---

        private bool IsCovered(int x, int y)
        {
            for (int row = y - 4; row > y - 22; row--)
                if (scout.IsSolid(x - 1, row) && scout.IsSolid(x, row)) return true;
            return false;
        }

        private bool WantsCover()
        {
            if (!saria.IsBotheredByRain) return coverKnown = false;
            if (IsCovered(body.Column, body.Row)) return Wish == RoamWish.TakeCover;
            if (coverKnown) return true;
            int range = onHerOwn ? 30 : 10, aroundX = onHerOwn ? body.Column : Column(OwnerPlace.X);
            for (int tries = 0; tries < 8; tries++)
            {
                int x = aroundX + Main.rand.Next(-range, range + 1);
                if (!scout.TryGround(x, body.Row - 6, 14, out int y) || !scout.CanStand(x, y) || !IsCovered(x, y)) continue;
                coverPlace = new Point(x, y);
                return coverKnown = true;
            }
            return false;
        }

        // --- Things worth a look ---

        // A few random spots around her per thought: over time she finds what is there, the way a gaze wanders.
        private void LookAround()
        {
            for (int tries = 0; tries < 14; tries++)
            {
                int x = body.Column + Main.rand.Next(-26, 27), y = body.Row - 3 + Main.rand.Next(-10, 11);
                if (!WorldGen.InWorld(x, y, 10)) continue;
                Tile tile = Main.tile[x, y];
                float interest = tile.HasTile ? SariaRoamTaste.InterestIn(tile.TileType, saria.Transform) : 0f;
                if (interest <= 0f) continue;
                interest -= Math.Abs(x - body.Column) * 0.15f;
                var name = new Point(x / 4, y / 4);
                if (interest <= thingInterest || IsRemembered(seenThings, name, now)) continue;
                if (!onHerOwn && Math.Abs(x - Column(OwnerPlace.X)) > 11) continue;
                if (!Collision.CanHitLine(Eyes, 1, 1, new Vector2(x * 16 + 8, y * 16 + 8), 1, 1)) continue;
                // On her side of it, or on the other one if her owner stands there.
                int stand = x + (body.Column < x ? -2 : 3), ground;
                if (!scout.TryGround(stand, y - 1, 7, out ground) || IsOnOwner(stand, ground)) stand = 2 * x + 1 - stand;
                if (!scout.TryGround(stand, y - 1, 7, out ground) || !scout.CanStand(stand, ground) || IsOnOwner(stand, ground)) continue;
                thingInterest = interest;
                thingPlace = new Point(stand, ground);
                thingAt = new Point(x, y);
                visitedNpc = -1;
            }
        }

        private bool TryInterestingSighting(out RoamSighting best)
        {
            best = default;
            float strongest = 0f;
            foreach (RoamSighting sighting in senses.Known)
            {
                if (sighting.Kind is not (RoamSight.Animal or RoamSight.Person) || !sighting.Noticed || !sighting.Visible) continue;
                float interest = (sighting.Kind == RoamSight.Animal ? 12f : 8f) - Vector2.Distance(sighting.At, Eyes) / 16f * 0.2f;
                if (interest <= strongest || IsRemembered(seenThings, new Point(-1, sighting.Npc), now)) continue;
                strongest = interest;
                best = sighting;
            }
            return strongest > 0f;
        }

        private float InterestNow()
        {
            if (nature.Curiosity <= 0f || tiredness > 0.8f || saria.IsAsleep) return 0f;
            if (!onHerOwn && now - ownerStillSince < SettledTicks / 2) return 0f;
            if (Wish == RoamWish.Visit) return now < visitEnds ? 30f : 0f;
            LookAround();
            float interest = thingInterest;
            if (TryInterestingSighting(out RoamSighting sighting) && 12f > interest
                && (onHerOwn || Vector2.Distance(sighting.At, OwnerPlace) < 11f * 16f)
                && TryPlaceNear(sighting.At - new Vector2(Math.Sign(sighting.At.X - body.X) * 46f, 0f), 8, out Point place)
                && scout.CanStand(place.X, place.Y) && !IsOnOwner(place.X, place.Y))
            {
                interest = 12f;
                thingPlace = place;
                visitedNpc = sighting.Npc;
            }
            return interest <= 0f ? 0f : (15f + interest) * nature.Curiosity;
        }

        private void ActVisit()
        {
            speed = SariaRoamTravel.WalkSpeed;
            if (!hasPlace)
            {
                visitEnds = now + 60 * 18;
                lookUntil = 0;
                Go(thingPlace, 1, false);
            }
            Vector2 thing = new Vector2(thingAt.X * 16 + 8, thingAt.Y * 16 + 8);
            if (visitedNpc >= 0)
            {
                NPC npc = Main.npc[visitedNpc];
                if (!npc.active) { visitEnds = now; return; }
                thing = npc.Center;
                float gap = Math.Abs(thing.X - body.X);
                // Slowly near an animal, and never right on top of it.
                if (gap < 120f) speed = SariaRoamTravel.StrollSpeed;
                // Once there she lets it move about a little instead of shuffling after it.
                bool settled = lookUntil != 0 && gap < 170f;
                if (now % 20 == 0 && !settled && gap is > 74f or < 30f && TryPlaceNear(thing - new Vector2(Math.Sign(thing.X - body.X) * 46f, 0f), 8, out Point place))
                    Go(place, 1, false);
            }
            if (!travel.Arrived && travel.Moving) return;
            // Right in front of her feet it can go to and fro without her turning along.
            Facing = Math.Abs(thing.X - body.X) < 22f ? null : SideOf(thing);
            lookAt = thing;
            gaze = thing;
            if (!travel.Arrived) return;
            observes = true;
            if (lookUntil == 0)
            {
                lookUntil = now + (uint)Main.rand.Next(LookTicksShort, LookTicksLong);
                if (visitedNpc >= 0 && nature.Playful && now >= nextJoy) { saria.SetMoodFor(MoodState.Happy, 120); nextJoy = now + 2400; }
            }
            if (now >= lookUntil) visitEnds = holdWishUntil = now;
        }

        private void EndVisit()
        {
            seenThings[nextSeenThing] = new Memory
            {
                Place = visitedNpc >= 0 ? new Point(-1, visitedNpc) : new Point(thingAt.X / 4, thingAt.Y / 4),
                Until = now + BoredTicks,
            };
            nextSeenThing = (nextSeenThing + 1) % seenThings.Length;
            thingInterest = 0f;
            visitedNpc = -1;
        }

        // --- Places she has not been to ---

        private void RememberPlace(Point place)
        {
            seenPlaces[nextSeenPlace] = new Memory { Place = new Point(place.X / 9, place.Y / 7), Until = now + KnownPlaceTicks };
            nextSeenPlace = (nextSeenPlace + 1) % seenPlaces.Length;
        }

        private void ActExplore()
        {
            speed = onHerOwn ? legs.Speed * 0.85f : SariaRoamTravel.WalkSpeed;
            if (hasPlace)
            {
                HopForJoy(Math.Abs(travel.Place.X - body.Column));
                // Takes the new place in for a moment.
                if (travel.Arrived && now - arrivedAt > 20) Glance();
                return;
            }
            int range = onHerOwn ? 34 : 7, middle = Column(Anchor.X);
            float leash = Leash * 0.8f, best = float.MinValue;
            Point bestPlace = default;
            if (exploreWay == 0) exploreWay = saria.Projectile.spriteDirection;
            for (int tries = 0; tries < 9; tries++)
            {
                int x = body.Column + Main.rand.Next(-range, range + 1), from = body.Row + Main.rand.Next(-14, 9);
                if (Math.Abs(x - body.Column) < 4 || !scout.TryGround(x, from, 12, out int y) || scout.Unpleasant(x, y) > 30f) continue;
                // Only her water form goes swimming or to the ground of a pond for the fun of it.
                if (!SariaRoamTaste.LikesWater(saria.Transform) && (scout.IsWater(x, y - 2) || !scout.CanStand(x, y)) || IsOnOwner(x, y)) continue;
                int away = Math.Abs(x - middle);
                // With them she only goes where she can also stay.
                if (away > (onHerOwn ? leash : 7f) || !onHerOwn && Math.Abs(y - ownerFooting.Y) > 4) continue;
                float score = Main.rand.NextFloat(2f) - Math.Abs(y - body.Row) * 0.12f;
                if (!IsRemembered(seenPlaces, new Point(x / 9, y / 7), now)) score += 7f;
                if (Math.Sign(x - body.Column) == exploreWay) score += 2.5f;     // onward rather than back and forth
                if (Math.Abs(x - body.Column) > 11) score += 1.5f;
                if (senses.ThreatTilesFrom(new Vector2(x * 16f, y * 16f)) < nature.Caution + 3f) score -= 12f;
                if (SariaRoamTaste.LikesWater(saria.Transform) && scout.IsWater(x, y - 1)) score += 4f;
                if (!Main.dedServ && Lighting.Brightness(x, y - 2) < 0.12f && saria.Transform != 6) score -= 4f;
                if (score <= best) continue;
                best = score;
                bestPlace = new Point(x, y);
            }
            if (best == float.MinValue)
            {
                exploreWay = -exploreWay;
                // Nothing to see here, in a small hole for example.
                if (now - wishSince > 40) Begin(RoamWish.Rest);
                return;
            }
            if (Math.Sign(bestPlace.X - body.Column) != exploreWay) exploreWay = -exploreWay;
            RememberPlace(bestPlace);
            pauseThere = (uint)Main.rand.Next(50, 170);
            Go(bestPlace, 1, false);
        }
    }
}
