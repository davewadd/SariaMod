using ReLogic.Utilities;
using Terraria.Audio;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Items.Strange;
using SariaMod.Items.Topaz;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static class SariaElectricDashRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.Length > 0 ? args[0] : @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run() => SariaElectricDashRuntimeTests.Run();
}

internal static class SariaElectricDashRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private const int BallType = 201, BoltType = 202, ContactType = 203, SariaType = 200, CooldownBuff = 180;
    private const float Speed = 32f, Burst = 44f, Leaving = 5f;
    private static readonly Assembly Mod = typeof(SariaElectricDashPlayer).Assembly;
    private static readonly Vector2 Start = new Vector2(3000f, 3300f);
    private static int checks;
    private static Player player;
    private static SariaElectricDashPlayer dash;
    private static Saria saria;
    private static Projectile body;
    private static bool left, right, up, down, key, usesDoubleTap;

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + message);
        checks++;
    }

    private static T Get<T>(object from, string name) => (T)from.GetType().GetField(name, All).GetValue(from);
    private static void Set(object on, string name, object value) => on.GetType().GetField(name, All).SetValue(on, value);
    private static bool Dashing => (bool)typeof(SariaElectricDashPlayer).GetProperty("IsDashing", All).GetValue(dash);
    private static bool Crashed => (bool)typeof(SariaElectricDashPlayer).GetProperty("IsHeldByCrash", All).GetValue(dash);
    private static SariaElectroBall AnyBall => (SariaElectroBall)GameMain.projectile.FirstOrDefault(p => p.active && p.ModProjectile is SariaElectroBall)?.ModProjectile;
    private static string PhaseOf(SariaElectroBall ball) => typeof(SariaElectroBall).GetProperty("Phase", All).GetValue(ball).ToString();
    // One that comes apart after a dash only shows.
    private static SariaElectroBall Ball => AnyBall is { } ball && PhaseOf(ball) != "None" ? ball : null;
    private static string Phase => Get<object>(dash, "phase").ToString();
    private static int ElectricCharge => (int)typeof(Saria).GetProperty("ElectricCharge", All).GetValue(saria);
    private static bool Recharging => player.HasBuff(CooldownBuff);
    private static readonly Type Planner = Mod.GetType("SariaMod.Items.Topaz.SariaLightningPlanner", true);
    private static readonly Type Lightning = Mod.GetType("SariaMod.Items.Topaz.SariaCrashLightning", true);
    private static bool HasSight(Vector2 from, Vector2 to) => (bool)Planner.GetMethod("HasSight", All).Invoke(null, new object[] { from, to });
    private static Vector2[] PointsOf(object arc) => Get<Vector2[]>(arc, "Points");
    private static Projectile[] ContactBolts => GameMain.projectile.Where(p => p.active && p.ModProjectile is SariaContactBolt).ToArray();
    private static Projectile[] Bolts => GameMain.projectile.Where(p => p.active && p.ModProjectile is SariaDashBolt).ToArray();

    private static void Register<T>(T content) => typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
        .MakeGenericType(typeof(T)).GetProperty("Instance", All).SetValue(null, content);

    private static void Block(int left, int top, int right, int bottom, ushort type = TileID.Stone, SlopeType slope = SlopeType.Solid)
    {
        for (int x = left; x <= right; x++)
        for (int y = top; y <= bottom; y++) { Tile tile = GameMain.tile[x, y]; tile.HasTile = true; tile.TileType = type; tile.Slope = slope; }
    }

    private static void Clear(int x, int y) { Tile tile = GameMain.tile[x, y]; tile.HasTile = false; }

    private static NPC Enemy(int slot, Vector2 center, int size = 30, float resist = 1f)
    {
        var npc = new NPC { whoAmI = slot, active = true, life = 5000, lifeMax = 5000, damage = 10, width = size, height = size, type = NPCID.Zombie, knockBackResist = resist };
        npc.Center = center;
        return GameMain.npc[slot] = npc;
    }

    // A fresh world, player and Saria, floating in the open.
    private static void Reset()
    {
        GameMain.maxTilesX = 640; GameMain.maxTilesY = 420;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)640, (ushort)420 }, null);
        for (int i = 0; i <= GameMain.maxNPCs; i++) GameMain.npc[i] = new NPC { whoAmI = i };
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile { whoAmI = i };
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        left = right = up = down = key = false;

        player = new Player { whoAmI = 0, active = true };
        var fairy = new FairyPlayer();
        dash = new SariaElectricDashPlayer();
        foreach (ModPlayer part in new ModPlayer[] { fairy, dash }) typeof(ModPlayer).GetProperty("Entity", All).SetValue(part, player);
        typeof(ModPlayer).GetProperty("Index", All).SetValue(dash, (ushort)1);
        typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { fairy, dash });
        Register(fairy); Register(dash);
        player.Center = Start;
        player.maxMinions = 20;
        player.grappling[0] = -1;
        GameMain.player[0] = player;

        saria = new Saria { Transform = 3 };
        body = new Projectile { owner = 0, active = true, width = 48, height = 78, type = SariaType, spriteDirection = 1, identity = 0, whoAmI = 0 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, body);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(body, saria);
        body.Center = Start + new Vector2(-150f, -40f);
        GameMain.projectile[0] = body;
    }

    private static readonly Dictionary<int, int> damageDone = new Dictionary<int, int>();
    private static readonly Dictionary<int, int> timesHit = new Dictionary<int, int>();
    private static readonly Dictionary<(int type, int npc), uint> sharedImmunity = new Dictionary<(int, int), uint>();

    // One tick in the game's order: keys, falling, the dash, collision, then the projectiles.
    private static void Tick(int ticks = 1)
    {
        for (int i = 0; i < ticks; i++)
        {
            typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, (uint)GameMain.GameUpdateCount + 1u);
            typeof(SariaElectricDashPlayer).GetMethod("Steer", All).Invoke(dash, new object[] { left, right, up, down, key, usesDoubleTap });
            key = false;
            if (player.immuneTime > 0 && --player.immuneTime == 0) player.immune = false;
            for (int buff = 0; buff < player.buffTime.Length; buff++)
                if (player.buffTime[buff] > 0 && --player.buffTime[buff] == 0) player.buffType[buff] = 0;
            player.GoingDownWithGrapple = false;
            dash.PostUpdateMiscEffects();
            player.velocity.Y = Math.Min(10f, player.velocity.Y + 0.4f);
            dash.PreUpdateMovement();
            bool through = player.GoingDownWithGrapple;
            player.DryCollision(down || through, through);
            player.SlopingCollision(down || through, through);
            dash.PostUpdate();
            foreach (Projectile projectile in GameMain.projectile.Where(p => p.active && p.ModProjectile is SariaElectroBall or SariaDashBolt or SariaContactBolt).ToArray())
            {
                projectile.ModProjectile.AI();
                Damage(projectile);
                if (projectile.active && --projectile.timeLeft <= 0) projectile.active = false;
            }
            typeof(Saria).GetMethod("HoldInElectricBall", All).Invoke(saria, null);
            if (saria.CantAttackTimer > 0) saria.CantAttackTimer--;
            foreach (NPC npc in GameMain.npc.Where(n => n.active)) npc.position += npc.velocity;
        }
    }

    private static void Damage(Projectile projectile)
    {
        ModProjectile content = projectile.ModProjectile;
        if (!projectile.active || content.CanDamage() == false) return;
        foreach (NPC npc in GameMain.npc.Where(n => n.active).ToArray())
        {
            var shared = (projectile.type, npc.whoAmI);
            if (projectile.usesIDStaticNPCImmunity && sharedImmunity.GetValueOrDefault(shared) > GameMain.GameUpdateCount) continue;
            if (projectile.localNPCImmunity[npc.whoAmI] != 0 || content.CanHitNPC(npc) == false || content.Colliding(projectile.Hitbox, npc.Hitbox) != true) continue;
            int damage = projectile.damage, side = 1; float push = projectile.knockBack; bool crit = false;
            content.ModifyHitNPC(npc, ref damage, ref push, ref crit, ref side);
            if (projectile.usesIDStaticNPCImmunity) sharedImmunity[shared] = GameMain.GameUpdateCount + (uint)projectile.idStaticNPCHitCooldown;
            else projectile.localNPCImmunity[npc.whoAmI] = -1;
            damageDone[npc.whoAmI] = damageDone.GetValueOrDefault(npc.whoAmI) + damage;
            timesHit[npc.whoAmI] = timesHit.GetValueOrDefault(npc.whoAmI) + 1;
            content.OnHitNPC(npc, damage, push, crit);
        }
    }

    // How far the player got in one tick.
    private static Vector2 Step() { Vector2 before = player.position; Tick(); return player.position - before; }

    private static void ClearHits() { damageDone.Clear(); timesHit.Clear(); sharedImmunity.Clear(); }

    // Until the dash is over and has recharged.
    private static void Recharge() { Hold(""); int waited = 0; while ((Phase != "None" || Recharging) && waited++ < 400) Tick(); }

    private static void Begin(string direction)
    {
        Hold(direction);
        key = true;
    }

    private static void Hold(string keys) { left = keys.Contains('L'); right = keys.Contains('R'); up = keys.Contains('U'); down = keys.Contains('D'); }

    private static void CheckInput()
    {
        Type type = Mod.GetType("SariaMod.SariaElectricDashInput", true);
        object input = Activator.CreateInstance(type, true);
        string Newest(string keys)
        {
            type.GetMethod("Update", All).Invoke(input, new object[] { keys.Contains('L'), keys.Contains('R'), keys.Contains('U'), keys.Contains('D') });
            return type.GetProperty("Newest", All).GetValue(input).ToString();
        }
        string Tapped() => type.GetProperty("DoubleTapped", All).GetValue(input).ToString();
        Check(Newest("") == "None" && Newest("L") == "Left" && Newest("LU") == "Up", "the last pressed direction wins while the first is still held");
        Check(Newest("L") == "Left", "letting go of it returns to the one still held");
        Check(Newest("LD") == "Down" && Newest("LDR") == "Right" && Newest("LD") == "Down" && Newest("D") == "Down", "with three keys it goes back one by one");
        Newest(""); for (int i = 0; i < 20; i++) Newest("");
        Newest("R"); Newest(""); Newest("R");
        Check(Tapped() == "Right", "two taps are a double tap");
        Newest(""); Newest("R");
        Check(Tapped() == "None", "a third tap is not another one");
        for (int i = 0; i < 20; i++) Newest("");
        Newest("U"); Newest(""); Newest("R"); 
        Check(Tapped() == "None", "two different directions are not");
        for (int i = 0; i < 20; i++) Newest("");
        Newest("L"); for (int i = 0; i < 20; i++) Newest(""); Newest("L");
        Check(Tapped() == "None", "nor two slow taps");
    }

    private static void CheckDirections()
    {
        foreach ((string keys, Vector2 heading) in new[] { ("L", -Vector2.UnitX), ("R", Vector2.UnitX), ("U", -Vector2.UnitY), ("D", Vector2.UnitY) })
        {
            Reset();
            Hold(keys);
            Tick(5);
            Check(!Dashing, "holding a direction alone starts nothing");
            Vector2 from = player.Center;
            key = true;
            Tick();
            Check(Dashing && Ball != null, "with the key it starts");
            Check(Vector2.Dot(player.Center - from, heading) > Burst - 1f, "at full speed in the first tick");
            for (int i = 2; i <= 10; i++) Check(player.immune && Vector2.Dot(Step(), heading) > Burst - 1f, $"much faster than later while the player is immune, tick {i}");
            float before = Burst + 0.1f;
            for (int i = 0; i < 8; i++) { float now = Vector2.Dot(Step(), heading); Check(now <= before + 0.05f && now > Speed - 0.6f, "then it slows down smoothly"); before = now; }
            Check(!player.immune, "without the immunity");
            for (int i = 0; i < 30; i++) Check(Math.Abs(Vector2.Dot(Step(), heading) - Speed) < 0.6f, "and keeps its speed while held");
            Vector2 moved = player.Center - from;
            Check(Math.Abs(moved.X * heading.Y) + Math.Abs(moved.Y * heading.X) < 6f, $"in a straight line: {moved}");
            Hold("");
            Vector2 letGo = player.Center;
            before = Speed;
            int glide = 0;
            while (Dashing && glide++ < 60) { float now = Vector2.Dot(Step(), heading); Check(now <= before + 0.05f && now > Leaving - 0.6f, "letting go slows it down"); before = now; }
            Check(glide is > 5 and < 15 && Vector2.Dot(player.Center - letGo, heading) is > 100f and < 170f, $"it takes a moment to stop: {glide} ticks, {Vector2.Distance(player.Center, letGo):F0} pixels");
            Check(Ball == null && player.velocity.Length() < Leaving + 0.5f, "then it is over and only a little speed is left");
        }

        // The ball comes apart where the dash ended, without hurting anybody, and is gone soon.
        Reset();
        Begin("R"); Tick(20); Hold("");
        while (Dashing) Tick();
        SariaElectroBall apart = AnyBall;
        Vector2 stays = apart.Projectile.Center;
        NPC near = Enemy(1, stays);
        ClearHits(); Hold("U"); player.position.Y -= 200f; Tick(5);
        Check(PhaseOf(apart) == "None" && apart.CanDamage() == false && timesHit.Count == 0, "it hurts nobody any more");
        Check(apart.Projectile.active && apart.Projectile.Center == stays, "and stays behind while the player goes on");
        Check(!(bool)typeof(Saria).GetProperty("IsInElectricBall", All).GetValue(saria), "without Saria");
        Tick(50);
        Check(AnyBall == null, "then it is gone");

        // A tap.
        Reset();
        Vector2 tapped = player.Center;
        Begin("R"); Tick(); Hold("");
        while (Dashing) Tick();
        Check(player.Center.X - tapped.X is > 180f and < 300f, $"even a short tap dashes a bit: {player.Center.X - tapped.X:F0} pixels");

        Reset();
        Begin("L"); Tick(20);
        Hold("LU");
        Vector2 turned = Step();
        Check(turned.Y < -Speed + 0.6f && Math.Abs(turned.X) < 0.01f, "pressing up turns at once, never at an angle, while left is still held");
        Hold("L"); turned = Step();
        Check(Dashing && turned.X < -Speed + 0.6f, "letting go of up goes left again");
        Hold("LR");
        float last = -Speed;
        while (Dashing) { float now = Step().X; Check(now < 0f && now >= last - 0.6f, "tapping right cancels it, but it glides on to the left and never turns around"); last = now; }
        Hold("L"); key = true; Tick();
        Check(!Dashing && Ball == null, "it has to recharge after that too");

        Reset();
        Begin("L"); Tick(20); Hold(""); Tick(2); Hold("U");
        Vector2 onward = Step();
        Check(Phase == "Gliding" && onward.X < 0f && Math.Abs(onward.Y) < 0.1f, "while it stops it cannot be steered any more");

        Reset();
        Begin("L"); Tick(20); Hold("LU"); Tick(3); Hold("LUR");
        Check(Step().X > Speed - 0.6f && Dashing, "up is not the opposite of right");
        Hold("L"); Tick();
        Check(Phase == "Gliding", "but it never turns around when only the opposite key is left");

        // The cooldown.
        Reset();
        Begin("R"); Tick(150);
        Check(Dashing && !Recharging, "one long dash is fine");
        Hold("");
        while (Dashing) Tick();
        int waited = 0;
        while (waited < 300) { Hold("R"); key = true; Tick(); if (Dashing) break; waited++; body.Center = player.Center; }
        Check(waited is >= 118 and <= 121, $"the next one has to wait for two seconds: {waited} ticks");

        Reset();
        key = true; Tick();
        Check(!Dashing, "the key alone, without a direction, does nothing");
    }

    // Chosen in the controls, two taps start it in place of a button. From then on only holding counts.
    private static void CheckDoubleTap()
    {
        void Tap(string keys, int ticks) { Hold(keys); Tick(ticks); }
        try
        {
            foreach ((string keys, Vector2 heading) in new[] { ("L", -Vector2.UnitX), ("R", Vector2.UnitX), ("U", -Vector2.UnitY), ("D", Vector2.UnitY) })
            {
                usesDoubleTap = false;
                Reset(); Tap(keys, 3); Tap("", 3); Tap(keys, 3);
                Check(!Dashing, $"only if it is chosen: {keys}");

                usesDoubleTap = true;
                Reset(); Tap(keys, 3); Tap("", 3);
                Check(!Dashing, $"one tap is not enough: {keys}");
                Tap(keys, 1);
                Check(Dashing, $"the second one starts it: {keys}");
                Tick(40);
                Check(Phase == "Dashing" && Math.Abs(Vector2.Dot(Step(), heading) - Speed) < 0.6f, $"holding it keeps it going: {keys}");
                string other = heading.X != 0f ? "U" : "R";
                Tap(keys + other, 1);
                Check(Phase == "Dashing" && Math.Abs(Vector2.Dot(Step(), heading)) < 0.6f, $"one press turns it: {keys}");
                Tap("", 1);
                Check(Phase == "Gliding", $"letting go ends it: {keys}");
            }
        }
        finally { usesDoubleTap = false; }
    }

    // The game itself says how a grappled player looks.
    private static void CheckPose()
    {
        int row = (int)(Start.Y / 16f);
        foreach (float gravity in new[] { 1f, -1f })
        foreach ((string keys, Vector2 heading) in new[] { ("L", -Vector2.UnitX), ("R", Vector2.UnitX), ("U", -Vector2.UnitY), ("D", Vector2.UnitY) })
        {
            Reset();
            player.gravDir = gravity;
            GameMain.projectile[5].Center = player.Center + heading * 200f;
            player.grappling[0] = 5; player.grapCount = 1;
            player.PlayerFrame();
            (int legs, int arm) grappled = (player.legFrame.Y / player.legFrame.Height, player.bodyFrame.Y / player.bodyFrame.Height);
            player.grappling[0] = -1; player.grapCount = 0;

            Reset();
            player.gravDir = gravity;
            Begin(keys); Tick(3);
            foreach (float fall in new[] { 0f, 0.00005f })
            {
                player.legFrame.Y = player.bodyFrame.Y = 0;
                player.compositeFrontArm.enabled = false;
                player.direction = heading.X != 0f ? -Math.Sign(heading.X) : player.direction;
                player.velocity = new Vector2(heading.X * 14f, heading.Y != 0f ? heading.Y * 14f : fall);
                player.PlayerFrame();
                dash.PostUpdate();
                (int legs, int arm) shown = (player.legFrame.Y / player.legFrame.Height, player.bodyFrame.Y / player.bodyFrame.Height);
                Check(shown == grappled, $"the dash looks like a grapple: {keys} {gravity} {fall}, {shown} instead of {grappled}");
                // Without a turn the arm hangs down, or up when gravity is reversed.
                Vector2 points = (player.compositeFrontArm.rotation + MathHelper.PiOver2 * gravity).ToRotationVector2();
                Check(player.compositeFrontArm.enabled && Vector2.Distance(points, heading) < 0.001f, $"with the arm straight along it: {keys} {gravity} {points}");
                Check(heading.X == 0f || player.direction == Math.Sign(heading.X), "and the player faces that way");
            }
        }

        Reset();
        Begin("R"); Tick(20); Hold("RU"); Tick();
        Check(Vector2.Distance((player.compositeFrontArm.rotation + MathHelper.PiOver2).ToRotationVector2(), -Vector2.UnitY) < 0.001f, "a turn moves the arm at once");
        Hold(""); Tick();
        Check(Phase == "Gliding" && player.compositeFrontArm.enabled, "it stays while the dash glides on");
        player.itemAnimation = 10; player.bodyFrame.Y = 0; player.compositeFrontArm.enabled = false; Tick();
        Check(player.bodyFrame.Y == 0 && !player.compositeFrontArm.enabled, "but an item in use keeps its own");

        Reset();
        Block((int)(Start.X / 16f) + 30, row - 20, (int)(Start.X / 16f) + 34, row + 20);
        Begin("R");
        while (!Crashed) Tick();
        player.bodyFrame.Y = 0; player.compositeFrontArm.enabled = false; Tick(3);
        Check(Crashed && player.bodyFrame.Y == 0 && !player.compositeFrontArm.enabled, "a crash lets go of it");
        Tick(100);
        Check(Phase == "None" && !player.compositeFrontArm.enabled, "and so does the end");
    }

    // The crackle lasts exactly as long as the ball travels.
    private static void CheckTravelSound()
    {
        var started = new List<(string path, Func<bool> lasts)>();
        MethodInfo play = typeof(FadingSoundPlayer).GetMethod("PlayManaged", new[] { typeof(string), typeof(Func<bool>), typeof(bool) });
        Action<FadingSoundPlayer, string, Func<bool>, bool> record = (_, path, lasts, _) => started.Add((path, lasts));
        MethodInfo light = typeof(Lighting).GetMethod("AddLight", new[] { typeof(Vector2), typeof(Vector3) });
        Action<Vector2, Vector3> dark = (_, _) => { };
        MethodInfo dust = typeof(Dust).GetMethod("NewDustPerfect", All);
        Func<Vector2, int, Vector2?, int, Color, float, Dust> noDust = (_, _, _, _, _, _) => new Dust();
        void Look() => typeof(SariaElectroBall).GetMethod("UpdateLook", All).Invoke(Ball, null);
        HookEndpointManager.Add(play, record); HookEndpointManager.Add(light, dark); HookEndpointManager.Add(dust, noDust);
        try
        {
            Reset();
            Begin("R"); Tick(); Look();
            Check(started.Count == 1 && started[0].path == "SariaMod/Sounds/ElectricDashLoop", "it starts with the dash");
            Check(File.Exists(Path.Combine("Sounds", "ElectricDashLoop.wav")), "and the sound is there");
            Tick(60); Check(started[0].lasts(), "goes on while the dash is held");
            Hold(""); Tick(); Check(Phase == "Gliding" && started[0].lasts(), "and while it glides");
            while (Dashing) Tick();
            Tick(); Check(!started[0].lasts(), "and ends with it");

            Reset(); started.Clear();
            Block((int)(Start.X / 16f) + 30, (int)(Start.Y / 16f) - 20, (int)(Start.X / 16f) + 34, (int)(Start.Y / 16f) + 20);
            Begin("R"); Tick(); Look();
            while (!Crashed) Tick();
            Check(!started[0].lasts(), "a crash ends it too");
        }
        finally { HookEndpointManager.Remove(play, record); HookEndpointManager.Remove(light, dark); HookEndpointManager.Remove(dust, noDust); }
    }

    private static void CheckTerrain()
    {
        int column = (int)(Start.X / 16f), row = (int)(Start.Y / 16f);
        foreach ((string keys, int x1, int y1, int x2, int y2) in new[]
            { ("R", 30, -20, 34, 20), ("L", -34, -20, -30, 20), ("U", -20, -34, 20, -30), ("D", -20, 30, 20, 34) })
        {
            Reset();
            Block(column + x1, row + y1, column + x2, row + y2);
            Begin(keys);
            int ticks = 0;
            while (!Crashed && ticks++ < 80) Tick();
            Check(Crashed && !Dashing, "running into tiles ends the dash in a crash");
            Rectangle near = player.Hitbox; near.Inflate(3, 3);
            Check(Collision.SolidCollision(near.TopLeft(), near.Width, near.Height) && !Collision.SolidCollision(player.position, player.width, player.height), "right at the tiles, not inside or before them");
            Vector2 held = player.position;
            Hold(keys == "R" ? "L" : "R");
            key = true;
            int stuck = 0;
            while (Crashed && stuck++ < 200) { Tick(); Check(Vector2.Distance(player.position, held) < 2f, "the player hangs there"); }
            Check(stuck is >= 89 and <= 91, $"for a second and a half: {stuck} ticks");
            Check(!Dashing && Ball == null && Recharging, "then the player is free again, but has to wait for the next dash");
            Recharge(); body.Center = player.Center; Hold(keys == "R" ? "L" : "R"); key = true; Tick();
            Check(Dashing, "and can dash again");
        }

        // The surface: bumps of one block, up and down.
        Reset();
        Block(0, row + 4, 639, row + 30);
        for (int x = column + 6; x < column + 200; x += 9) Block(x, row + 3, x + 3, row + 3);
        player.Bottom = new Vector2(Start.X, (row + 4) * 16f);
        Begin("R"); Tick(150);
        Check(Dashing && player.Center.X > Start.X + 4500f, "one block bumps do not stop it, neither at the start nor later");
        for (int away = 6; away < 40; away += 3)
        for (int offset = 0; offset < 16; offset++)
        {
            Reset();
            Block(column + away, row, 639, row + 30);
            player.Bottom = new Vector2(Start.X, row * 16f + offset + 0.4f);
            Begin("R"); Tick(60);
            Check(Dashing && Math.Abs(player.Bottom.Y - row * 16f) < 0.01f, $"flying at a ledge {offset}.4 below its edge climbs it, {away} blocks away");
        }
        for (int away = 2; away < 60; away++)
        {
            Reset();
            Block(column + away, row - 20, column + away, row + 20);
            Begin("R"); Tick();
            for (int i = 0; i < 90 && Dashing; i++) Tick();
            Check(Crashed && player.Right.X <= (column + away) * 16f + 0.01f, $"a wall one block thick stops it at any speed, {away} blocks away");
        }
        for (int away = 12; away < 24; away++)
        {
            Reset();
            Block(column + away, row - 20, column + away, row + 20);
            Begin("R"); Tick(2); Hold("");
            for (int i = 0; i < 90 && Dashing; i++) Tick();
            Check(Crashed == (player.Right.X > (column + away) * 16f - 1f), "gliding into a wall is a crash as well");
        }
        Reset();
        Block(0, row + 4, 639, row + 30);
        player.Bottom = new Vector2(Start.X, (row + 4) * 16f);
        Begin("R"); Tick(60);
        Block((int)(player.Center.X / 16f) + 12, row + 1, (int)(player.Center.X / 16f) + 12, row + 3);
        for (int i = 0; i < 40 && Dashing; i++) Tick();
        Check(Crashed, "a wall does");

        Reset();
        Block(0, row + 30, 639, row + 40);
        for (int i = 0; i < 12; i++) { Block(column + 10 + i, row + 2 - i, column + 10 + i, row + 29); Block(column + 10 + i, row + 1 - i, column + 10 + i, row + 1 - i, TileID.Stone, SlopeType.SlopeDownRight); }
        player.Bottom = new Vector2(Start.X, (row + 2) * 16f);
        Begin("R"); Tick(12);
        Check(Dashing && player.Bottom.Y < (row - 2) * 16f, "a slope does not stop it either");

        // Uneven tiles right next to the player: whatever the game does with slopes and half blocks, a dash never just hangs there.
        var random = new Terraria.Utilities.UnifiedRandom(11);
        for (int layout = 0; layout < 3000; layout++)
        {
            Reset();
            bool isUp = layout % 2 == 0;
            string tiles = "";
            for (int x = -2; x <= 2; x++)
            for (int y = 2; y <= 4; y++)
            {
                if (random.Next(3) == 0) continue;
                int shape = random.Next(6);
                int ty = isUp ? row - y : row + y;
                Block(column + x, ty, column + x, ty, TileID.Stone, shape < 5 ? (SlopeType)shape : SlopeType.Solid);
                if (shape == 5) { Tile half = GameMain.tile[column + x, ty]; half.IsHalfBlock = true; }
                tiles += $" {x}:{y}:{shape}";
            }
            player.position.X += random.Next(-12, 13);
            player.position.Y += random.Next(-10, 11);
            if (Collision.SolidCollision(player.position, player.width, player.height)) continue;
            Begin(isUp ? "U" : "D"); Tick();
            int still = 0;
            for (int i = 0; i < 40 && Dashing; i++) still = Step().Length() < 0.5f ? still + 1 : 0;
            Check(!Dashing || still < 3, $"a dash {(isUp ? "up" : "down")} never hangs at uneven tiles: layout {layout},{tiles}");
        }

        foreach (string keys in new[] { "U", "D" })
        {
            Reset();
            for (int y = -40; y <= 40; y += 5) if (y != 0) Block(column - 10, row + y, column + 10, row + y, TileID.Platforms);
            Begin(keys); Tick(50);
            Check(Dashing && Math.Abs(player.Center.Y - Start.Y) > 400f, "platforms let it through both ways");
        }

        Reset();
        Begin("R"); Tick(20);
        Check(player.velocity.Y != 0f, "in the air it never looks like standing, which would refresh wings");
        Check(player.fallStart == (int)(player.position.Y / 16f), "and no fall damage adds up");
    }

    private static void CheckImmunityAndKnockback()
    {
        int row = (int)(Start.Y / 16f), column = (int)(Start.X / 16f);
        Reset();
        Begin("R"); Tick();
        Check(player.immune, "immune when it starts");
        int immune = 1;
        while (player.immune && immune < 100) { Tick(); immune++; }
        Check(immune is >= 9 and <= 12 && Dashing, $"only for the start-up: {immune} ticks");
        Recharge();
        body.Center = player.Center;
        Begin("L"); Tick();
        Check(Dashing && player.immune, "and so is the next one");

        foreach (bool recharged in new[] { true, false })
        {
            Reset();
            Block(column + (recharged ? 300 : 40), row - 20, column + 304, row + 20);
            Begin("R");
            for (int i = 0; i < 250 && !Crashed; i++) Tick();
            Check(Crashed && player.immune == recharged, recharged ? "a crash is immune" : "a crash soon after the start is not");
            if (!recharged) continue;
            Tick(4);
            Check(Crashed && !player.immune, "for a couple of frames only");
        }

        bool dodge = false, crit = false, custom = false, sound = true, gore = true; int amount = 10, side = -1, counter = -1; PlayerDeathReason reason = null;
        void Hurt(Vector2 knockback)
        {
            dash.PreHurt(dodge, false, ref amount, ref side, ref crit, ref custom, ref sound, ref gore, ref reason, ref counter);
            player.velocity = knockback;
            dash.PostHurt(false, false, 10, side, false, -1);
        }
        foreach (int direction in new[] { -1, 1 })
        {
            Reset();
            Begin("R"); Tick(15);
            Hurt(new Vector2(4.5f * direction, -3.5f));
            Check(Step().X > Speed - 0.6f && Dashing, "a normal hit does not even slow it down");
            Hurt(new Vector2(10.5f * direction, -7.5f));
            Check(!Dashing && player.velocity == new Vector2(10.5f * direction, -7.5f), "the game's strong knockback ends it and throws the player");
            Check(Recharging, "after which it has to recharge too");
        }
        Reset();
        Begin("R"); Tick(15);
        player.velocity += new Vector2(-3f, 4f); Tick();
        Check(Dashing, "a weak push from anything else is ignored");
        player.velocity = new Vector2(-12f, -3f); Tick();
        Check(!Dashing && player.velocity.X < -11f, "a strong one is not");
    }

    private static void CheckSaria()
    {
        Reset();
        body.ai[0] = 2f; body.frame = 47;
        Begin("R"); Tick();
        Check(body.ai[0] == 0f, "she drops the attack she had started");
        Tick(9);
        for (int i = 0; i < 20; i++) { Tick(); Check(Vector2.Distance(body.Center, player.Center) < 40f && saria.CantAttackTimer >= 119, "she is right next to the player and cannot attack"); }
        Hold("");
        while (Dashing) Tick();
        Check(saria.CantAttackTimer > 110, "nor for a while after it");
        Tick(3);
        Vector2 stays = body.Center; player.Center += new Vector2(300f, 0f); Tick();
        Check(body.Center == stays, "afterwards she is free again");

        foreach ((string keys, Vector2 heading) in new[] { ("L", -Vector2.UnitX), ("R", Vector2.UnitX), ("U", -Vector2.UnitY), ("D", Vector2.UnitY) })
        {
            Reset();
            Begin(keys); Tick(14);
            Vector2 offset = body.Center - player.Center;
            Check(Vector2.Dot(offset, heading) is > 24f and < 40f, $"she is in front of the player: {offset}");
            Hold(keys + (heading.X != 0f ? "U" : "R")); Tick(12);
            Vector2 now = heading.X != 0f ? -Vector2.UnitY : Vector2.UnitX;
            Check(Vector2.Dot(body.Center - player.Center, now) > 24f, "also after a turn");
        }
        Reset();
        Block((int)(Start.X / 16f) + 30, (int)(Start.Y / 16f) - 20, (int)(Start.X / 16f) + 34, (int)(Start.Y / 16f) + 20);
        Begin("R"); Tick();
        while (Dashing) { Tick(); if (Dashing) Check(!Collision.SolidCollision(body.Center - new Vector2(8f), 16, 16), "but never inside the tiles"); }
        Check(!Collision.SolidCollision(body.Center - new Vector2(8f), 16, 16), "not even in a crash");

        foreach ((string what, Action change) in new (string, Action)[]
        {
            ("another form", () => saria.Transform = 2), ("her being asleep", () => typeof(Saria).GetField("Sleep", All).SetValue(saria, true)),
            ("her being gone", () => body.active = false), ("her being far away", () => body.Center = Start + new Vector2(1500f, 0f)),
            ("a frozen player", () => player.frozen = true), ("a grapple", () => player.grappling[0] = 3), ("a dead player", () => player.dead = true),
        })
        {
            Reset(); change();
            Begin("R"); Tick();
            Check(!Dashing, what + " means no dash");
        }
        foreach ((string what, Action change) in new (string, Action)[]
            { ("another form", () => saria.Transform = 2), ("her leaving", () => body.active = false), ("being frozen", () => player.frozen = true) })
        {
            Reset();
            Begin("R"); Tick(12); change(); Tick(2);
            Check(!Dashing && Ball == null, what + " ends it");
        }
    }

    private static void CheckEnemies()
    {
        Reset();
        damageDone.Clear(); timesHit.Clear();
        int row = (int)(Start.Y / 16f);
        Block(0, row + 3, 639, row + 30);
        player.Bottom = new Vector2(Start.X, (row + 3) * 16f);
        NPC ground = Enemy(1, new Vector2(Start.X + 500f, (row + 3) * 16f - 15f)), above = Enemy(2, new Vector2(Start.X + 700f, player.Center.Y - 45f));
        NPC boss = Enemy(3, new Vector2(Start.X + 900f, player.Center.Y - 30f)), heavy = Enemy(4, new Vector2(Start.X + 1100f, player.Center.Y - 30f), 30, 0f);
        boss.boss = true;
        Begin("R");
        float highest = 0f;
        for (int i = 0; i < 110; i++) { Tick(); highest = Math.Max(highest, player.Center.Y - ground.Center.Y); }
        Check(ground.velocity.Y < -5f && highest > 100f && ground.velocity.X > 0f, "an enemy on the ground flies up and over the player");
        Check(above.velocity.Y < -5f, "one above is thrown up");
        Check(boss.velocity == Vector2.Zero && heavy.velocity == Vector2.Zero, "a boss and an enemy that cannot be knocked back stay where they are");
        foreach (NPC npc in new[] { ground, above, boss, heavy })
            Check(timesHit[npc.whoAmI] == 2 && damageDone[npc.whoAmI] == 75, $"each is hit once by the ball for half and once by a small bolt for a quarter: {timesHit[npc.whoAmI]} hits, {damageDone[npc.whoAmI]} damage");

        MethodInfo thrown = typeof(SariaElectroBall).GetMethod("ThrowVelocity", All);
        Vector2 Throw(Vector2 heading, Vector2 offset, bool onGround) => (Vector2)thrown.Invoke(null, new object[] { heading, offset, onGround });
        Check(Throw(Vector2.UnitX, new Vector2(20f, 30f), false).Y > 5f, "in the air one below goes down");
        Check(Throw(Vector2.UnitY, new Vector2(-10f, 30f), true) is { X: < -5f, Y: < 0f }, "a dash down throws those on the ground aside and up");
        Check(Throw(-Vector2.UnitY, new Vector2(10f, -30f), false) is { X: > 5f, Y: < 0f }, "a dash up throws them aside");

        // Small bolts: only near the ball, not through tiles, and they nudge.
        Reset();
        damageDone.Clear(); timesHit.Clear();
        NPC beside = Enemy(1, Start + new Vector2(500f, 130f)), tooFar = Enemy(2, Start + new Vector2(500f, 230f)), hidden = Enemy(3, Start + new Vector2(800f, -130f));
        beside.velocity = new Vector2(-4f, 0f);
        Block((int)((Start.X + 700f) / 16f), row - 5, (int)((Start.X + 900f) / 16f), row - 5);
        Begin("R"); Tick(100);
        Check(timesHit.GetValueOrDefault(1) == 1 && damageDone[1] == 25, "an enemy beside the ball gets one small bolt for a quarter of the damage");
        Check(beside.velocity.Y > 0f && beside.velocity.Length() < 4f, "which stops it and pushes it away a little");
        Check(!timesHit.ContainsKey(2) && !timesHit.ContainsKey(3), "one out of reach or behind tiles gets none");

        // Her touch leaves enemies to the ball, or it would stop them in the air.
        Reset();
        Begin("R"); Tick(5);
        NPC flying = Enemy(1, player.Center);
        flying.velocity = new Vector2(5f, -11f);
        Touch(flying);
        Check(flying.velocity.Y == -11f, "an enemy she touches in the ball keeps flying");
    }

    private static void Wait(int ticks) => typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, (uint)GameMain.GameUpdateCount + (uint)ticks);

    // Everything the game is asked to play.
    private static readonly List<string> played = new List<string>();
    private delegate SlotId PlaySound(in SoundStyle style, Vector2? position);
    private static SlotId RecordSound(in SoundStyle style, Vector2? position) { played.Add(style.SoundPath); return default; }
    private static int TouchSounds => played.Count(path => path == "SariaMod/Sounds/StaticFast");
    private static void Touch(NPC npc) => typeof(Saria).GetMethod("TouchWithElectricity", All).Invoke(saria, new object[] { npc });

    private static bool FindStart(Vector2 center, Vector2 heading, out Vector2 start)
    {
        var arguments = new object[] { center, heading, null };
        bool found = (bool)Lightning.GetMethod("TryFindStart", All).Invoke(null, arguments);
        start = (Vector2)arguments[2];
        return found;
    }

    private static void CheckCrash()
    {
        int row = (int)(Start.Y / 16f), column = (int)(Start.X / 16f);
        var headings = new[] { ("L", -Vector2.UnitX), ("R", Vector2.UnitX), ("U", -Vector2.UnitY), ("D", Vector2.UnitY) };
        foreach ((string keys, Vector2 heading) in headings)
        {
            Reset();
            Check(FindStart(Start, heading, out Vector2 start) && Vector2.Distance(start, Start - heading * 260f) < 0.1f, "the bolt comes from straight behind");
            Vector2 wall = Start + heading * 400f;
            int x = (int)(wall.X / 16f), y = (int)(wall.Y / 16f);
            Block(x - (heading.X != 0f ? 1 : 20), y - (heading.Y != 0f ? 1 : 20), x + (heading.X != 0f ? 1 : 20), y + (heading.Y != 0f ? 1 : 20));
            Begin(keys); Tick();
            while (Dashing) Tick();
            Vector2[] strike = PointsOf(Get<object>(Ball, "strike"));
            Check(Vector2.Distance(strike[^1], player.Center) < 1f && Vector2.Dot(strike[0] - player.Center, heading) < -250f, "and hits the player");
        }

        // Tight places. The pocket is as wide and high as the player.
        Reset();
        Block(column - 30, row - 30, column + 30, row + 30);
        for (int x = column; x <= column + 1; x++) for (int y = row; y <= row + 2; y++) Clear(x, y);
        player.Bottom = new Vector2((column + 1) * 16f, (row + 3) * 16f);
        body.Center = player.Center;
        Begin("U"); Tick(2);
        Check(Phase == "None" && Recharging && Ball == null, "if the bolt cannot reach the player there is no crash, only the end of the dash");
        for (int x = column - 12; x <= column + 12; x++) for (int y = row; y <= row + 2; y++) Clear(x, y);
        foreach ((string keys, Vector2 heading) in headings)
            Check(FindStart(player.Center, heading, out Vector2 start) && HasSight(start, player.Center) && Vector2.Dot(start - player.Center, heading) < 0f,
                $"in a low tunnel it still finds a way from behind: {keys} {start - player.Center}");

        // All of the lightning stays out of the tiles.
        var random = new Terraria.Utilities.UnifiedRandom(7);
        Reset();
        for (int i = 0; i < 260; i++) { int x = column + random.Next(-16, 17), y = row + random.Next(-16, 17); if (Math.Abs(x - column) > 2 || Math.Abs(y - row) > 3) Block(x, y, x + 1, y + 1); }
        int pieces = 0;
        IEnumerable<object> Flashes() => ((System.Collections.IEnumerable)Lightning.GetMethod("Flashes", All).Invoke(null, new object[] { Start, random })).Cast<object>();
        float Brightness(object arc, float age) => (float)arc.GetType().GetMethod("Brightness", All).Invoke(arc, new object[] { age });
        for (int i = 0; i < 40; i++)
        {
            List<object> arcs = Flashes().ToList();
            pieces += arcs.Count;
            if (FindStart(Start, headings[i % 4].Item2, out Vector2 start)) arcs.Add(Lightning.GetMethod("Strike", All).Invoke(null, new object[] { start, Start, random }));
            foreach (Vector2[] points in arcs.Select(PointsOf))
                for (int j = 1; j < points.Length; j++) Check(HasSight(points[j - 1], points[j]), $"no piece of it goes through a tile: {points[j - 1]} {points[j]}");
        }
        Check(pieces > 1500, $"and there is still a lot of it: {pieces}");

        Reset();
        List<object> open = Flashes().ToList();
        int blanks = 0, flashes = 0;
        float size = 0f;
        bool wasLit = false;
        for (int age = 6; age <= 32; age++)
        {
            List<object> lit = open.Where(arc => Brightness(arc, age) > 0f).ToList();
            if (lit.Count == 0) { blanks++; wasLit = false; continue; }
            float reach = lit.Max(arc => PointsOf(arc).Max(p => Vector2.Distance(p, Start)));
            if (!wasLit) { flashes++; Check(reach > size + 15f, $"every flash is larger than the one before: {size:F0} {reach:F0}"); size = reach; }
            wasLit = true;
        }
        Check(flashes == 5 && blanks >= 8 && Brightness(open[^1], 31f) == 0f, $"it flashes in and out five times within half a second: {flashes} flashes, {blanks} ticks of nothing");
        Check(size is > 160f and < 190f, $"and covers the whole area at the end: {size:F0}");
        int sideways = open.Count(arc => { Vector2[] p = PointsOf(arc); return Math.Abs(Vector2.Dot((p[^1] - p[0]).SafeNormalize(Vector2.UnitX), ((p[0] + p[^1]) / 2f - Start).SafeNormalize(Vector2.UnitY))) < 0.5f; });
        Check(sideways > open.Count * 0.8f, $"its pieces run around the player instead of away from them: {sideways} of {open.Count}");

        // Fading out is not the same as not being there yet.
        Reset();
        Begin("R"); Tick();
        FieldInfo world = typeof(SariaElectroBall).GetField("worldArcs", All);
        object list = Activator.CreateInstance(world.FieldType);
        foreach (object flash in open) world.FieldType.GetMethod("Add").Invoke(list, new[] { Activator.CreateInstance(world.FieldType.GetGenericArguments()[0], flash, 0f) });
        int Left(float age) { Ball.Projectile.localAI[0] = age; typeof(SariaElectroBall).GetMethod("RemoveFaded", All).Invoke(Ball, new[] { list }); return ((System.Collections.ICollection)list).Count; }
        int lastFlash = open.Count(arc => Brightness(arc, 28f) > 0f);
        Check(Left(6f) == open.Count && Left(20f) < open.Count && Left(27f) == lastFlash && lastFlash > 20 && Left(31f) == 0, "every flash stays until its turn is over");

        // The damage.
        Reset();
        ClearHits();
        Block(column + 30, row - 20, column + 34, row + 20);
        for (int i = 0; i < 12; i++) Enemy(i + 1, Start + new Vector2(340f + i % 4 * 25f, 75f + i / 4 * 10f), 20);
        NPC onBolt = Enemy(20, Start + new Vector2(255f, 0f)), farAway = Enemy(21, Start + new Vector2(460f, -190f)), behindWall = Enemy(22, Start + new Vector2(590f, 0f)), boss = Enemy(23, Start + new Vector2(400f, -90f));
        boss.boss = true;
        Begin("R");
        while (!Crashed) Tick();
        ClearHits();
        foreach (NPC npc in GameMain.npc.Where(n => n.active)) npc.velocity = Vector2.Zero;
        onBolt.Center = player.Center - new Vector2(215f, 0f);
        Tick(5);
        Check(timesHit.Count <= 1, "nobody around is hurt before the bolt has hit the player");
        Tick(24);
        Check(Enumerable.Range(1, 12).All(i => timesHit.GetValueOrDefault(i) == 1) && timesHit.Values.All(t => t == 1) && damageDone.Values.All(d => d == 25), $"then everybody around is hit once, for as much as a small bolt does: {timesHit.Count}");
        Check(timesHit.ContainsKey(20) && timesHit.ContainsKey(23), "also whoever is on the bolt");
        Check(!timesHit.ContainsKey(21) && !timesHit.ContainsKey(22), "but nobody farther away or behind tiles");
        Check(GameMain.npc[1].velocity.Length() is > 0f and < 4f && boss.velocity == Vector2.Zero, "it pushes them away a little, except bosses");
        int after = timesHit.Values.Sum();
        Tick(60);
        Check(timesHit.Values.Sum() == after, "once");
    }

    private static void CheckTouchSound()
    {
        Reset(); Wait(50); played.Clear();
        body.Center = Start;
        int damage = 100, side = 1; float knockback = 10f; bool crit = false;
        void Hit(int slot) => saria.ModifyHitNPC(Enemy(slot, Start + new Vector2(30f, 0f)), ref damage, ref knockback, ref crit, ref side);
        Hit(1); Hit(2);
        Check(TouchSounds == 1, "her touch crackles, once for several enemies");
        Check(File.Exists(Path.Combine("Sounds", "StaticFast.wav")), "and the sound is there");
        Wait(50); Hit(1);
        Check(TouchSounds == 2, "again with the next touch");
        Wait(50); typeof(Saria).GetMethod("StayInElectricBall", All).Invoke(saria, new object[] { Vector2.UnitX }); Hit(1);
        Check(TouchSounds == 3, "in her dash too");
        Wait(50); saria.Transform = 4; Hit(1);
        Check(TouchSounds == 3, "but not in her other forms");
    }

    private static void CheckTouch()
    {
        void Charge(int charge) => typeof(Saria).GetProperty("ElectricCharge", All).SetValue(saria, charge);
        int row = (int)(Start.Y / 16f);

        MethodInfo play = typeof(SoundEngine).GetMethods(All).Single(m => m.Name == "PlaySound" && m.GetParameters().Length == 2
            && m.GetParameters()[0].ParameterType == typeof(SoundStyle).MakeByRefType());
        var recordSound = new PlaySound(RecordSound);
        HookEndpointManager.Add(play, recordSound);
        try { CheckTouchSound(); }
        finally { HookEndpointManager.Remove(play, recordSound); }
        Reset();
        body.Center = Start;
        NPC touched = Enemy(1, Start + new Vector2(30f, 0f)), boss = Enemy(2, Start + new Vector2(30f, 0f));
        boss.boss = true;
        touched.velocity = boss.velocity = new Vector2(3f, -2f);
        int damage = 100, side = 1; float knockback = 10f; bool crit = false;
        saria.ModifyHitNPC(touched, ref damage, ref knockback, ref crit, ref side);
        saria.ModifyHitNPC(boss, ref damage, ref knockback, ref crit, ref side);
        Check(knockback == 0f && touched.velocity == Vector2.Zero, "her touch does not knock back but stops the enemy");
        Check(boss.velocity == new Vector2(3f, -2f), "except a boss");
        Check(ContactBolts.Length == 0, "without the upgrade that is all");
        saria.Transform = 4; knockback = 10f; touched.velocity = Vector2.UnitX;
        saria.ModifyHitNPC(touched, ref damage, ref knockback, ref crit, ref side);
        Check(knockback == 10f && touched.velocity == Vector2.UnitX, "her other forms knock back as before");

        float before = 0f;
        for (int charge = 0; charge <= 6; charge++)
        {
            Reset(); player.Fairy().SariaUpgrade13 = true; Charge(charge); ClearHits();
            body.Center = Start;
            Touch(Enemy(1, Start + new Vector2(30f, 0f)));
            float reach = PointsOf(Get<Array>(ContactBolts.Single().ModProjectile, "arcs").GetValue(0)).Max(p => p.X) - Start.X;
            Check(reach > before + 30f, $"the more charge, the longer her bolt: {charge} {reach:F0}"); before = reach;
        }
        Check(before is > 310f and < 330f, "still a small one when she is full");

        Reset(); player.Fairy().SariaUpgrade13 = true; Charge(6); ClearHits();
        body.Center = Start;
        Block((int)((Start.X + 250f) / 16f), row - 4, (int)((Start.X + 250f) / 16f) + 1, row + 4);
        touched = Enemy(1, Start + new Vector2(30f, 0f)); NPC onBolt = Enemy(2, Start + new Vector2(180f, 0f)), bundled = Enemy(3, Start + new Vector2(180f, 28f)), next = Enemy(4, Start + new Vector2(180f, 56f));
        NPC beside = Enemy(5, Start + new Vector2(120f, 90f)), behind = Enemy(6, Start + new Vector2(300f, 0f)), back = Enemy(7, Start - new Vector2(90f, 0f));
        foreach (NPC npc in new[] { touched, onBolt, bundled, next, beside, behind, back }) npc.velocity = new Vector2(0f, 0.01f);
        boss = Enemy(8, Start + new Vector2(100f, 0f)); boss.boss = true; boss.velocity = new Vector2(0f, 0.01f);
        Touch(touched); Touch(onBolt);
        Check(ContactBolts.Length == 1, "touching several at once makes one bolt");
        Tick(6);
        foreach (int hit in new[] { 1, 2, 3, 4, 8 }) Check(timesHit.GetValueOrDefault(hit) == 1 && damageDone[hit] == 25, $"it goes through the enemy to everybody touching it: {hit}");
        foreach (int missed in new[] { 5, 6, 7 }) Check(!timesHit.ContainsKey(missed), $"but not to others, nor through tiles: {missed}");
        Check(bundled.velocity == Vector2.Zero && boss.velocity.Y > 0f, "it stops them, except bosses");
        Touch(touched); Tick(6);
        Check(timesHit[1] == 1, "another bolt right after it does not hurt them again");
        Tick(50); Touch(touched); Tick(3);
        Check(timesHit[1] == 2, "a later one does");

        // On the ground, with her above the enemy.
        Reset(); player.Fairy().SariaUpgrade13 = true; Charge(6); ClearHits();
        Block(0, row + 3, 639, row + 30);
        float floor = (row + 3) * 16f;
        body.Center = new Vector2(Start.X, floor - 55f);
        touched = Enemy(1, new Vector2(Start.X + 25f, floor - 20f), 40);
        for (int i = 2; i < 6; i++) Enemy(i, new Vector2(Start.X + 25f + (i - 1) * 60f, floor - 20f), 40);
        Touch(touched);
        Vector2[] along = PointsOf(Get<Array>(ContactBolts.Single().ModProjectile, "arcs").GetValue(0));
        Check(along[^1].X > Start.X + 240f && along.All(p => p.Y < floor), $"her bolt follows the ground instead of ending in it: {along[^1] - body.Center}");
        Tick(3);
        Check(Enumerable.Range(1, 5).All(i => timesHit.GetValueOrDefault(i) == 1), $"through everybody standing there: {timesHit.Count}");

        Reset(); player.Fairy().SariaUpgrade13 = true;
        body.Center = Start;
        Block((int)(Start.X / 16f) - 1, row - 1, (int)(Start.X / 16f), row + 1);
        Touch(Enemy(1, Start + new Vector2(45f, 0f)));
        Check(ContactBolts.Length == 1, "it also works when she floats inside tiles");

        var stream = new MemoryStream();
        ContactBolts[0].ModProjectile.SendExtraAI(new BinaryWriter(stream));
        long sent = stream.Position; stream.Position = 0;
        var copy = new SariaContactBolt();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(copy, new Projectile());
        copy.ReceiveExtraAI(new BinaryReader(stream));
        Check(stream.Position == sent && Get<Array>(copy, "arcs").Length == Get<Array>(ContactBolts[0].ModProjectile, "arcs").Length, "other players get all of it");

        // Her charge.
        Reset();
        MethodInfo raise = typeof(Saria).GetMethod("RaiseElectricCharge", All);
        for (int i = 1; i <= 8; i++) { raise.Invoke(saria, null); Check(ElectricCharge == Math.Min(i, 6), "each sparkle adds one until she is full"); }
        Begin("R"); Tick();
        Check(ElectricCharge == 3, "a dash takes half of it");
        Recharge(); body.Center = player.Center; Begin("R"); Tick(); Recharge(); body.Center = player.Center; Begin("R"); Tick();
        Check(Dashing && ElectricCharge == 0, "but works without any");
        saria.Transform = 2; raise.Invoke(saria, null);
        Check(ElectricCharge == 0, "she only charges in this form");
    }

    private static void CheckBiomes()
    {
        MethodInfo colors = Mod.GetType("SariaMod.Items.Topaz.SariaElectricity", true).GetMethod("GetColors", All);
        T Ask<T>(string name) { object now = colors.Invoke(null, new object[] { player }); return (T)now.GetType().GetProperty(name, All).GetValue(now); }
        Color Now() => Ask<Color>("Color");
        MethodInfo ease = typeof(Saria).GetMethod("UpdateElectricColors", All);
        void Ease(int ticks) { for (int i = 0; i < ticks; i++) ease.Invoke(saria, null); }
        void Charge(int charge) => typeof(Saria).GetProperty("ElectricCharge", All).SetValue(saria, charge);
        void Fresh() { Reset(); Set(saria, "shownElectricStep", 0f); Set(saria, "shownElectricSnow", 0f); Charge(0); }
        int Apart(Color a, Color b) => Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

        Color green = new Color(50, 235, 70);
        Color[] byCharge = { Color.Red, Color.Red, Color.Yellow, Color.Yellow, green, Color.DeepSkyBlue, Color.MediumOrchid };
        Fresh();
        for (int charge = 0; charge <= 6; charge++) { Charge(charge); Ease(200); Check(Now() == byCharge[charge], $"her charge decides the color: {charge} {Now()}"); }
        foreach (string zone in new[] { "UndergroundDesert", "Underworld", "RockLayer", "DirtLayer", "Underground", "Beach", "Rain", "SkyHeight" })
        { Fresh(); Set(saria, "SariaZone" + zone, true); Charge(2); Ease(200); Check(Now() == Color.Yellow, $"and no biome: {zone}"); }

        // From full to half, as in a dash.
        Fresh(); Charge(6); Ease(200); Charge(3);
        Color shown = Now(); int largest = 0; bool sawBlue = false, sawGreen = false;
        for (int i = 0; i < 200; i++)
        {
            Ease(1);
            largest = Math.Max(largest, Apart(shown, Now())); shown = Now();
            sawBlue |= Apart(shown, Color.DeepSkyBlue) < 30; sawGreen |= Apart(shown, green) < 30;
            if (i == 20) Check(shown != Color.Yellow, "it takes a while");
        }
        Check(largest < 45, $"the color never jumps: {largest}");
        Check(sawBlue && sawGreen && shown == Color.Yellow, "it goes past the colors in between and arrives");

        for (int charge = 0; charge <= 6; charge++)
        {
            Fresh(); Charge(charge); Ease(200); saria.SariaZoneSnow = saria.SariaZoneRockLayer = true;
            Ease(1); Check(Now() != Color.HotPink, "snow does not come at once either"); Ease(200);
            Check(Now() == Color.HotPink, $"but always ends in pink: {charge}");
            Check((Color)typeof(Saria).GetProperty("ElectricChargeColor", All).GetValue(saria) == byCharge[charge], "her sparkles still show the charge");
            saria.SariaZoneSnow = false; Ease(200); Check(Now() == byCharge[charge], "and pink is gone outside");
        }
        Fresh(); body.active = false;
        Check(Now() == Color.Yellow, "and still a color without her");

        // Dust slows down in front of tiles instead of flying through them.
        MethodInfo throwBurst = Mod.GetType("SariaMod.Items.Topaz.SariaElectricity", true).GetMethod("ThrowBurst", All);
        MethodInfo throwSpark = Mod.GetType("SariaMod.Items.Topaz.SariaElectricity", true).GetMethod("ThrowSpark", All);
        var thrown = new List<(Vector2 at, Vector2 velocity)>();
        MethodInfo method = typeof(Dust).GetMethod("NewDustPerfect", All);
        Func<Vector2, int, Vector2?, int, Color, float, Dust> record = (at, _, velocity, _, _, _) => { thrown.Add((at, velocity.Value)); return new Dust(); };
        HookEndpointManager.Add(method, record);
        try
        {
            Reset();
            int column = (int)(Start.X / 16f), row = (int)(Start.Y / 16f);
            Block(column + 5, row - 40, column + 6, row + 40);
            throwBurst.Invoke(null, new object[] { Start, 1, new Vector2(7f, 0f) }); throwBurst.Invoke(null, new object[] { Start, 1, new Vector2(-7f, 0f) });
            throwSpark.Invoke(null, new object[] { Start, 1, new Vector2(3f, 0f) }); throwSpark.Invoke(null, new object[] { new Vector2(column * 16f + 78f, Start.Y), 1, new Vector2(3f, 0f) });
            Check(thrown.Count == 3, "nothing is thrown right at a tile");
            Check(thrown[0].velocity.X * 0.4f * 155f is > 50f and < 82f && thrown[1].velocity == new Vector2(-7f, 0f), "a burst ends at the tile, and is as fast as ever where it is free");
            Check(thrown[2].velocity.X * 1.4f * 43f is > 50f and < 82f, "so do sparks");
        }
        finally { HookEndpointManager.Remove(method, record); }

        // The ball is pressed in by the ground.
        Reset();
        int ground = (int)(Start.Y / 16f) + 2;
        Block(0, ground, 639, ground + 20);
        player.Bottom = new Vector2(Start.X, ground * 16f);
        Begin("R"); Tick(20);
        object ring = typeof(SariaElectroBall).GetMethod("Ring", All).Invoke(null, new object[] { 0.3f, 8 });
        Vector2[] placed = PointsOf(typeof(SariaElectroBall).GetMethod("Place", All).Invoke(Ball, new[] { ring, Vector2.Zero }));
        Check(placed.Max(p => p.Y) <= ground * 16f && placed.Min(p => p.Y) < player.Center.Y - 30f, "the ball does not reach into the ground");
    }

    // On another player's machine the ball moves the player.
    private static void CheckOtherMachine()
    {
        Reset();
        Begin("R"); Tick(12);
        var stream = new MemoryStream();
        Enemy(1, player.Center + new Vector2(80f, 90f));
        Tick(5);
        Projectile bolt = Bolts.FirstOrDefault();
        Check(bolt != null, "there is a small bolt");
        bolt.ModProjectile.SendExtraAI(new BinaryWriter(stream));
        long sent = stream.Position;
        stream.Position = 0;
        var copy = new SariaDashBolt();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(copy, new Projectile());
        copy.ReceiveExtraAI(new BinaryReader(stream));
        Check(stream.Position == sent && Get<object>(copy, "arc") != null, "a small bolt arrives complete");

        Projectile ball = Ball.Projectile;
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.myPlayer = 1;
        GameMain.player[1] = new Player { whoAmI = 1, active = true };
        typeof(SariaElectricDashPlayer).GetMethod("StopMirroring", All).Invoke(dash, null);
        Check(!Dashing, "without the ball the other player just walks");
        void Encode(string direction, string phase) => ball.ai[0] = (float)typeof(SariaElectroBall).GetMethod("Encode", All).Invoke(null, new[]
            { Enum.Parse(Mod.GetType("SariaMod.DashDirection", true), direction), Enum.Parse(Mod.GetType("SariaMod.DashPhase", true), phase) });
        void Other(int ticks) { for (int i = 0; i < ticks; i++) { ball.ModProjectile.AI(); dash.PreUpdateMovement(); player.DryCollision(false, false); dash.PostUpdate(); } }
        Encode("Up", "Dashing");
        Vector2 from = player.position;
        Other(1);
        Check(Dashing && player.position.Y - from.Y < -Burst + 1f, "the ball makes them dash the same way, with the burst");
        Other(20); from = player.position; Other(1);
        Check(Math.Abs(from.Y - player.position.Y - Speed) < 0.6f, "and at the same speed later");
        Encode("Up", "Gliding");
        Other(8); from = player.position; Other(1);
        Check(Dashing && from.Y - player.position.Y is > Leaving - 0.6f and < Leaving + 2.5f, "slow down the same way");
        Encode("Up", "Crashed");
        Vector2 at = player.position;
        Other(100);
        Check(Crashed && Vector2.Distance(player.position, at) < 2f, "hang in a crash for as long as the owner does");
        Check(ball.localAI[0] <= 101f, "the lightning starts there from the beginning too");
        Check(PointsOf(Get<object>(ball.ModProjectile, "strike"))[0].Y > player.Center.Y + 100f, "and comes from the same side, from below");
        ball.ModProjectile.Kill(0);
        Check(!Crashed && !Dashing, "and stop when it is gone");

        // A dash that ends without a crash.
        Reset();
        Begin("R"); Tick(20);
        ball = Ball.Projectile;
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
        Other(3);
        Encode("Right", "None");
        Other(2);
        Vector2 left = player.position; player.velocity = Vector2.Zero; Other(1);
        Check(!Dashing && ball.active && player.position == left, "they are let go at once while the ball still comes apart there");
    }

    internal static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        GameMain.dedServ = true;
        GameMain.tileSolid[TileID.Stone] = GameMain.tileSolid[TileID.Platforms] = true;
        GameMain.tileSolidTop[TileID.Platforms] = true;
        var ballContent = new SariaElectroBall();
        var boltContent = new SariaDashBolt();
        var contactContent = new SariaContactBolt();
        var sariaContent = new Saria();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(ballContent, new Projectile { type = BallType });
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(boltContent, new Projectile { type = BoltType });
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(contactContent, new Projectile { type = ContactType });
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(sariaContent, new Projectile { type = SariaType });
        Register(ballContent); Register(boltContent); Register(contactContent); Register(sariaContent);
        var cooldown = new ElectricDashDeBuff();
        typeof(ModBuff).GetProperty("Type", All).SetValue(cooldown, CooldownBuff);
        Register(cooldown);

        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", All, null, new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2),
            typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> create = (source, position, velocity, type, damage, knockback, owner, ai0, ai1) =>
        {
            int slot = Array.FindIndex(GameMain.projectile, p => !p.active);
            ModProjectile content = type == BallType ? new SariaElectroBall() : type == ContactType ? new SariaContactBolt() : new SariaDashBolt();
            var shot = new Projectile { whoAmI = slot, identity = slot, active = true, owner = owner, type = type, damage = type == BoltType ? damage : 100 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(content, shot);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(shot, content);
            content.SetDefaults();
            shot.Center = position;
            shot.ai[0] = ai0; shot.ai[1] = ai1;
            GameMain.projectile[slot] = shot;
            return slot;
        };
        MethodInfo baseDamage = Mod.GetType("SariaMod.SariaCombatExtensions", true).GetMethod("SariaBaseDamage", All);
        Action<Projectile> keepDamage = _ => { };
        // Buffs and experience need the loaded game. The lightning tests and the real game cover them.
        MethodInfo electrify = Mod.GetType("SariaMod.Items.Topaz.SariaElectricity", true).GetMethod("Electrify", All);
        Action<Projectile, NPC> noBuffs = (_, _) => { };
        HookEndpointManager.Add(spawn, create);
        HookEndpointManager.Add(baseDamage, keepDamage);
        MethodInfo awardXp = typeof(FairyPlayer).GetMethod("AwardSariaXp", All), addBuff = typeof(NPC).GetMethod("AddBuff", All);
        Action<FairyPlayer, int> noXp = (_, _) => { };
        Action<NPC, int, int, bool> noBuff = (_, _, _, _) => { };
        HookEndpointManager.Add(electrify, noBuffs);
        HookEndpointManager.Add(awardXp, noXp);
        HookEndpointManager.Add(addBuff, noBuff);
        try
        {
            CheckInput();
            CheckDirections();
            CheckDoubleTap();
            CheckPose();
            CheckTravelSound();
            CheckTerrain();
            CheckImmunityAndKnockback();
            CheckSaria();
            CheckEnemies();
            CheckCrash();
            CheckTouch();
            CheckBiomes();
            CheckOtherMachine();
        }
        finally { HookEndpointManager.Remove(spawn, create); HookEndpointManager.Remove(baseDamage, keepDamage); HookEndpointManager.Remove(electrify, noBuffs); HookEndpointManager.Remove(awardXp, noXp); HookEndpointManager.Remove(addBuff, noBuff); }
        Console.WriteLine($"PASS: {checks} electric dash checks.");
    }
}
