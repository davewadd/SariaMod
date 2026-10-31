using System;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckSneezeAnimationExitCleanup()
    {
        void Cleanup(Saria saria) => Call(saria, "ClearSneezeStateOutsideAnimation");
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        NewOwner();
        foreach (bool active in new[] { false, true })
        foreach (bool blood in new[] { false, true })
        foreach (int frame in new[] { 0, 3, 4, 8, 11, 12, 18, 21, 22, 25, 35, 36, 37, 40, 44, 56, 97, 98 })
        {
            var saria = NewSaria();
            Set(saria, "Sneezing", active);
            Set(saria, "BloodSneeze", blood);
            saria.CanMove = 0;
            saria.Projectile.frame = frame;
            saria.Projectile.frameCounter = 17;
            saria.frameToSync = 21;
            saria.syncedFrameCounter = 3;
            saria.Projectile.velocity = new Vector2(1.5f, -2f);
            saria.Projectile.netUpdate = false;
            saria.IdleAnimator.OnSneezeStart();
            if (frame >= 22) saria.IdleAnimator.OnSneezeDust();
            float timer = saria.IdleAnimator.SneezeTimer;
            Vector2 position = saria.Projectile.position, velocity = saria.Projectile.velocity;
            bool cleared = active && (frame < 12 || frame >= 36);
            Cleanup(saria);
            Check(Get<bool>(saria, "Sneezing") == (active && !cleared), "only an active sneeze outside frames 12-35 is cleared");
            Check(Get<bool>(saria, "BloodSneeze") == (blood && !cleared), "blood bookkeeping clears only with an exited active sneeze");
            Check(saria.Projectile.frame == frame && saria.Projectile.frameCounter == 17
                && saria.Projectile.position == position && saria.Projectile.velocity == velocity && saria.CanMove == 0,
                "cleanup preserves animation, clock, physics and movement permission");
            Near(saria.IdleAnimator.SneezeTimer, timer, "cleanup preserves the existing sneeze countdown");
            Check(saria.Projectile.netUpdate == cleared, "only a real cleanup requests synchronization");
            if (cleared)
            {
                Check(saria.frameToSync == frame && saria.syncedFrameCounter == 17,
                    "sneeze flag and final animation frame are sent together");
                saria.Projectile.netUpdate = false;
                Cleanup(saria);
                Check(!saria.Projectile.netUpdate, "cleanup does not repeat packets after clearing the flag");
            }
        }

        foreach (int state in new[] { 0, 1, 2, 3, 4, 5 })
        {
            var saria = NewSaria();
            saria.CanMove = 0;
            if (state == 0) saria.Sleep = true;
            if (state == 1) Set(saria, "IsPlayerAsleep", true);
            if (state >= 2 && state <= 4) saria.Eating = state + 1;
            if (state == 5) { saria.ChannelState = 10; saria.Projectile.frame = 4; }
            bool sleep = saria.Sleep, playerSleep = Get<bool>(saria, "IsPlayerAsleep");
            int eating = saria.Eating, channel = saria.ChannelState;
            Set(saria, "Sneezing", true);
            Cleanup(saria);
            Check(!Get<bool>(saria, "Sneezing") && saria.CanMove == 0
                && (bool)Call(saria, "IsLinkCableMovementStateBlocked"), "another active restriction still blocks movement after sneeze cleanup");
            Check(saria.Sleep == sleep && Get<bool>(saria, "IsPlayerAsleep") == playerSleep
                && saria.Eating == eating && saria.ChannelState == channel, "sleep, eating and charge state are untouched");
        }

        GameMain.projFrames[100] = 100;
        foreach (int sneezeFrame in new[] { 12, 21, 22, 35 })
        {
            NewOwner();
            var saria = NewSaria();
            Set(saria, "Sneezing", true);
            saria.IdleAnimator.OnSneezeStart();
            saria.Projectile.frame = sneezeFrame;
            bool released = false;
            for (int tick = 0; tick < 180; tick++)
            {
                saria.ChannelState++;
                saria.IsCharging = saria.ChannelState > 20 ? 1 : 0;
                AdvanceJumpPeakAnimationFixture(saria);
                Cleanup(saria);
                if (tick < 20) Check((bool)Call(saria, "IsLinkCableMovementStateBlocked"), "intentional charge setup pause remains");
                if (!(bool)Call(saria, "IsLinkCableMovementStateBlocked")) released = true;
            }
            Check(released && !Get<bool>(saria, "Sneezing"), "actual charge animation releases the stale sneeze lock after its normal startup");
        }
        foreach (bool blood in new[] { false, true })
        {
            var saria = NewSaria();
            Set(saria, "Sneezing", true);
            Set(saria, "BloodSneeze", blood);
            saria.Projectile.frame = 12;
            saria.IdleAnimator.OnSneezeStart();
            for (int tick = 0; tick < 360; tick++)
            {
                AdvanceJumpPeakAnimationFixture(saria);
                Cleanup(saria);
                if (saria.Projectile.frame >= 12 && saria.Projectile.frame < 36)
                    Check(Get<bool>(saria, "Sneezing"), "normal and blood sneezes remain active through their actual frames");
            }
            Check(!Get<bool>(saria, "Sneezing") && !Get<bool>(saria, "BloodSneeze") && saria.Projectile.frame == 0,
                "normal completion clears sneeze state at its existing wrap");
            Near(saria.IdleAnimator.SneezeTimer, saria.IdleAnimator.SneezeThreshold, "completed sneeze retains its full post-dust countdown");
        }

        foreach (int netMode in new[] { NetmodeID.Server, NetmodeID.MultiplayerClient })
        {
            var remote = NewSaria();
            Set(remote, "Sneezing", true);
            GameMain.netMode = netMode;
            GameMain.myPlayer = netMode == NetmodeID.Server ? 255 : 1;
            Cleanup(remote);
            Check(Get<bool>(remote, "Sneezing") && !remote.Projectile.netUpdate, "server and observer do not author sneeze cleanup");
        }
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.myPlayer = 0;
        var owner = NewSaria();
        Set(owner, "Sneezing", true);
        Set(owner, "BloodSneeze", true);
        owner.Projectile.frame = 8;
        owner.Projectile.frameCounter = 13;
        owner.frameToSync = 21;
        Cleanup(owner);
        byte[] packet = Send(owner);
        var observer = NewSaria();
        GameMain.myPlayer = 1;
        Receive(observer, packet, owner.Projectile.position, owner.Projectile.velocity);
        Check(!Get<bool>(observer, "Sneezing") && !Get<bool>(observer, "BloodSneeze")
            && observer.Projectile.frame == 8 && observer.Projectile.frameCounter == 13,
            "observer receives the cleared flags with the actual charge frame and clock");
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        Console.WriteLine("PASS: one-way sneeze frame cleanup, real charge and sneeze animation sequences, shared-frame restrictions, unchanged countdown/physics and owner-only synchronization.");
    }

    private static void CheckLinkCableStateRestrictions()
    {
        EnvironmentBuff(new StatLower(), 301);
        EnvironmentBuff(new Sickness(), 314);
        EnvironmentBuff(new BloodmoonBuff(), 315);
        EnvironmentBuff(new EclipseBuff(), 316);
        uint tick = 20000;
        try
        {
            foreach (int blocked in new[] { 0, 1, 2, 3, 4, 5, 6 })
            foreach (int direction in new[] { -1, 1 })
            {
                var owner = NewOwner();
                var saria = NewSaria();
                GameMain.projectile[0] = saria.Projectile;
                saria.Projectile.spriteDirection = -direction;
                Vector2 start = saria.Projectile.position;
                if (blocked == 0) { Set(saria, "Sneezing", true); Set(saria, "BloodSneeze", true); }
                if (blocked == 1) saria.Eating = 3;
                if (blocked == 2) saria.Eating = 4;
                if (blocked == 3) saria.Eating = 5;
                if (blocked == 4) { Set(saria, "Sneezing", true); owner.Player.buffType[0] = 301; owner.Player.buffTime[0] = 30; }
                if (blocked == 5) { saria.ChannelState = 10; saria.Projectile.frame = 4; }
                if (blocked == 6) saria.CanMove = 0;
                Tick(tick); Capture(owner, right: direction > 0, left: direction < 0); Tick(++tick);
                Call(saria, "UpdateLinkCableManualControl", owner, true);
                Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
                Check(saria.Projectile.spriteDirection == -direction, $"locked state {blocked} cannot be turned by manual input");
                Check(saria.Projectile.position == start && saria.Projectile.velocity == Vector2.Zero && saria.CanMove == 0,
                    $"locked state {blocked} keeps movement disabled");
                Call(saria, "TrySetSariaDirection", direction);
                Check(saria.Projectile.spriteDirection == -direction, "late AI facing override cannot bypass the same state lock");
            }

            foreach (int input in new[] { 0, 1, 2, 3, 4 })
            {
                var owner = NewOwner();
                var saria = NewSaria();
                GameMain.projectile[0] = saria.Projectile;
                saria.Sleep = true;
                Set(saria, "MoveTimer", 7000);
                saria.Projectile.frame = 24;
                saria.Projectile.spriteDirection = -1;
                Vector2 start = saria.Projectile.position;
                Tick(tick); Capture(owner, left: input == 0, right: input == 1, up: input == 2, down: input == 3, jump: input == 4); Tick(++tick);
                Call(saria, "UpdateLinkCableManualControl", owner, true);
                Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
                Check(Get<bool>(saria, "_linkCableWakeRequested") && saria.Sleep && Get<int>(saria, "MoveTimer") == 1,
                    "each movement key starts the normal wake exit without clearing Sleep early");
                Check(saria.Projectile.frame == 24 && saria.Projectile.position == start && saria.Projectile.spriteDirection == -1,
                    "waking begins in the current sleep frame without movement or flipping");
                Tick(tick); Capture(owner); Tick(++tick);
                Set(saria, "MoveTimer", 600); // A pending sleep timer must not restart the loop.
                Call(saria, "UpdateLinkCableManualControl", owner, true);
                Check(Get<int>(saria, "MoveTimer") == 1 && saria.Sleep, "a tap stays committed to waking after the key is released");
                owner.Player.inventory[0].type = ItemID.DirtBlock;
                Call(saria, "UpdateLinkCableManualControl", owner, true);
                Check(Get<bool>(saria, "_linkCableWakeRequested") && Get<int>(saria, "MoveTimer") == 1,
                    "switching items during wake does not cancel its completion");
                // Native animation clears Sleep at frame 36. The manual path
                // must observe that completion, without imposing its own frames.
                saria.Sleep = false;
                saria.Projectile.frame = 0;
                Call(saria, "UpdateLinkCableManualControl", owner, true);
                Check(!Get<bool>(saria, "_linkCableWakeRequested") && Get<int>(saria, "MoveTimer") == 0,
                    "normal animation completion releases the wake request");
            }

            foreach (int curse in new[] { 0, 1, 2, 3 })
            {
                var owner = NewOwner();
                var saria = NewSaria();
                GameMain.projectile[0] = saria.Projectile;
                Set(saria, "_linkCableManual", true);
                if (curse == 0) Set(saria, "Cursed", true);
                if (curse == 1) saria.Mood = (int)MoodState.Cursed;
                if (curse >= 2) { owner.Player.buffType[0] = 313 + curse; owner.Player.buffTime[0] = 100; }
                Tick(tick); Capture(owner, right: true, jump: true); Tick(++tick);
                Check(owner.Player.controlRight && owner.Player.controlJump, "cursed Saria leaves mapped controls with the actual player");
                Check(!(bool)typeof(FairyPlayer).GetProperty("LinkCableControlActive", All).GetValue(owner),
                    "cursed state and freshly applied curse sources disable Link Cable control");
                object[] cameraArgs = { null, null };
                Check(!(bool)typeof(FairyPlayer).GetMethod("TryGetCameraSaria", All).Invoke(owner, cameraArgs),
                    "cursed Saria cannot become the camera subject");
                bool savedMenu = GameMain.gameMenu;
                GameMain.gameMenu = false;
                object[] perceptionArgs = { null };
                Check(!(bool)typeof(SariaPerceptionSystem).GetMethod("TryGetLocalCameraSaria", All).Invoke(null, perceptionArgs),
                    "perception follows the same cursed control restriction");
                GameMain.gameMenu = savedMenu;
                Call(saria, "UpdateLinkCableManualControl", owner, true);
                Check(!Get<bool>(saria, "_linkCableManual"), "becoming cursed exits an existing manual session");
                Set(saria, "Cursed", false);
                saria.Mood = 0;
                Array.Clear(owner.Player.buffType, 0, owner.Player.buffType.Length);
                Check((bool)typeof(FairyPlayer).GetProperty("LinkCableControlActive", All).GetValue(owner),
                    "control eligibility returns when curse clears without toggling the cable");
            }

            var normalOwner = NewOwner();
            var normal = NewSaria();
            GameMain.projectile[0] = normal.Projectile;
            Set(normal, "Sneezing", true);
            normal.Projectile.frame = 22;
            normal.IdleAnimator.OnSneezeStart();
            normal.IdleAnimator.OnSneezeDust();
            Tick(tick); Capture(normalOwner, left: true); Tick(++tick);
            Call(normal, "UpdateLinkCableManualControl", normalOwner, true);
            Check(!Get<bool>(normal, "Sneezing"), "ordinary sneeze retains movement interruption");
            Near(normal.IdleAnimator.SneezeTimer, normal.IdleAnimator.SneezeThreshold / 2f,
                "ordinary sneeze interruption retains half cooldown");
            normal.CanMove = 1; // The normal AI permission pass follows interruption.
            Call(normal, "ApplyLinkCableManualMovement", normalOwner.Player, normalOwner, true);
            Check(normal.Projectile.spriteDirection == -1 && normal.Projectile.velocity.X < 0,
                "ordinary sneeze interruption permits turning and movement immediately");
        }
        finally { GameMain.projectile[0] = new Projectile(); }
        Console.WriteLine("PASS: protected-state facing/movement, ordinary sneeze exception, wake requests and cursed control/camera handoff.");
    }
}
