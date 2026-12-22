using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items.Strange;
using SariaMod.Items.Topaz;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static class SariaLightningRuntimeLoader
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
    private static void Run() => SariaLightningRuntimeTests.Run();
}

internal static class SariaLightningRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static readonly Type Planner = typeof(SariaLightningStrike).Assembly.GetType("SariaMod.Items.Topaz.SariaLightningPlanner", true);
    private static readonly Type Arc = Planner.Assembly.GetType("SariaMod.Items.Topaz.SariaLightningArc", true);
    private static readonly Type Branches = Planner.Assembly.GetType("SariaMod.Items.Topaz.SariaLightningBranches", true);
    private const float JagWidth = 14f;
    private static readonly float MaxLength = (float)Planner.GetField("MaxLength", All).GetRawConstantValue();
    private static int checks;

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + message);
        checks++;
    }

    private static void World()
    {
        GameMain.maxTilesX = 384; GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)384, (ushort)256 }, null);
        GameMain.tileSolid[TileID.Stone] = GameMain.tileSolid[TileID.Platforms] = GameMain.tileSolid[TileID.ClosedDoor] = true;
        GameMain.tileSolidTop[TileID.Platforms] = true;
        for (int i = 0; i <= GameMain.maxNPCs; i++) GameMain.npc[i] = new NPC { whoAmI = i };
    }

    private static void Block(int left, int top, int right, int bottom, ushort type = TileID.Stone)
    {
        for (int x = left; x <= right; x++)
        for (int y = top; y <= bottom; y++) { Tile tile = GameMain.tile[x, y]; tile.HasTile = true; tile.TileType = type; }
    }

    private static NPC Enemy(int slot, float x, float y, int size = 32)
    {
        var npc = new NPC { whoAmI = slot, active = true, life = 100, lifeMax = 100, damage = 10, width = size, height = size, type = NPCID.Zombie };
        npc.Center = new Vector2(x, y);
        GameMain.npc[slot] = npc;
        return npc;
    }

    private static Vector2[] Plan(Vector2 origin, Vector2? range = null, int facing = 0)
    {
        object[] args = { origin, range ?? origin, facing, null };
        return (bool)Planner.GetMethod("TryPlan", All).Invoke(null, args) ? Points(args[3]) : null;
    }

    private static Vector2[] PlanTo(Vector2 origin, Vector2 target, bool mustReach = false)
    {
        object[] args = { origin, new Rectangle((int)target.X - 1, (int)target.Y - 1, 2, 2), mustReach, null };
        return (bool)Planner.GetMethod("TryPlanTo", All).Invoke(null, args) ? Points(args[3]) : null;
    }

    private static Vector2[] Points(object route) => (Vector2[])route.GetType().GetField("Points", All).GetValue(route);
    private static float Length(Vector2[] line) => line.Zip(line.Skip(1), Vector2.Distance).Sum();
    private static bool Hits(Vector2[] line, NPC npc)
        => line.Zip(line.Skip(1), (a, b) => (bool)Planner.GetMethod("Crosses", All).Invoke(null, new object[] { a, b, npc.Hitbox })).Any(hit => hit);

    private static bool StaysOutOfTiles(Vector2[] line)
    {
        for (int i = 1; i < line.Length; i++)
        {
            int steps = Math.Max(1, (int)(Vector2.Distance(line[i - 1], line[i]) / 2f));
            for (int s = 0; s <= steps; s++)
                if (Collision.SolidCollision(Vector2.Lerp(line[i - 1], line[i], s / (float)steps) - Vector2.One, 2, 2)) return false;
        }
        return true;
    }

    private static bool EndsAtTiles(Vector2[] line)
    {
        Vector2 ahead = (line[^1] - line[^2]).SafeNormalize(Vector2.Zero) * 16f;
        return Collision.SolidCollision(line[^1] + ahead - new Vector2(8f), 16, 16);
    }

    private static Vector2[] Jag(Vector2[] route, int seed)
        => (Vector2[])Arc.GetMethod("Jag", All).Invoke(null, new object[] { route, new UnifiedRandom(seed), 24f, JagWidth });

    private static float DistanceTo(Vector2[] line, Vector2 point)
    {
        float closest = float.MaxValue;
        for (int i = 1; i < line.Length; i++)
        {
            Vector2 piece = line[i] - line[i - 1];
            float along = MathHelper.Clamp(Vector2.Dot(point - line[i - 1], piece) / Math.Max(0.0001f, piece.LengthSquared()), 0f, 1f);
            closest = Math.Min(closest, Vector2.Distance(point, line[i - 1] + piece * along));
        }
        return closest;
    }

    private static (Vector2[] points, float root, (byte owner, short identity)[] projectiles)[] Split(Vector2[] strike, int seed)
        => ((Array)Branches.GetMethod("Find", All).Invoke(null, new object[] { strike, 5, new UnifiedRandom(seed) })).Cast<object>().Select(branch =>
        {
            object Get(string name) => branch.GetType().GetField(name, All).GetValue(branch);
            return ((Vector2[])Get("Points"), (float)Get("Root"), ((byte, short)[])Get("Projectiles"));
        }).ToArray();

    private static Projectile Threat(int slot, float x, float y, Vector2 velocity = default)
    {
        var arrow = new Projectile { whoAmI = slot, active = true, hostile = true, owner = 255, identity = slot + 40, width = 10, height = 10, velocity = velocity };
        arrow.Center = new Vector2(x, y);
        return GameMain.projectile[slot] = arrow;
    }

    private static int CountHits(Vector2[] line) => GameMain.npc.Count(n => n.active && Hits(line, n));

    // No direction in a fine fan may reach more enemies than the one the planner takes.
    private static void CheckMostEnemies(Vector2 origin)
    {
        MethodInfo clear = Planner.GetMethod("FarthestClear", All);
        var random = new Random(11);
        int better = 0, several = 0, scenes = 0;
        for (int scene = 0; scene < 80; scene++)
        {
            World();
            if (scene % 2 == 1)
                for (int i = 0; i < 60; i++) { int x = random.Next(66, 130), y = random.Next(30, 95); if (x < 62 || y < 55 || y > 70 || x > 72) Block(x, y, x + random.Next(0, 5), y + random.Next(0, 3)); }
            for (int i = 0; i < 24; i++) Enemy(i, 1000f + random.Next(-700, 700), 1000f + random.Next(-350, 350), random.Next(16, 60));
            int best = 0;
            for (int step = 0; step < 720; step++)
            {
                Vector2 end = origin + (step * MathF.PI / 360f).ToRotationVector2() * MaxLength;
                end = (Vector2)clear.Invoke(null, new object[] { origin, end, 12 });
                best = Math.Max(best, GameMain.npc.Count(n => n.active && (float)Planner.GetMethod("Distance", All).Invoke(null, new object[] { origin, end, n.Hitbox }) <= 0f));
            }
            if (best == 0) continue;
            scenes++;
            Vector2[] line = Plan(origin);
            int hits = line == null ? 0 : CountHits(line);
            Check(hits >= best, $"scene {scene}: a line through {best} enemies exists, not only {hits}");
            if (hits > 1) several++;
            int throughMiddle = GameMain.npc.Where(n => n.active).Select(n => { Vector2 end = (Vector2)clear.Invoke(null, new object[] { origin, origin + Vector2.Normalize(n.Center - origin) * MaxLength, 12 }); return GameMain.npc.Count(m => m.active && (float)Planner.GetMethod("Distance", All).Invoke(null, new object[] { origin, end, m.Hitbox }) <= 0f); }).Max();
            if (best > throughMiddle) better++;
        }
        Check(scenes > 60 && several > 50, $"the scenes really test it: {scenes}, {several} with more than one enemy hit");
        Console.WriteLine($"Aim: {scenes} scenes, no better direction found. In {better} of them aiming at the middle of an enemy would have hit fewer.");
    }

    // Past its last enemy the line ends in a tile.
    private static void CheckEnd(Vector2 origin)
    {
        float range = (float)Planner.GetField("GroundRange", All).GetRawConstantValue();
        World();
        Block(40, 69, 200, 80);
        NPC enemy = Enemy(0, 1300f, 1000f), beside = Enemy(1, 1500f, 950f);
        Vector2[] line = Plan(origin);
        Check(EndsAtTiles(line) && StaysOutOfTiles(line) && Hits(line, enemy) && !Hits(line, beside), "the line ends in the ground");
        Check(line[^1].X > beside.Right.X && line[^1].X < beside.Right.X + 250f, "right after the last enemy it can reach, one just beside it included");
        beside.active = false;
        Check(Plan(origin)[^1].X < 1500f, "without that one it ends sooner");

        World();
        Enemy(0, 1300f, 1000f);
        Block(40, 62 + (int)(range / 16f) + 6, 230, 160);
        Check(Math.Abs(Length(Plan(origin)) - MaxLength) < 1f, "ground out of range does not pull it down");
        Block(150, 40, 152, 100);
        line = Plan(origin);
        Check(EndsAtTiles(line) && line[^1].X < 150 * 16f && line[^1].X > 150 * 16f - 20f, "it goes on until a tile comes in range, and takes that");

        World();
        enemy = Enemy(0, 1300f, 1000f);
        Block(84, 60, 86, 61);
        line = Plan(origin);
        Check(EndsAtTiles(line) && line[^1].X > enemy.Right.X && line[^1].X < 86 * 16f, "a tile right behind the enemy ends it there");
        Block(40, 50, 60, 70);
        World();
        Enemy(0, 1300f, 1000f);
        Block(66, 64, 74, 64);
        line = Plan(origin);
        Check(Hits(line, GameMain.npc[0]) && line[^1].X > 1300f, "a tile before the enemy does not stop it");
    }

    // Compares the distance from a piece of lightning to a hitbox with one measured in small steps.
    private static void CheckHitTest()
    {
        MethodInfo distance = Planner.GetMethod("Distance", All);
        var random = new Random(3);
        for (int i = 0; i < 4000; i++)
        {
            var box = new Rectangle(random.Next(900, 1100), random.Next(900, 1100), random.Next(4, 160), random.Next(4, 160));
            var from = new Vector2(random.Next(860, 1200), random.Next(860, 1200));
            Vector2 to = i % 50 == 0 ? from : from + new Vector2(random.Next(-60, 60), i % 7 == 0 ? 0f : random.Next(-60, 60));
            float measured = float.MaxValue;
            for (int step = 0; step <= 600; step++)
            {
                Vector2 spot = Vector2.Lerp(from, to, step / 600f);
                measured = Math.Min(measured, Vector2.Distance(spot, Vector2.Clamp(spot, box.TopLeft(), box.BottomRight())));
            }
            float exact = (float)distance.Invoke(null, new object[] { from, to, box });
            Check(Math.Abs(exact - measured) < 0.2f, $"the distance from {from} to {to} and {box} is {measured}, not {exact}");
        }
    }

    private static void CheckBranches()
    {
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();
        Vector2 start = new Vector2(1000f, 1000f), end = new Vector2(2200f, 1000f);
        float spacing = (float)Branches.GetField("MinSpacing", All).GetRawConstantValue();
        int most = (int)Branches.GetField("BranchCount", All).GetRawConstantValue();
        Check(most == 2, "two branches by default");

        // The distances below count from the edge of the damaging part, 10 units off the middle of the bolt.
        int near = 0, far = 0, struckAnyway = 0, flat = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            World();
            Vector2[] strike = Jag(new[] { start, end }, seed);
            Check(Split(strike, seed).Length == 0, "nothing near, no branch");
            Enemy(0, 1600f, 1000f);
            Check(Split(strike, seed).Length == 0, "an enemy the bolt goes through gets no branch");
            NPC beside = Enemy(0, 1600f, 1000f - 16f - 10f - 20f - JagWidth / 2f);
            var branches = Split(strike, seed);
            if (!Hits(strike, beside)) { if (branches.Length == 1) near++; } else struckAnyway++;
            foreach (var (points, root, _) in branches)
            {
                Check(strike.Contains(points[0]), "a branch starts at a point of the bolt");
                int at = Array.IndexOf(strike, points[0]);
                Vector2 into = Vector2.Normalize(strike[at] - strike[at - 1]), onward = Vector2.Normalize(strike[at + 1] - strike[at]);
                Check(Vector2.Dot(into, onward) < Math.Cos(MathHelper.ToRadians(19f)), "and that point is a bend");
                Check(points[^1].X > points[0].X + 5f, "it starts in the direction of the bolt");
                Check(Hits(points, beside), "it hits the enemy");
                Check(Math.Abs(Length(strike[..(at + 1)]) - root) < 0.5f, "it knows how far along the bolt it starts");
                if (DistanceTo(strike, points[1]) < 2f) flat++;
            }
            Enemy(0, 1600f, 1000f - 16f - 10f - 31f - JagWidth);
            if (Split(strike, seed).Length > 0) far++;
        }
        Check(near >= 50 - struckAnyway, $"an enemy 20 units off gets a branch: {near} of {60 - struckAnyway}");
        Check(far == 0, "one further than 30 units off never does");
        Check(flat <= 4, $"branches lead away from the bolt: {flat} do not");

        for (int seed = 0; seed < 40; seed++)
        {
            World();
            Vector2[] strike = Jag(new[] { start, end }, seed);
            for (int i = 0; i < 24; i++) Enemy(i, 1100f + i / 2 * 90f, i % 2 == 0 ? 955f : 1045f, 24);
            var branches = Split(strike, seed);
            Check(branches.Length == most, "a crowd along a long bolt gives both branches");
            Check(branches[1].root - branches[0].root >= Math.Max(spacing, Length(strike) / (most * 2)), "and they are spread out");
            var hit = branches.Select(b => GameMain.npc.Where(n => n.active && b.points.Any(p => n.Hitbox.Contains(p.ToPoint()))).ToArray()).ToArray();
            Check(!hit[0].Intersect(hit[1]).Any(), "they never go for the same enemy");

            World();
            Enemy(0, 1000f, 955f, 24);
            Check(Split(strike, seed).Length == 0, "an enemy behind the first bend gets none, a branch never starts backward");

            Vector2[] brief = Jag(new[] { start, start + new Vector2(spacing - 20f, 0f) }, seed);
            Check(Split(brief, seed).Length <= 1, "a short bolt has room for only one");
        }

        World();
        int turned = 0;
        for (int seed = 0; seed < 40; seed++)
        {
            World();
            Vector2[] strike = Jag(new[] { start, end }, seed);
            NPC first = Enemy(0, 1600f, 950f, 24), second = Enemy(1, 1560f, 860f, 24);
            if (Hits(strike, first)) continue;
            var branches = Split(strike, seed);
            if (branches.Length == 1 && Hits(branches[0].points, first) && Hits(branches[0].points, second)) turned++;
            Block(90, 56, 110, 56);
            foreach (var branch in Split(strike, seed)) Check(StaysOutOfTiles(branch.points) && !Hits(branch.points, second), "a branch does not go through tiles");
        }
        Check(turned >= 25, $"after its first enemy a branch turns back to one behind it: {turned} times");

        int arrows = 0;
        for (int seed = 0; seed < 40; seed++)
        {
            World();
            Vector2[] strike = Jag(new[] { start, end }, seed);
            Projectile arrow = Threat(3, 1600f, 965f, new Vector2(-2f, 0f));
            foreach (var (points, _, projectiles) in Split(strike, seed))
                if (projectiles.SequenceEqual(new[] { ((byte)255, (short)arrow.identity) })) arrows++;
            GameMain.netMode = NetmodeID.MultiplayerClient;
            int onServer = Split(strike, seed).Length;
            arrow.owner = 0;
            Check(Split(strike, seed).Length == 0, "one her barrier turned around is left alone");
            GameMain.netMode = NetmodeID.SinglePlayer;
            Check(Split(strike, seed).Length == onServer, "alone, enemy projectiles belong to the player as well");
            arrow.hostile = false; arrow.friendly = true;
            Check(Split(strike, seed).Length == 0, "a friendly projectile is left alone");
            GameMain.projectile[3] = new Projectile();
        }
        Check(arrows >= 30, $"an enemy projectile beside the bolt gets a branch: {arrows} of 40");

        // How long the search takes when a lot is going on.
        World();
        Vector2[] busy = Jag(new[] { start, start + new Vector2(MaxLength, 0f) }, 5);
        for (int i = 0; i < 100; i++) Enemy(i, 1050f + i * 18f, i % 2 == 0 ? 940f : 1060f, 24);
        for (int i = 0; i < 100; i++) Threat(i, 1050f + i * 18f, i % 2 == 0 ? 900f : 1100f);
        Split(busy, 1);
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 40; i++) Split(busy, i);
        Console.WriteLine($"Branches among 100 enemies and 100 projectiles: {watch.Elapsed.TotalMilliseconds / 40:F2} ms.");
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();
    }

    // The whole attack on the owner: the line, the frame of the strike, and what stops it.
    private static void CheckStrike(Saria saria, Projectile body, Vector2 origin, int strikeType, Action<Projectile> onSpawn)
    {
        const int Slot = 7;
        T Get<T>(object from, string name) => (T)from.GetType().GetField(name, All).GetValue(from);
        void Call(string name) => typeof(Saria).GetMethod(name, All).Invoke(saria, null);
        SariaLightningStrike Line(int frame)
        {
            body.Center = origin; body.ai[0] = 2f; body.frame = frame; saria.Transform = 3; saria.ChannelAttack = 0;
            var strike = new SariaLightningStrike();
            var shot = new Projectile { whoAmI = Slot, active = true, owner = 0, type = strikeType, timeLeft = 180, damage = 10 };
            shot.ai[1] = body.whoAmI;
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(strike, shot);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(shot, strike);
            GameMain.projectile[Slot] = shot;
            onSpawn(shot);
            Check((bool)typeof(Saria).GetMethod("PrepareLightningAttack", All).Invoke(saria, null), "she can start");
            Call("LaunchLightning");
            return strike;
        }
        bool Striking(SariaLightningStrike strike) => Get<Array>(strike, "arcs").Length > 0;
        Vector2[] Path(SariaLightningStrike strike) => Get<Vector2[]>(Get<Array>(strike, "arcs").GetValue(0), "Points");
        Vector2 Hand() => (Vector2)typeof(Saria).GetMethod("LightningHand", All).Invoke(saria, new object[] { body.spriteDirection });

        World();
        NPC enemy = Enemy(0, 1400f, 1000f);
        SariaLightningStrike line = Line(44);
        Vector2[] shape = Get<Vector2[]>(line, "line").ToArray();
        Check(shape.Length > 20 && shape[0] == Hand() && shape[0].X > origin.X + 40f, "the line starts at the hand of her outstretched arm and is jagged");
        for (body.frame = 44; body.frame < 50; body.frame++)
            for (int tick = 0; tick < 30; tick++) { line.AI(); Check(line.Projectile.active && !Striking(line), "however long the frames take, there is no strike before frame 50"); }
        Check(line.CanDamage() == false && line.Colliding(default, enemy.Hitbox) == false, "the line does no damage");

        body.Center = origin + new Vector2(-90f, 40f);
        Call("StrikeLightning");
        Vector2[] path = Path(line);
        Check(Striking(line) && path[0] == Hand() && path[0] != shape[0], "on frame 50 the strike starts at her hand, wherever she is by then");
        Check(path[^shape.Length..].SequenceEqual(shape), "and then follows the line in exactly the same shape");
        bool hit = false;
        body.frame = 51;
        for (int tick = 1; tick < 26; tick++)
        {
            line.AI();
            Check(line.Projectile.active, "the strike does not need her anymore");
            Check(Path(line) == Path(line) && Path(line)[^shape.Length..].SequenceEqual(shape), "it never changes its shape");
            if (line.CanDamage() == null && line.Colliding(default, enemy.Hitbox) == true) hit = true;
        }
        Check(hit, "it hits the enemy");
        line.AI();
        Check(!line.Projectile.active, "then it is gone");
        Call("StrikeLightning");

        line = Line(44);
        Call("StrikeLightning");
        Check(Path(line).Length <= shape.Length + 40 && Path(line)[0] == Hand(), "if she stood still the strike starts right on the line");

        // Following a moving player she would turn away while her arm is still out.
        bool Turn(int direction) => (bool)typeof(Saria).GetMethod("TrySetSariaDirection", All).Invoke(saria, new object[] { direction });
        void Tick(int ticks) => typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, (uint)GameMain.GameUpdateCount + (uint)ticks);
        foreach (int side in new[] { 1, -1 })
        {
            Tick(10);
            typeof(Saria).GetField("UniversalDirectionFlipCooldownTimer", All).SetValue(saria, 0);
            World();
            Enemy(0, origin.X + side * 400f, 1000f);
            body.spriteDirection = -side;
            line = Line(44);
            float start = Get<Vector2[]>(line, "line")[0].X;
            Check(body.spriteDirection == side && (start - origin.X) * side > 40f, "she turns to the line, and it starts at that hand");
            for (int tick = 0; tick < 36; tick++)
            {
                Tick(1);
                line.AI();
                Check(!Turn(-side) && body.spriteDirection == side, "while the line is there she cannot turn away");
            }
            body.frame = 50;
            Call("StrikeLightning");
            path = Path(line);
            Check(Math.Abs(path[0].X - start) < 2f, "the strike starts at the hand she points at the enemy with, right at the line");
            for (int tick = 0; tick < 24; tick++) { Tick(1); line.AI(); Check(!Turn(-side), "nor while the strike is there"); }
            Tick(3);
            Check(Turn(-side), "afterwards she turns as always");
        }

        // Steering her with the Link Cable stays in the player's hands.
        FieldInfo manual = typeof(Saria).GetField("_linkCableManual", All), input = typeof(Saria).GetField("_linkCableLastInput", All);
        manual.SetValue(saria, true); input.SetValue(saria, new Vector2(-1f, 0f));
        body.spriteDirection = -1;
        typeof(Saria).GetMethod("FaceLightning", All).Invoke(saria, new object[] { 1 });
        Check(body.spriteDirection == -1, "a player who steers her decides where she faces");
        manual.SetValue(saria, false); input.SetValue(saria, Vector2.Zero);
        Tick(3);
        body.spriteDirection = 1;

        World();
        NPC left = Enemy(0, 600f, 1000f), right = Enemy(1, 1400f, 1000f);
        Enemy(2, 700f, 1000f);
        line = Line(44);
        shape = Get<Vector2[]>(line, "line");
        Check(Hits(shape, left) && !Hits(shape, right) && shape[0].X < origin.X, "the side with more enemies wins, and the line starts from that hand");

        World();
        Enemy(0, 1400f, 1000f);
        line = Line(44);
        Block(60, 40, 60, 90);
        body.Center = origin + new Vector2(-120f, 0f);
        Call("StrikeLightning");
        Check(!line.Projectile.active && !Striking(line), "with tiles between her and the line the attack fails");

        foreach ((string what, Action interrupt) in new (string, Action)[]
        {
            ("another form", () => saria.Transform = 1), ("a stopped attack", () => body.ai[0] = 0f),
            ("a frame past the strike", () => body.frame = 51), ("her leaving", () => body.active = false),
        })
        {
            World();
            Enemy(0, 1400f, 1000f);
            line = Line(44);
            line.AI();
            Check(line.Projectile.active, "the line waits for her");
            interrupt();
            line.AI();
            Check(!line.Projectile.active, what + " removes the waiting line");
            body.active = true;
        }

        // A branch takes an enemy projectile away on whichever machine runs this.
        int destroyed = 0;
        for (int attempt = 0; attempt < 20; attempt++)
        {
            World();
            Enemy(0, 1700f, 1000f);
            line = Line(44);
            Projectile arrow = Threat(3, 1500f, 962f);
            Call("StrikeLightning");
            for (int tick = 0; tick < 10; tick++) line.AI();
            if (!arrow.active) destroyed++;
            GameMain.projectile[3] = new Projectile();
        }
        Check(destroyed >= 12, $"branches destroy enemy projectiles: {destroyed} of 20");

        CheckSpread();

        void CheckSpread()
        {
            // The bolt runs along y = 1000. Two hang on to an enemy on it, one behind the other. One more stands apart.
            Tick(10);
            World();
            NPC onBolt = Enemy(0, 1400f, 1000f, 40), touching = Enemy(1, 1405f, 965f, 40), behindIt = Enemy(2, 1410f, 930f, 40), apart = Enemy(3, 1410f, 860f, 40);
            NPC later = Enemy(4, 1430f, 1000f, 40), boss = Enemy(5, 1395f, 1034f, 40);
            boss.boss = true;
            foreach (NPC npc in new[] { onBolt, touching, behindIt, later, boss }) npc.velocity = new Vector2(3f, -2f);
            // A fixed straight bolt, so this does not depend on bends or branches.
            line = Line(44);
            typeof(SariaLightningStrike).GetField("line", All).SetValue(line, new[] { new Vector2(1050f, 1000f), new Vector2(1900f, 1000f) });
            Call("StrikeLightning");
            typeof(SariaLightningStrike).GetField("branches", All).SetValue(line, Array.CreateInstance(Get<Array>(line, "branches").GetType().GetElementType(), 0));
            typeof(SariaLightningStrike).GetMethod("BuildArcs", All).Invoke(line, null);
            var taken = new Dictionary<int, List<int>>();
            int zapTick = 0, lastDirect = 0;
            for (int tick = 1; tick < 26; tick++)
            {
                Tick(1);
                line.AI();
                if (line.CanDamage() == false) continue;
                foreach (NPC npc in GameMain.npc.Where(n => n.active && !taken.ContainsKey(n.whoAmI)).ToArray())
                {
                    if (line.CanHitNPC(npc) == false || line.Colliding(default, npc.Hitbox) != true) continue;
                    int damage = 100, side = 1; float push = 0f; bool crit = false;
                    line.ModifyHitNPC(npc, ref damage, ref push, ref crit, ref side);
                    taken[npc.whoAmI] = new List<int> { damage };
                    if (damage == 100) lastDirect = tick; else zapTick = tick;
                    // Dying from the hit must not save the ones holding on to it.
                    if (npc == onBolt) npc.active = false;
                }
            }
            int Damage(NPC npc) => taken.TryGetValue(npc.whoAmI, out List<int> hits) ? hits.Single() : 0;
            Check(Damage(onBolt) == 100 && Damage(later) == 100, "enemies on the bolt take full damage, also when they touch each other");
            Check(Damage(touching) == 50 && Damage(boss) == 50, "whoever touches one takes half, also when that one died");
            Check(Damage(behindIt) == 50, "and it runs on through the bundle, still half");
            Check(Damage(apart) == 0, "an enemy that touches nobody is left alone");
            Check(zapTick > lastDirect, "the bolt always comes first");
            Check(onBolt.velocity == Vector2.Zero && touching.velocity == Vector2.Zero && behindIt.velocity == Vector2.Zero, "all of them are stopped");
            Check(boss.velocity == new Vector2(3f, -2f), "but not a boss");
            Check(Get<Array>(line, "sparks").Length == 3, "each zap shows a spark");

            // A worm counts as one enemy.
            World();
            NPC head = Enemy(0, 1400f, 1000f, 30);
            for (int i = 0; i < 12; i++) Enemy(i, 1400f, 1000f + i * 20f, 30);
            for (int i = 0; i < 12; i++)
            {
                NPC piece = GameMain.npc[i];
                piece.aiStyle = 6; piece.type = NPCID.DevourerBody;
                piece.ai[1] = i - 1; piece.ai[0] = i + 1;
            }
            GameMain.npc[0].ai[1] = 0;
            NPC friend = Enemy(20, 1425f, 1080f, 30);
            Type spread = Planner.Assembly.GetType("SariaMod.Items.Topaz.SariaLightningSpread", true), record = spread.GetNestedType("Struck", All);
            var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(record));
            list.Add(Activator.CreateInstance(record, All, null, new object[] { GameMain.npc[4] }, null));
            int others = ((System.Collections.ICollection)spread.GetMethod("Find", All).Invoke(null, new object[] { list, new UnifiedRandom(1) })).Count;
            Check(others == 1, $"a struck worm passes it to the enemy next to it, not to its own body: {others}");

            World();
            for (int i = 0; i < 200; i++) Enemy(i, 1400f + i % 20 * 12f, 1000f + i / 20 * 12f, 30);
            list.Clear();
            list.Add(Activator.CreateInstance(record, All, null, new object[] { GameMain.npc[0] }, null));
            var time = Stopwatch.StartNew();
            for (int i = 0; i < 20; i++) spread.GetMethod("Find", All).Invoke(null, new object[] { list, new UnifiedRandom(1) });
            Console.WriteLine($"A bundle of 200 enemies: {time.Elapsed.TotalMilliseconds / 20:F2} ms.");
        }

        // What the other players get.
        World();
        for (int i = 0; i < 20; i++) Enemy(i, 1100f + i * 45f, i % 2 == 0 ? 958f : 1000f, 24);
        line = Line(44);
        Call("StrikeLightning");
        FieldInfo sparks = typeof(SariaLightningStrike).GetField("sparks", All);
        Array spark = Array.CreateInstance(Arc, 1);
        spark.SetValue(typeof(SariaLightningStrike).GetMethod("Spark", All).Invoke(line, new object[] { new[] { origin, origin + Vector2.One * 20f } }), 0);
        sparks.SetValue(line, spark);
        var stream = new MemoryStream();
        line.SendExtraAI(new BinaryWriter(stream));
        var copy = new SariaLightningStrike();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(copy, new Projectile());
        long sent = stream.Position;
        stream.Position = 0;
        copy.ReceiveExtraAI(new BinaryReader(stream));
        Array mine = Get<Array>(line, "arcs"), theirs = Get<Array>(copy, "arcs");
        Check(stream.Position == sent && mine.Length == theirs.Length && mine.Length > 1, "other players read exactly what was sent, branches too");
        Check(((Array)sparks.GetValue(copy)).Length == 1 && Get<Vector2[]>(((Array)sparks.GetValue(copy)).GetValue(0), "Points")[1] == origin + Vector2.One * 20f, "and the sparks of a bundle");
        Check(Get<int>(line, "side") == Get<int>(copy, "side") && Get<int>(line, "side") == 1, "and the side she faces");
        for (int i = 0; i < mine.Length; i++)
            Check(Get<Vector2[]>(mine.GetValue(i), "Points").SequenceEqual(Get<Vector2[]>(theirs.GetValue(i), "Points")), "and see the same shape");
        Console.WriteLine($"One strike with {mine.Length - 1} branches: {sent} bytes.");
    }

    // Runs Saria's own decision code: what she aims at, whether she starts, and what she launches.
    private static void CheckAttackDecisions(Vector2 origin)
    {
        const int SariaType = 100, StrikeType = 101, HealBallType = 102;
        void Register<T>(T content) => typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(T)).GetProperty("Instance", All).SetValue(null, content);
        var strike = new SariaLightningStrike();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(strike, new Projectile { type = StrikeType });
        Register(strike);
        var heal = new HealBall();
        typeof(ModItem).GetProperty("Entity", All).SetValue(heal, new Item { type = HealBallType });
        Register(heal);
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();

        var player = new Player { whoAmI = 0, active = true };
        var fairy = new FairyPlayer();
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(fairy, player);
        typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { fairy });
        Register(fairy);
        player.inventory[0].type = HealBallType;
        player.Center = origin;
        GameMain.player[0] = player;
        var saria = new Saria { Transform = 3 };
        var body = new Projectile { owner = 0, active = true, width = 48, height = 78, type = SariaType, spriteDirection = 1, frame = 48 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, body);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(body, saria);
        body.Center = origin;

        int launched = 0;
        Projectile spawned = null;
        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", All, null, new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2),
            typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> record =
            (source, position, velocity, type, damage, knockback, owner, ai0, ai1) =>
            {
                if (type == StrikeType) launched++;
                if (type != StrikeType || spawned == null) return GameMain.maxProjectiles;
                spawned.Center = position;
                return spawned.whoAmI;
            };
        MethodInfo select = typeof(Saria).GetMethod("SelectLightningTarget", All);
        bool Aim(NPC target)
        {
            typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, (uint)GameMain.GameUpdateCount + 60);
            object[] args = { false, target != null, target?.Center ?? origin, false };
            select.Invoke(saria, args);
            return (bool)args[3];
        }
        bool Prepare() => (bool)typeof(Saria).GetMethod("PrepareLightningAttack", All).Invoke(saria, null);
        int Launch() { launched = 0; typeof(Saria).GetMethod("LaunchLightning", All).Invoke(saria, null); return launched; }

        MethodInfo baseDamage = typeof(Saria).Assembly.GetType("SariaMod.SariaCombatExtensions", true).GetMethod("SariaBaseDamage", All);
        Action<Projectile> keepDamage = _ => { };
        HookEndpointManager.Add(spawn, record);
        HookEndpointManager.Add(baseDamage, keepDamage);
        try
        {
            World();
            NPC enemy = Enemy(0, 1400f, 1000f);
            Check(Aim(enemy) && Prepare() && Launch() == 1, "an enemy in sight starts the attack and gets one line");
            Check(Prepare(), "the next attack starts the same way");
            enemy.active = false;
            Check(!Aim(null), "a dead enemy is no longer a target");
            Check(Launch() == 1, "when the enemy dies during her windup she still finishes at the spot she chose");
            Check(Launch() == 0, "a chosen spot is used only once");

            World();
            Block(75, 10, 76, 200);
            enemy = Enemy(0, 1500f, 1000f);
            Check(!Aim(enemy) && !Prepare(), "an enemy she cannot reach does not start an attack");
            player.MinionAttackTargetNPC = 0;
            Check(!Aim(enemy) && !Prepare(), "selecting it with the Heal Ball does not make her shoot the wall");
            Tile gap = GameMain.tile[75, 58]; gap.HasTile = false;
            gap = GameMain.tile[76, 58]; gap.HasTile = false;
            Check(!Collision.CanHitLine(body.Center, 1, 1, enemy.position, enemy.width, enemy.height) && Aim(enemy) && Prepare(),
                "with a way around the wall she attacks without direct sight");
            player.MinionAttackTargetNPC = -1;
            Check(Aim(enemy), "without the command she picks her own target again");

            GameMain.projectile[body.whoAmI] = body;
            CheckStrike(saria, body, origin, StrikeType, shot => spawned = shot);
        }
        finally { HookEndpointManager.Remove(spawn, record); HookEndpointManager.Remove(baseDamage, keepDamage); player.MinionAttackTargetNPC = -1; }
    }

    internal static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        var origin = new Vector2(1000f, 1000f);

        World();
        Check(Plan(origin) == null, "without an enemy there is no line");
        NPC near = Enemy(0, 1300f, 1000f);
        Vector2[] line = Plan(origin);
        Check(line.Length == 2 && line[0] == origin && Hits(line, near), "an enemy in plain sight gets one straight line");
        Check(Math.Abs(Length(line) - MaxLength) < 1f, "the line goes on through the enemy to its full length");
        Enemy(1, 1000f + 900f, 1000f);
        GameMain.npc[0].active = false;
        Check(Plan(origin) == null && Plan(origin, new Vector2(1500f, 1000f)) != null, "only enemies near the player's side count");

        World();
        near = Enemy(0, 1000f, 1200f);
        NPC second = Enemy(1, 1300f, 1000f), third = Enemy(2, 1500f, 1000f);
        line = Plan(origin);
        Check(!Hits(line, near) && Hits(line, second) && Hits(line, third), "a line through two enemies beats a nearer single one");
        NPC behind = Enemy(3, 700f, 1000f);
        Check(Hits(Plan(origin, null, -1), behind) && Hits(Plan(origin, null, 1), second), "with enemies on both sides the line goes to the one she faces");
        behind.active = false;
        Check(Hits(Plan(origin, null, -1), second), "with nobody there it goes to the other side");

        World();
        Block(75, 50, 76, 66);
        near = Enemy(0, 1500f, 1000f);
        Check(!Collision.CanHitLine(origin, 1, 1, near.position, near.width, near.height), "the wall hides the enemy");
        line = Plan(origin);
        Check(line != null && line.Length > 2 && Hits(line, near) && StaysOutOfTiles(line), "the line goes around a wall to reach the enemy");

        World();
        Block(75, 10, 76, 200);
        near = Enemy(0, 1500f, 1000f);
        Check(Plan(origin) == null, "a wall too long for the detour value means no attack");
        line = PlanTo(origin, near.Center);
        Check(line != null && StaysOutOfTiles(line) && EndsAtTiles(line) && line[^1].X < 75 * 16f, "a commanded attack then runs into the tiles");
        Check(PlanTo(origin, near.Center, mustReach: true) == null, "a selected enemy behind it is not attacked");
        Tile door = GameMain.tile[75, 62]; door.TileType = TileID.Platforms;
        door = GameMain.tile[76, 62]; door.TileType = TileID.Platforms;
        line = Plan(origin);
        Check(line != null && Hits(line, near), "platforms let the line through");

        World();
        near = Enemy(0, 1200f, 1000f);
        for (int pillar = 0; pillar < 6; pillar++)
        {
            Block(85 + pillar * 8, 59, 86 + pillar * 8, 65);
            Enemy(1 + pillar, (91 + pillar * 8) * 16f, 1000f, 24);
        }
        line = Plan(origin);
        Check(Hits(line, near) && line.Length > 2 && line[^1].X > 87 * 16f, "past the enemy the line still goes around a first pillar");
        Check(EndsAtTiles(line) && line[^1].X < (85 + 5 * 8) * 16f, "each detour uses up the value until the line ends in a pillar");
        Check(StaysOutOfTiles(line), "none of the detours cut through a pillar");

        foreach (int baffles in new[] { 2, 7 })
        {
            // A closed corridor five tiles high. Its baffles cost hardly any distance, only turns.
            World();
            Block(40, 40, 160, 59); Block(40, 65, 160, 90); Block(40, 40, 59, 90);
            for (int i = 0; i < baffles; i++) Block(66 + i * 5, i % 2 == 0 ? 60 : 62, 66 + i * 5, i % 2 == 0 ? 62 : 64);
            Block(66 + baffles * 5 + 6, 59, 160, 65);
            near = Enemy(0, (66 + baffles * 5 + 2) * 16f, 1000f);
            Check((Plan(origin) != null) == (baffles == 2), $"{baffles} turns in a row: too many turns use up the value even when the way is short");
        }

        // Right above a floor half of the bends would touch it.
        World();
        Block(40, 63, 200, 70);
        var above = new Vector2(1000f, 63 * 16f - 7f);
        int bent = 0, spots = 0;
        for (int seed = 0; seed < 40; seed++)
        {
            Vector2[] low = Jag(new[] { above, above + new Vector2(800f, 0f) }, seed);
            Check(StaysOutOfTiles(low), "the shape stays out of the floor");
            spots += low.Length - 2;
            bent += low.Count(p => p.Y < above.Y - 3f);
        }
        Check(bent > spots * 0.9f, $"along a floor the shape stays jagged: {bent} of {spots} bends");

        World();
        Block(80, 40, 80, 80);
        MethodInfo sees = Planner.GetMethod("HasSight", All);
        bool Sees(float x, float y) => (bool)sees.Invoke(null, new object[] { new Vector2(x, y), origin });
        Check(Sees(1200f, 1100f), "in the open she can throw the lightning to its start");
        Check(!Sees(1400f, 1000f), "with a wall between them the attack fails");
        Check(!Sees(80 * 16f + 8f, 1000f), "inside a tile the attack fails");
        World();
        Block(40, 40, 100, 61); Block(40, 63, 100, 80);
        Check(!Collision.CanHitLine(new Vector2(1100f, 1000f), 1, 1, origin, 1, 1) && Sees(1100f, 1000f), "a low tunnel does not count as a wall between them");

        GameMain.dedServ = true;
        CheckAttackDecisions(origin);
        GameMain.dedServ = false;
        CheckHitTest();
        CheckMostEnemies(origin);
        CheckEnd(origin);
        CheckBranches();

        // No way out at all: the most tiles a failed search ever looks at.
        World();
        Block(10, 10, 12, 180); Block(10, 10, 180, 12); Block(10, 178, 180, 180); Block(110, 10, 112, 180);
        for (int i = 0; i < 6; i++) Enemy(i, 115 * 16f, 900f + i * 40f);
        Plan(origin, new Vector2(1700f, 1000f));
        var failed = Stopwatch.StartNew();
        for (int i = 0; i < 40; i++) Check(Plan(origin, new Vector2(1700f, 1000f)) == null, "a closed room gives no line");
        double failedMs = failed.Elapsed.TotalMilliseconds / 40;

        var random = new Random(7);
        int planned = 0, around = 0, jaggedHits = 0, bends = 0;
        var jagging = new Stopwatch();
        var watch = new Stopwatch();
        double worst = 0, total = 0;
        for (int cave = 0; cave < 400; cave++)
        {
            World();
            for (int i = 0; i < 260; i++) { int x = random.Next(30, 200), y = random.Next(25, 110); Block(x, y, x + random.Next(0, 6), y + random.Next(0, 4)); }
            Block(60, 60, 65, 64); for (int x = 60; x <= 65; x++) for (int y = 60; y <= 64; y++) { Tile open = GameMain.tile[x, y]; open.HasTile = false; }
            for (int i = 0; i < 30; i++) Enemy(i, 1000f + random.Next(-700, 700), 1000f + random.Next(-500, 500));
            watch.Restart(); line = Plan(origin); double took = watch.Elapsed.TotalMilliseconds;
            if (cave > 20) { worst = Math.Max(worst, took); total += took; }
            if (line == null) continue;
            planned++;
            if (line.Length > 2) around++;
            Check(StaysOutOfTiles(line), $"cave {cave}: the line never runs through tiles");
            Check(Length(line) <= MaxLength + 1f, $"cave {cave}: the line keeps to its longest length");
            Check(GameMain.npc.Any(n => n.active && Hits(line, n)), $"cave {cave}: the line hits an enemy");

            jagging.Start(); Vector2[] shape = Jag(line, cave); jagging.Stop();
            Check(StaysOutOfTiles(shape), $"cave {cave}: the jagged shape stays out of tiles too");
            Check(shape.All(p => DistanceTo(line, p) <= JagWidth + 0.1f), $"cave {cave}: it keeps close to the line");
            Check(shape[0] == line[0] && shape[^1] == line[^1], $"cave {cave}: it starts and ends where the line does");
            Check(!shape.Zip(shape.Skip(1), Vector2.Distance).Any(d => d < 0.4f), $"cave {cave}: it has no empty pieces");
            if (GameMain.npc.Any(n => n.active && Hits(shape, n))) jaggedHits++;
            bends += shape.Length - 2;
        }
        Check(jaggedHits >= planned * 0.99f, $"the jagged shape still hits an enemy: {jaggedHits} of {planned}");
        Console.WriteLine($"Jagged shapes: {jaggedHits} of {planned} hit, {bends / planned} bends, {jagging.Elapsed.TotalMilliseconds / planned:F2} ms on average.");
        Check(planned > 200 && around > 100, $"the caves really test it: {planned} lines, {around} with detours");
        Console.WriteLine($"PASS: {checks} lightning line checks. 400 caves, 30 enemies: {planned} lines, {around} with detours, {total / 379:F2} ms on average, {worst:F2} ms at worst. Closed room: {failedMs:F2} ms.");
    }
}
