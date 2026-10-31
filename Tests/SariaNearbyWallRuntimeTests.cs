using Microsoft.Xna.Framework;
using System;
using Terraria;
using SariaMod.Items.Strange;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckStandingWetWall()
    {
        var system = new SariaNativeMovementSystem();
        system.Load();
        try
        {
            foreach (int facing in new[] { -1, 1 })
            foreach (bool wet in new[] { false, true })
            foreach (float goalX in new[] { 628f, 629.5f, 630f, 631f, 636f })
            foreach (float startX in new[] { 590f, 602.25f, 604.8f, 605.7f })
            {
                ResetTiles();
                for (int y = 1; y < 44; y++) Tile(40, y);
                for (int x = 20; x <= 60; x++) Tile(x, 44);
                var saria = NewSaria();
                var owner = NewOwner(); owner.LinkCable = false;
                var player = owner.Player;
                var p = saria.Projectile;
                p.position = new Vector2(facing > 0 ? startX : 1248f - startX, 627f);
                p.spriteDirection = facing; p.tileCollide = false; p.wet = wet;
                Vector2 goal = new Vector2(facing > 0 ? goalX : 1296f - goalX, 668f);
                player.width = 20; player.height = 42;
                player.Center = goal + new Vector2(0, 15);
                player.direction = facing;
                saria.SariaTalking = true;
                var configs = Get<SariaDetectorConfig[]>(saria, "_detectorConfigs");
                var probes = Get<SariaDetectorResult[]>(saria, "_detectorResults");
                int inWallTicks = 0, streak = 0, longest = 0, teleports = 0;
                for (int tick = 0; tick < 480; tick++)
                {
                    Set(saria, "_nativeWallBlockedDirection", 0);
                    Vector2 saved = p.velocity;
                    Vector2 direction = goal - p.Center;
                    if (direction.X < 0f && probes[2].GreenPaused || direction.X > 0f && probes[3].GreenPaused)
                        direction.X = 0;
                    p.velocity = (p.velocity * 11f + direction) / 20f;
                    int teleportBefore = Get<int>(saria, "_inWallTeleportTimer");
                    Call(saria, "UpdateFollowRecovery", player);
                    if (teleportBefore == 1 && Get<int>(saria, "_inWallTeleportTimer") == 0) teleports++;
                    bool inWall = Get<bool>(saria, "_inWall");
                    if (inWall) inWallTicks++;
                    streak = inWall ? streak + 1 : 0; longest = Math.Max(longest, streak);
                    Vector2 input = p.velocity;
                    Call(saria, "StopDescendingFollowWallApproach", goal, true, -1);
                    SariaDetector.Apply(configs, probes, p.position, true, false,
                        ref p.position, ref p.velocity, p.width, p.spriteDirection,
                        out SariaDetectorApplyDiagnostics diagnostics);
                    Vector2 beforeContact = p.velocity, beforePosition = p.position;
                    Call(saria, "StopWetFollowWallContact");
                    Check(p.position == beforePosition && p.velocity.Y == beforeContact.Y,
                        "wet wall contact preserves the existing position and Y velocity");
                    if (!wet) Check(p.velocity == beforeContact, "dry movement is unchanged exactly");
                    Call(saria, "RecordNativeWallCorrection", input, p.velocity);
                    if (p.velocity.X == 0f && (saved.X < 0f && probes[2].GreenPaused || saved.X > 0f && probes[3].GreenPaused))
                        Call(saria, "RecordNativeWallCorrection", new Vector2(saved.X, 0), p.velocity);
                    if (facing > 0 && probes[3].Pink && p.velocity.X > 0f || facing < 0 && probes[2].Pink && p.velocity.X < 0f)
                    {
                        p.velocity.X = 0; Set(saria, "_nativeWallBlockedDirection", facing);
                    }
                    NativePositionStep(saria, saved);
                    if (tick < 30 && Environment.GetEnvironmentVariable("SARIA_WET_WALL_TRACE") == "1")
                        Console.WriteLine($"{facing}/{wet}/{goalX}/{startX}/{tick}: pos={p.position}, vel={p.velocity}, saved={saved}, inWall={inWall}, pink={diagnostics.PinkMask}, green={diagnostics.GreenMask}, paused={diagnostics.GreenPausedMask}, delta={diagnostics.PositionDelta}");
                }
                Console.WriteLine($"Standing wall: facing={facing}, wet={wet}, goalX={goalX}, startX={startX}, teleports={teleports}, inWallTicks={inWallTicks}, longest={longest}, final={p.position}, velocity={p.velocity}.");
                Check(teleports == 0 && longest < 60,
                    "standing beside either wall never repeats escape teleports, including fractional contact positions");
                Check(saria.SariaTalking && p.frame == 0 && p.frameCounter == 0 && saria.CanMove == 1,
                    "water wall correction preserves ordinary conversation, animation and movement permission");
            }
            CheckWetWallContactExclusions();
            CheckWallRecoverySampling();
        }
        finally { system.Unload(); }
        Console.WriteLine($"PASS: {checks} standing-water wall, actual escape lifecycle, native displacement and exclusion assertions.");
    }

    private static void CheckWallRecoverySampling()
    {
        foreach (int facing in new[] { -1, 1 })
        {
            ResetTiles();
            for (int y = 1; y < 44; y++) Tile(40, y);
            for (float x = 604f; x <= 607f; x += .125f)
            {
                var saria = NewSaria();
                saria.Projectile.position = new Vector2(facing > 0 ? x : 1248f - x, 627);
                saria.Projectile.spriteDirection = facing;
                Rectangle body = (Rectangle)typeof(Saria).GetMethod("GetDetectorBodyRect", All).Invoke(null,
                    new object[] { saria.Projectile.position, saria.Projectile.width, facing });
                body.Height -= 3;
                bool embedded = Collision.SolidCollision(body.TopLeft(), body.Width, body.Height);
                Call(saria, "UpdateFollowRecovery", NewOwner().Player);
                Check(Get<bool>(saria, "_inWall") == embedded,
                    $"escape sampling agrees with the integer probe body at a fractional wall contact: facing={facing}, x={x}");
            }
            var stuck = NewSaria();
            var player = NewOwner().Player;
            stuck.Projectile.position = new Vector2(632, 627);
            Vector2 before = stuck.Projectile.position;
            for (int tick = 0; tick < 90; tick++) Call(stuck, "UpdateFollowRecovery", player);
            Check(stuck.Projectile.position != before && Get<int>(stuck, "_inWallTeleportTimer") == 0,
                "genuine wall embedding retains the existing escape timer and teleport");
        }
    }

    private static void CheckWetWallContactExclusions()
    {
        foreach (int wallDirection in new[] { -1, 1 })
        foreach (string mode in new[] { "contact", "dry", "path", "retreat", "no-contact", "tiny" })
        {
            var saria = NewSaria();
            var p = saria.Projectile;
            p.wet = mode != "dry";
            p.velocity = new Vector2(wallDirection * (mode == "tiny" ? .000001f : .25f), -2f);
            if (mode == "retreat") p.velocity.X *= -1;
            var probes = Get<SariaDetectorResult[]>(saria, "_detectorResults");
            probes[wallDirection < 0 ? 2 : 3].GreenPaused = mode != "no-contact";
            if (mode == "path") Get<System.Collections.Generic.List<Vector2>>(saria, "_followPath").Add(p.Center);
            Vector2 before = p.velocity, position = p.position;
            Call(saria, "StopWetFollowWallContact");
            bool stopped = mode == "contact" || mode == "tiny";
            Check(p.velocity == (stopped ? new Vector2(0f, before.Y) : before) && p.position == position,
                $"existing wet wall stop respects {mode}, direction={wallDirection}");
            if (stopped)
            {
                Vector2 nativeInput = new Vector2(3f * wallDirection, 1.5f);
                NativePositionStep(saria, nativeInput);
                Check(p.position == position + new Vector2(0, nativeInput.Y),
                    "native wet X uses the stopped result while native Y is preserved");
            }
        }
    }

    private static void CheckDescendingFollowCorner()
    {
        var system = new SariaNativeMovementSystem();
        system.Load();
        try
        {
            foreach (int facing in new[] { -1, 1 })
            foreach (bool wet in new[] { false, true })
            foreach (bool attacking in new[] { false, true })
            {
                var (saria, goal) = DescendingFollowCorner(facing);
                var p = saria.Projectile;
                p.wet = wet;
                saria.SariaTalking = true;
                var configs = Get<SariaDetectorConfig[]>(saria, "_detectorConfigs");
                var probes = Get<SariaDetectorResult[]>(saria, "_detectorResults");
                int stops = 0;
                for (int tick = 0; tick < 120; tick++)
                {
                    Vector2 saved = p.velocity;
                    Vector2 direction = goal - p.Center;
                    if (direction.X < 0f && probes[2].GreenPaused || direction.X > 0f && probes[3].GreenPaused)
                        direction.X = 0f;
                    if (attacking) p.velocity = (p.velocity * 11f + direction) / 20f;
                    p.velocity = (p.velocity * 11f + direction) / 20f;
                    Vector2 input = p.velocity;
                    Call(saria, "StopDescendingFollowWallApproach", goal, true, -1);
                    if (input.X != p.velocity.X) stops++;
                    Check(p.velocity.Y == input.Y, "wall anticipation leaves the existing vertical velocity unchanged");
                    SariaDetector.Apply(configs, probes, p.position, true, false,
                        ref p.position, ref p.velocity, p.width, p.spriteDirection,
                        out SariaDetectorApplyDiagnostics diagnostics);
                Call(saria, "StopWetFollowWallContact");
                    Call(saria, "RecordNativeWallCorrection", input, p.velocity);
                    NativePositionStep(saria, saved);
                    Check(diagnostics.PositionDelta.X == 0f,
                        $"descent never enters a side probe and needs no sideways pushback, tick={tick}, facing={facing}, wet={wet}, attacking={attacking}");
                    if (Environment.GetEnvironmentVariable("SARIA_CORNER_TRACE") == "1")
                        Console.WriteLine($"{facing}/{wet}/{attacking}/{tick}: pos={p.position}, vel={p.velocity}, pink={diagnostics.PinkMask}, green={diagnostics.GreenMask}, correction={diagnostics.PositionDelta}");
                }
                Check(stops > 0 && Vector2.Distance(p.Center, goal) < 6f, "descending shaft pauses sideways pressure and reaches the lower corridor");
                Check(saria.SariaTalking && p.frame == 0 && p.frameCounter == 0 && saria.CanMove == 1,
                    "corner approach preserves dialogue, animation and movement permission");
            }
        }
        finally { system.Unload(); }
        CheckDescendingWallExclusions();
        Console.WriteLine("PASS: descending corners in both directions retain vertical motion and have no sideways correction, dry or wet, while idle or attacking.");
    }

    private static (Saria saria, Vector2 goal) DescendingFollowCorner(int facing)
    {
        ResetTiles();
        for (int x = facing < 0 ? 25 : 43; x < (facing < 0 ? 40 : 58); x++)
            for (int y = 32; y < 40; y++) Tile(x, y);
        for (int y = 32; y < 44; y++) Tile(facing < 0 ? 43 : 39, y);
        for (int x = 25; x < 58; x++) Tile(x, 44);
        var saria = NewSaria();
        saria.Projectile.position = new Vector2(640f, 510f);
        saria.Projectile.spriteDirection = facing;
        saria.Projectile.tileCollide = false;
        return (saria, new Vector2(664f + facing * 64f, 661f));
    }

    private static void CheckDescendingWallExclusions()
    {
        foreach (int facing in new[] { -1, 1 })
        {
            foreach (string exclusion in new[] { "none", "disabled", "grounded", "ascending", "level",
                "near", "path", "stopped", "retreat", "open", "Sleep", "IsPlayerAsleep", "Eating",
                "Sneezing", "ChannelState", "Follow", "Cursed", "_linkCableManual", "_linkCableFollow",
                "_followSight", "_cursedSeparated", "_inWall", "_idleTeleportTimer", "_inWallTeleportTimer", "_pathTeleportTimer" })
            {
                var (saria, goal) = DescendingFollowCorner(facing);
                var p = saria.Projectile;
                p.position.X += facing * 10;
                p.velocity = new Vector2(facing * 3.5f, 2f);
                switch (exclusion)
                {
                    case "none": break;
                    case "disabled": break;
                    case "grounded":
                        for (int x = 40; x <= 42; x++) Tile(x, 36);
                        p.position.Y = 500f;
                        break;
                    case "ascending": p.velocity.Y = -2f; break;
                    case "level": p.velocity.Y = 0f; break;
                    case "near": goal.Y = p.Center.Y + 15.9f; break;
                    case "path": Get<System.Collections.Generic.List<Vector2>>(saria, "_followPath").Add(goal); break;
                    case "stopped": saria.CanMove = 0; break;
                    case "retreat": p.velocity.X *= -1f; break;
                    case "open": p.position.X -= facing * 20f; break;
                    case "Eating": case "ChannelState": case "_idleTeleportTimer": case "_inWallTeleportTimer": case "_pathTeleportTimer":
                        Set(saria, exclusion, 1); break;
                    default: Set(saria, exclusion, true); break;
                }
                Vector2 before = p.position, velocity = p.velocity;
                Call(saria, "StopDescendingFollowWallApproach", goal, exclusion != "disabled", -1);
                Check(p.position == before && p.velocity.Y == velocity.Y && !p.netUpdate,
                    "anticipation writes no position, vertical motion or extra network event");
                Check(p.velocity.X == (exclusion == "none" ? 0f : velocity.X),
                    $"descending-only lookahead respects {exclusion}, facing={facing}");
            }
        }
    }

    private static void CheckNearbyPlayerWallNativeBoundary()
    {
        var saria = NewSaria();
        Projectile projectile = saria.Projectile;
        Set(saria, "_linkCableManual", false);
        Set(saria, "_followSight", false);
        Check(saria.ShouldUpdatePosition(), "ordinary owner following retains native position integration");

        CheckWallBoundaryCase(saria, projectile, 1, "right");
        CheckWallBoundaryCase(saria, projectile, -1, "left");
        CheckRepeatedNativeWallPressure();

        var followPath = Get<System.Collections.Generic.List<Vector2>>(saria, "_followPath");
        Set(saria, "_nativeWallBlockedDirection", 0);
        followPath.Add(new Vector2(420f, 400f));
        Vector2 pathBefore = new Vector2(3f, -2f);
        Call(saria, "RecordNativeWallCorrection", pathBefore, new Vector2(0f, -2f));
        Vector2 pathInput = (Vector2)Call(saria, "CorrectNativeMovementInput", pathBefore, true);
        Check(pathInput == pathBefore, "path following bypasses the native wall marker");
        followPath.Clear();

        Set(saria, "_linkCableManual", true);
        Check(!saria.ShouldUpdatePosition(), "manual Link Cable movement remains native-position gated");
        Set(saria, "_linkCableManual", false);
        Console.WriteLine("PASS: nearby-player wall correction gates only the stale wet X component without changing ordinary following.");
    }

    private static void CheckWallBoundaryCase(Saria saria, Projectile projectile, int wallDirection, string label)
    {
        ResetTiles();
        var wallConfig = new SariaDetectorConfig(
            new Vector2(48f, 20f), wallDirection > 0 ? 90f : 270f, 20, 1, 2, 0, 0, false, 0, true);
        Vector2 detectorPosition = new Vector2(402f, 400f);
        SariaDetector.GetFacingDir(wallConfig.RotationDegrees, out int wallX, out int wallY);
        SariaDetector.GetProbeRects(in wallConfig, detectorPosition, wallX, wallY,
            out Rectangle pink, out _, out _, 48, 1);
        Tile(pink.Left / 16, pink.Top / 16);
        var wallConfigs = new[] { wallConfig };
        var wallResults = new SariaDetectorResult[1];
        Vector2 detectorBefore = new Vector2(3f * wallDirection, -2f);
        Vector2 detectorAfter = detectorBefore;
        SariaDetector.Apply(wallConfigs, wallResults, detectorPosition, true, false,
            ref detectorPosition, ref detectorAfter, 48, 1, out SariaDetectorApplyDiagnostics diagnostics);
        Check(wallResults[0].Pink && Math.Abs(diagnostics.VelocityDelta.X) > 0.0001f,
            $"{label} wall detector cancels the velocity component toward the wall");
        projectile.velocity = detectorAfter;
        projectile.tileCollide = false;
        projectile.wet = true;
        Call(saria, "RecordNativeWallCorrection", detectorBefore, detectorAfter);

        Vector2 wetCorrected = (Vector2)Call(saria, "CorrectNativeMovementInput", detectorBefore, projectile.wet);
        Check(wetCorrected == detectorAfter,
            $"{label} wall correction replaces only stale wet X and preserves diagonal Y");

        Vector2 consumed = (Vector2)Call(saria, "CorrectNativeMovementInput", detectorBefore, projectile.wet);
        Check(consumed == detectorBefore, $"{label} wall marker is consumed after one native update");

        Call(saria, "RecordNativeWallCorrection", detectorBefore, detectorAfter);
        projectile.wet = false;
        Vector2 dryUnchanged = (Vector2)Call(saria, "CorrectNativeMovementInput", detectorBefore, projectile.wet);
        Check(dryUnchanged == detectorBefore, $"{label} dry native input remains unchanged exactly");

        Call(saria, "RecordNativeWallCorrection", detectorBefore, detectorAfter);
        projectile.wet = true;
        Vector2 retreating = (Vector2)Call(saria, "CorrectNativeMovementInput", new Vector2(-3f * wallDirection, -2f), projectile.wet);
        Check(retreating == new Vector2(-3f * wallDirection, -2f),
            $"{label} cached X moving away from the wall remains unchanged");

        Call(saria, "RecordNativeWallCorrection", detectorBefore, detectorAfter);
        Vector2 zero = (Vector2)Call(saria, "CorrectNativeMovementInput", Vector2.Zero, projectile.wet);
        Check(zero == Vector2.Zero, $"{label} zero native X/Y input remains unchanged");
    }

    private static void CheckRepeatedNativeWallPressure()
    {
        var unhooked = NewSaria();
        unhooked.Projectile.position = new Vector2(605f, 600f);
        unhooked.Projectile.velocity = Vector2.Zero;
        unhooked.Projectile.wet = true;
        unhooked.Projectile.tileCollide = false;
        Vector2 unhookedStart = unhooked.Projectile.position;
        NativePositionStep(unhooked, new Vector2(3f, 0f));
        Check(unhooked.Projectile.position.X == unhookedStart.X + 3f,
            "unmodified native boundary reproduces movement into a wall after AI has stopped velocity");
        var system = new SariaNativeMovementSystem();
        system.Load();
        try
        {
            var dryPaths = new System.Collections.Generic.Dictionary<int, Vector2[]>();
            foreach (int wallDirection in new[] { -1, 1 })
            foreach (bool wet in new[] { false, true })
            {
                ResetTiles();
                for (int y = 1; y < 200; y++) Tile(40, y);
                var saria = NewSaria();
                var projectile = saria.Projectile;
                projectile.position = new Vector2(wallDirection > 0 ? 602f : 645f, 600f);
                projectile.tileCollide = false; projectile.wet = wet; projectile.aiStyle = 0;
                projectile.spriteDirection = wallDirection;
                Set(saria, "_linkCableManual", false);
                var configs = Get<SariaDetectorConfig[]>(saria, "_detectorConfigs");
                var results = new SariaDetectorResult[configs.Length];
                int corrections = 0, embeddedTicks = 0, longestEmbedding = 0;
                if (!wet) dryPaths[wallDirection] = new Vector2[600];
                for (int tick = 0; tick < 600; tick++)
                {
                    // Exercise the same probe resolution and native integration
                    // boundaries on a real tile wall. Alternate ascent/descent so
                    // both vertical directions keep moving under wall pressure.
                    Set(saria, "_nativeWallBlockedDirection", 0);
                    Vector2 input = new Vector2(3f * wallDirection, tick % 120 < 60 ? -1.5f : 1.5f);
                    projectile.velocity = input;
                    SariaDetector.Apply(configs, results, projectile.position, true, false,
                        ref projectile.position, ref projectile.velocity, projectile.width, projectile.spriteDirection,
                        out SariaDetectorApplyDiagnostics diagnostics);
                    Call(saria, "RecordNativeWallCorrection", input, projectile.velocity);
                    if (projectile.velocity.X == 0f) corrections++;
                    float beforeY = projectile.position.Y;
                    float expectedNativeY = wet ? input.Y : projectile.velocity.Y;
                    NativePositionStep(saria, input);
                    Near(projectile.position.Y - beforeY, expectedNativeY, "wall correction preserves existing wet/dry native vertical displacement");
                    Rectangle body = (Rectangle)typeof(Saria).GetMethod("GetDetectorBodyRect", All)
                        .Invoke(null, new object[] { projectile.position, projectile.width, projectile.spriteDirection });
                    bool overlaps = wallDirection > 0 ? body.Right > 640 : body.Left < 656;
                    embeddedTicks = overlaps ? embeddedTicks + 1 : 0;
                    longestEmbedding = Math.Max(longestEmbedding, embeddedTicks);
                    Check(wallDirection > 0 ? body.Right <= 643 : body.Left >= 653,
                        $"native wall stop cannot accumulate penetration, direction={wallDirection}, wet={wet}, tick={tick}, body={body}");
                    if (!wet) dryPaths[wallDirection][tick] = projectile.position;
                    else Check(projectile.position.X == dryPaths[wallDirection][tick].X,
                        "corrected native wet wall X matches existing dry collision resolution exactly");
                }
                Check(corrections > 300 && longestEmbedding <= 3,
                    $"existing brief probe correction stays bounded, without sustained wall occupancy (corrections={corrections}, longest={longestEmbedding})");
                Set(saria, "_nativeWallBlockedDirection", wallDirection);
                projectile.velocity = new Vector2(-3f * wallDirection, -2f);
                Vector2 before = projectile.position;
                NativePositionStep(saria, projectile.velocity);
                Check(projectile.position == before + projectile.velocity, "turning away and jumping leaves the wall immediately through native movement");
            }
            Console.WriteLine("PASS: 2,400 real detector/native-position wall-pressure ticks match existing dry collision, preserve ascent/descent/retreat, and never accumulate more than three correction ticks.");
        }
        finally { system.Unload(); }
    }

    private static void NativePositionStep(Saria saria, Vector2 savedVelocity)
    {
        int originalType = saria.Projectile.type;
        saria.Projectile.type = Terraria.ID.ProjectileID.Count;
        if (Terraria.ID.ProjectileID.Sets.IsAGolfBall.Length <= Terraria.ID.ProjectileID.Count)
            Array.Resize(ref Terraria.ID.ProjectileID.Sets.IsAGolfBall, Terraria.ID.ProjectileID.Count + 1);
        if (Terraria.Main.projPet.Length <= Terraria.ID.ProjectileID.Count)
            Array.Resize(ref Terraria.Main.projPet, Terraria.ID.ProjectileID.Count + 1);
        try { typeof(Projectile).GetMethod("UpdatePosition", All).Invoke(saria.Projectile, new object[] { savedVelocity }); }
        finally { saria.Projectile.type = originalType; }
    }
}
