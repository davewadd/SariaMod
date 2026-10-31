using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Items.Ruby;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static class RubySeekerRuntimeLoader
{
    public static int Main()
    {
        string install = @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string file = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return file == null ? null : context.LoadFromAssemblyPath(file);
        };
        try { Run(); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run() => RubySeekerRuntimeTests.Run();
}

internal static class RubySeekerRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Planner = typeof(RubyPsychicSeeker).Assembly.GetType("SariaMod.Items.Ruby.SariaFireShotPlanner", true);
    private static int checks, explosions;
    private static Player player;
    private static FairyPlayer fairy;
    private static Explosion lastExplosion;
    private static object Call(object value, string name, params object[] args) => value.GetType().GetMethod(name, All).Invoke(value, args);
    private static object PlanCall(string name, params object[] args) => Planner.GetMethod(name, All).Invoke(null, args);
    private static T Get<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static void Set(object value, string name, object data) => value.GetType().GetField(name, All).SetValue(value, data);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + message);
        checks++; Console.WriteLine("PASS: " + message);
    }
    private static void Register<T>(T content) where T : class
        => typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true).MakeGenericType(typeof(T))
            .GetProperty("Instance", All).SetValue(null, content);
    private static T Attach<T>(int slot, int type) where T : ModProjectile, new()
    {
        var result = new T();
        var projectile = new Projectile { whoAmI = slot, identity = slot + 100, owner = 0, type = type, active = true, width = 30, height = 30 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(result, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, result);
        projectile.Center = new Vector2(1000);
        GameMain.projectile[slot] = projectile;
        return result;
    }
    private static void RegisterProjectile<T>(int type) where T : ModProjectile, new()
    {
        T instance = Attach<T>(999, type); Register(instance); instance.Projectile.active = false;
    }
    private static void ResetWorld()
    {
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
        GameMain.tileSolid[TileID.Stone] = true;
        for (int i = 0; i < GameMain.maxNPCs; i++) GameMain.npc[i] = new NPC();
    }
    private static void Wall(int column, int bottom = 200)
    {
        for (int y = 1; y <= bottom; y++) { Tile tile = GameMain.tile[column, y]; tile.HasTile = true; tile.TileType = TileID.Stone; }
    }
    private static NPC Enemy(int slot, Vector2 center)
    {
        var npc = new NPC { whoAmI = slot, active = true, type = NPCID.Zombie, width = 24, height = 40, life = 100, lifeMax = 100 };
        npc.Center = center; GameMain.npc[slot] = npc; return npc;
    }
    private static bool Plan(Vector2 origin, Vector2 velocity, Vector2? command, out Vector2 destination, int lifetime = 200, float speed = 8f)
    {
        object[] args = { origin, velocity, player.Center, lifetime, speed, command, null };
        bool valid = (bool)PlanCall("TryPlan", args);
        destination = Get<Vector2>(args[6], "Destination");
        Console.WriteLine($"Plan: origin={origin} velocity={velocity} requested={command} valid={valid} destination={destination}");
        return valid;
    }
    internal static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        GameMain.dedServ = true; GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.SinglePlayer;
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();
        player = new Player { whoAmI = 0, active = true, MinionAttackTargetNPC = -1 };
        player.Center = new Vector2(1000); GameMain.player[0] = player;
        fairy = new FairyPlayer(); Register(fairy);
        typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { fairy });
        var up = new StatRaise(); typeof(ModBuff).GetProperty("Type", All).SetValue(up, BuffID.WellFed); Register(up);
        var down = new StatLower(); typeof(ModBuff).GetProperty("Type", All).SetValue(down, BuffID.Weak); Register(down);
        RegisterProjectile<Explosion>(802); RegisterProjectile<Explosion2>(803); RegisterProjectile<Explosion3>(804);
        RegisterProjectile<Flame>(805); RegisterProjectile<RubyPsychicSeeker>(806);
        ResetWorld(); CheckGeometry(); CheckPlanning(); CheckMovementAndCommands();
        Console.WriteLine($"Passed {checks} Ruby seeker runtime checks.");
    }
    private static void CheckGeometry()
    {
        Vector2 origin = new Vector2(1000), target = new Vector2(1400, 1000);
        Check((Vector2)PlanCall("VisibleDestination", origin, target) == target, "open paths preserve the requested destination");
        Wall(70);
        Vector2 stop = (Vector2)PlanCall("VisibleDestination", origin, target);
        Check(stop.X >= 1104 && stop.X < 1107 && stop.Y == origin.Y, "the full seeker body stops on the near side of a wall");
        Check(Collision.TileCollision(origin - new Vector2(15), stop - origin, 30, 30, true, true).X >= stop.X - origin.X - 1,
            "Terraria tile collision agrees that the assigned wall-side position is reachable");
        Check(!(bool)PlanCall("IsClear", new Vector2(1128, 1000)), "a point inside solid tiles cannot be assigned");
        Check(!(bool)PlanCall("IsClear", new Vector2(float.NaN, 1000)) && !(bool)PlanCall("IsClear", new Vector2(-100, 1000)),
            "invalid coordinates and world edges cannot become destinations");
        for (int y = 1; y <= 200; y++) { Tile tile = GameMain.tile[70, y]; tile.IsActuated = true; }
        Check((Vector2)PlanCall("VisibleDestination", origin, target) == target, "actuated tiles remain passable");
        ResetWorld(); Wall(70);
        Tile gap = GameMain.tile[70, 62]; gap.HasTile = false;
        Vector2 gapOrigin = new Vector2(1000, 1000);
        Vector2 slitStop = (Vector2)PlanCall("VisibleDestination", gapOrigin, target);
        Console.WriteLine($"Slit fixture: openTile={!GameMain.tile[70,62].HasTile} nativeSight={Collision.CanHitLine(gapOrigin,1,1,target,1,1)} stop={slitStop}");
        Check(!GameMain.tile[70,62].HasTile && slitStop.X < 1120,
            "a one-tile slit is rejected when the 30-pixel seeker cannot fit");
        ResetWorld();
    }
    private static void CheckPlanning()
    {
        Vector2 origin = new Vector2(1000);
        Check(!Plan(origin, Vector2.Zero, null, out _), "Saria does not attack with no target");
        Enemy(0, new Vector2(1400, 1000));
        Check(Plan(origin, Vector2.Zero, null, out Vector2 direct) && direct.X == 1400, "an open enemy receives a direct destination");
        Wall(70);
        Check(Plan(origin, Vector2.Zero, null, out Vector2 nearWall) && nearWall.X < 1120,
            "Saria selects a visible wall-side blast that can reach an enemy behind the wall");
        GameMain.npc[0].Center = new Vector2(1700, 1000);
        Check(!Plan(origin, Vector2.Zero, null, out _), "a wall more than one blast radius from the enemy is not a useful automatic shot");
        Enemy(1, new Vector2(900, 1200));
        Check(Plan(origin, Vector2.Zero, null, out Vector2 fallback) && fallback.X == 900,
            "an unreachable enemy does not prevent Saria from choosing a reachable enemy");
        ResetWorld();
        Enemy(0, new Vector2(1650,1000));
        for (int y = 60; y <= 64; y++) { Tile tile = GameMain.tile[70,y]; tile.HasTile = true; tile.TileType = TileID.Stone; }
        Check(Plan(origin, Vector2.Zero, null, out Vector2 besideObstacle)
            && Math.Abs(besideObstacle.Y-origin.Y) > 20
            && Vector2.Distance((Vector2)PlanCall("VisibleDestination",origin,besideObstacle),besideObstacle) < 0.1f,
            "a visible blast position beside a short obstruction reaches an enemy the centerline shot misses");
        var radiusBlast = Attach<Explosion>(12,802); radiusBlast.SetDefaults(); radiusBlast.Projectile.Center = besideObstacle;
        Check(radiusBlast.Colliding(radiusBlast.Projectile.Hitbox,GameMain.npc[0].Hitbox) == true,
            "the alternate shot is inside the actual eruption damage circle");
        radiusBlast.Projectile.active = false;
        ResetWorld(); Wall(70); Enemy(0,new Vector2(1515,1000));
        Check(Plan(origin,Vector2.Zero,null,out _), "the outer edge of the existing 400-pixel blast radius counts as reachable");
        GameMain.npc[0].Center = new Vector2(1519,1000);
        Check(!Plan(origin,Vector2.Zero,null,out _), "a target just beyond the damage circle is not falsely advertised as reachable");
        ResetWorld(); Enemy(0,new Vector2(1100,1000)).velocity = new Vector2(80,0);
        Check(Plan(origin,Vector2.Zero,null,out Vector2 fastTarget) && fastTarget.X == 1100,
            "an excessive short lead cannot hide a currently reachable enemy");
        ResetWorld();
        foreach (float speed in new[] { 5f, 8f, 10f })
        {
            Check(Plan(origin, Vector2.Zero, new Vector2(3000, 1000), out Vector2 capped, speed: speed),
                "a distant command is bounded by the actual lifetime at steering speed " + speed);
            Vector2 position = origin, velocity = Vector2.Zero;
            int tick = 0;
            for (; tick < 199 && Vector2.DistanceSquared(position, capped) > 4; tick++)
            {
                velocity = (Vector2)PlanCall("SteeringVelocity", position, velocity, capped, speed); position += velocity;
            }
            Check(tick < 199 && position.X < 3000, "the bounded destination is reached before timeout at speed " + speed);
        }
        Wall(70);
        Check(!Plan(new Vector2(1102, 1000), new Vector2(10, 0), new Vector2(1102, 900), out _),
            "a turn with unsafe sideways momentum is rejected");
        ResetWorld();
        Wall(70);
        for (int i = 0; i < 12; i++) Enemy(i,new Vector2(1700,950+i*8));
        object[] stress = { origin,Vector2.Zero,player.Center,200,8f,null,null };
        for (int i = 0; i < 8; i++) PlanCall("TryPlan",stress);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 120; i++) PlanCall("TryPlan",stress);
        watch.Stop();
        Console.WriteLine($"Planner stress: 12 obstructed enemies, 120 planning passes, meanMs={watch.Elapsed.TotalMilliseconds/120:0.000}");
        ResetWorld();
    }
    private static void CheckMovementAndCommands()
    {
        var saria = Attach<Saria>(1, 807); saria.Transform = 2; saria.Projectile.frame = 48;
        var seeker = Attach<RubyPsychicSeeker>(2, 806); seeker.SetDefaults(); seeker.Projectile.Center = new Vector2(1000);
        Check(seeker.Projectile.tileCollide && seeker.Projectile.timeLeft == 200 && seeker.Projectile.width == 30,
            "tile collision is enabled without changing size or lifetime");
        Enemy(0, new Vector2(1300, 1000));
        Call(seeker, "UpdateDirectedMovement", player);
        Check(seeker.Projectile.velocity == Vector2.Zero, "the seeker does not autonomously home on an enemy without a Saria command");
        Call(seeker, "SetDestination", saria.Projectile, new Vector2(1300, 1000), true);
        Call(seeker, "UpdateDirectedMovement", player);
        Check(seeker.Projectile.velocity == new Vector2(0.4f, 0), "the first movement step preserves the original speed and inertia");
        Wall(70);
        Call(seeker, "SetDestination", saria.Projectile, new Vector2(1400, 1000), true);
        Check(Get<Vector2>(seeker, "destination").X == 1300, "commands behind newly blocked terrain cannot replace the assigned spot");
        ResetWorld();
        GameMain.myPlayer = 1;
        Call(seeker, "SetDestination", saria.Projectile, new Vector2(1000, 1300), true);
        Check(Get<Vector2>(seeker, "destination").X == 1300, "remote clients cannot issue destination commands");
        GameMain.myPlayer = 0;
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) seeker.SendExtraAI(writer);
            stream.Position = 0;
            var replica = Attach<RubyPsychicSeeker>(3, 806); replica.SetDefaults(); replica.Projectile.ai[1] = 1;
            using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true)) replica.ReceiveExtraAI(reader);
            Check(Get<Vector2>(replica, "destination") == Get<Vector2>(seeker, "destination") && (bool)Call(replica, "IsDirectedBy", saria.Projectile),
                "multiplayer replicas retain the assigned destination and directing Saria identity");
            saria.Projectile.identity++;
            Check(!(bool)Call(replica, "IsDirectedBy", saria.Projectile), "a reused Saria slot cannot take over an old seeker");
            saria.Projectile.identity--; replica.Projectile.active = false;
        }
        Wall(70);
        seeker.Projectile.Center = new Vector2(1400, 1000);
        seeker.Projectile.velocity = Vector2.Zero;
        Enemy(0, new Vector2(1650, 1000));
        object[] aiming = { false, false, Vector2.Zero, false };
        Call(saria, "SelectFireSeekerTarget", aiming);
        Check((bool)aiming[1] && Get<Vector2>(seeker, "destination") == GameMain.npc[0].Center,
            "Saria updates the existing seeker from its own side of the wall, rather than tracing from herself");
        Set(saria, "firePlanTick", ulong.MaxValue);
        aiming = new object[] { true, true, new Vector2(1000, 1000), false };
        Call(saria, "SelectFireSeekerTarget", aiming);
        Check(Get<Vector2>(seeker, "destination").X > 1136 && Get<Vector2>(seeker, "destination").X < 1153,
            "a new manual direction also stops at the wall visible from the seeker's current position");
        Check(!Get<bool>(seeker,"detonateOnArrival"), "Saria marks manual guide destinations as waiting points rather than detonation commands");
        int width = 1, height = 1; bool fallThrough = false; Vector2 centerFraction = new Vector2(0.5f);
        Check(seeker.TileCollideStyle(ref width, ref height, ref fallThrough, ref centerFraction)
            && width == 30 && height == 30 && fallThrough,
            "the engine uses the same full body and passable platforms as the planner");
        Set(saria, "fireCommandedPoint", null);
        Set(saria, "fireHasManualGuide", false);
        ResetWorld();
        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2),
            typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) });
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> emit = (_, pos, velocity, type, damage, kb, owner, ai0, ai1) =>
        {
            if (type == 806)
            {
                seeker = Attach<RubyPsychicSeeker>(2, 806); seeker.SetDefaults(); seeker.Projectile.Center = pos;
                seeker.Projectile.ai[0] = ai0; seeker.Projectile.ai[1] = ai1; return 2;
            }
            Check(type == 802, "the seeker uses its existing Explosion type");
            explosions++; lastExplosion = Attach<Explosion>(10, 802); lastExplosion.SetDefaults();
            lastExplosion.Projectile.Center = pos; lastExplosion.Projectile.velocity = velocity; lastExplosion.Projectile.ai[1] = ai1;
            return 10;
        };
        Action<Projectile> die = p => { if (!p.active) return; p.active = false; p.ModProjectile?.Kill(p.timeLeft); };
        MethodInfo kill = typeof(Projectile).GetMethod("Kill", All);
        HookEndpointManager.Add(spawn, emit); HookEndpointManager.Add(kill, die);
        try
        {
            seeker.Projectile.active = false;
            Enemy(0, new Vector2(1400, 1000)); Wall(70);
            Call(saria, "TryFireRubySeeker");
            Check(seeker.Projectile.active && Get<bool>(seeker, "hasDestination") && Get<Vector2>(seeker, "destination").X < 1120,
                "Saria's real firing method creates a seeker with a validated wall-side destination");
            bool safe = true;
            for (int tick = 0; tick < 200 && seeker.Projectile.active; tick++)
            {
                Call(seeker, "UpdateDirectedMovement", player);
                if (!seeker.Projectile.active) break;
                Vector2 permitted = Collision.TileCollision(seeker.Projectile.position, seeker.Projectile.velocity, 30, 30, true, true);
                safe &= Vector2.DistanceSquared(permitted, seeker.Projectile.velocity) < 0.01f;
                seeker.Projectile.position += permitted; seeker.Projectile.timeLeft--;
            }
            Check(safe && !seeker.Projectile.active && explosions == 1 && lastExplosion.Projectile.Center.X < 1120,
                "the seeker follows the assigned position without tile penetration and detonates there once");
            Check(Get<bool>(lastExplosion, "StationarySeekerBlast") && lastExplosion.Projectile.velocity == Vector2.Zero,
                "the blast remains at its impact point instead of homing through the wall");
            Check(lastExplosion.Colliding(lastExplosion.Projectile.Hitbox, GameMain.npc[0].Hitbox) == true,
                "the unchanged circular explosion reaches the nearby enemy from the wall");
            using (var stream = new MemoryStream())
            {
                Set(lastExplosion, "HitBomb", 7);
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) lastExplosion.SendExtraAI(writer);
                stream.Position = 0; var replica = Attach<Explosion>(11, 802);
                using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true)) replica.ReceiveExtraAI(reader);
                Check(Get<bool>(replica, "StationarySeekerBlast") && Get<int>(replica, "HitBomb") == 7,
                    "blast anchoring and existing integer state round-trip through multiplayer sync");
                replica.Projectile.active = false;
            }
            lastExplosion.Projectile.active = false;
            var collision = Attach<RubyPsychicSeeker>(4, 806); collision.SetDefaults(); collision.Projectile.Center = new Vector2(1105, 1000);
            fairy.SariaUpgrade10 = true;
            if (collision.OnTileCollide(new Vector2(4, 0))) collision.Projectile.Kill();
            collision.Kill(0);
            Check(explosions == 2 && lastExplosion.Projectile.ai[1] == 1,
                "tile collision runs the existing death explosion once and preserves cluster upgrade damage behavior");
            lastExplosion.Projectile.active = false;
            GameMain.myPlayer = 1;
            var remote = Attach<RubyPsychicSeeker>(5, 806); remote.SetDefaults(); remote.Kill(0); remote.Kill(0);
            Check(explosions == 2, "remote death callbacks do not duplicate the owner's explosion");
            GameMain.myPlayer = 0;
            ResetWorld();
            Set(saria,"fireCommandedPoint",new Vector2(1220,1000)); Set(saria,"fireHasManualGuide",true);
            Call(saria,"TryFireRubySeeker");
            Check(!Get<bool>(seeker,"detonateOnArrival"), "newly fired manual seekers also wait when they arrive");
            seeker.Projectile.Center = Get<Vector2>(seeker,"destination");
            for (int i = 0; i < 20; i++) Call(seeker,"UpdateDirectedMovement",player);
            Check(seeker.Projectile.active && seeker.Projectile.velocity == Vector2.Zero && explosions == 2,
                "arrival at the manual marker stops the seeker without producing an eruption");
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream,System.Text.Encoding.UTF8,true)) seeker.SendExtraAI(writer);
                stream.Position = 0; var replica = Attach<RubyPsychicSeeker>(7,806); replica.SetDefaults();
                using (var reader = new BinaryReader(stream,System.Text.Encoding.UTF8,true)) replica.ReceiveExtraAI(reader);
                Check(!Get<bool>(replica,"detonateOnArrival"), "manual waiting behavior survives multiplayer synchronization");
                replica.Projectile.active = false;
            }
            Call(seeker,"SetDestination",saria.Projectile,seeker.Projectile.Center+new Vector2(0,100),false);
            Call(seeker,"UpdateDirectedMovement",player);
            Check(seeker.Projectile.active && seeker.Projectile.velocity.Y > 0, "a waiting seeker resumes its original steering toward the next manual point");
            seeker.Projectile.Center = Get<Vector2>(seeker,"destination");
            Call(seeker,"SetDestination",saria.Projectile,seeker.Projectile.Center,true);
            Call(seeker,"UpdateDirectedMovement",player);
            Check(!seeker.Projectile.active && explosions == 3, "an automatic blast command can replace a manual waiting command at the same position");
            lastExplosion.Projectile.active = false;
            var timed = Attach<RubyPsychicSeeker>(8,806); timed.SetDefaults();
            Call(timed,"SetDestination",saria.Projectile,timed.Projectile.Center,false); timed.Projectile.Kill();
            Check(explosions == 4, "manual guidance retains the normal expiry and death explosion path");
            lastExplosion.Projectile.active = false;
            var manualCollision = Attach<RubyPsychicSeeker>(9,806); manualCollision.SetDefaults();
            Call(manualCollision,"SetDestination",saria.Projectile,manualCollision.Projectile.Center,false);
            Call(manualCollision,"UpdateDirectedMovement",player);
            bool waiting = manualCollision.Projectile.active && explosions == 4;
            if (manualCollision.OnTileCollide(new Vector2(3,2))) manualCollision.Projectile.Kill();
            manualCollision.Kill(0);
            Check(waiting && !manualCollision.Projectile.active && explosions == 5,
                "a manual seeker waits at its marker but still detonates exactly once on actual tile collision");
            foreach (string surface in new[] { "wall", "floor", "ceiling" })
            {
                ResetWorld(); lastExplosion.Projectile.active = false;
                Vector2 requested;
                if (surface == "wall") { Wall(70); requested = new Vector2(1400,1000); }
                else
                {
                    int row = surface == "floor" ? 70 : 55;
                    for (int x = 1; x <= 200; x++) { Tile tile = GameMain.tile[x,row]; tile.HasTile = true; tile.TileType = TileID.Stone; }
                    requested = new Vector2(1000,surface == "floor" ? 1400 : 700);
                }
                var touching = Attach<RubyPsychicSeeker>(9,806); touching.SetDefaults(); touching.Projectile.Center = new Vector2(1000);
                Check(Plan(touching.Projectile.Center,Vector2.Zero,requested,out Vector2 contactPoint),
                    "manual guidance can plan a reachable point against a "+surface);
                Call(touching,"SetDestination",saria.Projectile,contactPoint,false);
                int count = explosions;
                int elapsed = 0;
                for (; elapsed < 180 && touching.Projectile.active; elapsed++)
                {
                    Call(touching,"UpdateDirectedMovement",player);
                    if (!touching.Projectile.active) break;
                    Vector2 velocity = touching.Projectile.velocity;
                    Vector2 allowed = Collision.TileCollision(touching.Projectile.position,velocity,30,30,true,true);
                    touching.Projectile.position += allowed;
                    if (allowed != velocity && touching.OnTileCollide(velocity)) touching.Projectile.Kill();
                }
                Console.WriteLine($"Manual terrain contact: surface={surface}, destination={contactPoint}, center={touching.Projectile.Center}, ticks={elapsed}, active={touching.Projectile.active}");
                Check(!touching.Projectile.active && explosions == count+1
                    && Vector2.Distance(touching.Projectile.Center,contactPoint) <= 1.1f,
                    "a manually guided seeker erupts at the "+surface+" without waiting for expiry or a synthetic collision callback");
            }
            ResetWorld(); lastExplosion.Projectile.active = false;
            var boundary = Attach<RubyPsychicSeeker>(9,806); boundary.SetDefaults(); boundary.Projectile.Center = new Vector2(1105,1000);
            Call(boundary,"SetDestination",saria.Projectile,boundary.Projectile.Center,false); Wall(70);
            int boundaryCount = explosions; Call(boundary,"UpdateDirectedMovement",player);
            Check(!boundary.Projectile.active && explosions == boundaryCount+1,
                "a stationary manual seeker already touching a wall detonates on its next update");
            ResetWorld(); lastExplosion.Projectile.active = false;
            Set(saria,"fireCommandedPoint",null); Set(saria,"fireHasManualGuide",false);
            Enemy(0,new Vector2(1400,1000));
            Check((bool)Call(saria,"PrepareFireSeekerAttack"), "attack entry commits a reachable shot before beginning its windup");
            GameMain.npc[0].active = false;
            Check((bool)Call(saria,"TryFireRubySeeker") && seeker.Projectile.active
                && Get<Vector2>(seeker,"destination") == new Vector2(1400,1000),
                "losing acquisition during windup still launches the committed, revalidated shot");
            seeker.Projectile.active = false;
            Check(!(bool)Call(saria,"PrepareFireSeekerAttack") && !(bool)Call(saria,"TryFireRubySeeker"),
                "an empty automatic cast is rejected and cannot reuse an earlier cast's destination");
            Enemy(0,new Vector2(1400,1000));
            saria.Projectile.spriteDirection = 1; saria.Projectile.scale = 1f;
            Tile besideHand = GameMain.tile[61,62]; besideHand.HasTile = true; besideHand.TileType = TileID.Stone;
            Check(!(bool)PlanCall("IsClear",saria.Projectile.Center)
                && (bool)Call(saria,"PrepareFireSeekerAttack") && (bool)Call(saria,"TryFireRubySeeker")
                && (bool)PlanCall("IsClear",seeker.Projectile.Center),
                "a clear extended hand can launch even when Saria's body overlaps terrain");
            ResetWorld();
        }
        finally { HookEndpointManager.Remove(spawn, emit); HookEndpointManager.Remove(kill, die); }
    }
}
