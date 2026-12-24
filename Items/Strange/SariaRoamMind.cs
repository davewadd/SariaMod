using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>What she is up to. A few clear things a player can read from the outside, each with a cause.</summary>
    internal enum RoamWish : byte
    {
        Rest,           // stands around, looks about
        KeepUp,         // goes to a good place near her owner
        GoHome,         // back to where she was told to stay
        Hunt,           // her cursed form walks up to her owner
        LookForOwner,   // goes where she last saw them
        GetAway,        // makes room between her and an enemy
        KeepMoving,     // a boss charges at people: she never stands still
        TakeCover,      // out of the rain
        Treat,          // her owner holds out food
        Visit,          // walks up to something and looks at it
        Explore,        // goes to see a place she has not been to
    }

    /// <summary>
    /// Saria's mind in free roam. It thinks a few times a second about what she knows (SariaRoamSenses), picks one wish
    /// and stays with it for a while. Being able to tell what she wants matters more than clever choices, so she turns
    /// to what she thinks about, and nothing she does is decided by a die roll alone.
    /// </summary>
    internal sealed partial class SariaRoamMind
    {
        private const int LostTicks = 80, SettledTicks = 420;
        // How far "around here" reaches, and how far she lets herself be pushed off her post.
        private const float LeashTiles = 32f, NightLeashTiles = 22f, PostTiles = 1.2f;
        // Her owner can move about this far without going anywhere.
        private const float FidgetRange = 70f, FidgetHeight = 60f;
        private const int SetOffTicks = 34, StrandedTicks = 420, StrandedTicksOnHunt = 600;
        private const float KeepsMovingNear = 26f, TreatTiles = 40f;
        private const int LongestRunway = 16, ShortestRunway = 7;
        private const int StrideTiles = 24, ShortestStride = 4;
        private const uint DetourTicks = 420;

        private readonly SariaRoamSenses senses = new SariaRoamSenses();
        private readonly SariaRoamTravel travel = new SariaRoamTravel();
        private readonly SariaRoamTiles scout = new SariaRoamTiles();
        private readonly SariaRoamReflexes reflexes = new SariaRoamReflexes();

        private Saria saria;
        private Player followed;
        private SariaRoamNature nature = SariaRoamNature.Healthy;
        private RoamBody body;
        private RoamLegs legs;
        // On her own the place that counts is her home, not her owner.
        private bool onHerOwn, guards, hunts, canFight, shotsBounceOff;
        private Vector2 home, fightAim;

        private uint now, nextThought, wishSince, holdWishUntil;
        private uint ownerStillSince, lostSince, apartSince, nextJoy, nextAlarm, nextHop, nextGlance;
        private Vector2 ownerPace, ownerSpot, madeRoomAt;
        private uint pulledAt, climbedAt, progressSince, turnedAt, turnedBefore;
        private Vector2 progressFrom;
        private float turnedPlace;
        private int ownerWay;
        private bool feelsOwner, wasReunited = true;
        private float tiredness;
        private int ownerInAirTicks, ownerDepth, stillTicks;
        private Point ownerFooting;
        private int breathTicks;
        private bool looksFromHere, placeByOwnerReached;
        private uint turnedLookAt;
        private int seenDirection;
        private bool crowdAhead, farFromShore;
        private Point runwayLeft, runwayRight;
        private int runwayWay = 1;
        private uint turnedOnRunway;
        private float speed;
        private bool hurried;
        private Vector2 lookAt;
        private bool observes;
        private Vector2? gaze;
        private uint glancesUntil;
        // Where she really came to stand for the home she was given.
        private Vector2 post, postOfHome;
        private uint detourUntil;
        private bool goesByDirection;

        internal RoamWish Wish { get; private set; }
        internal int? Facing { get; private set; }
        internal bool WantsToMove => travel.Moving && !travel.Hands.Looking;
        /// <summary>What her eyes rest on, and whether she stands there to take it in.</summary>
        internal Vector2? Gaze => gaze;
        internal bool Observes => observes && gaze != null;
        internal short GazesAtNpc => Wish == RoamWish.Visit ? visitedNpc : (short)-1;
        private Vector2 Eyes => new Vector2(body.X, body.Feet - 48f);
        // As high above the ground as the middle of a player.
        private Vector2 Middle => new Vector2(body.X, body.Feet - 21f);
        private Vector2 Chest => new Vector2(body.X, body.Feet - 20f);
        private float OwnerTilesAway => Vector2.Distance(OwnerPlace, Middle) / 16f;

        // Where she believes her owner is.
        private Vector2 OwnerPlace => senses.SeesOwner || feelsOwner ? followed.Center : senses.OwnerLastAt;

        /// <summary>What she stays around: her home, or her owner.</summary>
        private Vector2 Anchor => onHerOwn ? home : OwnerPlace;
        private float TilesFromAnchor => Vector2.Distance(Anchor, Middle) / 16f;
        private float Leash => Main.dayTime ? LeashTiles : NightLeashTiles;

        /// <summary>Lets go of everything, for as long as something else moves her.</summary>
        internal void Rest()
        {
            travel.Reset();
            senses.Clear();
            Wish = RoamWish.Rest;
            Facing = null;
            feelsOwner = true;
            nextThought = holdWishUntil = 0;
            reflexes.Rest();
            breathTicks = 0;
        }

        internal RoamButtons Update(Saria saria, Player owner, Player followed, in RoamBody body, in RoamLegs legs,
            bool enemyInAim, Vector2 enemyAim, out float wantedSpeed)
        {
            this.saria = saria;
            this.followed = followed;
            this.body = body;
            nature = saria.RoamNature;
            this.legs = legs.For(nature);
            guards = saria.RoamStyle == SariaRoamStyle.Guard;
            hunts = saria.RoamStyle == SariaRoamStyle.Hunt;
            onHerOwn = guards || saria.RoamStyle == SariaRoamStyle.Nearby;
            home = saria.RoamHome;
            shotsBounceOff = saria.ReflectsShots;
            canFight = enemyInAim;
            fightAim = enemyAim;
            now = Main.GameUpdateCount;
            if (nextThought == 0) Begin();

            senses.Update(now, Eyes, saria.Projectile.spriteDirection, followed);
            WatchOwner();
            GetTired();
            if (senses.NewThreat >= 0) Alarm(senses.Known[senses.NewThreat]);
            if (now >= nextThought || travel.Blocked)
            {
                Think(owner);
                nextThought = now + (uint)Main.rand.Next(9, 17);
            }
            Act();
            return Move(out wantedSpeed);
        }

        private void Begin()
        {
            ownerStillSince = wishSince = now;
            lostSince = apartSince = 0;
            nextHop = now + 300;
            nextGlance = now + 60;
            ownerPace = Vector2.Zero;
            ownerSpot = followed.Center;
            ownerFooting = new Point(Column(followed.Center.X), Row(followed.Center.Y + 21f));
            pulledAt = climbedAt = turnedAt = turnedBefore = 0;
            progressSince = now;
            feelsOwner = true;
        }

        private void WatchOwner()
        {
            ownerPace = Vector2.Lerp(ownerPace, followed.velocity, 0.08f);
            FollowOwnerSpot();
            if (OwnerTravels) ownerStillSince = now;
            if (senses.SeesOwner)
            {
                lostSince = 0;
                feelsOwner = false;
                if (OwnerTilesAway < 9f) Reunite();
            }
            else if (lostSince == 0) lostSince = now;
            else if (onHerOwn && now - lostSince > LostTicks) feelsOwner = true;
            if (now % 5 == 0 && (senses.SeesOwner || feelsOwner)) WatchOwnerFooting();
            // Her tie to them works over any distance, she only trusts her eyes first.
            if (!senses.SeesOwner && !feelsOwner && now - lostSince > LostTicks && OwnerTilesAwayForSure > 30f) feelsOwner = true;
            WatchProgress();
            if (OwnerTilesAway > 26f && apartSince == 0) { apartSince = now; wasReunited = false; }
        }

        // The place her owner is at follows them like something on a loose rope. Only when the rope is pulled are they
        // going somewhere, so running back and forth on the spot does not make her run back and forth too.
        private void FollowOwnerSpot()
        {
            Vector2 rope = OwnerPlace - ownerSpot;
            if (rope.LengthSquared() > 1600f * 1600f) { ownerSpot = OwnerPlace; return; }
            if (Math.Abs(rope.X) > FidgetRange)
            {
                if (!OwnerTravels) nextThought = Math.Min(nextThought, now + 5);
                if (Math.Sign(rope.X) != ownerWay)
                {
                    // Only within a few steps. A long way there and back is two ways.
                    turnedBefore = Math.Abs(OwnerPlace.X - turnedPlace) < 13f * 16f ? turnedAt : 0;
                    turnedAt = now;
                    turnedPlace = OwnerPlace.X;
                }
                ownerWay = Math.Sign(rope.X);
                ownerSpot.X = OwnerPlace.X - ownerWay * FidgetRange;
                pulledAt = now;
            }
            if (Math.Abs(rope.Y) > FidgetHeight)
            {
                ownerSpot.Y = OwnerPlace.Y - Math.Sign(rope.Y) * FidgetHeight;
                climbedAt = now;
            }
        }

        // Turning around again and again is pacing, not going somewhere.
        private bool OwnerPaces => turnedBefore != 0 && now - turnedBefore < 360;
        private bool OwnerTravels => now - pulledAt < SetOffTicks && !OwnerPaces;
        private bool OwnerClimbs => now - climbedAt < SetOffTicks;

        // Nothing leads to them: after a while of getting nowhere she uses the teleport she has for such cases.
        private void WatchProgress()
        {
            var at = new Vector2(body.X, body.Feet);
            if (Wish == RoamWish.GoHome) { WatchWayHome(at); return; }
            bool wants = (Wish is RoamWish.KeepUp or RoamWish.LookForOwner && !onHerOwn && !travel.Arrived || hunts) && !followed.dead && OwnerTilesAwayForSure > 11f;
            if (!wants || Vector2.DistanceSquared(at, progressFrom) > 64f * 64f) { progressFrom = at; progressSince = now; return; }
            if (now - progressSince < (hunts ? StrandedTicksOnHunt : StrandedTicks)) return;
            progressSince = now;
            saria.TeleportToOwnerInRoam(followed);
        }

        private void WatchWayHome(Vector2 at)
        {
            if (TilesFromAnchor < 6f || Vector2.DistanceSquared(at, progressFrom) > 64f * 64f) { progressFrom = at; progressSince = now; return; }
            if (now - progressSince < StrandedTicks) return;
            progressSince = now;
            saria.ReturnHomeInRoam();
        }

        // Where they stand, or last stood. Over a chasm or on a rope that place stays, she does not run to its bottom.
        private void WatchOwnerFooting()
        {
            int x = Column(followed.Center.X), y = Row(followed.Center.Y + 21f);
            ownerDepth = 0;
            while (ownerDepth < 40 && (SariaRoamTiles.Read(x, y - 2 - ownerDepth) & RoamTile.Water) != 0) ownerDepth++;
            if (ownerDepth > 0)
            {
                // In water she can stay at the surface above them.
                ownerFooting = new Point(x, y + 1 - ownerDepth + SariaRoamTiles.BodyRows - 1);
                ownerInAirTicks = 0;
                farFromShore = saria.AvoidsWaterInRoam && IsWideWater(x, ownerFooting.Y - SariaRoamTiles.BodyRows);
                return;
            }
            farFromShore = false;
            for (int row = y; row <= y + 5; row++)
                if (((SariaRoamTiles.Read(x - 1, row) | SariaRoamTiles.Read(x, row)) & (RoamTile.Solid | RoamTile.Top | RoamTile.Water)) != 0)
                {
                    ownerFooting = new Point(x, row);
                    ownerInAirTicks = 0;
                    return;
                }
            ownerInAirTicks += 5;
        }

        private static bool IsWideWater(int x, int surface)
        {
            for (int side = -6; side <= 6; side += 3)
                if ((SariaRoamTiles.Read(x + side, surface) & RoamTile.Water) == 0) return false;
            return true;
        }

        // Beside them there is no ground for her: they fly, she dives with them in her water form,
        // or they swim where she does not, and then she floats above the water.
        private bool OwnerFlies => (ownerInAirTicks > 40 || ownerDepth > 4 && saria.Transform == 1 || farFromShore) && nature.Flies;

        // She has been away for a while, or lost them, and is back.
        private void Reunite()
        {
            if (!wasReunited && apartSince != 0 && now - apartSince > 480 && nature.Playful && now >= nextJoy)
            {
                saria.SetMoodFor(MoodState.Happy, 150);
                nextJoy = now + 3600;
                if (body.Grounded && !travel.Moving) travel.Hands.Hop(5);
            }
            wasReunited = true;
            apartSince = 0;
        }

        private void GetTired()
        {
            float share = Math.Abs(body.SpeedX) / legs.Speed;
            float effort = -1.6f;  // she gets her breath back
            if (share > 0.86f) effort = 1f;
            else if (share > 0.33f) effort = 0.25f;
            if (travel.Hands.Leaping) effort += 0.6f;
            tiredness = Math.Clamp(tiredness + effort * nature.Tires / 3600f, 0f, 1f);
        }

        // The moment she notices an enemy after a quiet time shows.
        private void Alarm(in RoamSighting threat)
        {
            nextThought = now;
            lookAt = threat.At;
            if (now < nextAlarm || nature.Caution <= 0f) return;
            nextAlarm = now + 900;
            saria.ShowNotice();
        }

        private void Think(Player owner)
        {
            RoamWish wish = RoamWish.Rest;
            float strongest = 14f + tiredness * 26f;
            void Consider(RoamWish candidate, float strength)
            {
                // What she is doing keeps her a little longer, so she does not waver.
                if (candidate == Wish) strength += 7f;
                if (strength <= strongest) return;
                strongest = strength;
                wish = candidate;
            }

            scout.Begin(body.Column, body.Row, saria.AvoidsWaterInRoam);
            MarkDangers();
            if (hunts)
            {
                if (Wish != RoamWish.Hunt) Begin(RoamWish.Hunt);
                return;
            }
            Consider(RoamWish.Treat, saria.SeesTreat && OwnerTilesAwayForSure < TreatTiles ? 95f : 0f);
            // On guard she only steps aside and comes back.
            Consider(RoamWish.GetAway, guards && !saria.IsWounded ? 0f : FearNow());
            Consider(RoamWish.KeepMoving, !guards && nature.Caution > 0f && nature.Jumps > 0 && TilesFromAnchor < KeepsMovingNear && IsAttacked && FindRunway() ? 90f : 0f);
            Consider(onHerOwn ? RoamWish.GoHome : RoamWish.KeepUp, onHerOwn ? HomesickNow() : LonelyNow(owner));
            Consider(RoamWish.LookForOwner, !onHerOwn && lostSince != 0 && now - lostSince > LostTicks && !feelsOwner ? 58f : 0f);
            Consider(RoamWish.TakeCover, !guards && WantsCover() ? 34f : 0f);
            Consider(RoamWish.Visit, guards ? 0f : InterestNow());
            Consider(RoamWish.Explore, guards ? 0f : RestlessNow());

            bool urgent = wish is RoamWish.GetAway or RoamWish.KeepMoving or RoamWish.Treat || wish is RoamWish.KeepUp or RoamWish.LookForOwner && (Wish != RoamWish.GetAway || OwnerTilesAway > 13f);
            bool finished = Wish is not RoamWish.Rest && travel.Arrived && now >= holdWishUntil;
            if (wish != Wish && (urgent || now >= holdWishUntil || finished)) Begin(wish);
            else if (travel.Blocked) GiveUp();
        }

        // Her routes lead around the enemies she knows of. A crowd between her and her owner is flown over.
        private void MarkDangers()
        {
            travel.Planner.ForgetDangers();
            crowdAhead = false;
            if (nature.Caution <= 0f) return;
            int between = 0;
            foreach (ref readonly RoamSighting sighting in senses.Known)
            {
                if (sighting.Kind != RoamSight.Threat || !sighting.Noticed || now - sighting.LastSeen > 90) continue;
                Vector2 at = sighting.Expected(now);
                travel.Planner.AvoidDanger(new Point(Column(at.X), Row(at.Y)));
                if (Math.Abs(at.X - body.X) < 18f * 16f && (at.X - body.X) * (OwnerPlace.X - body.X) > 0f) between++;
            }
            crowdAhead = between >= 3 && nature.Flies;
        }

        private void Begin(RoamWish wish)
        {
            if (Wish == RoamWish.Visit && wish != RoamWish.Visit) EndVisit();
            Wish = wish;
            wishSince = now;
            holdWishUntil = now + wish switch
            {
                RoamWish.GetAway => 45u, RoamWish.Rest => 50u, RoamWish.Visit => 90u, RoamWish.Explore => 60u, _ => 30u,
            };
            hasPlace = looksFromHere = false;
            Facing = null;
            nextGlance = now + (uint)Main.rand.Next(50, 130);
            if (wish == RoamWish.Rest) travel.Stop();
        }

        // Nowhere to go: she lets it be, and does not try the same thing again at once.
        private void GiveUp()
        {
            if (Wish == RoamWish.Visit) EndVisit();
            if (Wish == RoamWish.Explore) RememberPlace(travel.Place);
            travel.Stop();
            hasPlace = false;
            if (Wish is RoamWish.Visit or RoamWish.Explore or RoamWish.TakeCover) Begin(RoamWish.Rest);
        }

        // --- How strongly she wants something ---

        private float FearNow()
        {
            if (nature.Caution <= 0f) return 0f;
            float caution = canFight ? nature.Caution * 0.7f : nature.Caution;
            if (!senses.TryNearestThreat(Chest, (caution + 5f) * 16f, out RoamSighting threat)) return 0f;
            Vector2 away = threat.Expected(now) - Chest;
            float tiles = away.Length() / 16f;
            bool comes = threat.Speed.X * away.X < 0f || Math.Abs(threat.Speed.X) < 0.2f;
            // One that walks off or only stands there worries her less.
            if (!comes) tiles += 3f;
            else if (threat.Speed.LengthSquared() < 0.1f) tiles += 2.5f;
            return tiles < caution ? 70f + (caution - tiles) * 2f : Wish == RoamWish.GetAway && tiles < caution + 4f ? 60f : 0f;
        }

        private float HomesickNow()
        {
            bool onTheWay = Wish == RoamWish.GoHome;
            if (!guards) return TilesFromAnchor > Leash || onTheWay && TilesFromAnchor > Leash * 0.55f ? 62f : 0f;
            if (onTheWay && travel.Arrived) { post = Middle; postOfHome = home; }
            float tiles = postOfHome == home ? Vector2.Distance(post, Middle) / 16f : TilesFromAnchor;
            return tiles > PostTiles || onTheWay && !travel.Arrived ? 66f : 0f;
        }

        private float LonelyNow(Player owner)
        {
            float tiles = OwnerTilesAway;
            if (!senses.SeesOwner && !feelsOwner && lostSince != 0 && now - lostSince > LostTicks) return 0f;
            // Beside water she keeps out of, or below a cliff, the place that counts is the one she can stand on.
            float sideways = Math.Abs(OwnerPlace.X - body.X) / 16f, upOrDown = Math.Abs(ownerFooting.Y * 16f - body.Feet) / 16f;
            if (ownerDepth > 0 && saria.AvoidsWaterInRoam && placeByOwnerReached && sideways < 30f && !OwnerTravels) return 0f;
            bool travels = OwnerTravels;
            if (OwnerFlies && tiles < 60f) return 52f;
            if (Wish == RoamWish.KeepUp && (travels || !travel.Arrived)) return 50f;
            // They stopped right where she stands: after a moment she makes room. Walking past them she just goes on.
            if (!travels && now - ownerStillSince > 90 && ownerPace.LengthSquared() < 0.1f && body.Footed && Math.Abs(OwnerPlace.X - body.X) < 34f && IsOnOwner(body.Column, body.Row)
                && (Wish == RoamWish.KeepUp && !travel.Arrived || !travel.Busy && Vector2.DistanceSquared(madeRoomAt, ownerSpot) > 64f)) { madeRoomAt = ownerSpot; return 46f; }
            if (sideways < RoomBeside(owner) && upOrDown < RoomAbove() && (senses.SeesOwner || feelsOwner)) return 0f;
            // Far from them she would rather run past an enemy than stay behind.
            return tiles > 13f ? 78f + Math.Min(tiles - 13f, 20f) * 2f : 44f + tiles * 0.5f;
        }

        // While both stand around she has room to move. Once they set off, or need her, she stays near.
        private float RoomBeside(Player owner)
        {
            if (OwnerTravels) return Math.Clamp(6f - Math.Abs(ownerPace.X) * 0.7f, 2.5f, 5.5f);
            if (owner.statLife < owner.statLifeMax2 * 0.4f) return 5.5f;
            return Wish is RoamWish.Visit or RoamWish.Explore ? 15f : 7.5f;
        }

        private float RoomAbove()
        {
            // On a stair or a rope she lets them get somewhere first.
            if (OwnerClimbs) return 7f;
            if (Wish is RoamWish.Visit or RoamWish.Explore) return 9f;
            return Wish == RoamWish.KeepUp || OwnerTravels ? 3.2f : 4.6f;
        }

        private float RestlessNow()
        {
            if (nature.Curiosity <= 0f || tiredness > 0.75f || saria.IsAsleep || saria.OwnerSleeps) return 0f;
            if (!onHerOwn && now - ownerStillSince < SettledTicks) return 0f;
            if (Wish == RoamWish.Explore) return !travel.Arrived || now - arrivedAt < pauseThere ? 26f : 0f;
            float idle = Wish == RoamWish.Rest ? (now - wishSince) / 60f : 0f;
            return (onHerOwn ? 12f : 8f) + idle * (onHerOwn ? 3.4f : 1.3f);
        }

        // --- Doing it ---

        private void Act()
        {
            hurried = false;
            observes = false;
            gaze = now < glancesUntil && !travel.Busy ? lookAt : null;
            speed = SariaRoamTravel.WalkSpeed;
            switch (Wish)
            {
                case RoamWish.KeepUp: ActKeepUp(); break;
                case RoamWish.GoHome: ActGoHome(); break;
                case RoamWish.Hunt: ActHunt(); break;
                case RoamWish.LookForOwner: ActLookForOwner(); break;
                case RoamWish.GetAway: ActGetAway(); break;
                case RoamWish.KeepMoving: ActKeepMoving(); break;
                case RoamWish.TakeCover: ActTakeCover(); break;
                case RoamWish.Treat: ActTreat(); break;
                case RoamWish.Visit: ActVisit(); break;
                case RoamWish.Explore: ActExplore(); break;
                default: ActRest(); break;
            }
            if (!nature.Rushes) speed = Math.Min(speed, legs.TopSpeed);
            // She first comes to a stop, then looks. Only an enemy makes her turn at once.
            stillTicks = travel.Busy || !body.Footed || Math.Abs(body.SpeedX) > 0.2f ? 0 : stillTicks + 1;
            if (saria.Projectile.spriteDirection != seenDirection) { seenDirection = saria.Projectile.spriteDirection; turnedLookAt = now; }
            if (travel.Busy || stillTicks < (Wish == RoamWish.GetAway ? 2 : 16) || now - turnedLookAt < 30) Facing = null;
        }

        private int SideOf(Vector2 place) => Math.Abs(place.X - body.X) < 6f ? 0 : Math.Sign(place.X - body.X);

        private void ActKeepUp()
        {
            float away = Math.Abs(OwnerPlace.X - body.X) / 16f;
            // While she only remembers where they were, that place does not change.
            bool knows = senses.SeesOwner || feelsOwner;
            int way = OwnerTravels ? ownerWay : 0;
            if (OwnerFlies) { if (now % 10 == 0 || !hasPlace) ChoosePlaceInAir(); }
            else if (way != 0) { if (knows || !hasPlace) ChoosePlaceAlong(way); }
            else if (now % 10 == 0 && knows && !(OwnerClimbs && OwnerTilesAway < 8f) || !hasPlace || walksAlong) ChoosePlaceByOwner();

            bool level = Math.Abs(OwnerPlace.Y + 21f - body.Feet) < 7f * 16f;
            if (way != 0 && level && away < 14f) speed = PaceBeside(way);
            else if (away > 9f || !level) { speed = legs.TopSpeed * CatchUp(away); hurried = away > 16f; }
            else speed = away > 5.5f ? legs.Speed : SariaRoamTravel.WalkSpeed;
            Facing = SideOf(OwnerPlace);
            HopForJoy(away);
        }

        // Two people walking together: she keeps her place beside them and only her pace changes.
        private float PaceBeside(int way)
        {
            float pace = Math.Max(0f, ownerPace.X * way), company = Math.Max(nature.Company, 3f);
            float ahead = (body.X - OwnerPlace.X) * way / 16f;
            float missing = (ahead > 0f ? company : -company) - ahead;
            // In front she waits for them to come up. Behind she closes the gap.
            float wanted = pace + missing * 0.2f;
            return Math.Clamp(wanted, ahead > company + 4f ? 0.5f : Math.Min(pace, 1f), legs.TopSpeed * CatchUp(missing));
        }

        // With the same boots she could never catch up, so the further behind she is the faster she may be.
        private static float CatchUp(float tiles) => 1.04f + Math.Clamp((tiles - 5f) * 0.035f, 0f, 0.4f);

        // On a long run people jump just because they can.
        private void HopForJoy(float tilesLeft)
        {
            if (!nature.Playful || now < nextHop || tilesLeft < 9f || !body.Grounded || travel.Hands.Leaping || Math.Abs(body.SpeedX) < 2.4f) return;
            nextHop = now + (uint)Main.rand.Next(320, 900);
            if (HasFurnitureAhead()) return;
            if (!scout.IsSolid(body.Column, body.Row - 6) && !travel.Hands.NeedsRun(body)) travel.Hands.Hop(Main.rand.Next(4, 13));
        }

        // She would come down on it.
        private bool HasFurnitureAhead()
        {
            int way = Math.Sign(body.SpeedX);
            for (int along = 0; along <= 12; along++)
                for (int up = 0; up <= 3; up++)
                    if (scout.IsFurniture(body.Column + along * way, body.Row - up)) return true;
            return false;
        }

        private void ActGoHome()
        {
            // After a sidestep she walks back to her post, from far away she runs.
            speed = TilesFromAnchor > 6f ? legs.Speed : SariaRoamTravel.WalkSpeed;
            // Further away than she can look ahead, the direction is enough to set off. Once it is in sight she looks for the right spot.
            var direct = new Point(Column(home.X), Row(home.Y + 21f));
            bool seen = scout.Contains(direct.X, direct.Y);
            if (hasPlace && !(goesByDirection && seen)) return;
            goesByDirection = !seen;
            hasPlace = !seen || TryPlaceNear(home, 20, out direct);
            if (hasPlace) travel.GoTo(direct, seen && guards ? 0 : 3);
        }

        // Straight at them, as far as her feet carry her. She neither hurries nor stops to think,
        // only where the way ends does she look for another one, and then she stays with it.
        private void ActHunt()
        {
            speed = legs.Speed;
            feelsOwner = true;
            Facing = SideOf(followed.Center);
            if (followed.dead) { travel.Stop(); hasPlace = false; return; }
            if (now % 12 != 0 && hasPlace) return;
            if (now < detourUntil && travel.Busy && !travel.Blocked) return;
            if (travel.Blocked) travel.Stop();
            scout.Begin(body.Column, body.Row, saria.AvoidsWaterInRoam);
            if (TryWalkToward(followed.Center, out Point ahead)) { detourUntil = 0; Go(ahead, 0, false); return; }
            ScoutAroundOwner();
            if (!TryOwnerGround(out Point ground)) return;
            detourUntil = now + DetourTicks;
            Go(ground, 1, false);
        }

        // Step by step in their direction, down a drop as well. Not worth it if they are right above or below her.
        private bool TryWalkToward(Vector2 place, out Point end)
        {
            int way = Math.Sign(place.X - body.X), left = Math.Abs(Column(place.X) - body.Column), x = body.Column, y = body.Row, steps = 0;
            for (; steps < Math.Min(left, StrideTiles); steps++)
            {
                if (!scout.TryStep(x, y, way, out int next) && !(scout.Fits(x + way, y) && scout.TryGround(x + way, y, 14, out next))) break;
                if (scout.Unpleasant(x + way, next) > 100f) break;
                x += way;
                y = next;
            }
            end = new Point(x, y);
            return steps >= ShortestStride || steps == left && Math.Abs(y - Row(place.Y + 21f)) <= 4;
        }

        private void ActLookForOwner()
        {
            speed = legs.Speed;
            if (!hasPlace)
            {
                // A little further than where they went out of sight, in the direction they were going.
                Vector2 last = senses.OwnerLastAt + new Vector2(Math.Clamp(senses.OwnerLastSpeed.X * 26f, -96f, 96f), 0f);
                hasPlace = TryPlaceNear(last, 14, out Point place);
                if (!hasPlace) feelsOwner = true;
                // Already there: no use in taking two steps, she only looks around.
                else if (Math.Abs(place.X - body.Column) <= 4 && Math.Abs(place.Y - body.Row) <= 1) { travel.Stop(); looksFromHere = true; arrivedAt = now; }
                else travel.GoTo(place, 1);
            }
            if (OwnerTilesAwayForSure > 45f || travel.Blocked) feelsOwner = true;
            if (travel.Arrived || looksFromHere)
            {
                // Looks to both sides. If they are gone, the bond between them tells her where to go.
                uint waited = now - arrivedAt;
                int went = senses.OwnerLastSpeed.X < 0f ? -1 : 1;
                bool near = OwnerTilesAwayForSure < 24f;
                Facing = near || waited < 44 ? went : -went;
                if (waited > (near ? 40 : 78)) feelsOwner = true;
            }
        }

        private float OwnerTilesAwayForSure => Vector2.Distance(followed.Center, Middle) / 16f;

        private void ActGetAway()
        {
            speed = legs.Speed;
            hurried = true;
            if (!senses.TryNearestThreat(Chest, 40f * 16f, out RoamSighting threat)) return;
            Vector2 at = threat.Expected(now);
            // She runs a good way, then turns and watches until it is close again.
            float gap = Vector2.Distance(at, Chest) / 16f;
            if (!hasPlace || travel.Blocked || travel.Arrived && gap < nature.Caution * 0.7f) ChoosePlaceAway(at);
            Facing = SideOf(at);
        }

        // A boss charges or somebody shoots: whoever stands still is hit. Her barrier takes care of shots, but not of a boss that fires them.
        private bool IsAttacked => senses.UnderFire && (!shotsBounceOff || senses.KnowsBoss) || senses.KnowsCharger(Eyes, 60f * 16f);

        // The even stretch around her owner or her home she can run up and down on.
        private bool FindRunway()
        {
            if (!body.Footed) return Wish == RoamWish.KeepMoving;
            runwayLeft = RunwayEnd(-1);
            runwayRight = RunwayEnd(1);
            return runwayRight.X - runwayLeft.X >= ShortestRunway;
        }

        private Point RunwayEnd(int way)
        {
            int x = body.Column, y = body.Row, middle = Column(Anchor.X);
            while ((x + way - middle) * way <= LongestRunway && Math.Abs(x + way - body.Column) <= 40 && scout.TryStep(x, y, way, out int next)
                && scout.Unpleasant(x + way, next) < 30f) { x += way; y = next; }
            return new Point(x, y);
        }

        // Up and down at full speed, so that nothing aimed at her arrives where she is. The rest is done by her reflexes.
        private void ActKeepMoving()
        {
            speed = legs.TopSpeed;
            hurried = true;
            // Right after it shot past there is time to turn. Better there than at the end, with the next one already coming.
            float left = Math.Abs((runwayWay > 0 ? runwayRight.X : runwayLeft.X) - body.Column), length = runwayRight.X - runwayLeft.X;
            bool turnsNow = hasPlace && now - turnedOnRunway > 70 && left < length * 0.6f && senses.ChargerIsLeaving(Chest);
            if (hasPlace && !turnsNow && !travel.Arrived && !travel.Blocked) return;
            // Turning around takes her speed away, so not while something is on its way to her.
            if (hasPlace && !turnsNow && travel.Arrived && reflexes.SeesOneComing && now - arrivedAt < 40) return;
            if (hasPlace) { runwayWay = -runwayWay; turnedOnRunway = now; }
            else if (Math.Abs(body.SpeedX) > 0.5f) runwayWay = Math.Sign(body.SpeedX);
            if (!FindRunway()) return;
            hasPlace = true;
            travel.GoTo(runwayWay > 0 ? runwayRight : runwayLeft, 1);
        }

        private void ActTakeCover()
        {
            speed = legs.Speed;
            if (!hasPlace) { hasPlace = true; travel.GoTo(coverPlace, 1); }
            if (travel.Arrived) Glance();
        }

        private void ActTreat()
        {
            speed = legs.Speed;
            if (now % 8 == 0 || !hasPlace)
            {
                hasPlace = TryPlaceNear(followed.Center + new Vector2(followed.direction * 16f, 0f), 10, out Point place);
                if (hasPlace) travel.GoTo(place, 0);
            }
            Facing = SideOf(followed.Center);
        }

        private void ActRest()
        {
            if (travel.Wanted) travel.Stop();
            Glance();
        }

        // Standing still she looks at whatever is going on, most often at her owner.
        private void Glance()
        {
            if (travel.Moving || now < nextGlance) return;
            nextGlance = now + (uint)Main.rand.Next(110, 300);
            if (senses.TryNearestThreat(Eyes, 30f * 16f, out RoamSighting threat)) lookAt = threat.At;
            else if (TryInterestingSighting(out RoamSighting sighting) && Main.rand.NextBool()) lookAt = sighting.At;
            else if (senses.SeesOwner && !Main.rand.NextBool(3)) lookAt = followed.Center;
            else lookAt = new Vector2(body.X - saria.Projectile.spriteDirection * 200f, body.Feet);
            Facing = SideOf(lookAt);
            glancesUntil = now + 100;
        }

        // --- Moving ---

        private RoamButtons Move(out float wantedSpeed)
        {
            bool wasArrived = travel.Arrived;
            RoamButtons keys = travel.Update(body, legs, speed, hurried, nature.Flies, saria.AvoidsWaterInRoam, out wantedSpeed);
            if (travel.Arrived && !wasArrived) arrivedAt = now;
            if (Wish == RoamWish.KeepUp) placeByOwnerReached = travel.Arrived && travel.Place == lastPlaceByOwner;
            CatchBreath(ref keys);
            // Her attacks go on while she moves, so in front of a boss or under fire she does not stop for them.
            if (saria.IsCastingAttack && body.Footed && !travel.Hands.Leaping && Wish is not (RoamWish.GetAway or RoamWish.KeepMoving) && !reflexes.Active)
            {
                // She stands still for an attack and faces what she aims at.
                keys = default;
                Facing = SideOf(fightAim);
            }
            GetOutOfTheWay(ref keys, ref wantedSpeed);
            return keys;
        }

        // Getting hit comes before everything else.
        private void GetOutOfTheWay(ref RoamButtons keys, ref float wantedSpeed)
        {
            if (nature.Caution <= 0f) return;
            bool was = reflexes.Active;
            if (reflexes.Update(now, senses, body, legs, keys, travel.Hands, nature.Flies, shotsBounceOff, Anchor, out RoamButtons escape))
            {
                if (!was) travel.Hands.Drop();
                keys = escape;
                wantedSpeed = legs.TopSpeed;
            }
            else if (was)
            {
                hasPlace = false;
                nextThought = now;
                if (reflexes.EndedFlying) travel.GoOnFlying();
            }
        }

        // Hurt or worn out, she stops every so often.
        private void CatchBreath(ref RoamButtons keys)
        {
            if (nature.Tires < 3f || Wish is RoamWish.GetAway || travel.Hands.Leaping || !body.Footed) return;
            if (breathTicks > 0) { breathTicks--; travel.Hands.StandsOnPurpose(); keys.X = 0; keys.Jump = false; return; }
            if (tiredness < 0.35f || !travel.Moving) return;
            breathTicks = Main.rand.Next(70, 130);
            tiredness = 0.05f;
        }
    }
}
