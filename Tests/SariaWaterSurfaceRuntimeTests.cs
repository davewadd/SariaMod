using System;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckLinkCableWaterSurface()
    {
        uint tick = 97000;
        void Pool(int type = LiquidID.Water, byte amount = 255)
        {
            ResetTiles();
            for (int x = 18; x <= 55; x++)
            for (int y = 40; y <= 70; y++)
            {
                Tile tile = GameMain.tile[x, y];
                tile.LiquidType = type;
                tile.LiquidAmount = y == 40 ? amount : (byte)255;
            }
        }
        Saria Actor(float y)
        {
            Saria saria = NewSaria();
            saria.Projectile.position = new Vector2(400, y);
            return saria;
        }
        void Step(Saria saria, FairyPlayer owner, bool down = false, bool up = false, bool jump = false) =>
            StepManual(saria, owner, ref tick, jump, up, down);
        void Surface(Saria saria, float y)
        {
            Console.WriteLine($"Water surface: position={saria.Projectile.position}, velocity={saria.Projectile.velocity}, held={Get<bool>(saria, "_waterSurfaceHeld")}, gravity={Get<bool>(saria, "_linkCableGravity")}");
            Check(Get<bool>(saria, "_waterSurfaceHeld") && Math.Abs(saria.Projectile.position.Y - y) < 0.04f,
                "surface catches exactly at shoulder depth with a dry head");
            Check((bool)Call(saria, "IsSubmergedToShoulders")
                && !Collision.WetCollision(saria.Projectile.position, saria.Projectile.width / 2, saria.Projectile.height / 2),
                "surface enables swimming depth without triggering the fire form's head immersion check");
            Check(saria.Projectile.velocity.Y == 0 && !Get<bool>(saria, "_linkCableGravity")
                && Get<int>(saria, "_linkCableJumpsUsed") == 0, "surface rests, clears falling and restores all three jumps");
        }
        Pool();
        FairyPlayer controls = NewOwner();
        Saria falling = Actor(540);
        Step(falling, controls);
        Set(falling, "_linkCableGravity", true);
        Set(falling, "_linkCableJumpsUsed", 3);
        falling.Projectile.velocity.Y = 10;
        for (int i = 0; i < 80; i++) Step(falling, controls);
        Surface(falling, 608.25f);
        Step(falling, controls, jump: true);
        Check(falling.Projectile.velocity.Y < 0 && Get<bool>(falling, "_linkCableGravity")
            && !Get<bool>(falling, "_waterSurfaceHeld"), "fresh Space jumps away from the surface");
        for (int i = 0; i < 180; i++) Step(falling, controls);
        Surface(falling, 608.25f);
        Step(falling, controls, down: true);
        Check(Get<bool>(falling, "_linkCableGravity") && falling.Projectile.velocity.Y > 0,
            "Down releases a gravity-driven catch back into falling instead of hovering");
        Step(falling, controls);
        Console.WriteLine("Released Down after surface: " + $"position={falling.Projectile.position}, velocity={falling.Projectile.velocity}");
        Check(Get<bool>(falling, "_linkCableGravity") && falling.Projectile.velocity.Y > 0,
            "gravity continues after releasing Down beneath the caught surface");

        controls = NewOwner(); Saria diving = Actor(570);
        for (int i = 0; i < 60; i++) Step(diving, controls, down: true);
        Console.WriteLine($"Held Down entry: position={diving.Projectile.position}, velocity={diving.Projectile.velocity}, held={Get<bool>(diving, "_waterSurfaceHeld")}");
        Check(diving.Projectile.position.Y > 618 && !Get<bool>(diving, "_waterSurfaceHeld"),
            "holding Down from above passes straight into water without a surface catch");
        Set(diving, "_linkCableJumpsUsed", 3);
        Step(diving, controls);
        Check(Get<int>(diving, "_linkCableJumpsUsed") == 0, "mostly submerged manual movement replenishes exhausted jumps");
        controls = NewOwner(); Saria rising = Actor(645);
        for (int i = 0; i < 80 && !Get<bool>(rising, "_waterSurfaceHeld"); i++) Step(rising, controls, up: true);
        Surface(rising, 608.25f);
        for (int i = 0; i < 59; i++) Step(rising, controls, up: true);
        Surface(rising, 608.25f);
        Step(rising, controls, up: true);
        Check(!Get<bool>(rising, "_waterSurfaceHeld") && rising.Projectile.velocity.Y < 0,
            "Up catches on ascent and one full second of continued holding releases the surface");
        controls = NewOwner(); rising = Actor(645);
        for (int i = 0; i < 80 && !Get<bool>(rising, "_waterSurfaceHeld"); i++) Step(rising, controls, up: true);
        Step(rising, controls);
        Step(rising, controls, up: true);
        Check(!Get<bool>(rising, "_waterSurfaceHeld") && rising.Projectile.velocity.Y < 0,
            "release and fresh Up leave the surface immediately");
        foreach (int form in new[] { 0, 1, 2, 3, 4, 5, 6 })
        foreach (bool holdSpace in new[] { false, true })
        {
            controls = NewOwner(); Saria risingJump = Actor(620);
            risingJump.Transform = form;
            Step(risingJump, controls, jump: true);
            for (int i = 0; i < 20 && (risingJump.Projectile.position.Y >= 608 || i < 5); i++)
                Step(risingJump, controls, jump: holdSpace);
            bool leap = Get<bool>(risingJump, "waterDashLaunching");
            Console.WriteLine($"Water jump exit: form={form}, held={holdSpace}, position={risingJump.Projectile.position}, velocity={risingJump.Projectile.velocity}, leap={leap}");
            Check(risingJump.Projectile.position.Y < 608 && !Get<bool>(risingJump, "_waterSurfaceHeld"),
                "Space jumping crosses the surface in every form");
            Check(leap == (form == 1 && holdSpace)
                && (leap ? risingJump.Projectile.velocity.Y == -18f : risingJump.Projectile.velocity.Y > -10f),
                "only water form exiting while still holding Space gains the extra leap");
        }
        foreach (bool hold in new[] { false, true })
        {
            controls = NewOwner(); Saria jumpAtEdge = Actor(608.25f); jumpAtEdge.Transform = 1;
            Step(jumpAtEdge, controls);
            Step(jumpAtEdge, controls, jump: true);
            Check(!Get<bool>(jumpAtEdge, "waterDashLaunching"), "one update of Space at the exact surface is an ordinary jump");
            for (int i = 0; i < 5; i++) Step(jumpAtEdge, controls, jump: hold);
            Check(Get<bool>(jumpAtEdge, "waterDashLaunching") == hold,
                "only a continued Space hold adds the water-form surface leap");
        }
        controls = NewOwner(); Saria walking = Actor(611);
        walking.Projectile.position.X = 263.95f;
        Set(walking, "_linkCableManual", true);
        Tick(++tick);
        Call(walking, "ApplyControlledMovement", controls.Player, controls, true, Vector2.UnitX, false, false, false, 0f);
        Surface(walking, 608.25f);
        Check((bool)typeof(Saria).GetProperty("HasWaterSurfaceExtinguishGrace", All).GetValue(walking),
            "a shore catch starts the brief Extinguished grace");
        tick += 90; Tick(tick);
        Check(!(bool)typeof(Saria).GetProperty("HasWaterSurfaceExtinguishGrace", All).GetValue(walking),
            "surface grace expires with the settling wobble");
        Step(walking, controls, down: true);
        Check(!Get<bool>(walking, "_waterSurfaceHeld") && walking.Projectile.velocity.Y > 0,
            "Down immediately dives from the caught surface");
        Saria wobble = Actor(608.25f);
        Set(wobble, "_linkCableManual", true);
        wobble.Projectile.wet = false;
        Vector2 resting = wobble.Projectile.position;
        float minBob = 0, maxBob = 0;
        for (int i = 0; i < 180; i++)
        {
            Tick(++tick);
            Call(wobble, "UpdateSwimmingVisuals", false);
            using ((IDisposable)Call(wobble, "BeginSwimmingDraw"))
            {
                minBob = Math.Min(minBob, wobble.Projectile.gfxOffY); maxBob = Math.Max(maxBob, wobble.Projectile.gfxOffY);
                Check(wobble.Projectile.rotation == 0f, "water bobbing does not rotate Saria during drawing");
            }
            Check(wobble.Projectile.position == resting && wobble.Projectile.velocity == Vector2.Zero
                && wobble.Projectile.gfxOffY == 0f && wobble.Projectile.rotation == 0f,
                "surface wobble restores drawing and never moves her probes or wet-check location");
        }
        Check(minBob < -.5f && maxBob > 3f && maxBob < 7.2f,
            "head-clear resting water has a settling wobble followed by the normal swimming bob");

        Pool(amount: 128);
        controls = NewOwner(); Saria partial = Actor(570);
        Step(partial, controls);
        Set(partial, "_linkCableGravity", true);
        for (int i = 0; i < 120; i++) Step(partial, controls);
        Surface(partial, 640 + 16f - 128 * 16f / 255f - 32 + 0.25f);
        Pool();
        for (int x = 18; x < 55; x++) Tile(x, 39);
        controls = NewOwner(); Saria solid = Actor(520);
        for (int i = 0; i < 150; i++) Step(solid, controls, down: true);
        Check(solid.Projectile.position.Y + 76 <= 624.01f && !Get<bool>(solid, "_waterSurfaceHeld"),
            "a solid floor above water stops movement before the proposed surface, without teleporting through it");

        foreach (int liquid in new[] { LiquidID.Honey, LiquidID.Lava })
        {
            Pool(liquid);
            controls = NewOwner(); Saria other = Actor(570);
            for (int i = 0; i < 120; i++) Step(other, controls, down: true);
            Check(other.Projectile.position.Y > 650 && !Get<bool>(other, "_waterSurfaceHeld"),
                "the water surface rule does not create a platform on another liquid");
        }
        Pool();
        controls = NewOwner(); Saria blocked = Actor(570);
        blocked.Sleep = true;
        Vector2 before = blocked.Projectile.position;
        Set(blocked, "_linkCableManual", true);
        Call(blocked, "ApplyControlledMovement", controls.Player, controls, true, Vector2.UnitY, false, false, false, 0f);
        Check(blocked.Projectile.position == before && !Get<bool>(blocked, "_waterSurfaceHeld"),
            "surface handling cannot move Saria through a protected animation");
        blocked.Sleep = false; blocked.CanMove = 1;
        Call(blocked, "ApplyControlledMovement", controls.Player, controls, false, Vector2.UnitY, false, false, false, 0f);
        Check(blocked.Projectile.position == before, "remote peers never integrate water-stop controls");
        Set(blocked, "_linkCableManual", false);
        blocked.Projectile.position.Y = 605;
        blocked.Projectile.velocity.Y = 5;
        Call(blocked, "ApplyControlledMovement", controls.Player, controls, true, Vector2.UnitY, false, false, false, 0f);
        Check(blocked.Projectile.position.Y > 609 && !Get<bool>(blocked, "_waterSurfaceHeld"),
            "the new water stop does not change autonomous following");
        Saria arms = Actor(608.25f); arms.Projectile.wet = true;
        foreach (bool submerged in new[] { true, false })
        {
            if (!submerged) ResetTiles();
            Call(arms, "UpdateSwimmingVisuals", false);
            foreach (SariaIdleAnimator.ArmState state in Enum.GetValues<SariaIdleAnimator.ArmState>())
            {
                arms.IdleAnimator.CurrentArmState = state;
                bool ready = arms.IdleAnimator.IsSneezeReady;
                for (int frame = 0; frame < 4; frame++)
                {
                    int actual = (int)Call(arms.IdleAnimator, "GetIdleArmFrame", arms.Projectile, frame);
                    int expected = (int)typeof(SariaIdleAnimator).GetMethod("GetAbsoluteFrame", All).Invoke(null,
                        new object[] { submerged ? SariaIdleAnimator.ArmState.Down : state, frame });
                    Check(actual == expected && arms.IdleAnimator.CurrentArmState == state
                        && ready == arms.IdleAnimator.IsSneezeReady,
                        "water idle draws lowered arms without changing the idle or sneeze state machine");
                }
            }
        }
        int type = Terraria.ModLoader.ModContent.ProjectileType<Saria>();
        int oldFrames = GameMain.projFrames[type];
        GameMain.projFrames[type] = 99;
        try
        {
            foreach (int liquid in new[] { LiquidID.Water, LiquidID.Honey, LiquidID.Lava })
            foreach (float horizontal in new[] { 0f, .25f, 1f, 5f })
            foreach (bool talking in new[] { false, true })
            {
                Pool(liquid);
                Saria swimmer = Actor(650);
                swimmer.SariaTalking = talking;
                swimmer.Projectile.wet = true;
                swimmer.Projectile.frame = 41;
                swimmer.Projectile.velocity = new Vector2(horizontal, .4f);
                Vector2 velocity = swimmer.Projectile.velocity;
                for (int i = 0; i < 15; i++) AdvanceJumpPeakAnimationFixture(swimmer);
                Check(swimmer.Projectile.frame != 97 && swimmer.Projectile.frame != 98
                    && swimmer.Projectile.velocity == velocity && swimmer.SariaTalking == talking,
                    "slow submerged descent keeps the ordinary locomotion threshold without affecting speed or dialogue");
                swimmer.Projectile.velocity.Y = 5f;
                for (int i = 0; i < 15; i++) AdvanceJumpPeakAnimationFixture(swimmer);
                if (horizontal != .25f)
                    Check(swimmer.Projectile.frame == 97, "ordinary falling threshold still enters falling underwater");
            }
        }
        finally { GameMain.projFrames[type] = oldFrames; ResetTiles(); }
        Console.WriteLine("PASS: manual water surface catches, fresh input, jumping, native collision, idle arms and normal liquid falling.");
    }
}
