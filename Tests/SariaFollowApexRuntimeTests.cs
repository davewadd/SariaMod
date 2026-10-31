using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckFollowApexVisual()
    {
        CheckFollowFurnitureRest();
        void Update(Saria s) => Call(s, "UpdateJumpPeakVisual");
        int Draw(Saria s)
        {
            int original = s.Projectile.frame, timer = s.Projectile.frameCounter, displayed;
            using ((IDisposable)Call(s, "BeginWalkingStartupDraw"))
            using ((IDisposable)Call(s, "BeginJumpPeakDraw")) displayed = s.Projectile.frame;
            Check(s.Projectile.frame == original && s.Projectile.frameCounter == timer,
                "follow apex draw restores real frame and timer");
            return displayed;
        }
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        var owner = NewOwner(); owner.LinkCable = false;
        ResetTiles();
        int type = ModContent.ProjectileType<Saria>(), previousFrames = GameMain.projFrames[type];
        GameMain.projFrames[type] = 99;
        int originalIdleTicks = 0;
        try
        {
            // Original follow integrator and original animation branches, with
            // different jump heights/clock phases to exercise the rare overlap.
            foreach (float jumpSpeed in new[] { 5.01f, 8f, 11f })
            foreach (float gravity in new[] { .2f, .4f })
            foreach (bool talking in new[] { false, true })
            for (int phase = 0; phase < 30; phase += 2)
            {
                var s = NewSaria(); s.SariaTalking = talking;
                s.Projectile.frame = s.frameToSync = 41; s.Projectile.frameCounter = phase;
                owner.Player.Center = s.Projectile.Center + new Vector2(0, 15);
                float floorY = owner.Player.Center.Y;
                float playerVy = -jumpSpeed;
                bool rememberedFlight = false;
                for (int tick = 0; tick < 150; tick++)
                {
                    owner.Player.velocity = new Vector2(0, playerVy);
                    owner.Player.position.Y += playerVy;
                    if (owner.Player.Center.Y >= floorY && playerVy > 0)
                    { owner.Player.Center = new Vector2(owner.Player.Center.X, floorY); playerVy = 0; owner.Player.velocity.Y = 0; }
                    else playerVy += gravity;
                    Vector2 goal = owner.Player.Center - new Vector2(0, 15);
                    Set(s, "_debugIdlePosition", goal);
                    s.Projectile.velocity = (s.Projectile.velocity * 11f + goal - s.Projectile.Center) / 20f;
                    s.frameToSync = s.Projectile.frame;
                    if (s.Projectile.frame >= 40 && s.Projectile.frame <= 42) rememberedFlight = true;
                    AdvanceJumpPeakAnimationFixture(s);
                    int frame = s.Projectile.frame, timer = s.Projectile.frameCounter;
                    Vector2 position = s.Projectile.position, velocity = s.Projectile.velocity;
                    Update(s);
                    int shown = Draw(s);
                    if (frame <= SariaIdleAnimator.IdleFrameMax && rememberedFlight
                        && owner.Player.velocity.Y != 0 && velocity.Y > -1 && velocity.Y < 1)
                    {
                        originalIdleTicks++;
                        Check(shown >= 40 && shown <= 42,
                            $"normal-follow jump must not briefly show idle: jump={jumpSpeed}, gravity={gravity}, phase={phase}, tick={tick}, vy={velocity.Y}, ownerVy={owner.Player.velocity.Y}, frame={frame}, shown={shown}");
                    }
                    if (frame == 97 || frame == 98) rememberedFlight = false;
                    Check(s.Projectile.frame == frame && s.Projectile.frameCounter == timer
                        && s.Projectile.position == position && s.Projectile.velocity == velocity && s.SariaTalking == talking,
                        "follow display does not alter logical clock, movement or dialogue");
                    s.Projectile.position += velocity;
                }
                Check(Get<byte>(s, "jumpPeakVisualPose") == 0,
                    "ordinary resting hover returns to its original idle presentation");
            }
            Check(originalIdleTicks > 0, "real follow equation reproduces rare airborne idle entries");

            Saria Peak()
            {
                var s = NewSaria(); s.Projectile.frame = s.frameToSync = 42;
                s.Projectile.velocity.Y = -2; owner.Player.velocity.Y = -2;
                Set(s, "_debugIdlePosition", s.Projectile.Center - new Vector2(0, 20));
                Update(s); s.Projectile.frame = s.frameToSync = 0; s.Projectile.velocity.Y = 0;
                Update(s); return s;
            }
            foreach (float verticalSpeed in new[] { -2f, 2f })
            {
                var jump = Peak();
                Set(jump, "_lastProbeApplyDiagnostics", new SariaDetectorApplyDiagnostics { YellowCorrectionMask = 1 });
                owner.Player.velocity.Y = verticalSpeed;
                Update(jump);
                Check(Draw(jump) == 42, "actual ascent and descent keep jump coverage even near the ground-settling probe");
            }
            var nearGroundApex = Peak();
            Set(nearGroundApex, "_lastProbeApplyDiagnostics", new SariaDetectorApplyDiagnostics { YellowCorrectionMask = 1 });
            owner.Player.velocity.Y = 0;
            Update(nearGroundApex);
            Check(Draw(nearGroundApex) == 42, "one exact zero-speed jump peak stays covered while near ground");
            Update(nearGroundApex);
            Check(Draw(nearGroundApex) == 0, "a continuing stationary ground-settling offset cannot keep the jump pose");
            foreach (Action<Saria> stop in new Action<Saria>[] {
                s => s.CanMove = 0, s => s.Sleep = true, s => s.Eating = 1,
                s => Set(s, "Sneezing", true), s => s.ChannelState = 1,
                s => s.TransformTimer = 1, s => s.Projectile.ai[0] = 1,
                s => Set(s, "_followSight", true), s => Set(s, "_idleTeleportTimer", 10),
                s => Set(s, "_dbgGroundTouching", true) })
            {
                var s = Peak(); Check(Draw(s) == 42, "normal follow starts with an active peak hold");
                stop(s); Update(s); Check(Get<byte>(s, "jumpPeakVisualPose") == 0,
                    "action, arrival lock, teleport or actual ground contact ends the follow hold");
            }
            var resting = Peak(); owner.Player.velocity = Vector2.Zero;
            Set(resting, "_debugIdlePosition", resting.Projectile.Center);
            Update(resting); Check(Draw(resting) == 42, "one exact zero-speed apex after ascent remains covered");
            Update(resting); Check(Draw(resting) == 0, "stationary destination does not latch the flight pose");
            var landedOwner = Peak(); owner.Player.velocity.Y = 2; Update(landedOwner);
            owner.Player.velocity = Vector2.Zero; Set(landedOwner, "_debugIdlePosition", landedOwner.Projectile.Center);
            Update(landedOwner); Check(Draw(landedOwner) == 0, "destination arrival after descent releases pose immediately");

            var synced = Peak(); byte[] packet = Send(synced); var server = NewSaria(); var observer = NewSaria();
            GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255;
            Receive(server, packet, synced.Projectile.position, synced.Projectile.velocity);
            packet = Send(server); GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
            Receive(observer, packet, synced.Projectile.position, synced.Projectile.velocity);
            Check(Draw(observer) == 42 && observer.Projectile.frame == 0,
                "ordinary following transmits held flight pose over the existing owner/server/observer channel");
            GameMain.myPlayer = 0;
            synced.Projectile.frame = 97; synced.frameToSync = 0; synced.Projectile.velocity.Y = 2;
            Update(synced); packet = Send(synced); GameMain.myPlayer = 1;
            Receive(observer, packet, synced.Projectile.position, synced.Projectile.velocity);
            Check(Draw(observer) == 42, "last pre-animation idle packet remains covered during falling handoff");
            GameMain.myPlayer = 0; synced.frameToSync = 97; Update(synced);
            packet = Send(synced); GameMain.myPlayer = 1;
            Receive(observer, packet, synced.Projectile.position, synced.Projectile.velocity);
            Check(Draw(observer) == 97, "natural fall frame takes over at its original time");
            Console.WriteLine($"Follow apex: covered {originalIdleTicks} original idle samples across 180 player-jump/animation-phase trajectories.");
        }
        finally
        {
            GameMain.projFrames[type] = previousFrames;
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0; ResetTiles();
        }
    }

    private static void CheckFollowFurnitureRest()
    {
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        int type = ModContent.ProjectileType<Saria>(), previousFrames = GameMain.projFrames[type];
        GameMain.projFrames[type] = 99;
        try
        {
            foreach (int height in new[] { 0, 16, 32 })
            foreach (int facing in new[] { -1, 1 })
            foreach (bool talking in new[] { false, true })
            {
                ResetTiles();
                for (int x = 10; x < 180; x++) Tile(x, 100);
                GameMain.tileSolid[TileID.WorkBenches] = false;
                GameMain.tileSolidTop[TileID.WorkBenches] = true;
                if (height > 0)
                    for (int x = 80; x <= 81; x++)
                    {
                        Tile tile = GameMain.tile[x, 100 - height / 16];
                        tile.HasTile = true; tile.TileType = TileID.WorkBenches; tile.TileFrameY = 0;
                    }
                var owner = NewOwner(); owner.LinkCable = false;
                owner.Player.width = 20; owner.Player.height = 42;
                owner.Player.Bottom = new Vector2(1296, 1600 - height);
                owner.Player.velocity = Vector2.Zero; owner.Player.direction = facing;
                var saria = NewSaria(); saria.SariaTalking = talking;
                saria.Projectile.Center = owner.Player.Center + new Vector2(facing * 60, -15);
                saria.Projectile.frame = saria.frameToSync = 0;
                var configs = Get<SariaDetectorConfig[]>(saria, "_detectorConfigs");
                var results = new SariaDetectorResult[configs.Length];
                int settledSamples = 0;
                for (int tick = 0; tick < 240; tick++)
                {
                    if (tick == 60) owner.Player.direction = -facing;
                    saria.Projectile.spriteDirection = owner.Player.direction;
                    Vector2 goal = owner.Player.Center + new Vector2(owner.Player.direction * 60, -15);
                    Vector2 delta = goal - saria.Projectile.Center;
                    Set(saria, "_debugIdlePosition", goal);
                    float previousX = saria.Projectile.velocity.X;
                    saria.Projectile.velocity = (saria.Projectile.velocity * 11 + delta) / 20;
                    Vector2 position = saria.Projectile.position, velocity = saria.Projectile.velocity;
                    SariaDetector.Apply(configs, results, position, true, false, ref position, ref velocity,
                        saria.Projectile.width, saria.Projectile.spriteDirection, out SariaDetectorApplyDiagnostics diagnostics);
                    saria.Projectile.position = position; saria.Projectile.velocity = velocity;
                    Set(saria, "_dbgGroundTouching", results[0].Green);
                    Set(saria, "_lastProbeApplyDiagnostics", diagnostics);
                    saria.frameToSync = saria.Projectile.frame;
                    AdvanceJumpPeakAnimationFixture(saria);
                    bool slow = velocity.Y > -1 && velocity.Y < 1 && Math.Abs(velocity.X) <= .25;
                    if (slow && saria.Projectile.frame <= SariaIdleAnimator.IdleFrameMax && !saria.IdleAnimator.IsActive)
                    {
                        saria.IdleAnimator.IsActive = true;
                        saria.Projectile.frameCounter = 0;
                    }
                    else if (!slow && saria.IdleAnimator.IsActive) saria.IdleAnimator.Interrupt();
                    int logical = saria.Projectile.frame, timer = saria.Projectile.frameCounter, shown;
                    Call(saria, "UpdateWalkingStartupVisual", previousX, delta.X);
                    Call(saria, "UpdateJumpPeakVisual");
                    using ((IDisposable)Call(saria, "BeginWalkingStartupDraw"))
                    using ((IDisposable)Call(saria, "BeginJumpPeakDraw")) shown = saria.Projectile.frame;
                    Check(saria.Projectile.frame == logical && saria.Projectile.frameCounter == timer
                        && saria.Projectile.position == position && saria.Projectile.velocity == velocity
                        && saria.SariaTalking == talking, "furniture presentation preserves the frame clock, physics and dialogue");
                    if (tick >= 180 && logical <= SariaIdleAnimator.IdleFrameMax)
                    {
                        settledSamples++;
                        Check(shown == logical,
                            $"settled furniture must show its actual idle: height={height}, direction={facing}, talking={talking}, logical={logical}, shown={shown}");
                        if (height == 16)
                            Check((diagnostics.YellowCorrectionMask & 1) != 0 && velocity.Y < 0
                                && Math.Abs(goal.Y - saria.Projectile.Center.Y) > 1,
                                "native workbench fixture retains the opposing ground pull and height offset");
                    }
                    saria.Projectile.position += velocity;
                }
                Check(settledSamples == 60, "each furniture reversal reaches sixty actual idle samples");
            }
            Console.WriteLine("PASS: native ground settling after furniture reversals returns to idle in both directions, including during dialogue.");
        }
        finally { GameMain.projFrames[type] = previousFrames; ResetTiles(); }
    }
}
