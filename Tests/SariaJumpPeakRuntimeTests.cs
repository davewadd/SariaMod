using System;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckJumpPeakVisual()
    {
        void Update(Saria s) => Call(s, "UpdateJumpPeakVisual");
        int Draw(Saria s)
        {
            int logical = s.Projectile.frame, timer = s.Projectile.frameCounter, result;
            using ((IDisposable)Call(s, "BeginWalkingStartupDraw"))
            using ((IDisposable)Call(s, "BeginJumpPeakDraw")) result = s.Projectile.frame;
            Check(s.Projectile.frame == logical && s.Projectile.frameCounter == timer,
                "jump draw restores logical animation and preserves its timer");
            return result;
        }
        Saria Jumper(int flight = 41)
        {
            var s = NewSaria();
            Set(s, "_linkCableManual", true); Set(s, "_linkCableGravity", true); Set(s, "_linkCableJumpsUsed", 1);
            s.Projectile.frame = s.frameToSync = flight; s.Projectile.velocity.Y = -2;
            Update(s); return s;
        }
        void AtPeak(Saria s)
        { s.frameToSync = s.Projectile.frame; s.Projectile.frame = 0; s.Projectile.velocity.Y = 0; Update(s); }

        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0; GameMain.dedServ = true;
        NewOwner(); ResetTiles();
        int type = ModContent.ProjectileType<Saria>();
        int previousCount = GameMain.projFrames[type]; GameMain.projFrames[type] = 99;
        int idleSamples = 0, clockComparisons = 0;
        try
        {
            CheckMovementHoverCadence();
            foreach (int facing in new[] { -1, 1 })
            foreach (bool talking in new[] { false, true })
            foreach (float horizontal in new[] { 0f, .12f, 1f, 5f })
            for (int phase = 0; phase < 30; phase += 2)
            {
                var s = Jumper(); var baseline = NewSaria();
                s.SariaTalking = baseline.SariaTalking = talking;
                s.Projectile.spriteDirection = baseline.Projectile.spriteDirection = facing;
                s.Projectile.frameCounter = baseline.Projectile.frameCounter = phase;
                baseline.Projectile.frame = s.Projectile.frame;
                int networkTransitions = 0;
                for (int tick = 0; tick < 60; tick++)
                {
                    s.Projectile.velocity = baseline.Projectile.velocity = new Vector2(horizontal * facing, -5f + .35f * tick);
                    s.frameToSync = s.Projectile.frame;
                    s.Projectile.netUpdate = false;
                    AdvanceJumpPeakAnimationFixture(baseline);
                    AdvanceJumpPeakAnimationFixture(s);
                    Vector2 position = s.Projectile.position, velocity = s.Projectile.velocity;
                    Update(s);
                    if (s.Projectile.netUpdate) networkTransitions++;
                    int presented = Draw(s);
                    Check(s.Projectile.frame == baseline.Projectile.frame && s.Projectile.frameCounter == baseline.Projectile.frameCounter,
                        "actual extracted idle/walk/run/rise/fall branches keep the same frames and clock");
                    Check(s.Projectile.position == position && s.Projectile.velocity == velocity && s.CanMove == 1
                        && s.SariaTalking == talking, "presentation leaves movement and dialogue state alone");
                    if (baseline.Projectile.frame <= SariaIdleAnimator.IdleFrameMax)
                    {
                        idleSamples++;
                        Check(presented >= 40 && presented <= 42, "jump peak retains the last flight pose instead of displaying neutral idle");
                    }
                    else Check(presented == baseline.Projectile.frame, "walking, running and falling retain their exact normal entry time and pose");
                    s.Projectile.position += velocity; baseline.Projectile.position += velocity;
                    clockComparisons++;
                }
                Check(networkTransitions <= 2, "only entering and leaving the hold request additional sync");
            }
            Check(idleSamples > 0, "existing animation branches reproduce the reported airborne idle flash");
            Console.WriteLine($"Jump peak reproduction: originalIdleSamples={idleSamples}, unchangedClockSamples={clockComparisons}, displayedIdleSamples=0.");

            ResetTiles();
            foreach (int pose in new[] { 40, 41, 42 })
            {
                var s = Jumper(pose); AtPeak(s);
                Check(Draw(s) == pose, "retains the actual last flight pose, without restarting at flight frame one");
                s.Projectile.frame = 0; s.frameToSync = 0; Set(s, "walkingStartupVisual", true);
                Check(Draw(s) == 36, "walking startup retains priority when both visual rules apply");
                Set(s, "walkingStartupVisual", false);
                try
                {
                    using ((IDisposable)Call(s, "BeginJumpPeakDraw")) throw new InvalidOperationException("Interrupted jump drawing");
                }
                catch (InvalidOperationException e) when (e.Message == "Interrupted jump drawing") { }
                Check(s.Projectile.frame == 0, "interrupted rendering still restores the real frame");
            }
            foreach (Action<Saria> block in new Action<Saria>[] {
                s => s.CanMove = 0, s => s.Sleep = true, s => Set(s, "IsPlayerAsleep", true),
                s => s.Eating = 1, s => Set(s, "Sneezing", true), s => s.ChannelState = 1,
                s => s.TransformTimer = 1, s => s.Projectile.ai[0] = 1, s => s.Projectile.ai[0] = 2,
                s => Set(s, "Cursed", true) })
            {
                var s = Jumper(); AtPeak(s); block(s);
                Check(Draw(s) == 0, "protected actions suppress even a previously received hold before the next update");
                Update(s); Check(Get<byte>(s, "jumpPeakVisualPose") == 0, "protected action clears the hold");
            }
            foreach (Action<Saria> stopJump in new Action<Saria>[] {
                s => Set(s, "_linkCableManual", false), s => Set(s, "_linkCableGravity", false),
                s => Set(s, "_linkCableJumpsUsed", 0) })
            {
                var s = Jumper(); AtPeak(s); stopJump(s); Update(s);
                Check(Draw(s) == 0 && Get<int>(s, "jumpPeakLastFlightFrame") == -1,
                    "control handoff, Up flight or landing clears the remembered jump pose");
            }
            var idle = NewSaria(); idle.Projectile.velocity = new Vector2(.001f, -.1f); Update(idle);
            Check(Draw(idle) == 0, "ordinary idle settling and hovering never arm this jump-only rule");
            var headBump = Jumper(); AtPeak(headBump);
            Check(Draw(headBump) == 41, "zero vertical speed without floor support retains the pose after a ceiling stop");

            int restingCases = 0;
            foreach (int shape in new[] { 0, -1, 1, 2, 5, 6 })
            foreach (int facing in new[] { -1, 1 })
            foreach (float offset in new[] { -19.75f, -10f, 2.25f, 10f, 14.25f })
            {
                ResetTiles();
                Tile(40, 40, shape == 5 ? TileID.Platforms : shape == 6 ? TileID.Tables : TileID.Stone);
                var tile = GameMain.tile[40, 40];
                if (shape == -1) tile.IsHalfBlock = true;
                if (shape == 1 || shape == 2) tile.Slope = (SlopeType)shape;
                var landing = Move(new Vector2(640 + offset, 580), new Vector2(0, 80));
                var rest = Move(landing.position, new Vector2(0, .4f));
                var s = Jumper(); AtPeak(s);
                s.Projectile.spriteDirection = facing; s.Projectile.position = rest.position - new Vector2(13, 36);
                s.Projectile.velocity = Vector2.Zero;
                Vector2 position = s.Projectile.position;
                Update(s);
                Check(Draw(s) == 0 && s.Projectile.position == position && s.Projectile.velocity == Vector2.Zero,
                    "native full/half/slope/platform/furniture landing clears the display hold without moving her");
                restingCases++;
            }
            Console.WriteLine($"Jump peak landing: {restingCases} native contact positions release the pose.");

            ResetTiles();
            foreach (int frame in new[] { 40, 41, 42 })
            {
                GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
                var owner = Jumper(frame); owner.Projectile.frame = owner.frameToSync = 0; owner.Projectile.velocity = Vector2.Zero;
                uint sequence = Get<uint>(owner, "_followDiagnosticSendSequence");
                byte[] original = Send(owner); int originalFields = lastSerializedFieldCount;
                Update(owner);
                Set(owner, "_followDiagnosticSendSequence", sequence);
                byte[] active = Send(owner);
                Check(active.Length == original.Length && originalFields == lastSerializedFieldCount
                    && original.Zip(active, (a, b) => a != b ? 1 : 0).Sum() == 1,
                    "pose uses only the two unused bits in one existing byte, preserving all payload fields and size");
                var server = NewSaria(); var observer = NewSaria();
                GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255;
                Receive(server, active, owner.Projectile.position, owner.Projectile.velocity);
                byte[] relay = Send(server);
                GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
                Receive(observer, relay, owner.Projectile.position, owner.Projectile.velocity);
                Check(Draw(observer) == frame && observer.Projectile.frame == 0, "server relay retains the same held pose for observers without changing their logical frame");
                GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 0;
                Receive(owner, original, owner.Projectile.position, owner.Projectile.velocity);
                Check(Draw(owner) == frame, "a stale server echo cannot clear the owner's current visual choice");
                foreach (int nextFrame in new[] { 36, 40, 97 })
                {
                    owner.Projectile.frame = nextFrame; owner.frameToSync = 0;
                    owner.Projectile.velocity = new Vector2(nextFrame == 36 ? 1 : 0, nextFrame == 97 ? 2 : 0);
                    Set(owner, "jumpPeakVisualPose", (byte)(frame - 39)); Update(owner);
                    byte[] transition = Send(owner);
                    GameMain.myPlayer = 1; Receive(observer, transition, owner.Projectile.position, owner.Projectile.velocity);
                    Check(Draw(observer) == frame, "final pre-animation idle snapshot carries its pose through the normal movement handoff");
                    GameMain.myPlayer = 0; owner.frameToSync = nextFrame; Update(owner);
                    transition = Send(owner); GameMain.myPlayer = 1;
                    Receive(observer, transition, owner.Projectile.position, owner.Projectile.velocity);
                    Check(Draw(observer) == nextFrame && Get<byte>(observer, "jumpPeakVisualPose") == 0,
                        "next snapshot clears the override together with the normal walking/flight/falling frame");
                    GameMain.myPlayer = 0;
                }
            }
        }
        finally
        {
            GameMain.projFrames[type] = previousCount;
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            ResetTiles();
        }
        Console.WriteLine("PASS: jump peak display hold, original clock and transitions, dialogue/action priority, native landings and same-layout multiplayer handoff.");
    }

    private static void CheckMovementHoverCadence()
    {
        var clockField = typeof(GameMain).GetField("_gameUpdateCount", All);
        object oldTick = clockField.GetValue(null);
        try
        {
            var saria = NewSaria();
            saria.Projectile.frame = 40;
            int[] sounds = Get<int[]>(saria, "_lastSoundTick");
            Vector2[] travel = { new(5, 0), new(5, -2), new(2, -2), new(0, -2), new(-2, -2), new(-5, 0) };
            for (int i = 0; i < travel.Length; i++)
            {
                clockField.SetValue(null, (uint)(1000 + i * 15));
                saria.Projectile.velocity = travel[i];
                saria.Projectile.frameCounter = 28;
                AdvanceJumpPeakAnimationFixture(saria);
                int expected = i < 2 ? 0 : i < 5 ? 1030 : 1075;
                Check(sounds[1] == expected,
                    "running, vertical flight and slow diagonal flight share one hover cadence across transitions");
            }
            foreach (float state in new[] { 0f, 1f, 2f })
            {
                saria.Projectile.ai[0] = state;
                saria.Projectile.velocity = state == 0 ? Vector2.Zero : new Vector2(5, -2);
                saria.Projectile.frameCounter = 28;
                AdvanceJumpPeakAnimationFixture(saria);
                Check(Get<int>(saria, "movementHoverFrameSteps") == 0 && sounds[1] == 1075,
                    "idle and attack phases end the movement cadence without adding hover cues");
            }
        }
        finally { clockField.SetValue(null, oldTick); }
    }
}
