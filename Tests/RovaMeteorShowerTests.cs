using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class RovaCoreVisualTests
{
    private const int ShowerMeteorType = 806;
    private const float MeteorEruptionMarker = -2f;
    private const float BeamImpactMarker = -3f;
    private static readonly Type MeteorTail = typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.RovaMeteorTail", true);

    private static EruptionClusterEmber SkyMeteor(int slot = -1)
    {
        var value = new EruptionClusterEmber();
        var projectile = new Projectile { owner = 0, active = true, type = 0, identity = 400 + Math.Max(0, slot) };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(value, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, value);
        value.SetDefaults();
        if (slot >= 0) { projectile.whoAmI = slot; GameMain.projectile[slot] = projectile; }
        return value;
    }

    private static void ConfigureSkyFall(EruptionClusterEmber meteor, Vector2 landing)
        => typeof(EruptionClusterEmber).GetMethod("ConfigureSkyFall", All).Invoke(meteor, new object[] { landing });

    private static T Constant<T>(Type type, string name) => (T)type.GetField(name, All).GetRawConstantValue();

    private static void CheckMeteorShower(RovaBeam beam, FairyPlayer fairy,
        List<(int type, int damage, float marker, Vector2 position, float kind)> spawned,
        List<Vector2> velocities)
    {
        RegisterProjectile<EruptionClusterEmber>(ShowerMeteorType);
        var update = typeof(RovaBeam).GetMethod("UpdateMeteorShower", All);
        var reset = typeof(RovaBeam).GetMethod("ResetMeteorShower", All);
        var warning = typeof(RovaBeam).GetMethod("MeteorWarningIntensity", All);
        int cap = Constant<int>(typeof(RovaBeam), "MaximumShowerMeteorsPerOwner");
        var owner = GameMain.player[0];
        Vector2 savedOwnerCenter = owner.Center; bool savedOwnerActive = owner.active;
        Vector2 impact = new Vector2(1200, 2400);
        int age = 1000;
        // The spawn hook returns slot 999. A real meteor there receives each
        // ConfigureSkyFall call; with its start at zero, its horizontal travel
        // is the landing X chosen by the beam.
        Projectile previousProbe = GameMain.projectile[999];
        EruptionClusterEmber probe = null;
        var landingX = new List<float>();
        void NewProbe() { probe = SkyMeteor(999); probe.Projectile.Center = Vector2.Zero; }
        void Tick(int count = 1)
        {
            for (int i = 0; i < count; i++)
            {
                Set(beam, "BeamActiveTimer", ++age);
                update.Invoke(beam, new object[] { owner });
                if (Field<bool>(probe, "flightConfigured"))
                {
                    landingX.Add(probe.Projectile.velocity.X * Field<int>(probe, "returnTicks"));
                    probe.Projectile.active = false; NewProbe();
                }
            }
        }
        void Contact(Vector2 point, bool touching = true, bool liquid = false)
        {
            Set(beam, "SurfaceContactReached", touching);
            Set(beam, "SurfaceContactIsLiquid", liquid);
            Set(beam, "SurfaceContactPosition", point);
        }
        void Reset()
        {
            reset.Invoke(beam, null);
            Set(beam, "BeamEnding", false);
            Set(beam, "BeamTravelLength", 400f);
            beam.Projectile.Center = new Vector2(800, 2400);
            beam.Projectile.rotation = 0f;
            Contact(impact);
            fairy.SariaUpgrade10 = true;
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            // The owner stands at the hit, so the usual start is already above their view.
            owner.active = true; owner.dead = false; owner.Center = impact;
            landingX.Clear();
            if (probe != null) probe.Projectile.active = false;
            NewProbe();
        }
        float Heat(Vector2 observer) => (float)warning.Invoke(beam, new object[] { observer });
        int Meteors(int start) => spawned.Skip(start).Count(p => p.type == ShowerMeteorType);

        try
        {
            Reset(); fairy.SariaUpgrade10 = false; int start = spawned.Count; Tick(120);
            Check(Meteors(start) == 0 && Heat(impact) == 0f, "the tile shower and its warning need the first eruption upgrade");

            Reset(); start = spawned.Count; Tick();
            float firstHeat = Heat(impact);
            Check(firstHeat > 0f && firstHeat < 0.1f, "the meteor warning starts as soon as the beam touches tiles and ramps up");
            Tick(28);
            Check(Meteors(start) == 0, "the beam must rest on tiles for half a second before the first meteor");
            Tick();
            var first = spawned.Skip(start).Where(p => p.type == ShowerMeteorType).ToArray();
            Check(first.Length == 1 && first[0].damage == Math.Max(1, beam.Projectile.damage / 4)
                && first[0].marker == impact.Y && first[0].kind >= 0 && first[0].kind < 5 && first[0].kind == (int)first[0].kind,
                "the first shower meteor uses one fourth of the beam damage, aims at the hit height and keeps a normal flame lane");
            Check(first[0].position.Y <= impact.Y - 760f && first[0].position.Y >= impact.Y - 1100f
                && Math.Abs(first[0].position.X - impact.X) <= 540f,
                "the meteor starts far above the screen and to one side of the hit");
            Check(Math.Abs(Heat(impact) - 1f) < 0.001f && Heat(impact + new Vector2(1000, 0)) == 0f
                && Heat(impact + new Vector2(0, -1100)) == 0f,
                "the warning covers the landing area only, at full strength once the shower starts");
            update.Invoke(beam, new object[] { owner });
            Check(Meteors(start) == 1, "a repeated beam timer sample cannot add another meteor");

            float maximumDrop = Constant<float>(typeof(EruptionClusterEmber), "MaximumSkyFallDrop");
            float margin = Constant<float>(typeof(EruptionClusterEmber), "SkyFallViewMargin");
            Vector2 view = (Vector2)typeof(EruptionClusterEmber).GetMethod("AssumedViewHalfSize", All).Invoke(null, null);
            Vector2 FirstStart(Vector2 ownerCenter)
            {
                Reset(); owner.Center = ownerCenter; int from = spawned.Count; Tick(30);
                var made = spawned.Skip(from).Where(p => p.type == ShowerMeteorType).ToArray();
                return made.Length == 1 ? made[0].position : new Vector2(float.NaN);
            }
            Vector2 above = impact - new Vector2(0, 900f);
            Vector2 raised = FirstStart(above);
            Check(raised.Y <= above.Y - view.Y - margin + 0.5f && raised.Y >= impact.Y - maximumDrop - 0.5f,
                "a player standing above the hit never sees the meteor appear: it starts above their view");
            Vector2 highest = FirstStart(impact - new Vector2(0, 3000f));
            Check(Math.Abs(highest.Y - (impact.Y - maximumDrop)) < 0.5f,
                "for a player far above the hit, the meteor starts no higher than its highest point");
            Vector2 aside = FirstStart(impact + new Vector2(4000f, -3000f));
            Check(aside.Y <= impact.Y - 760f && aside.Y >= impact.Y - 1100f,
                "a player far to the side does not raise the meteor");

            var spawnTicks = new List<int>(); int seen = Meteors(start);
            for (int i = 0; i < 300; i++)
            {
                Tick();
                if (Meteors(start) > seen) { spawnTicks.Add(age); seen = Meteors(start); }
            }
            var gaps = spawnTicks.Zip(spawnTicks.Skip(1), (a, b) => b - a).ToArray();
            Console.WriteLine($"Shower cadence: meteors={spawnTicks.Count}, gaps={string.Join(",", gaps)}");
            Check(gaps.Length > 10 && gaps.All(gap => gap >= 16 && gap <= 24) && gaps.Distinct().Count() > 2,
                "meteors fall about three times a second with slightly varied spacing");
            Check(landingX.Count == spawnTicks.Count + 1, "every spawned meteor is configured toward its landing");

            Reset(); start = spawned.Count; Tick(2400);
            var distances = landingX.Select(x => x - impact.X).ToArray();
            Console.WriteLine($"Shower landing offsets: count={distances.Length}, near={distances.Count(d => Math.Abs(d) < 90f)}, far={distances.Count(d => Math.Abs(d) > 150f)}, max={distances.Max(d => Math.Abs(d)):F1}");
            Check(distances.Length > 90 && distances.All(d => Math.Abs(d) >= 23.9f && Math.Abs(d) <= 220.1f)
                && distances.Any(d => d < 0) && distances.Any(d => d > 0)
                && distances.Count(d => Math.Abs(d) < 90f) > distances.Count(d => Math.Abs(d) > 150f)
                && distances.Any(d => Math.Abs(d) > 170f),
                "landings spread to both sides of the hit, mostly close with some farther out");

            Reset();
            for (int i = 0; i < 54; i++) { Contact(impact + new Vector2(i / 6 * 120f, 0)); Tick(); }
            Check(Field<int>(beam, "meteorImpactCount") == 8, "a sweeping beam keeps a short trail of eight recent hit points");
            Check(Heat(impact + new Vector2(360, 0)) > 0.99f && Heat(impact + new Vector2(960, 0)) > 0.99f,
                "the warning covers the whole recent sweep");

            Reset(); start = spawned.Count; Tick(40);
            int beforeLoss = Meteors(start);
            Contact(impact, touching: false); Tick(80);
            Check(Meteors(start) > beforeLoss, "meteors keep falling briefly on recent hits after the beam leaves the tiles");
            Tick(20); int afterLoss = Meteors(start); Tick(120);
            Check(Meteors(start) == afterLoss && Heat(impact) == 0f,
                "a second and a half after the last hit, the shower and warning stop");

            Reset(); start = spawned.Count; Contact(impact, liquid: true); Tick(120);
            Check(Meteors(start) == 0 && Heat(impact) == 0f, "liquid contact cannot start a meteor shower or its warning");
            Reset(); start = spawned.Count; Contact(impact, touching: false); Tick(120);
            Check(Meteors(start) == 0, "a beam in open air without a tile hit cannot start a meteor shower");

            foreach (int mode in new[] { NetmodeID.Server, NetmodeID.MultiplayerClient })
            {
                Reset(); GameMain.netMode = mode; GameMain.myPlayer = 1; start = spawned.Count; Tick(120);
                Check(Meteors(start) == 0 && (mode == NetmodeID.Server || Heat(impact) > 0.99f),
                    "observers see the warning but never duplicate the owner's meteors, mode " + mode);
            }

            Reset(); start = spawned.Count; Tick(30); Set(beam, "BeamEnding", true); int ended = Meteors(start); Tick(120);
            Check(ended == 1 && Meteors(start) == ended && Heat(impact) == 0f, "the shower and warning stop when the beam fades out");

            Reset(); start = spawned.Count;
            var capped = new List<EruptionClusterEmber>();
            for (int slot = 100; slot < 100 + cap; slot++)
            {
                var meteor = SkyMeteor(slot); Set(meteor, "skyFall", true); capped.Add(meteor);
            }
            var eruption = SkyMeteor(120);
            Tick(120);
            Check(cap == 10 && Meteors(start) == 0,
                "ten falling shower meteors cap further meteors, while ordinary eruption meteors do not count");
            capped[0].Projectile.active = false;
            for (int i = 0; i < 30 && Meteors(start) == 0; i++) Tick();
            Check(Meteors(start) == 1, "a free slot admits the next meteor within one spawn interval");
            foreach (var meteor in capped) meteor.Projectile.active = false;
            eruption.Projectile.active = false;
        }
        finally
        {
            if (probe != null) probe.Projectile.active = false;
            GameMain.projectile[999] = previousProbe;
            reset.Invoke(beam, null);
            Set(beam, "SurfaceContactReached", false);
            Set(beam, "BeamEnding", false);
            beam.Projectile.Center = new Vector2(800);
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            owner.Center = savedOwnerCenter; owner.active = savedOwnerActive;
        }
        CheckMeteorLandingSurface();
        CheckSkyFallFlight(spawned);
    }

    private static void CheckSkyFallFade(Action<EruptionClusterEmber> step, Vector2 landing)
    {
        var fade = typeof(EruptionClusterEmber).GetMethod("UpdateSkyFallFade", All);
        int fadeTicks = Constant<int>(typeof(EruptionClusterEmber), "SkyFallFadeInTicks");
        int savedWidth = GameMain.screenWidth, savedHeight = GameMain.screenHeight;
        Vector2 savedScreen = GameMain.screenPosition;
        try
        {
            // This client's view is centered on the landing.
            GameMain.screenWidth = 1920; GameMain.screenHeight = 1080;
            GameMain.screenPosition = landing - new Vector2(960f, 540f);
            EruptionClusterEmber Fly(float height)
            {
                var meteor = SkyMeteor(); meteor.Projectile.Center = landing - new Vector2(0, height);
                meteor.Projectile.ai[0] = landing.Y; ConfigureSkyFall(meteor, landing);
                step(meteor); fade.Invoke(meteor, null);
                return meteor;
            }
            var seen = Fly(400f);
            float first = seen.Projectile.Opacity;
            for (int i = 0; i < fadeTicks / 2; i++) { step(seen); fade.Invoke(seen, null); }
            float half = seen.Projectile.Opacity;
            Color halfColor = seen.GetAlpha(Color.White) ?? Color.Transparent;
            for (int i = 0; i < fadeTicks; i++) { step(seen); fade.Invoke(seen, null); }
            Check(first == 0f && half > 0.4f && half < 0.6f && seen.Projectile.Opacity == 1f
                && halfColor == new Color(255, 255, 255, 100) * half,
                "a meteor that starts inside this player's view fades in over its first ticks");
            var hidden = Fly(2000f);
            Check(hidden.Projectile.Opacity == 1f, "a meteor that starts above this player's view is drawn at full strength");
        }
        finally
        {
            GameMain.screenWidth = savedWidth; GameMain.screenHeight = savedHeight; GameMain.screenPosition = savedScreen;
        }
    }

    // A hill on the slanted path must be hit on its surface, and a meteor that
    // starts inside rock must still arm once it falls into the open cave.
    private static void CheckSkyFallArming(Action<EruptionClusterEmber> step, Vector2 landing)
    {
        float armHeight = Constant<float>(typeof(EruptionClusterEmber), "SkyFallArmHeight");
        bool wasStoneSolid = GameMain.tileSolid[TileID.Stone];
        GameMain.tileSolid[TileID.Stone] = true;
        var placed = new List<Point>();
        void Stone(int x, int y) { Tile tile = GameMain.tile[x, y]; tile.HasTile = true; tile.TileType = TileID.Stone; placed.Add(new Point(x, y)); }
        EruptionClusterEmber Replica(EruptionClusterEmber source)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) source.SendExtraAI(writer);
            stream.Position = 0; var replica = SkyMeteor();
            using (var reader = new BinaryReader(stream)) replica.ReceiveExtraAI(reader);
            replica.Projectile.ai[0] = landing.Y;
            replica.Projectile.position = source.Projectile.position; replica.Projectile.velocity = source.Projectile.velocity;
            return replica;
        }
        bool Solid(EruptionClusterEmber meteor)
            => Collision.SolidCollision(meteor.Projectile.position, meteor.Projectile.width, meteor.Projectile.height);
        try
        {
            // Fly the open path once, then raise a hill 10 tiles tall where the
            // same path passes 160 px above the landing.
            var free = SkyMeteor(); free.Projectile.Center = landing + new Vector2(-260f, -950f);
            free.Projectile.ai[0] = landing.Y; ConfigureSkyFall(free, landing);
            var hillMeteor = Replica(free);
            int ticks = Field<int>(free, "returnTicks");
            Vector2 crossing = Vector2.Zero;
            for (int i = 0; i < ticks && crossing == Vector2.Zero; i++)
            {
                step(free);
                if (free.Projectile.Center.Y >= landing.Y - 160f) crossing = free.Projectile.Center;
            }
            int column = (int)(crossing.X / 16f), top = (int)((landing.Y - 160f) / 16f);
            for (int x = column - 1; x <= column + 1; x++)
                for (int y = top; y < (int)(landing.Y / 16f) + 2; y++) Stone(x, y);
            bool armedBeforeHill = false; float contactY = 0f;
            for (int i = 0; i < ticks + 10 && contactY == 0f; i++)
            {
                step(hillMeteor);
                if (Solid(hillMeteor)) { armedBeforeHill = hillMeteor.Projectile.tileCollide; contactY = hillMeteor.Projectile.Center.Y; }
            }
            Check(contactY > 0f && contactY < landing.Y - 56f && armedBeforeHill,
                $"a hill above the old 56 px window is hit on its surface (contact {landing.Y - contactY:F0} px above the landing)");
            foreach (Point point in placed) { Tile tile = GameMain.tile[point.X, point.Y]; tile.HasTile = false; }
            placed.Clear();

            // Rock from above the start down to 200 px over the landing, then a cave.
            var buried = SkyMeteor(); buried.Projectile.Center = landing + new Vector2(0f, -950f);
            buried.Projectile.ai[0] = landing.Y; ConfigureSkyFall(buried, landing);
            int rockBottom = (int)((landing.Y - 200f) / 16f);
            for (int x = (int)(landing.X / 16f) - 6; x <= (int)(landing.X / 16f) + 6; x++)
                for (int y = (int)((landing.Y - 1100f) / 16f); y < rockBottom; y++) Stone(x, y);
            int buriedTicks = Field<int>(buried, "returnTicks");
            float armedY = 0f;
            for (int i = 0; i < buriedTicks && armedY == 0f; i++)
            {
                step(buried);
                if (buried.Projectile.tileCollide) armedY = buried.Projectile.Center.Y;
            }
            Check(armedY > rockBottom * 16f && armedY < landing.Y && landing.Y - armedY <= armHeight,
                "a meteor that starts inside rock arms only once it is in the open cave above its landing");
        }
        finally
        {
            foreach (Point point in placed) { Tile tile = GameMain.tile[point.X, point.Y]; tile.HasTile = false; }
            GameMain.tileSolid[TileID.Stone] = wasStoneSolid;
        }
    }

    private static void CheckMeteorLandingSurface()
    {
        var find = typeof(RovaBeam).GetMethod("FindMeteorLanding", All);
        Vector2 Landing(float x, Vector2 impact) => (Vector2)find.Invoke(null, new object[] { x, impact });
        bool wasStoneSolid = GameMain.tileSolid[TileID.Stone];
        GameMain.tileSolid[TileID.Stone] = true;
        var placed = new List<Point>();
        void Stone(int x, int y) { Tile tile = GameMain.tile[x, y]; tile.HasTile = true; tile.TileType = TileID.Stone; placed.Add(new Point(x, y)); }
        try
        {
            Vector2 impact = new Vector2(1200, 2400);
            Check(Landing(1288, impact) == new Vector2(1288, impact.Y), "without a floor nearby the meteor aims at the hit height");
            for (int y = 156; y < 162; y++) Stone(80, y);
            Check(Landing(1288, impact) == new Vector2(1288, 156 * 16f), "a meteor lands on top of the first floor below the hit");
            for (int y = 143; y < 147; y++) Stone(81, y);
            Check(Landing(1300, impact) == new Vector2(1300, 143 * 16f),
                "a ledge up to eight tiles above the hit is a landing surface");
            for (int y = 130; y < 142; y++) Stone(82, y);
            Check(Landing(1312, impact) == new Vector2(1312, impact.Y),
                "rock that starts above the search, like a ceiling, is not a floor");
        }
        finally
        {
            foreach (Point point in placed) { Tile tile = GameMain.tile[point.X, point.Y]; tile.HasTile = false; }
            GameMain.tileSolid[TileID.Stone] = wasStoneSolid;
        }
    }

    private static void CheckSkyFallFlight(List<(int type, int damage, float marker, Vector2 position, float kind)> spawned)
    {
        var flight = typeof(EruptionClusterEmber).GetMethod("UpdateFlight", All);
        bool IsSky(EruptionClusterEmber meteor) => Field<bool>(meteor, "skyFall");
        void Step(EruptionClusterEmber meteor)
        {
            flight.Invoke(meteor, null);
            meteor.Projectile.position += meteor.Projectile.velocity;
        }
        int tailLength = Constant<int>(MeteorTail, "HistoryLength");
        float maximumPitch = Constant<float>(typeof(EruptionClusterEmber), "MaximumExplosionPitchOffset");
        Vector2 landing = new Vector2(1500, 2400);
        foreach (float side in new[] { -260f, 0f, 240f })
        {
            var meteor = SkyMeteor(); meteor.Projectile.Center = landing + new Vector2(side, -950f);
            meteor.Projectile.ai[0] = landing.Y; meteor.Projectile.ai[1] = 2;
            ConfigureSkyFall(meteor, landing);
            int ticks = Field<int>(meteor, "returnTicks");
            bool armed = false, falling = true; int armedAt = -1;
            for (int i = 0; i < ticks; i++)
            {
                Step(meteor);
                falling &= meteor.Projectile.velocity.Y > 0f;
                if (!armed && meteor.Projectile.tileCollide) { armed = true; armedAt = i; }
            }
            Console.WriteLine($"Sky fall: side={side}, ticks={ticks}, end={meteor.Projectile.Center}, armedAt={armedAt}, scale={meteor.Projectile.scale}");
            Check(IsSky(meteor) && ticks >= 60 && ticks <= 90 && Vector2.Distance(meteor.Projectile.Center, landing) < 1f && falling,
                "a sky-fall meteor only falls and reaches its landing at its own planned time, side " + side);
            Check(armed && armedAt > ticks / 2 && meteor.Projectile.scale > 1.8f,
                "it uses the eruption meteor tile collision, armed only in its final fall, and grows on the way down");
            Check(Field<int>(meteor, "tailCount") == tailLength, "the fire tail keeps a short fixed history");
        }
        CheckSkyFallArming(Step, landing);

        var original = SkyMeteor(); original.Projectile.Center = landing + new Vector2(-200, -900);
        original.Projectile.ai[0] = landing.Y; ConfigureSkyFall(original, landing);
        for (int i = 0; i < 12; i++) Step(original);
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) original.SendExtraAI(writer);
            stream.Position = 0; var replica = SkyMeteor();
            using (var reader = new BinaryReader(stream)) replica.ReceiveExtraAI(reader);
            replica.Projectile.ai[0] = landing.Y;
            replica.Projectile.position = original.Projectile.position; replica.Projectile.velocity = original.Projectile.velocity;
            Check(IsSky(replica) && Field<int>(replica, "returnTicks") == Field<int>(original, "returnTicks")
                && Field<bool>(replica, "descentRetimed"), "sky-fall flight survives network sync without the eruption retiming");
            for (int i = 0; i < 20; i++) { Step(original); Step(replica); }
            Check(replica.Projectile.Center == original.Projectile.Center && replica.Projectile.scale == original.Projectile.scale,
                "observers follow the same fall without rerolling it");
        }

        int longest = Constant<int>(typeof(EruptionClusterEmber), "SkyFallLongestTicks");
        var high = SkyMeteor(); high.Projectile.Center = landing + new Vector2(-300, -2200f);
        high.Projectile.ai[0] = landing.Y; ConfigureSkyFall(high, landing);
        int highTicks = Field<int>(high, "returnTicks");
        bool highFalling = true;
        for (int i = 0; i < highTicks; i++) { Step(high); highFalling &= high.Projectile.velocity.Y > 0f; }
        Check(highTicks >= 84 && highTicks <= longest && highFalling && Vector2.Distance(high.Projectile.Center, landing) < 1f,
            "a meteor from twice the usual height falls a little longer and still lands on time");
        var highStart = SkyMeteor(); highStart.Projectile.Center = landing + new Vector2(-300, -2200f);
        highStart.Projectile.ai[0] = landing.Y; ConfigureSkyFall(highStart, landing);
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) highStart.SendExtraAI(writer);
            stream.Position = 0; var replica = SkyMeteor();
            using (var reader = new BinaryReader(stream)) replica.ReceiveExtraAI(reader);
            Check(Field<int>(replica, "returnTicks") == Field<int>(highStart, "returnTicks"),
                "observers keep the longer flight time of a high meteor");
        }
        CheckSkyFallFade(Step, landing);

        var configureFlight = typeof(EruptionClusterEmber).GetMethod("ConfigureFlight", All);
        var lane = SkyMeteor(); lane.Projectile.Center = new Vector2(1600, 2400); lane.Projectile.ai[0] = 2400; lane.Projectile.ai[1] = 3;
        configureFlight.Invoke(lane, new object[] { 3 });
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) lane.SendExtraAI(writer);
            stream.Position = 0; var replica = SkyMeteor();
            using (var reader = new BinaryReader(stream)) replica.ReceiveExtraAI(reader);
            Check(!IsSky(lane) && !IsSky(replica) && Field<int>(replica, "returnTicks") == Field<int>(lane, "returnTicks")
                && Field<int>(lane, "returnTicks") >= 135, "base eruption meteors keep their own flight and sync");
        }

        var overdue = typeof(EruptionClusterEmber).GetProperty("SkyFallOverdue", All);
        var late = SkyMeteor(); late.Projectile.Center = landing - new Vector2(0, 900); ConfigureSkyFall(late, landing);
        Set(late, "age", Field<int>(late, "returnTicks") + 89);
        bool early = (bool)overdue.GetValue(late);
        Set(late, "age", Field<int>(late, "returnTicks") + 90);
        Check(!early && (bool)overdue.GetValue(late) && !(bool)overdue.GetValue(lane),
            "a sky-fall meteor that misses every surface erupts a second and a half after its landing time");

        var pitches = new List<float>();
        for (int i = 0; i < 24; i++)
        {
            var meteor = SkyMeteor(); meteor.Projectile.Center = landing - new Vector2(0, 40); meteor.Projectile.damage = 30;
            ConfigureSkyFall(meteor, landing);
            int before = spawned.Count; meteor.Kill(0);
            var blast = spawned.Skip(before).Single(p => p.type == 804);
            Check(blast.marker == MeteorEruptionMarker && blast.damage == 30,
                "a shower meteor erupts like an eruption meteor with its own damage");
            pitches.Add(blast.kind);
        }
        Check(pitches.All(p => Math.Abs(p) <= maximumPitch) && pitches.Distinct().Count() > 12,
            "each shower meteor explosion carries its own small pitch change");
        var plain = SkyMeteor(); plain.Projectile.Center = new Vector2(1600, 2360);
        configureFlight.Invoke(plain, new object[] { 1 });
        int plainBefore = spawned.Count; plain.Kill(0);
        Check(spawned.Skip(plainBefore).Single(p => p.type == 804).kind == 0f,
            "base eruption meteor explosions keep their normal pitch");

        var pitchProperty = typeof(Explosion3).GetProperty("SoundPitchOffset", All);
        float Pitch(float marker, float second)
        {
            var value = new Explosion3();
            var projectile = new Projectile { owner = 0, active = true, type = 804 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(value, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, value);
            projectile.ai[0] = marker; projectile.ai[1] = second;
            return (float)pitchProperty.GetValue(value);
        }
        Check(Pitch(MeteorEruptionMarker, 0.4f) == maximumPitch && Pitch(MeteorEruptionMarker, -0.07f) == -0.07f
            && Pitch(BeamImpactMarker, 1.2f) == 0f,
            "only meteor eruptions read a pitch change, clamped to a slight shift");
    }

    private static void CaptureMeteorTail(GraphicsDevice device, SpriteBatch batch)
    {
        GameMain.GameViewMatrix ??= new Terraria.Graphics.SpriteViewMatrix(device);
        GameMain.screenPosition = Vector2.Zero;
        using var target = new RenderTarget2D(device, 400, 400, false, SurfaceFormat.Color, DepthFormat.None);
        var meteor = SkyMeteor(); meteor.Projectile.Center = new Vector2(260, 60);
        ConfigureSkyFall(meteor, new Vector2(200, 360));
        var flight = typeof(EruptionClusterEmber).GetMethod("UpdateFlight", All);
        for (int i = 0; i < 30; i++) { flight.Invoke(meteor, null); meteor.Projectile.position += meteor.Projectile.velocity; }
        var history = Field<Vector2[]>(meteor, "tailHistory");
        int count = Field<int>(meteor, "tailCount");
        device.SetRenderTarget(target); device.Clear(Color.Black);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
        MeteorTail.GetMethod("Draw", All).Invoke(null, new object[] { meteor.Projectile, history, count });
        batch.End(); device.SetRenderTarget(null);
        string directory = "Performance/Temporary/Reports/RovaMeteorShower"; Directory.CreateDirectory(directory);
        using (var png = File.Create(Path.Combine(directory, "MeteorTail.png"))) target.SaveAsPng(png, 400, 400);
        var pixels = new Color[400 * 400]; target.GetData(pixels);
        int Bright(Vector2 point)
        {
            int total = 0;
            for (int y = (int)point.Y - 4; y <= point.Y + 4; y++)
                for (int x = (int)point.X - 4; x <= point.X + 4; x++)
                    if (x >= 0 && y >= 0 && x < 400 && y < 400) total += pixels[y * 400 + x].R;
            return total;
        }
        Vector2 head = meteor.Projectile.Center, end = history[count - 1];
        Vector2 near = Vector2.Lerp(head, end, 0.15f), far = Vector2.Lerp(head, end, 0.85f), ahead = head - (end - head) * 0.5f;
        Console.WriteLine($"Meteor tail capture: head={head}, end={end}, near={Bright(near)}, far={Bright(far)}, ahead={Bright(ahead)}");
        Check(Bright(near) > Bright(far) && Bright(far) > 0 && Bright(ahead) == 0,
            "the meteor tail trails behind the head and fades toward its end");
    }
}
