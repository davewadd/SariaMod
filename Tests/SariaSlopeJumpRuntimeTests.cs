using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckSlopeJumpReset()
    {
        int missed = 0, floatingContacts = 0, samples = 0;
        Vector2 floatingRest = Vector2.Zero;
        int floatingShape = 0, floatingFacing = 0;
        bool Ground(Saria s) => (bool)Motion.GetMethod("IsGrounded", All).Invoke(null,
            new object[] { s.Projectile.position, 48, false, s.Projectile.spriteDirection, 0f });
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
            var rest = Move(landing.position, new Vector2(0, 0.4f));
            Check(Math.Abs(rest.position.Y - landing.position.Y) < 0.02f,
                "jump-reset fixture rests on native solid geometry");
            var saria = NewSaria(); var owner = NewOwner();
            saria.Projectile.spriteDirection = facing;
            saria.Projectile.position = rest.position - new Vector2(13, 36);
            saria.Projectile.frame = 7; saria.Projectile.frameCounter = 11;
            saria.SariaTalking = true;
            Set(saria, "_linkCableJumpsUsed", 3);
            bool grounded = Ground(saria);
            if (!grounded)
            {
                floatingContacts++;
                if (shape == 1 || shape == 2)
                {
                    floatingRest = saria.Projectile.position;
                    floatingShape = shape; floatingFacing = facing;
                }
            }
            Vector2 before = saria.Projectile.position;
            Call(saria, "UpdateLinkCableVerticalMovement", owner.Player, owner, Vector2.Zero);
            if (Get<int>(saria, "_linkCableJumpsUsed") != 0)
            {
                missed++;
                Console.WriteLine($"Missed resting jump refill: shape={shape}, facing={facing}, position={before}, footGrounded={grounded}");
            }
            Check(saria.Projectile.position == before && saria.Projectile.velocity == Vector2.Zero
                && saria.Projectile.frame == 7 && saria.Projectile.frameCounter == 11
                && saria.SariaTalking && saria.CanMove == 1 && !saria.Projectile.netUpdate,
                "refilling jumps preserves dialogue, frame/timer, position, hover and network state");
            Check(Ground(saria) == grounded, "jump-only support does not change the ordinary foot result");
            samples++;
        }
        Console.WriteLine($"Resting jump support: samples={samples}, floatingContacts={floatingContacts}, missedRefills={missed}");
        Check(floatingContacts > 0 && floatingShape != 0, "fixtures reproduce physically supported but floating slopes");
        Check(missed == 0, "resting on native ground geometry restores all three jumps");

        ResetTiles(); Tile(40, 40);
        var slope = GameMain.tile[40, 40]; slope.Slope = (SlopeType)floatingShape;
        var jumper = NewSaria(); var jumpControls = NewOwner();
        jumper.Projectile.position = floatingRest;
        jumper.Projectile.spriteDirection = floatingFacing;
        jumper.SariaTalking = true; jumper.Projectile.frame = 7;
        Set(jumper, "_linkCableJumpsUsed", 3);
        Set(jumper, "_linkCableManual", true);
        uint jumpTick = 14000;
        for (int jump = 1; jump <= 3; jump++)
        {
            StepManual(jumper, jumpControls, ref jumpTick);
            StepManual(jumper, jumpControls, ref jumpTick, jump: true);
            Check(Get<int>(jumper, "_linkCableJumpsUsed") == jump && jumper.Projectile.velocity.Y < -1f,
                "manual controls allow all three jumps after resting on a floating slope");
            Check(jumper.SariaTalking && jumper.Projectile.frame == 40,
                "accepted slope jumps enter flight without closing ordinary conversation");
        }
        StepManual(jumper, jumpControls, ref jumpTick);
        StepManual(jumper, jumpControls, ref jumpTick, jump: true);
        Check(Get<int>(jumper, "_linkCableJumpsUsed") == 3, "airborne fourth press cannot use the resting refill");

        bool[] collisionFlags = { Collision.up, Collision.down, Collision.stair, Collision.stairFall, Collision.sloping };
        bool HasSupport(Vector2 p, bool down = false) => (bool)Motion.GetMethod("HasRestingJumpSupport", All)
            .Invoke(null, new object[] { p, 48, floatingFacing, down });
        Collision.up = true; Collision.down = false; Collision.stair = true;
        Collision.stairFall = false; Collision.sloping = true;
        Check(HasSupport(floatingRest), "resting query detects native slope contact");
        Check(Collision.up && !Collision.down && Collision.stair && !Collision.stairFall && Collision.sloping,
            "resting query restores native collision flags");
        Collision.up = collisionFlags[0]; Collision.down = collisionFlags[1]; Collision.stair = collisionFlags[2];
        Collision.stairFall = collisionFlags[3]; Collision.sloping = collisionFlags[4];
        foreach (Vector2 offset in new[] { new Vector2(0, -2), new Vector2(0, -12), new Vector2(40, 0) })
        {
            var saria = NewSaria(); var owner = NewOwner();
            saria.Projectile.position = floatingRest + offset;
            saria.Projectile.spriteDirection = floatingFacing;
            Set(saria, "_linkCableJumpsUsed", 3);
            Call(saria, "UpdateLinkCableVerticalMovement", owner.Player, owner, Vector2.Zero);
            Check(Get<int>(saria, "_linkCableJumpsUsed") == 3, "air above/beside a slope does not refill jumps");
        }
        slope.IsActuated = true;
        var unsupported = NewSaria(); var controls = NewOwner();
        unsupported.Projectile.position = floatingRest;
        unsupported.Projectile.spriteDirection = floatingFacing;
        Set(unsupported, "_linkCableJumpsUsed", 3);
        Call(unsupported, "UpdateLinkCableVerticalMovement", controls.Player, controls, Vector2.Zero);
        Check(Get<int>(unsupported, "_linkCableJumpsUsed") == 3, "actuated slope does not refill jumps");
        foreach (int type in new[] { TileID.Platforms, TileID.Tables })
        {
            ResetTiles(); Tile(40, 40, (ushort)type);
            Check(HasSupport(new Vector2(637, 564)) && !HasSupport(new Vector2(637, 564), true),
                "native platform/furniture support respects Down drop-through");
        }
        ResetTiles(); Tile(40, 40);
        Check(!HasSupport(new Vector2(605, 576)) && !HasSupport(new Vector2(637, 620)),
            "touching only a wall side or ceiling does not grant jumps");
        var observer = NewSaria(); var observerControls = NewOwner();
        observer.Projectile.position = new Vector2(637, 564);
        Set(observer, "_linkCableJumpsUsed", 3);
        Call(observer, "ApplyLinkCableManualMovement", observerControls.Player, observerControls, false);
        Check(Get<int>(observer, "_linkCableJumpsUsed") == 3,
            "observers do not independently recalculate the owner's jump budget");
        ResetTiles();
        Console.WriteLine("PASS: jump-only resting body support on slopes/edges, no air refill, unchanged floating/dialogue state.");
    }
}
