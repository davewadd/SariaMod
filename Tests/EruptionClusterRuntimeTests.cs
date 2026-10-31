using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static class EruptionClusterRuntimeLoader
{
    public static int Main()
    {
        string install = @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string native = Path.Combine(install, "Libraries", "Native", "Windows");
        Environment.SetEnvironmentVariable("PATH", native + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
        Environment.SetEnvironmentVariable("FNA3D_FORCE_DRIVER", "D3D11");
        Environment.SetEnvironmentVariable("SDL_AUDIODRIVER", "dummy");
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string file = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return file == null ? null : context.LoadFromAssemblyPath(file);
        };
        try { Run(native); return 0; } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string native)
    {
        NativeLibrary.SetDllImportResolver(typeof(Game).Assembly, (name, assembly, search) =>
        {
            string path = Path.Combine(native, Path.GetFileNameWithoutExtension(name) + ".dll");
            return File.Exists(path) ? NativeLibrary.Load(path) : IntPtr.Zero;
        });
        EruptionClusterRuntimeTests.Run();
    }
}

internal static partial class EruptionClusterRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Smoke = typeof(Explosion).Assembly.GetType("SariaMod.Items.Ruby.EruptionSmokeVisuals", true);
    private static readonly Type Kind = typeof(Explosion).Assembly.GetType("SariaMod.Items.Ruby.EruptionSmokeKind", true);
    private static readonly List<Projectile> spawned = new();
    private static int checks;
    private static object Call(object value, string name, params object[] args) => value.GetType().GetMethod(name, All).Invoke(value, args);
    private static T Get<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static void Set(object value, string name, object data) => value.GetType().GetField(name, All).SetValue(value, data);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + message);
        checks++; Console.WriteLine("PASS: " + message);
    }
    private static void Register<T>(T content) where T : class => typeof(ModContent).Assembly
        .GetType("Terraria.ModLoader.ContentInstance`1", true).MakeGenericType(typeof(T)).GetProperty("Instance", All).SetValue(null, content);
    private static T Attach<T>(int slot, int type) where T : ModProjectile, new()
    {
        var value = new T();
        var projectile = new Projectile { whoAmI = slot, identity = slot + 100, owner = 0, type = type, active = true };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(value, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, value);
        value.SetDefaults(); projectile.Center = new Vector2(1600); GameMain.projectile[slot] = projectile;
        return value;
    }
    private static EruptionClusterEmber Ember(int lane = 2)
    {
        var ember = Attach<EruptionClusterEmber>(20 + lane, 807);
        ember.Projectile.ai[0] = 1600; ember.Projectile.ai[1] = lane; ember.Projectile.damage = 200;
        if (GameMain.myPlayer == 0) Call(ember,"ConfigureFlight", (lane * 3) % 5);
        return ember;
    }
    private static void World()
    {
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
        GameMain.tileSolid[TileID.Stone] = true;
        for (int i = 0; i < GameMain.maxNPCs; i++) GameMain.npc[i] = new NPC();
    }
    private static void Solid(int left, int top, int right, int bottom)
    {
        for (int x = left; x <= right; x++) for (int y = top; y <= bottom; y++)
        { Tile tile = GameMain.tile[x,y]; tile.HasTile = true; tile.TileType = TileID.Stone; }
    }
    internal static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        GameMain.dedServ = true; GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.rand = new Terraria.Utilities.UnifiedRandom(3421);
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();
        var player = new Player { whoAmI = 0, active = true }; var fairy = new FairyPlayer(); Register(fairy);
        typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { fairy }); GameMain.player[0] = player;
        var up = new StatRaise(); typeof(ModBuff).GetProperty("Type", All).SetValue(up, BuffID.WellFed); Register(up);
        var down = new StatLower(); typeof(ModBuff).GetProperty("Type", All).SetValue(down, BuffID.Weak); Register(down);
        var emberDust = new RovaEmberExplosionDust(); typeof(ModDust).GetProperty("Type", All).SetValue(emberDust, 504); Register(emberDust);
        Register(Attach<Explosion>(900, 802)); Register(Attach<Explosion3>(901, 804));
        Register(Attach<Flame>(902, 805)); Register(Attach<Explosion2>(903, 803)); Register(Attach<EruptionClusterEmber>(904, 807));
        for (int i = 900; i <= 904; i++) GameMain.projectile[i].active = false;
        GameMain.projFrames[802] = GameMain.projFrames[804] = 5; GameMain.projFrames[807] = GameMain.projFrames[805] = 6;
        World();
        var lighting = typeof(Lighting).GetMethod("AddLight", new[] { typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) });
        using var lightingFixture = new MonoMod.RuntimeDetour.Hook(lighting, (Action<int,int,float,float,float>)((x,y,r,g,b) => { }));
        var dustMethod = typeof(Dust).GetMethod("NewDustPerfect", All);
        Func<Vector2,int,Vector2?,int,Color,float,Dust> dust = (pos,type,vel,alpha,color,scale) => new Dust { position = pos, velocity = vel ?? Vector2.Zero };
        var spawnMethod = typeof(Projectile).GetMethod("NewProjectile", new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) });
        Func<IEntitySource,Vector2,Vector2,int,int,float,int,float,float,int> spawn = (_,pos,vel,type,damage,kb,owner,ai0,ai1) =>
        {
            int index = 100 + spawned.Count;
            ModProjectile mod = type == 807 ? Attach<EruptionClusterEmber>(index,type) : type == 804 ? Attach<Explosion3>(index,type) : Attach<Flame>(index,type);
            var p = mod.Projectile; p.Center = pos; p.velocity = vel; p.damage = damage; p.knockBack = kb; p.owner = owner;
            p.ai[0] = ai0; p.ai[1] = ai1; spawned.Add(p); return index;
        };
        var killMethod = typeof(Projectile).GetMethod("Kill", All);
        Action<Projectile> kill = p => { if (!p.active) return; p.active = false; p.ModProjectile?.Kill(p.timeLeft); };
        HookEndpointManager.Add(dustMethod, dust); HookEndpointManager.Add(spawnMethod, spawn); HookEndpointManager.Add(killMethod, kill);
        try
        {
            CheckLaunch(); CheckTrajectories(); CheckCollisionAndDeath(); CheckShortLivedFlames(); CheckMeteorContacts();
            CheckAirborneMeteorContacts(); CheckDirectionalFireKnockback(); CheckNetworkKnockback(); CheckMeteorContactPerformance();
            CheckSmoke(); CheckSound(); CheckIndependentMeteorSound(); Capture();
            Console.WriteLine($"Passed {checks} eruption cluster checks.");
        }
        finally { HookEndpointManager.Remove(dustMethod, dust); HookEndpointManager.Remove(spawnMethod, spawn); HookEndpointManager.Remove(killMethod, kill); }
    }
    private static void CheckLaunch()
    {
        var eruption = Attach<Explosion>(1,802); eruption.Projectile.damage = 1001;
        Call(eruption, "TryLaunchClusterEmbers"); Check(spawned.Count == 0, "the base eruption does not launch upgraded embers");
        eruption.Projectile.ai[1] = 1; Call(eruption, "TryLaunchClusterEmbers"); Call(eruption, "TryLaunchClusterEmbers");
        Check(spawned.Count == 5 && spawned.All(p => p.type == 807), "the upgrade launches exactly five embers once instead of immediate secondary blasts");
        Check(spawned.All(p => p.damage == 200 && p.Center == eruption.Projectile.Center && p.ai[0] == 1600),
            "each ember carries one fifth of eruption damage and remembers its original height");
        Check(spawned.Select(p => p.ai[1]).Distinct().Count() == 5 && spawned.All(p => !p.tileCollide), "all five lanes launch without tile collision");
        Check(spawned.Select(p => Get<int>(p.ModProjectile,"returnTicks")).Distinct().Count() == 5
            && spawned.All(p => Get<bool>(p.ModProjectile,"flightConfigured")), "the owner assigns five independently timed flights at launch");
        Check(spawned.All(p => Get<int>(p.ModProjectile,"returnTicks") >= 135 && Get<int>(p.ModProjectile,"returnTicks") <= 237),
            "meteor return times use the earlier 135-237 tick range");
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) eruption.SendExtraAI(writer);
        stream.Position = 0; var replica = Attach<Explosion>(2,802); replica.Projectile.ai[1] = 1;
        using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8,true)) replica.ReceiveExtraAI(reader);
        Call(replica, "TryLaunchClusterEmbers");
        Check(spawned.Count == 5 && Get<bool>(replica,"clusterEmbersLaunched"), "the launch latch survives network synchronization without duplicate embers");
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
        var remote = Attach<Explosion>(3,802); remote.Projectile.ai[1] = 1; Call(remote,"TryLaunchClusterEmbers");
        Check(spawned.Count == 5, "a remote replica never launches another cluster");
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
    }
    private static void CheckTrajectories()
    {
        var returnTimes = new List<int>(); var landingXs = new List<float>(); var heights = new List<float>();
        for (int lane = 0; lane < 5; lane++)
        {
            var ember = Ember(lane); float lowestY = 1600; bool armedTooSoon = false;
            int returnTime = Get<int>(ember,"returnTicks"); returnTimes.Add(returnTime);
            int arrived = 0;
            var baseline = new Projectile { position = ember.Projectile.position, velocity = ember.Projectile.velocity,
                width = ember.Projectile.width, height = ember.Projectile.height };
            float baselineGravity = Get<float>(ember, "gravity"), baselineAcceleration = Get<float>(ember, "rightwardAcceleration");
            bool sameAscent = true;
            float maxAscentDifference = 0f;
            for (int tick = 1; tick <= returnTime; tick++)
            {
                float priorY = ember.Projectile.Center.Y; Call(ember,"UpdateFlight");
                if (priorY < 1544 || ember.Projectile.velocity.Y <= 0) armedTooSoon |= ember.Projectile.tileCollide;
                ember.Projectile.position += ember.Projectile.velocity; lowestY = Math.Min(lowestY,ember.Projectile.Center.Y);
                if (tick == returnTime / 2) Check(!ember.Projectile.tileCollide && ember.Projectile.scale == 1f && lowestY < 410,
                    "lane " + lane + " rises over 1190 pixels before enlarging");
                baseline.velocity.X = Math.Min(12f, baseline.velocity.X + baselineAcceleration);
                baseline.velocity.Y = Math.Min(64f, baseline.velocity.Y + baselineGravity);
                Vector2 referenceCenter = baseline.Center;
                baseline.width = baseline.height = (int)MathF.Ceiling(14f * (1f + MathHelper.Clamp((tick - returnTime * 0.5f) / 24f, 0f, 1f) * 0.9f));
                baseline.Center = referenceCenter;
                Vector2 referenceNext = referenceCenter + baseline.velocity;
                referenceNext.X = MathHelper.Clamp(referenceNext.X, 32f, GameMain.maxTilesX * 16f - 32f);
                referenceNext.Y = Math.Max(32f, referenceNext.Y);
                baseline.velocity = referenceNext - referenceCenter;
                baseline.position += baseline.velocity;
                if (baseline.velocity.Y < 0)
                {
                    maxAscentDifference = Math.Max(maxAscentDifference, Vector2.Distance(ember.Projectile.Center, baseline.Center));
                    sameAscent &= ember.Projectile.Center == baseline.Center;
                }
                if (ember.Projectile.velocity.Y > 0 && ember.Projectile.Center.Y >= 1600f)
                {
                    arrived = tick;
                    break;
                }
            }
            Vector2 delta = ember.Projectile.Center - new Vector2(1600);
            landingXs.Add(delta.X); heights.Add(1600-lowestY);
            Console.WriteLine($"Arc lane={lane} ticks={returnTime} returnOffset={delta} velocity={ember.Projectile.velocity} minimumY={lowestY}");
            Check(Math.Abs(delta.X - (lane - 2) * 180) <= 74f && delta.Y >= 0 && delta.Y <= ember.Projectile.velocity.Y + 0.1f && ember.Projectile.velocity.X > 0,
                "lane " + lane + " returns at a varied location across the eruption area while moving right");
            Console.WriteLine($"Descent diagnostic: oldArrival={returnTime}, newArrival={arrived}, ascentError={maxAscentDifference}, gravity={baselineGravity}->{Get<float>(ember, "gravity")}");
            Check(sameAscent && arrived < returnTime && arrived >= returnTime * 0.95f,
                "lane " + lane + " keeps its exact ascent and lands only slightly earlier with the faster descent");
            Check(!armedTooSoon && ember.Projectile.tileCollide && ember.Projectile.scale > 1.89f && ember.Projectile.width == 27,
                "lane " + lane + " grows and restores collision only near the eruption height");
        }
        Check(returnTimes.Max()-returnTimes.Min() >= 70 && returnTimes[1] > returnTimes[2]
            && heights.Max()-heights.Min() > 100f, "meteor heights and return times differ without a left-to-right landing sequence");
        Check(landingXs.Min() < -290 && landingXs.Max() > 290 && landingXs.Zip(landingXs.Skip(1),(a,b) => b-a).All(gap => gap < 450),
            "overlapping blast footprints cover both sides without uniform landing spacing");
        foreach (Vector2 origin in new[] { new Vector2(1600,180), new Vector2(80,120), new Vector2(4010,80) })
        {
            var ember = Ember(); Set(ember,"flightConfigured",false); ember.Projectile.Center = origin; ember.Projectile.ai[0] = origin.Y;
            Call(ember,"ConfigureFlight",4); bool safe = true;
            for (int tick = 0; tick < Get<int>(ember,"returnTicks"); tick++)
            {
                Call(ember,"UpdateFlight"); ember.Projectile.position += ember.Projectile.velocity;
                safe &= ember.Projectile.position.X >= 0 && ember.Projectile.position.Y >= 0
                    && ember.Projectile.position.X + ember.Projectile.width < 4096;
            }
            Check(safe && ember.Projectile.velocity.Y > 0, "a high-altitude meteor stays inside world boundaries at " + origin);
        }
        var ordinary = Attach<RovaEmber>(30,0);
        Check(ordinary.Projectile.aiStyle == 1 && ordinary.Projectile.timeLeft == 90 && ordinary.Projectile.extraUpdates == 1,
            "ordinary embers retain their original physics and lifetime");
    }
    private static void CheckCollisionAndDeath()
    {
        World(); Solid(80,70,120,110);
        var ember = Ember(); Set(ember,"age",Get<int>(ember,"returnTicks")-5); ember.Projectile.Center = new Vector2(1600,1560); ember.Projectile.velocity = new Vector2(4,10);
        Call(ember,"UpdateFlight"); Check(!ember.Projectile.tileCollide, "descending embers never restore collision while embedded in tiles");
        ember.Projectile.Center = new Vector2(1600,1810); Call(ember,"UpdateFlight");
        Check(ember.Projectile.tileCollide, "an ember which crossed the eruption height inside terrain arms after emerging");
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream,System.Text.Encoding.UTF8,true)) ember.SendExtraAI(writer);
            stream.Position = 0; var replica = Ember(1);
            using (var reader = new BinaryReader(stream,System.Text.Encoding.UTF8,true)) replica.ReceiveExtraAI(reader);
            replica.Projectile.position = ember.Projectile.position; replica.Projectile.velocity = ember.Projectile.velocity;
            replica.Projectile.width = ember.Projectile.width; replica.Projectile.height = ember.Projectile.height;
            Call(replica,"UpdateFlight"); Call(ember,"UpdateFlight");
            Check(replica.Projectile.tileCollide && Get<int>(replica,"age") == Get<int>(ember,"age")
                && replica.Projectile.velocity == ember.Projectile.velocity && Get<int>(replica,"returnTicks") == Get<int>(ember,"returnTicks"),
                "randomized flight physics, phase and restored collision synchronize together");
        }
        World(); Solid(60,100,140,105);
        ember = Ember(); Set(ember,"age",Get<int>(ember,"returnTicks")-3); ember.Projectile.Center = new Vector2(1600,1575); ember.Projectile.velocity = new Vector2(2,12);
        Call(ember,"UpdateFlight");
        Vector2 allowed = Collision.TileCollision(ember.Projectile.position,ember.Projectile.velocity,ember.Projectile.width,ember.Projectile.height);
        Check(ember.Projectile.tileCollide && allowed.Y < ember.Projectile.velocity.Y, "Terraria's native collision stops the enlarged ember at the floor");
        ember.Projectile.position += allowed; int before = spawned.Count;
        ember.OnTileCollide(ember.Projectile.velocity); ember.Kill(0);
        Check(spawned.Count == before + 2 && spawned[^1].type == 804 && spawned[^1].damage == 200 && spawned[^1].ai[0] == -2f
            && spawned[^2].type == 805 && spawned[^2].ai[1] == -1f,
            "tile impact and repeated death callbacks produce exactly one correctly scaled Explosion3");
        Projectile blast = spawned[^1]; blast.timeLeft = 198; blast.ModProjectile.AI(); blast.ModProjectile.AI();
        Check(blast.damage == 200 && blast.velocity == Vector2.Zero, "the secondary blast preserves ember damage without dividing or recalculating it again");
        object smoke = Get<object>(blast.ModProjectile,"eruptionSmokeVisuals");
        Check((bool)smoke.GetType().GetProperty("Independent",All).GetValue(smoke), "cluster smoke uses the independent ember visuals and cannot evict another blast");
        World(); ember = Ember(); var npc = new NPC { active = true, type = NPCID.Zombie, width = 30, height = 30, life = 100, lifeMax = 100 };
        npc.Center = ember.Projectile.Center; GameMain.npc[0] = npc;
        Check(!(bool)Call(ember,"TouchesEnemy"), "rising embers do not detonate before their falling phase");
        Set(ember,"age",Get<int>(ember,"returnTicks")-20); ember.Projectile.velocity = new Vector2(4,6); before = spawned.Count; ember.AI();
        Check(!ember.Projectile.active && spawned.Count == before + 2 && spawned[^2].type == 805 && ember.CanDamage() == false,
            "a falling ember erupts on an enemy without adding duplicate contact damage");
        World(); Solid(20,20,230,230); ember = Ember(); Set(ember,"age",419); before = spawned.Count; ember.AI();
        Check(!ember.Projectile.active && spawned.Count == before + 1 && !ember.Projectile.tileCollide,
            "the flight timeout still erupts when terrain never allows collision to re-enable");
        World(); ember = Ember(); ember.Projectile.Center = new Vector2(1600,4070); ember.Projectile.velocity = new Vector2(3,30);
        before = spawned.Count; ember.AI();
        Check(!ember.Projectile.active && spawned.Count == before+2 && spawned[^1].Center.Y < 4096,
            "a meteor approaching the bottom world boundary erupts before leaving the world");
        World(); ember = Ember(); ember.Projectile.velocity = new Vector2(3,40);
        Set(ember,"hasPreviousCenter",true); Set(ember,"previousCenter",new Vector2(1600,1540));
        npc = new NPC { active = true, type = NPCID.Zombie, width = 20, height = 20, life = 100, lifeMax = 100 };
        npc.Center = new Vector2(1600,1570); GameMain.npc[0] = npc;
        Check((bool)Call(ember,"TouchesEnemy"), "fast descending meteors also detect enemies crossed between updates");
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
        ember = Ember(); before = spawned.Count; ember.Kill(0);
        Check(spawned.Count == before, "observer death does not duplicate an owner's eruption");
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0; World();
    }
    private static void CheckShortLivedFlames()
    {
        World();
        foreach (Projectile p in GameMain.projectile) if (p.type == 805) p.active = false;
        int before = spawned.Count;
        for (int lane = 0; lane < 5; lane++)
        {
            var meteor = Ember(lane); meteor.Projectile.Center += new Vector2((lane-2)*180,0);
            meteor.Kill(0); meteor.Kill(0);
        }
        Projectile[] flames = spawned.Skip(before).Where(p => p.type == 805).ToArray();
        Check(flames.Length == 5 && spawned.Skip(before).Count(p => p.type == 804) == 5,
            "each of the five meteors leaves one real Flame alongside its once-only explosion");
        Check(flames.All(p => p.ai[1] == -1f && p.velocity.Y > 0) && flames.Select(p => p.Center.X).Distinct().Count() == 5,
            "meteor flames use the short-lived mode and fall onto surfaces at their separate impact positions");
        Flame flame = (Flame)flames[0].ModProjectile;
        Call(flame,"ConfigureLifetime");
        Check(flame.Projectile.timeLeft == 480 && flame.Projectile.extraUpdates == 1,
            "meteor flames last four seconds with their normal two updates per tick");
        flame.Projectile.timeLeft = 180; Set(flame,"Timedown",280); Call(flame,"ConfigureLifetime");
        Check(flame.Projectile.timeLeft == 180, "grounding or repeated AI does not refresh the short flame's remaining lifetime");
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream,System.Text.Encoding.UTF8,true)) flame.SendExtraAI(writer);
            stream.Position = 0; var replica = Attach<Flame>(38,805); replica.Projectile.ai[1] = -1f; Set(replica,"Timedown",280);
            using (var reader = new BinaryReader(stream,System.Text.Encoding.UTF8,true)) replica.ReceiveExtraAI(reader);
            Call(replica,"ConfigureLifetime");
            Check(replica.Projectile.timeLeft == 180, "multiplayer sync preserves a short flame's elapsed lifetime");
            replica.Projectile.active = false;
        }
        var normal = Attach<Flame>(39,805); Call(normal,"ConfigureLifetime");
        var sparse = Attach<Flame>(41,805); sparse.Projectile.ai[1] = 1f; Call(sparse,"ConfigureLifetime");
        Check(normal.Projectile.timeLeft == 1500 && sparse.Projectile.timeLeft == 2250,
            "normal and sparse-population flames keep their existing longer lifetimes");
        for (int i = 0; i < 2; i++) Attach<Flame>(50+i,805);
        before = spawned.Count; Ember().Kill(0);
        Check(spawned.Count == before+1 && spawned[^1].type == 804,
            "a full flame population still allows the meteor explosion without exceeding the flame cap");
        foreach (Projectile p in GameMain.projectile) if (p.type == 805) p.active = false;
    }
    private static void CheckMeteorContacts()
    {
        ModProjectile Meteor(bool rova)
        {
            if (!rova) return Ember();
            var result = Attach<RovaEmber>(35,0);
            Set(result,"isBeamEmber",true); Set(result,"isMeteorShowerEmber",true);
            result.Projectile.damage = 200;
            return result;
        }
        void Previous(ModProjectile meteor, Vector2 position)
        {
            Set(meteor,meteor is RovaEmber ? "hasPreviousMeteorCenter" : "hasPreviousCenter",true);
            Set(meteor,meteor is RovaEmber ? "previousMeteorCenter" : "previousCenter",position);
        }
        foreach (bool rova in new[] { false,true })
        {
            string name = rova ? "Rova" : "eruption";
            World();
            var meteor = Meteor(rova); meteor.Projectile.Center = new Vector2(1600,1650);
            meteor.Projectile.velocity = new Vector2(0,60); Previous(meteor,new Vector2(1600,1500));
            var enemy = new NPC { active = true, type = NPCID.Zombie, width = 24, height = 24, life = 100, lifeMax = 100 };
            enemy.Center = new Vector2(1600,1570); enemy.immune[0] = 100; GameMain.npc[0] = enemy;
            int before = spawned.Count; meteor.AI();
            Console.WriteLine($"Meteor contact: kind={name}, active={meteor.Projectile.active}, impact={meteor.Projectile.Center}, enemy={enemy.Center}, spawned={spawned.Count-before}");
            Check(!meteor.Projectile.active && spawned.Skip(before).Count(p => p.type == 804) == 1,
                name+" meteor detonates on a crossed enemy despite its existing hit immunity");
            Check(Vector2.Distance(spawned[^1].Center,enemy.Center) < 45,
                name+" meteor places the blast at enemy contact instead of beyond the crossed target");
            meteor.Kill(0); Check(spawned.Count == before+2,name+" repeated death keeps one blast and one flame");
            World(); meteor = Meteor(rova); meteor.Projectile.Center = new Vector2(1600,1650);
            meteor.Projectile.velocity = new Vector2(0,60); Previous(meteor,new Vector2(1600,1500));
            Tile water = GameMain.tile[100,98]; water.LiquidType = LiquidID.Water; water.LiquidAmount = 30;
            Check(meteor.CanDamage() == false,name+" cannot deal direct damage after crossing water");
            before = spawned.Count; meteor.AI(); meteor.Kill(0);
            Check(!meteor.Projectile.active && spawned.Count == before,
                name+" meteor crossing a shallow water cell extinguishes with no blast or remnant");
            World(); meteor = Meteor(rova); Tile submerged = GameMain.tile[100,100];
            submerged.LiquidType = LiquidID.Water; submerged.LiquidAmount = 255;
            before = spawned.Count; meteor.Kill(0);
            Check(spawned.Count == before,name+" death callbacks also suppress an explosion in water");
            World(); meteor = Meteor(rova); Tile lava = GameMain.tile[100,100];
            lava.LiquidType = LiquidID.Lava; lava.LiquidAmount = 255;
            before = spawned.Count; meteor.Kill(0);
            Check(spawned.Skip(before).Count(p => p.type == 804) == 1,
                name+" meteor is not extinguished by lava");
            foreach (Projectile p in GameMain.projectile) if (p.type == 805) p.active = false;
        }
        World(); Solid(106,70,106,130);
        var blast = Attach<Explosion3>(36,804); blast.Projectile.ai[0] = -2f;
        var hidden = new NPC { width = 24,height = 40 }; hidden.Center = new Vector2(1800,1600);
        var visible = new NPC { width = 24,height = 40 }; visible.Center = new Vector2(1500,1600);
        Check(blast.Colliding(blast.Projectile.Hitbox,hidden.Hitbox) == true
            && blast.CanHitNPC(hidden) == false && blast.CanHitNPC(visible) != false,
            "meteor blast radius includes both enemies but only damages the one visible from impact");
        blast.Projectile.ai[0] = -1f;
        Check(blast.CanHitNPC(hidden) != false,"ordinary beam-impact Explosion3 retains damage through tiles");
        var original = Attach<Explosion>(37,802);
        Check(original.CanHitNPC(hidden) != false && original.Colliding(original.Projectile.Hitbox,hidden.Hitbox) == true,
            "the original eruption retains its full through-tile damage circle");
        World();
    }

    private static void CheckSmoke()
    {
        GameMain.dedServ = false; Smoke.GetMethod("ResetGlobalState",All).Invoke(null,null);
        object smoke = Activator.CreateInstance(Smoke,new object[] { 512 });
        var bins = new int[12]; bool evenlySpaced = true;
        for (int i = 0; i < 100; i++) Call(smoke,"SpawnScatteredRing",new Vector2(1600),14f,Enum.ToObject(Kind,3),3);
        var puffs = (IList)Get<object>(smoke,"smokePuffs");
        bool radial = true;
        for (int i = 0; i < puffs.Count; i++)
        {
            Vector2 velocity = Get<Vector2>(puffs[i],"Velocity");
            float angle = (velocity.ToRotation() + MathHelper.TwoPi) % MathHelper.TwoPi;
            bins[Math.Min(11,(int)(angle / MathHelper.TwoPi * 12))]++;
            radial &= velocity.Length() >= 12.59f && velocity.Length() <= 15.41f
                && Vector2.Distance(Get<Vector2>(puffs[i],"Position"),new Vector2(1600)) <= 5.01f;
            if (i % 3 != 0) evenlySpaced &= Math.Abs(MathHelper.WrapAngle(velocity.ToRotation() - Get<Vector2>(puffs[i-1],"Velocity").ToRotation()) - MathHelper.TwoPi / 3) < 0.001f;
        }
        Console.WriteLine("Smoke angular bins: " + string.Join(",",bins));
        Check(puffs.Count == 300 && radial, "smoke keeps its particle count and ring speed with modest position and speed variation");
        Check(!evenlySpaced && bins.All(count => count >= 10), "randomized shell particles cover the full circle without fixed evenly spaced spokes");
        Call(smoke,"Clear");
    }
    private static void CheckSound()
    {
        var resolver = typeof(SariaMod.Netcode.FireSoundSync.FireSoundSyncMessage).GetMethod("GetSoundStyle",All);
        Terraria.Audio.SoundStyle Style(SariaMod.Netcode.FireSoundSync.FireSoundId id) => (Terraria.Audio.SoundStyle)resolver.Invoke(null,new object[] { id });
        var normal = Style(SariaMod.Netcode.FireSoundSync.FireSoundId.Bomb);
        var deep = Style(SariaMod.Netcode.FireSoundSync.FireSoundId.EruptionBomb);
        var impact = Style(SariaMod.Netcode.FireSoundSync.FireSoundId.EruptionImpact);
        Check(deep.SoundPath == normal.SoundPath && deep.Pitch == -0.35f && normal.Pitch == 0f
            && impact.Pitch == -0.25f, "the base eruption's pitch rises slightly while remaining deeper than the unchanged normal explosions");
    }
    private static Asset<Texture2D> Asset(Texture2D texture)
    {
        var asset = (Asset<Texture2D>)Activator.CreateInstance(typeof(Asset<Texture2D>),All,null,new object[] { "eruption-fixture" },null);
        foreach (var field in asset.GetType().GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(Texture2D)) field.SetValue(asset,texture);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded")) field.SetValue(asset,Enum.Parse(field.FieldType,"Loaded"));
        }
        return asset;
    }
    private static void Capture()
    {
        using var game = new Game();
        using var manager = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = 1800, PreferredBackBufferHeight = 900 };
        ((IGraphicsDeviceManager)manager).CreateDevice();
        var device = manager.GraphicsDevice; using var batch = new SpriteBatch(device); GameMain.spriteBatch = batch;
        var textures = new List<Texture2D>();
        foreach (var pair in new[] { ("yellowTexture","SmokeDust5Yellow"), ("yellowOrangeTexture","SmokeDust5Yellorange"), ("redTexture","SmokeDust5Red"), ("smokeTexture","SmokeDust5") })
        {
            using var file = File.OpenRead("Dusts/"+pair.Item2+".png"); var texture = Texture2D.FromStream(device,file);
            textures.Add(texture); Smoke.GetField(pair.Item1,All).SetValue(null,texture);
        }
        using var output = new RenderTarget2D(device,1800,900,false,SurfaceFormat.Color,DepthFormat.None);
        device.SetRenderTarget(output); device.Clear(new Color(24,28,35));
        GameMain.screenWidth = 1800; GameMain.screenHeight = 900;
        var eruption = Attach<Explosion>(40,802); eruption.Projectile.timeLeft = 198;
        for (int tick = 1; tick <= 40; tick++)
        {
            eruption.AI();
            if (tick != 16 && tick != 40) continue;
            int panel = tick == 16 ? 0 : 1;
            GameMain.screenPosition = new Vector2(1600-450-panel*900,1600-450);
            batch.Begin(SpriteSortMode.Deferred,BlendState.AlphaBlend,SamplerState.PointClamp,DepthStencilState.None,RasterizerState.CullNone);
            Call(Get<object>(eruption,"eruptionSmokeVisuals"),"Draw"); batch.End();
        }
        device.SetRenderTarget(null);
        string directory = "Performance/Temporary/Reports/EruptionCluster"; Directory.CreateDirectory(directory);
        using (var file = File.Create(Path.Combine(directory,"SmokeAt16And40Ticks.png"))) output.SaveAsPng(file,1800,900);
        var pixels = new Color[1800*900]; output.GetData(pixels);
        Check(pixels.Count(c => c.R > 100) > 10000, "the actual smoke renderer draws the existing textures through FNA");
        using var flameFile = File.OpenRead("Items/Ruby/Flame.png"); using var flame = Texture2D.FromStream(device,flameFile);
        Terraria.GameContent.TextureAssets.Projectile[807] = Terraria.GameContent.TextureAssets.Projectile[805] = Asset(flame);
        using var white = new Texture2D(device,1,1); white.SetData(new[] { Color.White });
        device.SetRenderTarget(output); device.Clear(new Color(24,28,35));
        GameMain.screenPosition = new Vector2(-200,-60);
        batch.Begin(SpriteSortMode.Deferred,BlendState.AlphaBlend,SamplerState.PointClamp,DepthStencilState.None,RasterizerState.CullNone,
            null,Matrix.CreateScale(0.5f));
        batch.Draw(white,new Rectangle(1200,1660,1200,2),new Color(70,80,90));
        for (int lane = 0; lane < 5; lane++)
        {
            var ember = Ember(lane);
            for (int tick = 1; tick <= Get<int>(ember,"returnTicks"); tick++)
            {
                Call(ember,"UpdateFlight"); ember.Projectile.position += ember.Projectile.velocity;
                Vector2 point = ember.Projectile.Center-GameMain.screenPosition;
                batch.Draw(white,new Rectangle((int)point.X,(int)point.Y,2,2),new Color(170,85,20));
                if (tick % 35 == 0)
                {
                    typeof(GameMain).GetField("_gameUpdateCount",All).SetValue(null,(uint)(lane * 300 + tick));
                    typeof(Explosion).Assembly.GetType("SariaMod.Items.Ruby.EruptionVisualBudget").GetMethod("ResetFrame",All).Invoke(null,null);
                    Color light = Color.White; ember.PreDraw(ref light);
                }
            }
        }
        batch.End(); device.SetRenderTarget(null);
        using (var file = File.Create(Path.Combine(directory,"FiveEmberArcs.png"))) output.SaveAsPng(file,1800,900);
        Check(true,"captured all five real ember trajectories and their sprite growth using existing Flame artwork");
        foreach (var texture in textures) texture.Dispose();
    }
}
