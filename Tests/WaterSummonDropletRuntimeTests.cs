using System;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class WaterSummonRuntimeTests
{
    private static void CheckFieldDroplets(WaterSummonField field, WaterSummon core)
    {
        const int maxSurfaceTicks = 900;
        Type type = typeof(WaterBall).Assembly.GetType("SariaMod.Items.Sapphire.WaterBallDropletVisual", true);
        object Create(int sequence) => type.GetMethod("Create", All).Invoke(null, new object[] { core.Projectile, sequence });
        object Surface(int sequence) => type.GetMethod("CreateFieldSurface", All).Invoke(null, new object[] { field.Projectile, sequence });
        void Update(object drop, Projectile parent) => type.GetMethod("Update", All).Invoke(drop, new object[] { parent });
        Vector2 Position(object drop) => (Vector2)type.GetField("center", All).GetValue(drop);
        Vector2 Velocity(object drop) => (Vector2)type.GetField("velocity", All).GetValue(drop);
        Vector2 Shape(object drop)
        {
            object[] values = { 0f, 0f, 0f };
            type.GetMethod("GetVisualShape", All).Invoke(drop, values);
            return new Vector2((float)values[0], (float)values[1]);
        }
        float Scalar(object drop, string name) => (float)type.GetField(name, All).GetValue(drop);
        int Counter(object drop, string name) => (int)type.GetField(name, All).GetValue(drop);
        bool State(object drop, string name) => (bool)type.GetField(name, All).GetValue(drop);
        bool Active(object drop) => (bool)type.GetProperty("Active", All).GetValue(drop);
        void Invalidate() => typeof(WaterBallLiquidSystem).GetMethod("Invalidate", All).Invoke(null, null);
        Vector2 fieldCenter = field.Projectile.Center;
        var oldTiles = GameMain.tile;
        try
        {
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
                new object[] { (ushort)256, (ushort)256 }, null);
            GameMain.tileSolid[TileID.Dirt] = true;
            Invalidate();
            bool detached = true, rising = true, reachedTop = true;
            for (int sequence = 0; sequence < 16; sequence++)
            {
                object drop = Create(sequence);
                Vector2 spawn = Position(drop);
                detached &= State(drop, "released") && State(drop, "buoyant");
                Update(drop, core.Projectile);
                rising &= Position(drop).Y < spawn.Y && !State(drop, "splashing");
                for (int tick = 0; tick < 900 && !State(drop, "splashing"); tick++) Update(drop, core.Projectile);
                reachedTop &= Position(drop).Y < fieldCenter.Y - 280f && State(drop, "splashing");
            }
            Check(detached && rising && reachedTop,
                "core droplets detach at spawn and rise slowly to the field top without rolling down the core");

            field.Projectile.active = false; Invalidate();
            object ordinary = Create(2);
            Check(!State(ordinary, "released") && !State(ordinary, "buoyant"),
                "droplets outside summon fields retain their original attached rolling behavior");
            field.Projectile.active = true; Invalidate();

            bool lowerHemisphere = true, descending = true, falling = true;
            bool slowedSurfaceTravel = true, observedBrake = false;
            bool observedDroop = false, observedHang = false, gravityDrop = true;
            bool fieldRimThin = true, releaseStartsSmall = true;
            float largestHangingRadius = 0f;
            float minimumReleaseX = float.MaxValue, maximumReleaseX = 0f;
            float minimumSpawnY = float.MaxValue, maximumSpawnY = float.MinValue;
            float minimumSpawnX = float.MaxValue, maximumSpawnX = float.MinValue;
            int nearbyReleases = 0, longSurfaceSlides = 0;
            float longestSurfaceSlide = 0f;
            bool stayedOnSurface = true;
            for (int sequence = 0; sequence < 32; sequence++)
            {
                object drop = Surface(sequence);
                Check(drop != null, "clear lower field areas can spawn normal water-ball droplets");
                Vector2 previous = Position(drop);
                float initialAngle = (previous - fieldCenter).ToRotation();
                float surfaceRadius = (previous - fieldCenter).Length();
                Vector2 rimShape = Shape(drop);
                float maximumSurfaceStep = 0f;
                float minimumSurfaceSpeed = float.MaxValue;
                fieldRimThin &= rimShape.X >= 0.25f && rimShape.X <= 0.4f;
                lowerHemisphere &= previous.Y >= fieldCenter.Y - .001f;
                minimumSpawnY = Math.Min(minimumSpawnY, previous.Y);
                maximumSpawnY = Math.Max(maximumSpawnY, previous.Y);
                minimumSpawnX = Math.Min(minimumSpawnX, previous.X);
                maximumSpawnX = Math.Max(maximumSpawnX, previous.X);
                for (int tick = 0; tick < maxSurfaceTicks && !State(drop, "released") && !State(drop, "splashing"); tick++)
                {
                    bool travelingOnSurface = State(drop, "fieldSurface") && !State(drop, "fieldDrooping");
                    float surfaceSpeed = Scalar(drop, "fieldSurfaceSpeed");
                    Update(drop, field.Projectile);
                    Vector2 next = Position(drop);
                    if (!State(drop, "released"))
                        stayedOnSurface &= Math.Abs((next - fieldCenter).Length() - surfaceRadius) <= 3.1f;
                    if (travelingOnSurface)
                    {
                        maximumSurfaceStep = Math.Max(maximumSurfaceStep, (next - previous).Length());
                        minimumSurfaceSpeed = Math.Min(minimumSurfaceSpeed, surfaceSpeed);
                        observedBrake |= surfaceSpeed < 0.35f;
                    }
                    observedDroop |= Scalar(drop, "fieldDroopProgress") > 0.05f;
                    if (Counter(drop, "fieldHangAge") > 0)
                    {
                        observedHang = true;
                        largestHangingRadius = Math.Max(largestHangingRadius, Shape(drop).X);
                    }
                    descending &= next.Y >= previous.Y - .001f;
                    previous = next;
                }
                slowedSurfaceTravel &= maximumSurfaceStep <= 1.6f && minimumSurfaceSpeed < 0.25f;
                if (maximumSurfaceStep > 1.6f || minimumSurfaceSpeed >= 0.25f)
                    Console.WriteLine($"Lower drip motion diagnostic: sequence={sequence}, maxStep={maximumSurfaceStep:F3}, minSpeed={minimumSurfaceSpeed:F3}, release={Position(drop)}, angle={Scalar(drop, "fieldAngle"):F4}.");
                float releaseX = Math.Abs(previous.X - fieldCenter.X);
                float availableArc = Math.Abs(MathHelper.PiOver2 - initialAngle);
                float traveledArc = Math.Abs(Scalar(drop, "fieldAngle") - initialAngle);
                if (availableArc > 0.4f)
                {
                    float travelFraction = traveledArc / availableArc;
                    if (travelFraction < 0.35f) nearbyReleases++;
                    if (travelFraction > 0.65f) longSurfaceSlides++;
                    longestSurfaceSlide = Math.Max(longestSurfaceSlide, traveledArc * surfaceRadius);
                }
                minimumReleaseX = Math.Min(minimumReleaseX, releaseX);
                maximumReleaseX = Math.Max(maximumReleaseX, releaseX);
                falling &= State(drop, "released") && !State(drop, "splashing")
                    && previous.Y > fieldCenter.Y - 1f && releaseX < 305f;
                gravityDrop &= State(drop, "released") && Velocity(drop).Y > 0f;
                float releaseRadius = Shape(drop).X;
                releaseStartsSmall &= releaseRadius <= 1.55f
                    && releaseRadius <= largestHangingRadius + 0.05f;
                for (int tick = 0; tick < 90; tick++) Update(drop, field.Projectile);
                falling &= Position(drop).Y > fieldCenter.Y + 350f && !State(drop, "buoyant");
                for (int tick = 0; tick < 31; tick++) Update(drop, field.Projectile);
                falling &= !Active(drop);
            }
            Check(lowerHemisphere && maximumSpawnY - minimumSpawnY > 100f
                && maximumSpawnX - minimumSpawnX > 100f,
                "field droplets spawn across the lower hemisphere instead of the upper field");
            Console.WriteLine($"Mixed droplet routes: short={nearbyReleases}, long={longSurfaceSlides}, longestArc={longestSurfaceSlide:F2}, attached={stayedOnSurface}.");
            Check(nearbyReleases > 0 && longSurfaceSlides > 0 && longestSurfaceSlide > 90f && stayedOnSurface,
                "field droplets mix nearby drops with longer slides that remain attached down the curved surface");
            Check(descending && falling && maximumReleaseX - minimumReleaseX > 70f,
                "field droplets roll nearby through the lower area, fall below the field and fade");
            Check(slowedSurfaceTravel && observedBrake,
                "field droplets travel below the old constant speed and brake rapidly near the lower arc");
            Check(observedDroop && observedHang && gravityDrop,
                "field droplets visibly enter a short hanging droop before a downward gravity release");
            Check(fieldRimThin && releaseStartsSmall,
                "field droplets stay rim-thin until hanging and carry their small size into release");

            object joinedDrop = Surface(3);
            for (int tick = 0; tick < maxSurfaceTicks && !State(joinedDrop, "released"); tick++) Update(joinedDrop, field.Projectile);
            var secondField = Attach<WaterSummonField>(45, 108);
            secondField.Projectile.ai[0] = core.Projectile.identity;
            secondField.Projectile.Center = Position(joinedDrop);
            secondField.Projectile.scale = 120f / 28f;
            Invalidate();
            Update(joinedDrop, field.Projectile);
            Check(State(joinedDrop, "buoyant"), "an outward droplet can still become buoyant in a different overlapping field");
            secondField.Projectile.active = false; Invalidate();

            object clearCandidate = Surface(3);
            Vector2 clearStart = Position(clearCandidate);
            int row = (int)(clearStart.Y / 16f) + 1;
            for (int x = 0; x < 256; x++) { var tile = GameMain.tile[x, row]; tile.HasTile = true; tile.TileType = TileID.Dirt; }
            Check(Surface(3) == null,
                "lower-field droplets require a short clear downward corridor before spawning");
            for (int x = 0; x < 256; x++) GameMain.tile[x, row].ClearEverything();
            bool oldPlatformSolid = GameMain.tileSolid[TileID.Platforms];
            bool oldPlatformTop = GameMain.tileSolidTop[TileID.Platforms];
            int platformRow = (int)Math.Ceiling((clearStart.Y + 5f) / 16f);
            try
            {
                GameMain.tileSolid[TileID.Platforms] = true;
                GameMain.tileSolidTop[TileID.Platforms] = true;
                for (int x = 0; x < 256; x++)
                {
                    var tile = GameMain.tile[x, platformRow]; tile.HasTile = true; tile.TileType = TileID.Platforms;
                }
                Check(Surface(3) == null, "platforms directly below the lower edge also prevent droplet spawning");
            }
            finally
            {
                for (int x = 0; x < 256; x++) GameMain.tile[x, platformRow].ClearEverything();
                GameMain.tileSolid[TileID.Platforms] = oldPlatformSolid;
                GameMain.tileSolidTop[TileID.Platforms] = oldPlatformTop;
            }

            object transient = Surface(0);
            Vector2 transientStart = Position(transient);
            int transientRow = (int)(transientStart.Y / 16f) + 1;
            for (int tick = 0; tick < 4; tick++) Update(transient, field.Projectile);
            for (int x = 0; x < 256; x++) { var tile = GameMain.tile[x, transientRow]; tile.HasTile = true; tile.TileType = TileID.Dirt; }
            Update(transient, field.Projectile);
            Check(State(transient, "splashing") && !State(transient, "released"),
                "a newly closed downward corridor stops an attached field droplet before release");
            for (int x = 0; x < 256; x++) GameMain.tile[x, transientRow].ClearEverything();

            object blocked = Surface(0);
            Vector2 start = Position(blocked);
            row = (int)(start.Y / 16f) + 3;
            for (int x = 0; x < 256; x++) { var tile = GameMain.tile[x, row]; tile.HasTile = true; tile.TileType = TileID.Dirt; }
            for (int tick = 0; tick < maxSurfaceTicks && !State(blocked, "splashing"); tick++) Update(blocked, field.Projectile);
            // The ten-pixel drop stops five pixels above the tile, then its
            // existing splash is inset six pixels onto the contact surface.
            if (!State(blocked, "splashing") || Position(blocked).Y > row * 16f + 1.001f)
                Console.WriteLine($"Lower drip obstacle diagnostic: start={start}, current={Position(blocked)}, tileTop={row * 16f}, released={State(blocked, "released")}, splash={State(blocked, "splashing")}, active={Active(blocked)}.");
            Check(State(blocked, "splashing") && Position(blocked).Y <= row * 16f + 1.001f,
                "a lower-field droplet stops at the first solid tile instead of crossing through it");
            for (int tick = 0; tick < 17; tick++) Update(blocked, field.Projectile);
            Check(!Active(blocked), "contact droplets fade completely after their short splash");
            for (int x = 0; x < 256; x++) GameMain.tile[x, row].ClearEverything();
            Point occupied = start.ToTileCoordinates();
            var covered = GameMain.tile[occupied.X, occupied.Y]; covered.HasTile = true; covered.TileType = TileID.Dirt;
            Check(Surface(0) == null, "covered field surfaces do not spawn droplets inside tiles");
            covered.ClearEverything();
            Vector2 outward = Vector2.Normalize(start - fieldCenter);
            Point liquidPoint = (start + outward * 14f).ToTileCoordinates();
            var liquid = GameMain.tile[liquidPoint.X, liquidPoint.Y]; liquid.LiquidAmount = 255; liquid.LiquidType = LiquidID.Water;
            Check(Surface(0) == null, "field edges joined to native water do not count as exposed droplet surfaces");
        }
        finally { GameMain.tile = oldTiles; field.Projectile.active = true; Invalidate(); }
    }

    private static void CheckColoredRingLights(WaterSummonField field, WaterSummon core)
    {
        Type type = typeof(WaterBall).Assembly.GetType("SariaMod.Items.Sapphire.WaterSummonBubbleLight", true);
        var attach = type.GetMethod("TryAttach", All);
        var random = GameMain.rand;
        GameMain.rand = new Terraria.Utilities.UnifiedRandom(1236);
        int colored = 0;
        var seen = new System.Collections.Generic.HashSet<Vector3>();
        var emitted = new System.Collections.Generic.HashSet<Vector3>();
        var lightMethod = typeof(Lighting).GetMethod("AddLight", new[] { typeof(Vector2), typeof(Vector3) });
        Action<Vector2, Vector3> capture = (_, color) => { if (color.LengthSquared() > .001f) emitted.Add(color); };
        MonoMod.RuntimeDetour.HookGen.HookEndpointManager.Add(lightMethod, capture);
        bool oldServer = GameMain.dedServ;
        GameMain.dedServ = false;
        var bubble = new SariaMod.Dusts.BubbleDust2();
        Dust sample = null;
        try
        {
            for (int i = 0; i < 6000; i++)
            {
                var dust = new Dust { active = true, position = field.Projectile.Center, scale = 2f };
                attach.Invoke(null, new object[] { dust, core.Projectile });
                if (dust.customData == null) continue;
                colored++;
                seen.Add((Vector3)type.GetField("color", All).GetValue(dust.customData));
                for (int age = 0; age < 16; age++) bubble.MidUpdate(dust);
                sample = dust;
            }
            Check(colored > 180 && colored < 330 && seen.Count == 3,
                "only about one in 24 ring bubbles carries green, yellow or reddish light");
            Check(emitted.Any(c => c.Y > c.X && c.Y > c.Z)
                && emitted.Any(c => c.X > c.Z * 2f && c.Y > c.Z * 1.8f)
                && emitted.Any(c => c.X > c.Y * 1.8f && c.X > c.Z * 2f),
                "rare bubble variants emit their green, yellow and reddish colors through native lighting");
            emitted.Clear();
            sample.position = field.Projectile.Center + new Vector2(800, 0);
            bubble.MidUpdate(sample);
            Check(emitted.Count == 0, "colored ring bubbles stop emitting when outside the field");
            var other = new Projectile { active = true, ai = new float[] { 0, -1 } };
            var untouched = new Dust { active = true };
            for (int i = 0; i < 100; i++) attach.Invoke(null, new object[] { untouched, other });
            Check(untouched.customData == null, "unrelated bubble attacks retain their existing blue lighting");
        }
        finally {
            GameMain.rand = random; GameMain.dedServ = oldServer;
            MonoMod.RuntimeDetour.HookGen.HookEndpointManager.Remove(lightMethod, capture);
        }
    }
}
