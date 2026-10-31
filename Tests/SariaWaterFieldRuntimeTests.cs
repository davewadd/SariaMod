using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckSariaWaterField()
    {
        ResetTiles(); NewOwner();
        int sariaType = ModContent.ProjectileType<Saria>();
        int oldFrameCount = GameMain.projFrames[sariaType];
        GameMain.projFrames[sariaType] = 99;
        foreach (Projectile p in GameMain.projectile) if (p != null) p.active = false;
        foreach (Dust dust in GameMain.dust) dust.active = false;
        var system = new WaterBallLiquidSystem(); system.Load(); system.OnWorldLoad();
        var liquidReads = new WaterBallLiquidReads();
        typeof(WaterBallLiquidReads).GetMethod("InstallAssembly", All).Invoke(null, new object[] { typeof(Saria).Assembly });
        Projectile Attach(ModProjectile mod, int slot, int identity)
        {
            var p = new Projectile { active = true, whoAmI = slot, identity = identity, owner = 0,
                Center = new Vector2(424, 500), scale = 1f };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, p);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, mod);
            GameMain.projectile[slot] = p; return p;
        }
        Projectile core = Attach(new WaterSummon(), 90, 901);
        Projectile field = Attach(new WaterSummonField(), 91, 902);
        field.ai[0] = core.identity;
        Call(field.ModProjectile, "SynchronizeWithCore", core);
        field.Center = new Vector2(424, 500); field.scale = 200f / 28f;
        var bubbles = new List<Dust>(); int rings = 0;
        Func<Vector2, int, Vector2?, int, Color, float, Dust> dustHook = (p, type, v, alpha, color, scale) =>
        {
            var dust = new Dust { active = true, position = p, type = type, velocity = v ?? Vector2.Zero, scale = scale };
            bubbles.Add(dust); return dust;
        };
        Action<IEntitySource, Vector2, int, float, int> ringHook = (_, _, _, _, _) => rings++;
        // Leave Terraria's real wet-state update intact; isolate unrelated Saria AI/attacks.
        Action<Projectile> aiHook = _ => { };
        MethodInfo spawnDust = typeof(Dust).GetMethod("NewDustPerfect", All);
        MethodInfo spawnRing = typeof(PsychicJumpPlatformProjectile).GetMethod("SpawnPair", All);
        MethodInfo projectileAI = typeof(ProjectileLoader).GetMethod("ProjectileAI", All);
        HookEndpointManager.Add(spawnDust, dustHook); HookEndpointManager.Add(spawnRing, ringHook);
        HookEndpointManager.Add(projectileAI, aiHook);
        uint tick = 260000;
        void NativeWet(Saria saria)
        {
            Projectile p = saria.Projectile;
            p.whoAmI = 92; p.timeLeft = 600; p.penetrate = -1; p.wetCount = 10;
            p.tileCollide = false; p.aiStyle = -1; p.ignoreWater = false;
            GameMain.projectile[92] = p;
            Tick(++tick); p.Update(92);
        }
        void Advance(Saria saria) { Tick(++tick); Call(saria, "UpdatePsychicMovementWaves"); }
        bool Shoulders(Saria saria) => (bool)Call(saria, "IsSubmergedToShoulders");
        MethodInfo pointQuery = typeof(WaterBallLiquidSystem).GetMethod("TryGetLiquidAtPoint", All);
        int LiquidAt(Vector2 p)
        {
            object[] args = { p, 0 };
            return (bool)pointQuery.Invoke(null, args) ? (int)args[1] : -1;
        }
        try
        {
            GameMain.dedServ = false;
            foreach (bool observer in new[] { false, true })
            foreach (bool manual in new[] { false, true })
            foreach (bool moving in new[] { false, true })
            {
                GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = observer ? 1 : 0;
                Saria saria = NewSaria(); Set(saria, "_linkCableManual", manual);
                saria.Projectile.velocity = moving ? Vector2.UnitX : Vector2.Zero;
                saria.Projectile.frame = moving ? 40 : 0;
                saria.SariaTalking = true;
                NativeWet(saria);
                Check(saria.Projectile.wet && !saria.Projectile.lavaWet && !saria.Projectile.honeyWet,
                    "Saria's real native projectile update registers field water without forcing a wet flag");
                Check(Shoulders(saria), "field water reaches Saria's shoulders with every world tile still dry");
                bubbles.Clear(); rings = 0;
                int packetSize = Send(saria).Length;
                Vector2 position = saria.Projectile.position, velocity = saria.Projectile.velocity;
                int frame = saria.Projectile.frame;
                float minimum = 0f, maximum = 0f;
                for (int i = 0; i < 180; i++)
                {
                    Advance(saria);
                    Check(Get<bool>(saria, "swimmingVisualActive"), "field enables swimming visuals on owner and observer");
                    using ((IDisposable)Call(saria, "BeginSwimmingDraw"))
                    { minimum = Math.Min(minimum, saria.Projectile.gfxOffY); maximum = Math.Max(maximum, saria.Projectile.gfxOffY); }
                }
                Check(minimum < -.3f && maximum > .3f && Math.Max(-minimum, maximum) <= 2.101f,
                    "field produces the same bounded swimming bob as tile water");
                Check(bubbles.Count >= (moving ? 10 : 4) && rings == 0 && Get<float>(saria, "psychicFeetOpacity") == 0f,
                    "field body bubbles replace psychic hover rings and feet glow");
                Check(bubbles.TrueForAll(d => LiquidAt(d.position) == LiquidID.Water && saria.Projectile.Hitbox.Contains(d.position.ToPoint())),
                    "swimming bubbles originate in the actual water volume around her body");
                Check(saria.Projectile.position == position && saria.Projectile.velocity == velocity && saria.Projectile.frame == frame
                    && saria.Projectile.gfxOffY == 0f && Send(saria).Length == packetSize,
                    "field swimming preserves movement, action frame, draw state and animation packet layout");
                var animator = saria.IdleAnimator;
                animator.CurrentLegState = SariaIdleAnimator.LegState.Casual;
                Check((int)Call(animator, "GetLegDrawFrame", saria.Projectile, 2) == 10,
                    "swimming inside the field uses formal leg artwork");
                if (!observer)
                {
                    saria.Projectile.frame = 0; saria.Projectile.frameCounter = 0; saria.Projectile.velocity.X = 1f;
                    foreach (int expected in new[] { 36, 40, 41, 42, 40 })
                    {
                        for (int i = 0; i < 15; i++) { Tick(++tick); AdvanceWaterWalkingFixture(saria); }
                        Check(saria.Projectile.frame == expected,
                            $"field walking clock: expected={expected}, actual={saria.Projectile.frame}, timer={saria.Projectile.frameCounter}, wet={saria.Projectile.wet}, shoulders={Shoulders(saria)}, velocity={saria.Projectile.velocity}, manual={manual}");
                    }
                }
                Console.WriteLine($"Saria field sample: observer={observer}, manual={manual}, moving={moving}, bubbles={bubbles.Count}, rings={rings}, bob={minimum:F2}..{maximum:F2}, wet={saria.Projectile.wet}.");
            }

            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            Saria threshold = NewSaria();
            field.scale = 100f / 28f;
            field.Center = new Vector2(424, 532.1f); NativeWet(threshold);
            Check(threshold.Projectile.wet && !Shoulders(threshold), "wet feet/body alone do not trigger shoulder-deep swimming at the field's top");
            field.Center = new Vector2(424, 531.9f);
            Check(Shoulders(threshold), "moving the curved water surface just above the shoulders enables swimming");
            threshold.Projectile.Center = new Vector2(504, 439);
            field.Center = new Vector2(424, 492.1f);
            Check(!Shoulders(threshold), "shoulder detection follows the curved side rather than the bounding square");
            field.Center = new Vector2(424, 491.9f);
            Check(Shoulders(threshold), "curved-side shoulder crossing is detected at subpixel precision");
            threshold.Projectile.Center = new Vector2(504, 400);
            Check(!Shoulders(threshold), "empty upper corner of the field bounds stays dry");

            field.scale = 200f / 28f; field.Center = new Vector2(424, 500);
            Saria grounded = NewSaria(); NativeWet(grounded);
            for (int x = 24; x <= 29; x++) Tile(x, 30);
            Advance(grounded);
            Check(!Get<bool>(grounded, "swimmingVisualActive"), "standing on solid terrain in the field keeps the grounded animation");
            ResetTiles();
            Saria exiting = NewSaria(); NativeWet(exiting); Advance(exiting);
            field.scale = 0f; NativeWet(exiting); Advance(exiting);
            Check(!exiting.Projectile.wet && !Shoulders(exiting) && !Get<bool>(exiting, "swimmingVisualActive"),
                "unformed field supplies no swimming or stale wet state");
            field.scale = 200f / 28f; NativeWet(exiting); Advance(exiting);
            core.active = false; NativeWet(exiting);
            for (int i = 0; i < 90; i++) Advance(exiting);
            Check(!exiting.Projectile.wet && !Get<bool>(exiting, "swimmingVisualActive") && Get<float>(exiting, "swimmingVisualBlend") == 0f,
                "removing the core releases native wet state and smoothly finishes swimming visuals");
            core.active = true; NativeWet(exiting); Advance(exiting);
            typeof(WaterBall).GetField("expirationStarted", All).SetValue(field.ModProjectile, true);
            Check(!Shoulders(exiting), "expiring field no longer supplies shoulder water");
            typeof(WaterBall).GetField("expirationStarted", All).SetValue(field.ModProjectile, false);
            Projectile replacement = Attach(new WaterSummon(), 90, 901);
            Check(!Shoulders(exiting), "reusing the core slot and identity cannot revive a stale field");
            replacement.active = false; field.active = false;

            Tile native = GameMain.tile[26, 27]; native.LiquidAmount = 191;
            Check(LiquidAt(new Vector2(424, 436)) == -1, "shared point query retains partial-tile dry space");
            native.LiquidAmount = 192;
            foreach (int type in new[] { LiquidID.Water, LiquidID.Honey, LiquidID.Lava })
            { native.LiquidType = type; Check(LiquidAt(new Vector2(424, 436)) == type, "shared point query preserves native liquid classification at exact surface height"); }
            native.ClearEverything();
            Check(LiquidAt(new Vector2(-1, -1)) == -1, "out-of-world liquid samples are safely dry");
            Console.WriteLine("PASS: Saria field native wet state, shoulder depth, swimming frames, body bubbles, formal feet, bob, owner/observer, grounded behavior and field lifecycle.");
        }
        finally
        {
            HookEndpointManager.Remove(projectileAI, aiHook); HookEndpointManager.Remove(spawnRing, ringHook);
            HookEndpointManager.Remove(spawnDust, dustHook);
            core.active = field.active = false;
            for (int i = 90; i <= 92; i++) GameMain.projectile[i].active = false;
            liquidReads.Unload(); system.Unload(); GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0; GameMain.dedServ = true;
            GameMain.projFrames[sariaType] = oldFrameCount;
            foreach (Dust dust in GameMain.dust) dust.active = false;
            ResetTiles();
        }
    }
}
