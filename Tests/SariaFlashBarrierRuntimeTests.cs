using System;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items;
using SariaMod.Items.zDinner;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void AttachBarrierShotGlobals(Projectile shot, FairyProjectile effects)
    {
        Set(effects, "Index", (ushort)0);
        var source = new SariaMod.Netcode.PsychicPelletSourceGlobal();
        Set(source, "Index", (ushort)1); Register(source);
        var globals = typeof(Projectile).GetField("globalProjectiles", All);
        Type entry = globals.FieldType.GetElementType();
        Array instances = Array.CreateInstance(entry, 2);
        instances.SetValue(Activator.CreateInstance(entry, All, null, new object[] { (ushort)0, effects }, null), 0);
        instances.SetValue(Activator.CreateInstance(entry, All, null, new object[] { (ushort)1, source }, null), 1);
        globals.SetValue(shot, instances);
    }

    private static void CheckFlashBarrierReflection()
    {
        var flash = new FlashBarrier();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(flash,
            new Projectile { type = 600, owner = 0, whoAmI = 20, active = true, width = 260, height = 260 });
        Register(flash);
        var dinner = new ReflectingProjectile();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(dinner,
            new Projectile { type = 601, owner = 0, whoAmI = 21, active = false, width = 48, height = 68 });
        Register(dinner);
        var global = new FairyProjectile();
        foreach (Projectile p in GameMain.projectile) p.active = false;
        foreach (NPC n in GameMain.npc) n.active = false;
        // This harness has no graphics/light engine; exercise barrier AI while
        // suppressing only its rendering-side light submission.
        var addLight = typeof(Lighting).GetMethod("AddLight", All, null,
            new[] { typeof(Vector2), typeof(float), typeof(float), typeof(float) }, null);
        Action<Vector2, float, float, float> ignoreLight = (position, r, g, b) => { };
        HookEndpointManager.Add(addLight, ignoreLight);
        var publish = typeof(SariaMod.Netcode.FlashBarrierReflectionNetworking).GetMethod("Publish", All);
        Action<Projectile, int, int> noTransport = (_, _, _) => { };
        HookEndpointManager.Add(publish, noTransport);
        try
        {
            foreach (bool linked in new[] { false, true })
            foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.MultiplayerClient, NetmodeID.Server })
            foreach (int type in new[] { ProjectileID.PoisonDart, ProjectileID.Boulder,
                184 /* native super dart trap */, ProjectileID.SpikyBallTrap, ProjectileID.SpearTrap, ProjectileID.FlamesTrap })
            {
                GameMain.netMode = mode;
                GameMain.myPlayer = mode == NetmodeID.Server ? 255 : 0;
                var owner = NewOwner();
                owner.LinkCable = linked;
                owner.Player.Center = new Vector2(300, 300);
                var saria = NewSaria();
                saria.Projectile.Center = new Vector2(1600, 1600);
                GameMain.projectile[37] = saria.Projectile;
                flash.Projectile.ai[1] = saria.Projectile.identity;
                GameMain.projectile[20] = flash.Projectile;
                flash.AI();
                Check(flash.Projectile.Center == (linked ? saria.Projectile.Center : owner.Player.Center),
                    "Flash Barrier follows the existing player/Saria context");
                var incoming = new Projectile();
                incoming.SetDefaults(type);
                AttachBarrierShotGlobals(incoming, global);
                Check(incoming.trap && incoming.friendly && incoming.hostile,
                    $"native trap defaults are both friendly and hostile: type={type}");
                incoming.active = true;
                incoming.owner = 255;
                incoming.whoAmI = 30;
                incoming.Center = flash.Projectile.Center;
                incoming.velocity = new Vector2(7f, 2f);
                incoming.damage = 30;
                GameMain.projectile[30] = incoming;
                global.AI(incoming);
                if (mode == NetmodeID.MultiplayerClient)
                {
                    Check(incoming.velocity == new Vector2(7, 2) && incoming.hostile && incoming.owner == 255 && incoming.damage == 30,
                        "clients wait for authoritative reflection rather than racing the server");
                    incoming.active = saria.Projectile.active = false;
                    continue;
                }
                Check(incoming.velocity == new Vector2(-7f, -2f) && incoming.friendly && !incoming.hostile
                    && incoming.owner == 0 && incoming.damage == 60 && incoming.netUpdate,
                    $"trap reflects with native flags: type={type}, link={linked}, mode={mode}, velocity={incoming.velocity}, friendly={incoming.friendly}, hostile={incoming.hostile}, owner={incoming.owner}, damage={incoming.damage}");
                global.AI(incoming);
                Check(incoming.velocity == new Vector2(-7f, -2f) && incoming.damage == 60,
                    "remaining inside the barrier does not repeatedly reverse or double trap damage");
                Check(!(bool)typeof(FlashBarrier).GetMethod("IsThreat", All).Invoke(null, new object[] { incoming }),
                    "a reflected trap no longer triggers barrier effects or Saria's threat/Flash scans");
                incoming.active = false;
                saria.Projectile.active = false;
            }
            GameMain.netMode = NetmodeID.SinglePlayer;
            GameMain.myPlayer = 0;
            NewOwner().LinkCable = false;
            flash.Projectile.Center = new Vector2(300, 300);
            GameMain.projectile[20] = flash.Projectile;
            foreach (var flags in new[] { (false, true, false, false, false, true),
                (true, false, false, false, false, false), (true, true, false, false, false, false),
                (true, true, true, true, false, false), (true, true, true, false, true, false) })
            {
                var incoming = new Projectile { active = true, owner = 255, whoAmI = 30,
                    width = 10, height = 10, velocity = Vector2.UnitX, damage = 10,
                    friendly = flags.Item1, hostile = flags.Item2, trap = flags.Item3,
                    minion = flags.Item4, sentry = flags.Item5 };
                incoming.Center = flash.Projectile.Center;
                AttachBarrierShotGlobals(incoming, global);
                global.AI(incoming);
                Check((incoming.velocity.X < 0) == flags.Item6,
                    "ordinary hostile reflection and friendly/minion/sentry exclusions remain intact");
            }
            var target = new NPC { active = true, whoAmI = 0, life = 100, lifeMax = 100,
                damage = 10, width = 20, height = 20, position = new Vector2(1200, 300) };
            GameMain.npc[0] = target;
            GameMain.player[0].MinionAttackTargetNPC = 0;
            var aimed = new Projectile { active = true, owner = 255, whoAmI = 30,
                width = 10, height = 10, velocity = Vector2.UnitX, damage = 10, friendly = true, hostile = true, trap = true };
            aimed.Center = flash.Projectile.Center;
            AttachBarrierShotGlobals(aimed, global);
            global.AI(aimed);
            Near(Vector2.Distance(aimed.velocity, aimed.DirectionTo(target.Center) * 20f), 0f,
                "Flash Barrier uses its owner's designated target, not the incoming trap's owner sentinel");
            Check(!aimed.tileCollide && aimed.timeLeft == 200, "homing keeps existing collision/lifetime settings");
            GameMain.npc[0].active = false;
            var outside = new Projectile { active = true, owner = 255, whoAmI = 30,
                width = 10, height = 10, velocity = Vector2.UnitX, damage = 10,
                friendly = true, hostile = true, trap = true, position = new Vector2(3000) };
            AttachBarrierShotGlobals(outside, global);
            global.AI(outside);
            Check(outside.velocity == Vector2.UnitX && outside.owner == 255 && outside.damage == 10,
                "traps outside the barrier are untouched");
            flash.Projectile.active = false;
            dinner.Projectile.active = true;
            dinner.Projectile.Center = outside.Center;
            GameMain.projectile[21] = dinner.Projectile;
            global.AI(outside);
            Check(outside.hostile && outside.damage == 10, "the separate dinner shield keeps its prior trap behavior");
            CheckBarrierClosingReflection(global);
        }
        finally
        {
            HookEndpointManager.Remove(addLight, ignoreLight);
            HookEndpointManager.Remove(publish, noTransport);
            foreach (Projectile p in GameMain.projectile) p.active = false;
            foreach (NPC n in GameMain.npc) n.active = false;
            GameMain.netMode = NetmodeID.SinglePlayer;
            GameMain.myPlayer = 0;
        }
        Console.WriteLine("PASS: native trap reflection, repeat prevention, shield context, ordinary shots and homing.");
    }

    private static void CheckBarrierClosingReflection(FairyProjectile global)
    {
        int finishTicks = (int)typeof(SariaMod.Dusts.PsychicShimmerDust).GetField("FinishDuration", All).GetRawConstantValue();
        bool Intersects(FlashBarrier barrier, Vector2 offset) => (bool)Call(barrier, "Intersects", barrier.Projectile,
            new Rectangle((int)(barrier.Projectile.Center.X + offset.X - 4),
                (int)(barrier.Projectile.Center.Y + offset.Y - 4), 8, 8));
        void FireAt(FlashBarrier barrier, Vector2 offset, bool expected)
        {
            var shot = new Projectile { active = true, owner = 255, whoAmI = 30, width = 8, height = 8,
                hostile = true, damage = 10, velocity = -Vector2.UnitX * 7f };
            shot.Center = barrier.Projectile.Center + offset;
            AttachBarrierShotGlobals(shot, global);
            global.AI(shot);
            Check((shot.owner == 0 && shot.friendly && !shot.hostile && shot.damage == 20) == expected,
                $"closing reflection at offset {offset}, mode={GameMain.netMode}, expected={expected}");
            if (expected)
                Check(shot.velocity == Vector2.UnitX * 7f && Get<int>(global, "FlashBarrierTrailTicks") > 0,
                    "closing reflection keeps the normal rebound and psychic trail");
        }
        foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.Server })
        foreach (bool linked in new[] { false, true })
        {
            foreach (Projectile p in GameMain.projectile) p.active = false;
            GameMain.netMode = mode; GameMain.myPlayer = mode == NetmodeID.Server ? 255 : 0;
            var owner = NewOwner(); owner.LinkCable = linked;
            owner.Player.Center = new Vector2(300, 300);
            var saria = NewSaria(); saria.Projectile.Center = new Vector2(1600, 1600);
            GameMain.projectile[0] = saria.Projectile;
            var barrier = new FlashBarrier();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(barrier,
                new Projectile { active = true, type = 600, owner = 0, whoAmI = 20 });
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(barrier.Projectile, barrier);
            barrier.SetDefaults(); barrier.Projectile.ai[1] = saria.Projectile.identity;
            GameMain.projectile[20] = barrier.Projectile;
            Register(barrier); barrier.AI();
            Call(barrier, "OnProjectileReflection", barrier.Projectile.Center + new Vector2(40, 0), -Vector2.UnitX);
            for (int i = 0; i < 250; i++) barrier.AI();
            for (int age = 0; age < finishTicks; age++)
            {
                Check(barrier.Projectile.ai[0] == -1f && barrier.Projectile.width == 260,
                    "closing protection retains the full circle throughout its visual lifetime");
                int cooldown = Get<int>(barrier, "rechargeTicks");
                FireAt(barrier, new Vector2(120, 0), true);
                Check(Get<int>(barrier, "networkPhaseAge") == age && Get<int>(barrier, "rechargeTicks") == cooldown
                    && barrier.Projectile.ai[0] == -1f,
                    "closing hits do not extend the ending or restart recharge");
                Check(!Intersects(barrier, new Vector2(120, 120)), "closing collision retains circular corner exclusion");
                owner.Player.Center += Vector2.UnitX;
                saria.Projectile.Center += Vector2.UnitY;
                barrier.AI();
                Check(barrier.Projectile.Center == (linked ? saria.Projectile.Center : owner.Player.Center),
                    "closing shield continues following its current owner context");
            }
            Check(barrier.Projectile.width == 88 && !Get<bool>(barrier, "IsProtecting"),
                "protection ends exactly when the final visual duration is over");
            FireAt(barrier, Vector2.Zero, false);
            for (int i = 0; i < 30; i++) barrier.AI();
            FireAt(barrier, Vector2.Zero, false);
            barrier.Projectile.active = saria.Projectile.active = false;
        }
        var kill = typeof(Projectile).GetMethod("Kill", All);
        Action<Projectile> retire = projectile => projectile.active = false;
        HookEndpointManager.Add(kill, retire);
        try
        {
            foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.Server })
            {
                GameMain.netMode = mode; GameMain.myPlayer = mode == NetmodeID.Server ? 255 : 0;
                var preview = new FlashBarrier();
                typeof(ModProjectile).GetProperty("Entity", All).SetValue(preview,
                    new Projectile { active = true, type = 600, owner = 0, whoAmI = 20 });
                typeof(Projectile).GetProperty("ModProjectile", All).SetValue(preview.Projectile, preview);
                preview.SetDefaults(); preview.Projectile.ai[0] = 1; preview.Projectile.ai[1] = -1;
                preview.Projectile.Center = new Vector2(800, 800);
                Register(preview); GameMain.projectile[20] = preview.Projectile;
                preview.AI();
                for (int age = 0; age < finishTicks; age++)
                {
                    Check(preview.Projectile.active && Get<bool>(preview, "IsProtecting"),
                        "staff preview remains reflective until its closing burst disappears");
                    FireAt(preview, new Vector2(120, 0), true);
                    preview.AI();
                }
                Check(!preview.Projectile.active, "staff preview retires at the same existing lifetime boundary");
                FireAt(preview, Vector2.Zero, false);
            }
        }
        finally { HookEndpointManager.Remove(kill, retire); }
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        Console.WriteLine("PASS: full-size closing reflections, exact expiry, unchanged recharge, circular collision and both owner contexts on server and single-player.");
    }
}
