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
    private const int BallType = 201, BoltType = 202, SariaType = 200, CooldownBuff = 180;
    private const float Speed = 14.5f;
    private static readonly Assembly Mod = typeof(SariaElectricDashPlayer).Assembly;
    private static readonly Vector2 Start = new Vector2(3000f, 1600f);
    private static int checks;
    private static Player player;
    private static SariaElectricDashPlayer dash;
    private static Saria saria;
    private static Projectile body;
    private static bool left, right, up, down, key;

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + message);
        checks++;
    }

    private static T Get<T>(object from, string name) => (T)from.GetType().GetField(name, All).GetValue(from);
    private static void Set(object on, string name, object value) => on.GetType().GetField(name, All).SetValue(on, value);
    private static bool Dashing => (bool)typeof(SariaElectricDashPlayer).GetProperty("IsDashing", All).GetValue(dash);
    private static bool Crashed => (bool)typeof(SariaElectricDashPlayer).GetProperty("IsHeldByCrash", All).GetValue(dash);
    private static SariaElectroBall Ball => (SariaElectroBall)GameMain.projectile.FirstOrDefault(p => p.active && p.ModProjectile is SariaElectroBall)?.ModProjectile;
    private static Projectile[] Bolts => GameMain.projectile.Where(p => p.active && p.ModProjectile is SariaDashBolt).ToArray();

    private static void Register<T>(T content) => typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
        .MakeGenericType(typeof(T)).GetProperty("Instance", All).SetValue(null, content);

    private static void Block(int left, int top, int right, int bottom, ushort type = TileID.Stone, SlopeType slope = SlopeType.Solid)
    {
        for (int x = left; x <= right; x++)
        for (int y = top; y <= bottom; y++) { Tile tile = GameMain.tile[x, y]; tile.HasTile = true; tile.TileType = type; tile.Slope = slope; }
    }

    private static NPC Enemy(int slot, Vector2 center, int size = 30, float resist = 1f)
    {
        var npc = new NPC { whoAmI = slot, active = true, life = 5000, lifeMax = 5000, damage = 10, width = size, height = size, type = NPCID.Zombie, knockBackResist = resist };
        npc.Center = center;
        return GameMain.npc[slot] = npc;
    }

    // A fresh world, player and Saria, floating in the open.
    private static void Reset()
    {
        GameMain.maxTilesX = 500; GameMain.maxTilesY = 300;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)500, (ushort)300 }, null);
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

    // One tick in the game's order: keys, falling, the dash, collision, then the projectiles.
    private static void Tick(int ticks = 1)
    {
        for (int i = 0; i < ticks; i++)
        {
            typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, (uint)GameMain.GameUpdateCount + 1u);
            typeof(SariaElectricDashPlayer).GetMethod("Steer", All).Invoke(dash, new object[] { left, right, up, down, key });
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
            foreach (Projectile projectile in GameMain.projectile.Where(p => p.active && p.ModProjectile is SariaElectroBall or SariaDashBolt).ToArray())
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
            if (projectile.localNPCImmunity[npc.whoAmI] != 0 || content.CanHitNPC(npc) == false || content.Colliding(projectile.Hitbox, npc.Hitbox) != true) continue;
            int damage = projectile.damage, side = 1; float push = projectile.knockBack; bool crit = false;
            content.ModifyHitNPC(npc, ref damage, ref push, ref crit, ref side);
            projectile.localNPCImmunity[npc.whoAmI] = -1;
            damageDone[npc.whoAmI] = damageDone.GetValueOrDefault(npc.whoAmI) + damage;
            timesHit[npc.whoAmI] = timesHit.GetValueOrDefault(npc.whoAmI) + 1;
            content.OnHitNPC(npc, damage, push, crit);
        }
    }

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
            float before = 0f;
            for (int i = 1; i < 10; i++) { Tick(); float now = player.velocity.Length(); Check(now >= before - 0.02f && now <= Speed + 0.1f, "it speeds up smoothly"); before = now; }
            Tick(30);
            Vector2 moved = player.Center - from;
            Check(Dashing && Vector2.Dot(player.velocity, heading) > Speed - 0.1f, "and keeps going while held");
            Check(Math.Abs(moved.X * heading.Y) + Math.Abs(moved.Y * heading.X) < 6f && Vector2.Dot(moved, heading) > 400f, $"in a straight line: {moved}");
            Hold("");
            Tick();
            Check(!Dashing && Ball == null && player.velocity.Length() < 6f, "letting go ends it and keeps only a little speed");
        }

        Reset();
        Begin("L"); Tick(20);
        Hold("LU"); Tick();
        Check(player.velocity.Y < -Speed + 0.1f && Math.Abs(player.velocity.X) < 0.01f, "pressing up turns at once, never at an angle, while left is still held");
        Hold("L"); Tick();
        Check(Dashing && player.velocity.X < -Speed + 0.1f, "letting go of up goes left again");
        Hold("LR"); Tick();
        Check(!Dashing && player.velocity.X == 0f, "tapping right cancels it and its momentum");
        Tick(5);
        Check(!Dashing && Ball == null, "and it does not start again by itself");

        Reset();
        Begin("L"); Tick(12); Hold("LU"); Tick(3); Hold("LUR"); Tick(3);
        Check(Dashing && player.velocity.X > Speed - 0.1f, "up is not the opposite of right");
        Hold("L"); Tick();
        Check(!Dashing, "but it never turns around when only the opposite key is left");

        Reset();
        key = true; Tick();
        Check(!Dashing, "the key alone, without a direction, does nothing");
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
            Check(!Dashing && Ball == null, "then the player is free again");
            Hold(""); Tick(); Hold(keys == "R" ? "L" : "R"); key = true; Tick();
            Check(Dashing, "and can dash again");
        }

        // The surface: bumps of one block, up and down.
        Reset();
        Block(0, row + 4, 499, row + 30);
        for (int x = column + 6; x < column + 200; x += 9) Block(x, row + 3, x + 3, row + 3);
        player.Bottom = new Vector2(Start.X, (row + 4) * 16f);
        Begin("R"); Tick(150);
        Check(Dashing && player.Center.X > Start.X + 1900f, "one block bumps do not stop it");
        for (int offset = 0; offset < 16; offset++)
        {
            Reset();
            Block(column + 20, row, 499, row + 30);
            player.Bottom = new Vector2(Start.X, row * 16f + offset + 0.4f);
            Begin("R"); Tick(60);
            Check(Dashing && Math.Abs(player.Bottom.Y - row * 16f) < 0.01f, $"flying at a ledge {offset}.4 below its edge climbs it");
        }
        Reset();
        Block(0, row + 4, 499, row + 30);
        player.Bottom = new Vector2(Start.X, (row + 4) * 16f);
        Begin("R"); Tick(60);
        Block((int)(player.Center.X / 16f) + 12, row + 1, (int)(player.Center.X / 16f) + 12, row + 3);
        for (int i = 0; i < 40 && Dashing; i++) Tick();
        Check(Crashed, "a wall does");

        Reset();
        Block(0, row + 30, 499, row + 40);
        for (int i = 0; i < 12; i++) { Block(column + 10 + i, row + 2 - i, column + 10 + i, row + 29); Block(column + 10 + i, row + 1 - i, column + 10 + i, row + 1 - i, TileID.Stone, SlopeType.SlopeDownRight); }
        player.Bottom = new Vector2(Start.X, (row + 2) * 16f);
        Begin("R"); Tick(20);
        Check(Dashing, "a slope does not stop it either");

        foreach (string keys in new[] { "U", "D" })
        {
            Reset();
            for (int y = -40; y <= 40; y += 5) if (y != 0) Block(column - 10, row + y, column + 10, row + y, TileID.Platforms);
            Begin(keys); Tick(40);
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
        Hold(""); Tick(5);
        Begin("L"); Tick();
        Check(Dashing && !player.immune, "the next dash works right away, but without immunity");
        Hold(""); Tick(120);
        body.Center = player.Center;
        Begin("L"); Tick();
        Check(player.immune, "until that has recharged");

        foreach (bool recharged in new[] { true, false })
        {
            Reset();
            Block(column + (recharged ? 140 : 20), row - 20, column + 150, row + 20);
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
            Hurt(new Vector2(4.5f * direction, -3.5f)); Tick();
            Check(Dashing && player.velocity.X > Speed - 0.1f, "a normal hit does not even slow it down");
            Hurt(new Vector2(10.5f * direction, -7.5f));
            Check(!Dashing && player.velocity == new Vector2(10.5f * direction, -7.5f), "the game's strong knockback ends it and throws the player");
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
        Hold(""); Tick();
        Check(saria.CantAttackTimer > 110, "nor for a while after it");
        Vector2 stays = body.Center;
        Begin("R"); Tick(3); Hold(""); Tick(3); stays = body.Center; player.Center += new Vector2(300f, 0f); Tick();
        Check(body.Center == stays, "afterwards she is free again");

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
        Block(0, row + 3, 499, row + 30);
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

        // A crash.
        Reset();
        damageDone.Clear(); timesHit.Clear();
        Block((int)(Start.X / 16f) + 30, row - 20, (int)(Start.X / 16f) + 34, row + 20);
        for (int i = 0; i < 12; i++) Enemy(i + 1, Start + new Vector2(340f + i % 4 * 25f, 95f + i / 4 * 10f));
        Begin("R");
        while (!Crashed) Tick();
        damageDone.Clear(); timesHit.Clear();
        Tick(10);
        Check(timesHit.Count is >= 4 and <= 8 && damageDone.Values.All(d => d == 25), $"a crash bursts into small bolts at the enemies around: {timesHit.Count}");
        int after = timesHit.Values.Sum();
        Tick(60);
        Check(timesHit.Values.Sum() == after, "once");
    }

    // On another player's machine the ball moves the player.
    private static void CheckOtherMachine()
    {
        Reset();
        Begin("R"); Tick(12);
        var stream = new MemoryStream();
        Enemy(1, player.Center + new Vector2(0f, 100f));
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
        void Other(int ticks) { for (int i = 0; i < ticks; i++) { ball.ModProjectile.AI(); dash.PreUpdateMovement(); player.DryCollision(false, false); dash.PostUpdate(); } }
        ball.ai[0] = 3f;
        Other(15);
        Check(Dashing && player.velocity.Y < -Speed + 0.1f, "the ball makes them dash the same way");
        ball.ai[0] = 5f;
        Vector2 at = player.position;
        Other(100);
        Check(Crashed && Vector2.Distance(player.position, at) < 2f, "hang in a crash for as long as the owner does");
        Check(ball.localAI[0] <= 101f, "the burst starts there from the beginning too");
        ball.ModProjectile.Kill(0);
        Check(!Crashed && !Dashing, "and stop when it is gone");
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
        var sariaContent = new Saria();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(ballContent, new Projectile { type = BallType });
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(boltContent, new Projectile { type = BoltType });
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(sariaContent, new Projectile { type = SariaType });
        Register(ballContent); Register(boltContent); Register(sariaContent);
        var cooldown = new ElectricDashDeBuff();
        typeof(ModBuff).GetProperty("Type", All).SetValue(cooldown, CooldownBuff);
        Register(cooldown);

        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", All, null, new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2),
            typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> create = (source, position, velocity, type, damage, knockback, owner, ai0, ai1) =>
        {
            int slot = Array.FindIndex(GameMain.projectile, p => !p.active);
            ModProjectile content = type == BallType ? new SariaElectroBall() : new SariaDashBolt();
            var shot = new Projectile { whoAmI = slot, identity = slot, active = true, owner = owner, type = type, damage = type == BallType ? 100 : damage };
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
        HookEndpointManager.Add(electrify, noBuffs);
        try
        {
            CheckInput();
            CheckDirections();
            CheckTerrain();
            CheckImmunityAndKnockback();
            CheckSaria();
            CheckEnemies();
            CheckOtherMachine();
        }
        finally { HookEndpointManager.Remove(spawn, create); HookEndpointManager.Remove(baseDamage, keepDamage); HookEndpointManager.Remove(electrify, noBuffs); }
        Console.WriteLine($"PASS: {checks} electric dash checks.");
    }
}
