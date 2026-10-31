using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static (Saria saria, Vector2 goal) PlatformTunnel(bool left, bool blocked = true)
    {
        ResetTiles();
        for (int x = 25; x <= 55; x++)
        {
            Tile(x, 44);
            if (blocked && (left ? x < 40 : x > 42))
                for (int y = 32; y < 40; y++) Tile(x, y);
        }
        for (int x = blocked ? 40 : 25; x <= (blocked ? 42 : 55); x++) Tile(x, 40, TileID.Platforms);
        var saria = NewSaria();
        saria.Projectile.position = new Vector2(640, 563);
        saria.Projectile.spriteDirection = left ? -1 : 1;
        Vector2 goal = saria.Projectile.Center + new Vector2(left ? -56f : 56f, 66f);
        return (saria, goal);
    }

    private static int DecidePlatformDrop(Saria saria, Vector2 goal, bool enabled = true, bool owner = true,
        bool movingToThreatSide = false) =>
        (int)Call(saria, "UpdateFollowPlatformDrop", goal, enabled, owner, movingToThreatSide);

    private static void ApplyPlatformDropProbes(Saria saria, int row, Vector2? goal = null)
    {
        var p = saria.Projectile;
        Vector2 before = p.velocity;
        if (goal.HasValue)
            Call(saria, "StopDescendingFollowWallApproach", goal.Value, true, row);
        object[] args = { Get<SariaDetectorConfig[]>(saria, "_detectorConfigs"),
            Get<SariaDetectorResult[]>(saria, "_detectorResults"), p.position,
            true, saria.Sleep, p.position, p.velocity, p.width, p.spriteDirection,
            default(SariaDetectorApplyDiagnostics), row };
        typeof(SariaDetector).GetMethod("ApplyFollowing", All).Invoke(null, args);
        p.position = (Vector2)args[5];
        p.velocity = (Vector2)args[6];
        Call(saria, "StopWetFollowWallContact");
        Call(saria, "RecordNativeWallCorrection", before, p.velocity);
    }

    private static void CheckFollowPlatformDrop()
    {
        var system = new SariaNativeMovementSystem();
        system.Load();
        try
        {
            foreach (bool left in new[] { false, true })
            foreach (bool wet in new[] { false, true })
            foreach (int talkingMode in new[] { 0, 1, 2 })
            foreach (bool threatSide in new[] { false, true })
            {
                Vector2[] baseline = TraceUnobstructedPlatformTunnel(left, wet, !threatSide);
                var (saria, goal) = PlatformTunnel(left, !threatSide);
                var p = saria.Projectile;
                p.wet = wet;
                p.tileCollide = false;
                p.aiStyle = 0;
                Set(saria, "SariaTalking", talkingMode == 1);
                Check(DecidePlatformDrop(saria, goal, movingToThreatSide: threatSide) == 40,
                    $"tunnel or defensive destination selects only its supporting platform row (left={left}, wet={wet}, talkingMode={talkingMode}, threatSide={threatSide})");
                int drops = 0;
                for (int tick = 0; tick < 180; tick++)
                {
                    if (talkingMode == 2 && tick == 2)
                        Set(saria, "SariaTalking", true);
                    Vector2 savedVelocity = p.velocity;
                    Vector2 direction = goal - p.Center;
                    var probes = Get<SariaDetectorResult[]>(saria, "_detectorResults");
                    if (direction.X < 0 && probes[2].GreenPaused || direction.X > 0 && probes[3].GreenPaused)
                        direction.X = 0;
                    p.velocity = (p.velocity * 11f + direction) / 20f;
                    // The selected row must finish crossing even if the enemy
                    // disappears or the player moves after the drop starts.
                    int row = DecidePlatformDrop(saria, goal, movingToThreatSide: threatSide && tick < 2);
                    if (row >= 0) drops++;
                    ApplyPlatformDropProbes(saria, row, goal);
                    NativePositionStep(saria, savedVelocity);
                    if (tick < 24 && Environment.GetEnvironmentVariable("SARIA_PLATFORM_DROP_TRACE") == "1")
                        Console.WriteLine(typeof(Saria).Assembly.GetType("SariaMod.Performance.SariaPlatformDropDiagnostics")
                            .GetMethod("FormatStep", All).Invoke(null, new object[] { p, row, probes, tick }));
                    Check(p.position == baseline[tick],
                        $"drop preserves existing solid-wall/floor motion exactly, tick={tick}, actual={p.position}, baseline={baseline[tick]}, left={left}, wet={wet}, talkingMode={talkingMode}, threatSide={threatSide}");
                }
                Check(drops > 0 && drops < 60 && Get<short>(saria, "_followPlatformDropRow") == -1,
                    "support exception finishes after crossing, without becoming a permanent fall-through state");
                Check(Math.Abs(p.Center.X - goal.X) < 6f && Math.Abs(p.Center.Y - goal.Y) < 6f,
                    $"existing following reaches lower corridor, position={p.Center}, goal={goal}");
                Check(p.frame == 0 && p.ai[0] == 0f && Get<int>(saria, "MoveTimer") == 0,
                    "platform decision and probe pass do not write animation or idle state");
                Check(Get<bool>(saria, "SariaTalking") == (talkingMode != 0),
                    "ordinary conversation remains active throughout platform traversal");
            }
        }
        finally { system.Unload(); }

        foreach (bool left in new[] { false, true })
        {
            var open = PlatformTunnel(left, false);
            Check(DecidePlatformDrop(open.saria, open.goal) == -1,
                "open raised platform keeps support despite a lower idle position");
            var noExit = PlatformTunnel(left);
            for (int y = 40; y < 44; y++) Tile(left ? 39 : 43, y);
            Check(DecidePlatformDrop(noExit.saria, noExit.goal) == -1,
                "wall continuing below platform cannot trigger an unhelpful drop");
            var solid = PlatformTunnel(left);
            for (int x = 40; x <= 42; x++) Tile(x, 40);
            Check(DecidePlatformDrop(solid.saria, solid.goal) == -1, "solid floor never qualifies as a platform");
            var furniture = PlatformTunnel(left);
            for (int x = 40; x <= 42; x++) Tile(x, 40, TileID.Tables);
            Check(DecidePlatformDrop(furniture.saria, furniture.goal) == -1, "furniture is not a droppable platform");
            var filled = PlatformTunnel(left);
            for (int x = 40; x <= 42; x++) Tile(x, 41);
            Check(DecidePlatformDrop(filled.saria, filled.goal) == -1, "solid geometry below rejects the descent");
            var upper = PlatformTunnel(left);
            Check(DecidePlatformDrop(upper.saria, upper.goal - new Vector2(0, 80)) == -1,
                "an upper target does not request a drop");
        }

        foreach (bool threatSide in new[] { false, true })
        {
            foreach (string flag in new[] { "Sleep", "IsPlayerAsleep", "Sneezing", "Cursed", "Follow",
                "_linkCableManual", "_linkCableFollow", "_inWall", "_followSight" })
            {
                var (saria, goal) = PlatformTunnel(true);
                Set(saria, flag, true);
                Check(DecidePlatformDrop(saria, goal, movingToThreatSide: threatSide) == -1, $"{flag} retains existing behavior, threatSide={threatSide}");
            }
            foreach (string flag in new[] { "Eating", "ChannelState", "_inWallTeleportTimer", "_idleTeleportTimer", "_pathTeleportTimer" })
            {
                var (saria, goal) = PlatformTunnel(true);
                Set(saria, flag, 1);
                Check(DecidePlatformDrop(saria, goal, movingToThreatSide: threatSide) == -1, $"{flag} retains existing behavior, threatSide={threatSide}");
            }
            var stopped = PlatformTunnel(true);
            stopped.saria.CanMove = 0;
            Check(DecidePlatformDrop(stopped.saria, stopped.goal, movingToThreatSide: threatSide) == -1, "cannot override an existing stop");
            Set(stopped.saria, "SariaTalking", true);
            Check(DecidePlatformDrop(stopped.saria, stopped.goal, movingToThreatSide: threatSide) == -1,
                "conversation with an explicit movement stop still cannot drop");
            stopped.saria.CanMove = 1;
            Check(DecidePlatformDrop(stopped.saria, stopped.goal, false, movingToThreatSide: threatSide) == -1, "distance/probe bypass stays unchanged");
        }

        foreach (bool left in new[] { false, true })
        {
            var blockedDefense = PlatformTunnel(left, false);
            for (int x = 25; x <= 55; x++) Tile(x, 41);
            Check(DecidePlatformDrop(blockedDefense.saria, blockedDefense.goal, movingToThreatSide: true) == -1,
                "defensive side choice still cannot descend through solid tiles");
            var upperDefense = PlatformTunnel(left, false);
            Check(DecidePlatformDrop(upperDefense.saria, upperDefense.goal - new Vector2(0, 80), movingToThreatSide: true) == -1,
                "defensive side choice on an upper level does not cause a drop");
            var solidDefense = PlatformTunnel(left, false);
            for (int x = 25; x <= 55; x++) Tile(x, 40);
            Check(DecidePlatformDrop(solidDefense.saria, solidDefense.goal, movingToThreatSide: true) == -1,
                "defensive side choice cannot bypass a solid floor");
        }

        var interrupted = PlatformTunnel(true);
        Check(DecidePlatformDrop(interrupted.saria, interrupted.goal) == 40, "interruption fixture starts on platform");
        interrupted.saria.Sleep = true;
        interrupted.saria.Projectile.netUpdate = false;
        Check(DecidePlatformDrop(interrupted.saria, interrupted.goal) == -1
            && Get<short>(interrupted.saria, "_followPlatformDropRow") == -1
            && interrupted.saria.Projectile.netUpdate, "protected action cancels and synchronizes an active exception");

        var half = PlatformTunnel(true);
        for (int x = 40; x <= 42; x++)
        {
            var tile = GameMain.tile[x, 40];
            tile.IsHalfBlock = true;
        }
        half.saria.Projectile.position.Y += 8;
        Check(DecidePlatformDrop(half.saria, half.goal) == 40, "half-height platform uses its actual foot contact");

        var rising = PlatformTunnel(true);
        rising.saria.Projectile.velocity.Y = -1;
        Check(DecidePlatformDrop(rising.saria, rising.goal) == -1, "an upward-moving follower does not start dropping");

        var expired = PlatformTunnel(true);
        Check(DecidePlatformDrop(expired.saria, expired.goal) == 40, "timeout fixture starts on platform");
        for (int tick = 0; tick < 61; tick++) DecidePlatformDrop(expired.saria, expired.goal);
        Check(Get<short>(expired.saria, "_followPlatformDropRow") == -1, "stalled crossing expires rather than keeping a permanent exception");

        var lower = PlatformTunnel(true, false);
        Check(DecidePlatformDrop(lower.saria, lower.goal, movingToThreatSide: true) == 40, "defensive lower support fixture starts drop");
        for (int x = 40; x <= 42; x++) Tile(x, 42, TileID.Platforms);
        lower.saria.Projectile.position.Y += 32;
        lower.saria.Projectile.velocity.Y = 3;
        ApplyPlatformDropProbes(lower.saria, 40);
        Near(lower.saria.Projectile.velocity.Y, 0, "another platform row still stops descent during a synced drop");

        CheckPlatformDropRelay(false);
        CheckPlatformDropRelay(true);
        Console.WriteLine("PASS: ordinary following reaches blocked tunnels and lower defensive side destinations, including conversation before/during descent; preserves peaceful raised platforms, solid/lower support, movement restrictions and owner relay.");
    }

    private static Vector2[] TraceUnobstructedPlatformTunnel(bool left, bool wet, bool blocked)
    {
        var (saria, goal) = PlatformTunnel(left, blocked);
        for (int x = 25; x <= 55; x++)
        {
            var tile = GameMain.tile[x, 40];
            tile.HasTile = false;
        }
        var p = saria.Projectile;
        p.wet = wet; p.tileCollide = false; p.aiStyle = 0;
        var positions = new Vector2[180];
        int overlap = 0, longestOverlap = 0;
        for (int tick = 0; tick < positions.Length; tick++)
        {
            Vector2 savedVelocity = p.velocity;
            Vector2 direction = goal - p.Center;
            var probes = Get<SariaDetectorResult[]>(saria, "_detectorResults");
            if (direction.X < 0 && probes[2].GreenPaused || direction.X > 0 && probes[3].GreenPaused)
                direction.X = 0;
            p.velocity = (p.velocity * 11f + direction) / 20f;
            Vector2 before = p.velocity;
            Call(saria, "StopDescendingFollowWallApproach", goal, true, -1);
            SariaDetector.Apply(Get<SariaDetectorConfig[]>(saria, "_detectorConfigs"), probes,
                p.position, true, false, ref p.position, ref p.velocity, p.width, p.spriteDirection);
            Call(saria, "StopWetFollowWallContact");
            Call(saria, "RecordNativeWallCorrection", before, p.velocity);
            NativePositionStep(saria, savedVelocity);
            positions[tick] = p.position;
            Rectangle body = (Rectangle)typeof(Saria).GetMethod("GetDetectorBodyRect", All)
                .Invoke(null, new object[] { p.position, p.width, p.spriteDirection });
            body.Height -= 3;
            overlap = Collision.SolidCollision(body.TopLeft(), body.Width, body.Height) ? overlap + 1 : 0;
            longestOverlap = Math.Max(longestOverlap, overlap);
        }
        Check(longestOverlap <= 6, $"baseline correction remains brief, left={left}, wet={wet}, longest={longestOverlap}");
        Console.WriteLine($"Unchanged probe baseline: left={left}, wet={wet}, maximum consecutive correction ticks={longestOverlap}.");
        return positions;
    }

    private static void CheckPlatformDropRelay(bool threatSide)
    {
        var (owner, goal) = PlatformTunnel(true, !threatSide);
        Check(DecidePlatformDrop(owner, goal, movingToThreatSide: threatSide) == 40, "owner accepts route");
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.myPlayer = 0;
        byte[] data = Send(owner);
        var server = NewSaria();
        GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255;
        Receive(server, data, owner.Projectile.position, owner.Projectile.velocity);
        Check(Get<short>(server, "_followPlatformDropRow") == 40, "server receives supporting row");
        var observer = NewSaria();
        data = Send(server);
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
        Receive(observer, data, owner.Projectile.position, owner.Projectile.velocity);
        Check(DecidePlatformDrop(observer, goal, true, false) == 40,
            "observer uses owner's drop without independently choosing a route");
        Check(observer.ShouldUpdatePosition(), "ordinary follow retains its existing native integration");
        Call(owner, "SetFollowPlatformDrop", -1);
        GameMain.myPlayer = 0; data = Send(owner); GameMain.myPlayer = 1;
        Receive(observer, data, owner.Projectile.position, owner.Projectile.velocity);
        Check(DecidePlatformDrop(observer, goal, true, false) == -1, "cleared support exception arrives through the same channel");
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
    }
}
