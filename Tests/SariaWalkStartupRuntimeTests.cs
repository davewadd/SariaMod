using System;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckWalkStartupVisual()
    {
        ResetTiles();
        // The one hold length both walk stops use (Saria.WalkStopAnimation.cs).
        int holdTicks = (int)typeof(Saria).GetField("WalkStopHoldTicks", All).GetValue(null);
        int Presented(Saria saria)
        {
            int logicalFrame = saria.Projectile.frame;
            int timer = saria.Projectile.frameCounter;
            int presented;
            using ((IDisposable)Call(saria, "BeginWalkingStartupDraw")) presented = saria.Projectile.frame;
            Check(saria.Projectile.frame == logicalFrame && saria.Projectile.frameCounter == timer,
                "rendering restores the logical frame and leaves the existing timer alone");
            return presented;
        }
        void Update(Saria saria, float previous, float goal) => Call(saria, "UpdateWalkingStartupVisual", previous, goal);
        foreach (int direction in new[] { -1, 1 })
        foreach (bool manual in new[] { false, true })
        {
            Saria slow = NewSaria();
            slow.Projectile.spriteDirection = direction;
            Set(slow, "_linkCableManual", manual);
            Set(slow, "_linkCableLastInput", new Vector2(direction, 0));
            float previous = 0f;
            int poseChanges = 0, lastPose = 0;
            var poses = new System.Collections.Generic.List<int>();
            foreach (float speed in new[] { .08f, .08f, .0802f, .08019f, .081f, .081f, .0812f })
            {
                slow.Projectile.velocity.X = direction * speed;
                Update(slow, previous * direction, direction * 20);
                int pose = Presented(slow);
                if (pose != lastPose) poseChanges++;
                poses.Add(pose); lastPose = pose; previous = speed;
            }
            Console.WriteLine($"Slow startup reproduction: direction={direction}, manual={manual}, poses={string.Join(",", poses)}, changes={poseChanges}");
            Check(poseChanges == 1 && lastPose == 36,
                "one slow continuous start survives plateaus and insignificant speed jitter without restarting");
            for (int i = 0; i < 5; i++)
            {
                float speed = previous - .00004f;
                slow.Projectile.velocity.X = direction * speed;
                Update(slow, previous * direction, direction * 20);
                previous = speed;
            }
            Check(Presented(slow) == 36 && slow.Projectile.frame == 36 && Get<int>(slow, "walkStopHoldTimer") == holdTicks,
                "accumulated tiny decreases end the pose, which is then held as walking frame one like a walk stop");
            // Back on an idle frame, so accelerating again starts a new startup pose.
            slow.Projectile.frame = 0;
            Set(slow, "walkStopHoldTimer", 0);
            foreach (float speed in new[] { .24999f, .25f, .25001f, .25f, .25002f, .25002f, .26f })
            {
                slow.Projectile.velocity.X = direction * speed;
                Update(slow, previous * direction, direction * 20);
                Check(Presented(slow) == 36, "crossing the slow-walk boundary no longer changes the startup rule");
                previous = speed;
            }
        }
        foreach (int direction in new[] { -1, 1 })
        foreach (bool talking in new[] { false, true })
        {
            Saria saria = NewSaria();
            saria.Projectile.spriteDirection = direction;
            saria.Projectile.frame = 2;
            saria.Projectile.frameCounter = 18;
            saria.SariaTalking = talking;
            saria.IdleAnimator.IsActive = true;
            Set(saria, "MoveTimer", 274);
            Vector2 position = saria.Projectile.position;
            float previous = 0;
            foreach (float speed in new[] { .08f, .16f, .24f, .32f, .4f })
            {
                saria.Projectile.velocity = new Vector2(speed * direction, 0);
                saria.Projectile.netUpdate = false;
                Update(saria, previous * direction, direction * 20);
                Check(Presented(saria) == 36, "accelerating starts display walking frame one, including dialogue");
                Check(saria.Projectile.netUpdate == (previous == 0), "continuing a startup pose does not repeatedly request synchronization");
                Check(saria.Projectile.position == position && saria.Projectile.velocity.X == speed * direction
                    && saria.Projectile.frame == 2 && saria.Projectile.frameCounter == 18
                    && saria.CanMove == 1 && Get<int>(saria, "MoveTimer") == 274 && saria.IdleAnimator.IsActive,
                    "startup leaves movement, stopping inputs, idle animation and frame clock unchanged");
                previous = speed;
            }
            saria.Projectile.netUpdate = false;
            saria.Projectile.velocity = new Vector2(.24f * direction, 0);
            Update(saria, .4f * direction, direction * 20);
            Check(Presented(saria) == 36 && saria.Projectile.frame == 36 && saria.frameToSync == 36 && saria.Projectile.netUpdate
                && Get<int>(saria, "walkStopHoldTimer") == holdTicks && !saria.IdleAnimator.IsActive,
                "slowing to a stop ends the startup pose by holding walking frame one, sent with the pose ending");
            foreach (float speed in new[] { .12f, .04f, .001f, .000001f, 0f })
            {
                saria.Projectile.velocity.X = speed * direction;
                Update(saria, previous * direction, direction * 20);
                Check(Presented(saria) == 36 && !Get<bool>(saria, "walkingStartupVisual"),
                    "deceleration and residual idle velocity keep the held pose without restarting the startup");
                previous = speed;
            }
            // The hold uses the same tick count as a walk stop, then goes to idle.
            for (int tick = 1; tick < holdTicks; tick++)
            {
                Call(saria, "UpdateWalkStopHold");
                Check(saria.Projectile.frame == 36, "the start pose is held for the walk stop tick count");
            }
            Call(saria, "UpdateWalkStopHold");
            Check(saria.Projectile.frame == 0 && Get<int>(saria, "walkStopHoldTimer") == 0, "after the hold she goes to the idle frames");
        }

        foreach (Action<Saria> block in new Action<Saria>[] {
            s => s.CanMove = 0, s => s.Sleep = true, s => Set(s, "IsPlayerAsleep", true),
            s => s.Eating = 1, s => Set(s, "Sneezing", true), s => s.ChannelState = 1,
            s => s.TransformTimer = 1, s => s.Projectile.ai[0] = 1, s => s.Projectile.ai[0] = 2,
            s => s.Projectile.frame = 8, s => s.Projectile.frame = 36, s => s.Projectile.frame = 40,
            s => s.Projectile.frame = 97, s => s.Projectile.velocity.Y = 2,
            s => s.Projectile.velocity.Y = -2, s => s.Projectile.velocity.X = 4,
            s => s.Projectile.spriteDirection = -1 })
        {
            Saria saria = NewSaria();
            saria.Projectile.velocity.X = .08f;
            block(saria);
            int frame = saria.Projectile.frame;
            Update(saria, 0, 20);
            Check(Presented(saria) == frame && !Get<bool>(saria, "walkingStartupVisual"), "protected states and other animation ranges retain their own pose");
        }

        Saria idle = NewSaria();
        idle.Projectile.velocity.X = .08f;
        Update(idle, 0, .5f);
        Check(Presented(idle) == 0, "small corrections at the idle destination do not trigger a walk start");
        idle.Projectile.position.X = 35000;
        idle.Projectile.velocity.X = .001f;
        Update(idle, 0, 20);
        Check(Presented(idle) == 0, "velocity too small to move the float world position is not a start");
        idle.Projectile.position.X = 400;
        idle.Projectile.velocity.X = .08f;
        Set(idle, "_linkCableManual", true);
        Update(idle, 0, 20);
        Check(Presented(idle) == 0, "manual startup needs actual horizontal input");
        Set(idle, "_linkCableLastInput", Vector2.UnitX);
        Update(idle, 0, 0);
        Check(Presented(idle) == 36, "manual horizontal acceleration starts the pose independently of the idle goal");
        Update(idle, .08f, 0);
        Check(Presented(idle) == 36, "continued intentional slow movement keeps the same startup pose across a plateau");
        Set(idle, "_linkCableLastInput", Vector2.Zero);
        Update(idle, .08f, 0);
        Check(Presented(idle) == 36 && idle.Projectile.frame == 36 && Get<int>(idle, "walkStopHoldTimer") == holdTicks,
            "released input ends the pose by holding it like a walk stop, even before residual movement slows");

        var configs = (SariaDetectorConfig[])typeof(Saria).GetField("_detectorConfigs", All).GetValue(null);
        bool sampledProbe = false;
        for (int y = 394; y <= 425 && !sampledProbe; y++)
        {
            ResetTiles();
            for (int x = 20; x < 40; x++) Tile(x, 31);
            Saria saria = NewSaria();
            saria.Projectile.position = new Vector2(400, y);
            Vector2 p = saria.Projectile.position, v = Vector2.Zero;
            SariaDetector.Apply(configs, new SariaDetectorResult[configs.Length], p, true, false,
                ref p, ref v, saria.Projectile.width, 1, out SariaDetectorApplyDiagnostics diagnostic);
            if (diagnostic.PositionDelta == Vector2.Zero) continue;
            saria.Projectile.position = p; saria.Projectile.velocity = v;
            Update(saria, 0, 20);
            Check(Presented(saria) == 0, "an actual probe-only position correction does not start walking");
            Console.WriteLine($"Walk startup probe sample: positionDelta={diagnostic.PositionDelta}, velocity={v}, correctionMask={diagnostic.PositionCorrectionMask}, yellowMask={diagnostic.YellowCorrectionMask}");
            sampledProbe = true;
        }
        Check(sampledProbe, "reproduced a real zero-velocity probe correction");

        Saria source = NewSaria(), server = NewSaria(), observer = NewSaria();
        source.Projectile.velocity = new Vector2(.08f, 0);
        uint sequenceBefore = Get<uint>(source, "_followDiagnosticSendSequence");
        byte[] before = Send(source);
        Update(source, 0, 20);
        // Isolate the pose flag from the diagnostic counter incremented by every send.
        Set(source, "_followDiagnosticSendSequence", sequenceBefore);
        byte[] start = Send(source);
        int changedBytes = before.Zip(start, (a, b) => a != b ? 1 : 0).Sum();
        Console.WriteLine($"Walk startup packet sample: beforeBytes={before.Length}, afterBytes={start.Length}, changedBytes={changedBytes}");
        Check(before.Length == start.Length && changedBytes == 1,
            "startup uses one previously unused flag bit without changing the payload layout");
        try
        {
            using ((IDisposable)Call(source, "BeginWalkingStartupDraw"))
            {
                Check(source.Projectile.frame == 36, "startup scope presents the walking pose");
                throw new InvalidOperationException("Expected draw interruption");
            }
        }
        catch (InvalidOperationException e) when (e.Message == "Expected draw interruption") { }
        Check(source.Projectile.frame == 0, "a draw interruption still restores the logical frame");
        GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255;
        Receive(server, start, source.Projectile.position, source.Projectile.velocity);
        byte[] relay = Send(server);
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
        Receive(observer, relay, server.Projectile.position, server.Projectile.velocity);
        Check(Presented(observer) == 36 && observer.Projectile.frame == 0, "observer shares the startup pose while keeping the original logical idle frame");
        GameMain.myPlayer = 0;
        Receive(source, before, source.Projectile.position, source.Projectile.velocity);
        Check(Presented(source) == 36, "an old server echo cannot overwrite the owner's current startup decision");
        GameMain.netMode = NetmodeID.SinglePlayer;
        source.Projectile.frame = 36;
        source.frameToSync = 0;
        source.Projectile.velocity.X = .3f;
        Update(source, .24f, 20);
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
        Receive(observer, Send(source), source.Projectile.position, source.Projectile.velocity);
        Check(Presented(observer) == 36, "the existing pre-animation snapshot cannot flash idle during the first walking handoff");
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        source.frameToSync = 36;
        Update(source, .3f, 20);
        Check(!Get<bool>(source, "walkingStartupVisual") && Presented(source) == 36, "normal walking takes over without resetting its frame or timer");
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
        Receive(observer, Send(source), source.Projectile.position, source.Projectile.velocity);
        Check(Presented(observer) == 36 && !Get<bool>(observer, "walkingStartupVisual"), "observer receives normal walking and cleared startup together");
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        ResetTiles();
        Console.WriteLine("PASS: accelerating startup pose, unchanged logical frames/timers/stopping state, idle/probe rejection, dialogue, actions and same-layout owner/server/observer handoff.");
    }
}
