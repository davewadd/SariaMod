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
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static class WaterSummonRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault() ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes") && !path.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(file => Path.GetFileNameWithoutExtension(file) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        typeof(MonoModHooks).GetMethod("Initialize", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).Invoke(null, null);
        WaterSummonRuntimeTests.Run();
        WaterBallVisualLinkRuntimeTests.Run();
        WaterSummonDrawRuntimeTests.Run();
        WaterSummonRuntimeTests.CheckThundercloudSentry();
    }
}

internal static partial class WaterSummonRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static int checks;
    private static readonly List<(int Type, int Damage, int Owner, Vector2 Center, float Parent, float Scale)> spawns = new();
    private static bool underCloud;
    private static bool rejectSpawn;
    private delegate int SpawnProjectile(IEntitySource source, float x, float y, float vx, float vy,
        int type, int damage, float knockback, int owner, float ai0, float ai1);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        checks++;
        Console.WriteLine("PASS: " + message);
    }

    private static void Register<T>(T instance) => typeof(ModContent).Assembly
        .GetType("Terraria.ModLoader.ContentInstance`1", true).MakeGenericType(typeof(T))
        .GetProperty("Instance", All).SetValue(null, instance);

    private static T Attach<T>(int slot, int type) where T : ModProjectile, new()
    {
        var mod = new T();
        var projectile = new Projectile { active = true, owner = 0, whoAmI = slot, identity = 123 + slot, type = type };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, mod);
        mod.SetDefaults();
        projectile.numUpdates = -1;
        projectile.Center = new Vector2(1600, 1600);
        GameMain.projectile[slot] = projectile;
        Register(mod);
        return mod;
    }

    private static bool Inside(Rectangle hitbox) => (bool)typeof(WaterBall)
        .GetMethod("IsInsideAnyWaterBall", All).Invoke(null, new object[] { hitbox });

    private static ModPlayer WaterPlayer(Player player)
    {
        var mod = (ModPlayer)Activator.CreateInstance(typeof(WaterBall).Assembly
            .GetType("SariaMod.Items.Sapphire.WaterBallPlayer", true), true);
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(mod, player);
        return mod;
    }

    private static bool Flag(WaterBall ball, string name) => (bool)typeof(WaterBall).GetProperty(name, All).GetValue(ball);

    private static void CheckPulseDustReach()
    {
        MethodInfo lookup = typeof(DustLoader).GetMethod("GetDust", All);
        var bubble = new SariaMod.Dusts.BubbleDust2();
        Func<int, ModDust> getDust = type => type == 1000 ? bubble : null;
        int oldHeight = GameMain.screenHeight, oldLimit = GameMain.maxDustToDraw;
        Vector2 oldScreen = GameMain.screenPosition;
        GameMain.screenPosition = Vector2.Zero;
        GameMain.screenHeight = 6000;
        GameMain.maxDustToDraw = 6000;
        HookEndpointManager.Add(lookup, getDust);
        try
        {
            foreach (var pulse in new[] { (Speed: 23f, Scale: 3.1f, Radius: 304f), (Speed: 44f, Scale: 5.1f, Radius: 576f) })
            {
                float furthest = 0f;
                foreach (Vector2 direction in new[] { Vector2.UnitX, Vector2.UnitY, Vector2.Normalize(Vector2.One) })
                {
                    var dust = new Dust { active = true, type = 1000, noGravity = true, scale = pulse.Scale * 1.2f,
                        position = new Vector2(2000, 2000), velocity = direction * pulse.Speed, frame = new Rectangle(0, 0, 8, 8) };
                    GameMain.dust[0] = dust;
                    for (int age = 0; dust.active && age < 180; age++)
                    {
                        Dust.UpdateDust();
                        if (pulse.Speed == 23f && new[] { 1, 4, 12, 24, 40, 60, 72 }.Contains(age + 1))
                        {
                            Vector2 radii = (Vector2)typeof(WaterSummonPulseRipples).GetMethod("RadiiAtAge", All)
                                .Invoke(null, new object[] { age + 1 });
                            float rippleRadius = (direction * radii).Length();
                            float dustEdge = Vector2.Distance(dust.position, new Vector2(2000, 2000))
                                + dust.scale * (float)Math.Sqrt(32f);
                            Console.WriteLine($"Pulse edge diagnostic age={age + 1}, native={dustEdge}, ripple={rippleRadius}, position={dust.position}, scale={dust.scale}, velocity={dust.velocity}");
                            Check(Math.Abs(rippleRadius - dustEdge) < 0.1f,
                                "pulse ripple follows the real native bubble edge, age=" + (age + 1) + ", direction=" + direction);
                        }
                        furthest = Math.Max(furthest, Vector2.Distance(dust.position, new Vector2(2000, 2000))
                            + dust.scale * (float)Math.Sqrt(32f));
                    }
                    Check(!dust.active, "native pulse bubble completes its lifetime, speed=" + pulse.Speed + ", direction=" + direction);
                }
                Console.WriteLine($"Native pulse bubble extent: speed={pulse.Speed}, furthest={furthest}, fieldRadius={pulse.Radius}");
                Check(furthest > (pulse.Speed == 23f ? 250f : 500f) && furthest <= pulse.Radius - 10f,
                    "field encloses the actual native dust update and full sprite beyond the damage circle, speed=" + pulse.Speed);
            }
        }
        finally
        {
            HookEndpointManager.Remove(lookup, getDust);
            GameMain.screenHeight = oldHeight;
            GameMain.maxDustToDraw = oldLimit;
            GameMain.screenPosition = oldScreen;
        }
    }

    private static void RoundTrip(ModProjectile source, ModProjectile target)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
        source.SendExtraAI(writer);
        stream.Position = 0;
        target.ReceiveExtraAI(new BinaryReader(stream));
        Check(stream.Position == stream.Length, "entire synchronized water state is consumed");
    }
    public static void Run()
    {
        GameMain.dedServ = true;
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        GameMain.rand = new UnifiedRandom(17);
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();
        for (int i = 0; i < GameMain.npc.Length; i++) GameMain.npc[i] = new NPC();
        for (int i = 0; i < GameMain.dust.Length; i++) GameMain.dust[i] = new Dust();
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        GameMain.rightWorld = GameMain.bottomWorld = 256 * 16;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)256, (ushort)256 }, null);
        Player player = new Player { active = true, whoAmI = 0, width = 20, height = 42, statLife = 100 };
        var fairy = new FairyPlayer { Sarialevel = 3 };
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(fairy, player);
        typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { fairy });
        Register(fairy);
        RegisterBurning();
        GameMain.player[0] = player;
        var saria = Attach<Saria>(1, 100);
        player.ownedProjectileCounts[100] = 1;
        var normalPulse = Attach<WaterBarrier>(2, 101);
        var cloudPulse = Attach<WaterBarrier3>(3, 102);
        normalPulse.Projectile.active = cloudPulse.Projectile.active = false;
        Attach<WaterBallFrontOverlay>(4, 103).Projectile.active = false;
        Attach<WaterBallFoam>(5, 104).Projectile.active = false;
        Attach<WaterBallFoamUnderlay>(6, 105).Projectile.active = false;
        GameMain.projFrames[106] = 4;
        GameMain.projFrames[108] = 4;
        Attach<WaterSummonField>(8, 108).Projectile.active = false;

        MethodInfo cloudMethod = typeof(MiscUtilities).GetMethod("IsUnderThunderCloud", All);
        Func<Projectile, bool> cloud = _ => underCloud;
        MethodInfo spawnMethod = typeof(Projectile).GetMethod("NewProjectile", new[] {
            typeof(IEntitySource), typeof(float), typeof(float), typeof(float), typeof(float), typeof(int),
            typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) });
        SpawnProjectile spawn = (source, x, y, vx, vy, type, damage, kb, owner, ai0, ai1) =>
        {
            if (rejectSpawn) return GameMain.maxProjectiles;
            spawns.Add((type, damage, owner, new Vector2(x, y), ai0, ai1));
            GameMain.projectile[999] = new Projectile { active = true, type = type };
            return 999;
        };
        MethodInfo lightMethod = typeof(Lighting).GetMethod("AddLight", new[] {
            typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) });
        Action<int, int, float, float, float> light = (x, y, r, g, b) => { };
        Console.WriteLine($"Fixture: isolate lighting and projectile allocation; execute real summon AI, water hooks and network serialization. Mod MVID={typeof(WaterSummon).Module.ModuleVersionId}");
        HookEndpointManager.Add(cloudMethod, cloud);
        HookEndpointManager.Add(spawnMethod, spawn);
        HookEndpointManager.Add(lightMethod, light);
        try
        {
            CheckPulseDustReach();
            CheckChargeRing();
            CheckChargeSounds();
            CheckSummonSnowClimate();
            var summon = Attach<WaterSummon>(7, 106);
            summon.Projectile.ai[1] = 1;
            summon.OnSpawn(null);
            Check(spawns.Count == 3 && spawns.All(p => p.Damage == 0), "core spawns only its three normal water-ball layers");
            Check(Flag(summon, "IsStarting") && !Flag(summon, "IsWaterActive"), "core begins normal water-ball formation with inactive water physics");
            spawns.Clear();
            for (int tick = 0; tick < 11; tick++) summon.AI();
            Check(Flag(summon, "IsStarting") && spawns.Count == 0, "formation does not fire attacks or create surrounding field");
            summon.AI();
            Check(!Flag(summon, "IsStarting") && summon.Projectile.scale == 1f, "stationary core completes water-ball formation after twelve ticks");
            Check(!Flag(summon, "IsIceImbued"), "summon uses unfrozen water");
            Check(summon.CanDamage() == false && summon.CanHitNPC(new NPC()) == false
                && !summon.MinionContactDamage() && summon.Projectile.penetrate == -1,
                "core cannot deal contact damage or consume penetration on enemy hits");
            for (int tick = 0; tick < 299; tick++) summon.AI();
            Check(spawns.Count == 0, "field waits for first successful pulse, including the whole pulse interval");
            FieldInfo pulseSequence = typeof(WaterSummon).GetField("pulseSequence", All);
            Check((uint)pulseSequence.GetValue(summon) == 0u, "formation and charging do not request pulse jiggles");
            summon.AI();
            Check((uint)pulseSequence.GetValue(summon) == 1u && summon.Projectile.netUpdate,
                "first successful pulse requests a synchronized jiggle");
            Check(spawns.Count == 2 && spawns[0].Type == 101 && spawns[0].Damage > 0
                && spawns[1].Type == 108 && spawns[1].Damage == 0, "damaging pulse spawns before its harmless water field");
            Check(spawns[0].Center == summon.Projectile.position + new Vector2(20, 13)
                && spawns[0].Scale == summon.Projectile.identity + 1
                && spawns[1].Parent == summon.Projectile.identity, "pulse preserves original anchor and field uses network identity");
            var field = Attach<WaterSummonField>(8, 108);
            field.Projectile.ai[0] = summon.Projectile.identity;
            field.Projectile.ai[1] = spawns[1].Scale;
            int beforeField = spawns.Count;
            field.OnSpawn(null);
            Check(spawns.Count == beforeField && field.Projectile.scale == 0f, "native water field starts empty and does not allocate giant ball layers");
            float previousRadius = 0f;
            bool continuousGrowth = true;
            for (int tick = 1; tick <= 66; tick++)
            {
                field.AI();
                float radius = field.Projectile.scale * 28f;
                continuousGrowth &= radius >= previousRadius && radius <= 304.001f;
                if (tick <= 2) continuousGrowth &= radius == 0f;
                if (tick == 14) Check(radius > 180f && radius < 200f,
                    "growing field follows the slowing bubble ring rather than overtaking it");
                previousRadius = radius;
            }
            Check(continuousGrowth && Math.Abs(previousRadius - 304f) < 0.001f,
                "field grows continuously into the complete bubble envelope after its delay");
            foreach (bool cloudState in new[] { false, true, false })
            {
                underCloud = cloudState;
                summon.AI();
                field.AI();
                Check(Math.Abs(field.Projectile.scale * 56 - 608) < 0.001f && summon.Projectile.scale == 1f,
                    "established field holds its set size when cloud changes to " + cloudState);
                Point center = field.Projectile.Center.ToPoint();
                Check(field.Projectile.Center == summon.Projectile.position + new Vector2(20, 13), "field keeps original burst center");
                Check(Inside(new Rectangle(center.X + 303, center.Y, 1, 1)), "water reaches the pulse's complete visual radius");
                Check(!Inside(new Rectangle(center.X + 305, center.Y, 1, 1)), "water ends beyond the visible field radius");
                Check(!Inside(new Rectangle(center.X + 245, center.Y + 245, 1, 1)), "water boundary stays circular");
            }
            CheckNativeWater(field, player);
            CheckSharedLiquidReads(field, player);
            CheckLiquidHeatProtection(field, player);
            CheckNpcPulseBuffs(field, normalPulse);
            CheckDeepBubbles(field);
            CheckFieldDroplets(field, summon);
            CheckColoredRingLights(field, summon);
            CheckWaterTiles(field);
            summon.Projectile.timeLeft = 1;
            summon.AI();
            Check(!Flag(summon, "IsExpiring") && summon.Projectile.timeLeft == 1500, "living Saria keeps core active at lifetime boundary");
            foreach (bool cloudState in new[] { false, true })
            {
                underCloud = cloudState;
                spawns.Clear();
                typeof(WaterSummon).GetField("ChannelTimer3", All).SetValue(summon, 0);
                for (int tick = 0; tick < 299; tick++) { summon.AI(); field.AI(); }
                Check(spawns.Count == 0 && Inside(player.Hitbox), "water stays active between pulses, cloud=" + cloudState);
                summon.AI();
                Check(spawns.Count == 1 && spawns[0].Type == 101
                    && spawns[0].Damage > 0, "later pulses retain damage and do not restart field, cloud=" + cloudState);
                Check((uint)pulseSequence.GetValue(summon) == (cloudState ? 3u : 2u) && summon.Projectile.netUpdate,
                    "later pulse also requests a synchronized jiggle, cloud=" + cloudState);
            }
            spawns.Clear();
            player.ownedProjectileCounts[101] = 1;
            typeof(WaterSummon).GetField("ChannelTimer3", All).SetValue(summon, 300);
            summon.AI();
            Check(spawns.Count == 0 && Inside(player.Hitbox), "existing pulse suppresses duplicate while permanent water remains");
            Check((uint)pulseSequence.GetValue(summon) == 3u, "suppressed duplicate pulse does not request a jiggle");
            player.ownedProjectileCounts[101] = 0;
            rejectSpawn = true;
            summon.Projectile.netUpdate = false;
            summon.AI();
            rejectSpawn = false;
            Console.WriteLine($"Rejected pulse: sequence={pulseSequence.GetValue(summon)}, netUpdate={summon.Projectile.netUpdate}, spawns={spawns.Count}, maxProjectiles={GameMain.maxProjectiles}");
            Check((uint)pulseSequence.GetValue(summon) == 3u,
                "projectile allocation failure does not request a jiggle");
            foreach (int slot in new[] { 4, 5, 6 })
            {
                Projectile layer = GameMain.projectile[slot];
                layer.active = true;
                layer.ai[0] = summon.Projectile.identity;
                layer.ModProjectile.AI();
                Check(layer.Center == summon.Projectile.Center && layer.scale == summon.Projectile.scale,
                    "center retains its own normal water-ball layer, slot=" + slot);
            }
            var cloudCore = Attach<WaterSummon>(18, 106);
            cloudCore.Projectile.Center = new Vector2(3200, 3200);
            cloudCore.OnSpawn(null);
            for (int tick = 0; tick < 12; tick++) cloudCore.AI();
            spawns.Clear();
            typeof(WaterSummon).GetField("ChannelTimer3", All).SetValue(cloudCore, 300);
            cloudCore.AI();
            Check(spawns.Count == 2 && spawns[0].Type == 101 && Math.Abs(spawns[1].Scale * 56f - 608f) < 0.001f,
                "summoning under a thundercloud still uses the normal pulse and normal field size");
            field.Projectile.ai[1] = 576f / 28f;
            field.AI();
            Check(Math.Abs(field.Projectile.scale * 56f - 608f) < 0.001f
                && Math.Abs(field.Projectile.ai[1] * 56f - 608f) < 0.001f,
                "field synchronization rejects the former larger size and retains one shared size");
            cloudCore.Projectile.active = false;
            GameMain.netMode = NetmodeID.MultiplayerClient;
            GameMain.myPlayer = 1;
            spawns.Clear();
            typeof(WaterSummon).GetField("ChannelTimer3", All).SetValue(summon, 300);
            summon.AI();
            Check(spawns.Count == 0, "observer does not duplicate damaging pulses or fields");
            var replica = Attach<WaterSummon>(13, 106);
            RoundTrip(summon, replica);
            Check((int)typeof(WaterSummon).GetField("ChannelTimer3", All).GetValue(replica)
                == (int)typeof(WaterSummon).GetField("ChannelTimer3", All).GetValue(summon)
                && (bool)typeof(WaterSummon).GetField("fieldCreated", All).GetValue(replica), "pulse clock and field creation latch serialize together");
            replica.Projectile.active = false;
            var orphan = Attach<WaterSummonField>(14, 108);
            orphan.Projectile.ai[0] = 99999;
            orphan.OnSpawn(null);
            Check(!Flag(orphan, "IsWaterActive") && orphan.Projectile.scale == 0f, "waiting remote field has no phantom water");
            WaterSummon original = summon;
            Attach<WaterSummon>(7, 106);
            Check(!Flag(field, "IsWaterActive"), "field rejects reused core owner, identity and array slot");
            GameMain.projectile[7] = original.Projectile;
            var arrivingCore = Attach<WaterSummon>(16, 106);
            arrivingCore.Projectile.active = false;
            var wrongOwner = Attach<WaterSummon>(15, 106);
            wrongOwner.Projectile.owner = 1;
            wrongOwner.Projectile.identity = arrivingCore.Projectile.identity;
            var waitingField = Attach<WaterSummonField>(17, 108);
            waitingField.Projectile.ai[0] = arrivingCore.Projectile.identity;
            waitingField.OnSpawn(null);
            for (int tick = 0; tick < 119; tick++) waitingField.AI();
            Check(waitingField.Projectile.active && waitingField.Projectile.scale == 0f,
                "remote field tolerates packet delay and rejects wrong-owner identity");
            arrivingCore.Projectile.active = true;
            for (int tick = 0; tick < 3; tick++) waitingField.AI();
            Check(Flag(waitingField, "IsWaterActive") && waitingField.Projectile.Center == arrivingCore.Projectile.position + new Vector2(20, 13),
                "remote field binds arriving core by identity and starts growth");
            foreach (int slot in new[] { 14, 15, 16, 17 }) GameMain.projectile[slot].active = false;
            GameMain.netMode = NetmodeID.SinglePlayer;
            GameMain.myPlayer = 0;
            underCloud = false;
            MethodInfo killMethod = typeof(Projectile).GetMethod("Kill", Type.EmptyTypes);
            int finalRemovals = 0;
            Action<Projectile> finalKill = projectile =>
            {
                finalRemovals++;
                projectile.ModProjectile?.Kill(projectile.timeLeft);
                projectile.active = false;
            };
            HookEndpointManager.Add(killMethod, finalKill);
            MethodInfo aiMethod = typeof(Projectile).GetMethod("AI", Type.EmptyTypes);
            Action<Projectile> modAi = projectile => projectile.ModProjectile?.AI();
            HookEndpointManager.Add(aiMethod, modAi);
            var lifecycle = new WaterSummonLifecycle();
            lifecycle.Load();
            try
            {
                spawns.Clear();
                summon.Projectile.Kill();
                Check(summon.Projectile.active && field.Projectile.active && Flag(summon, "IsExpiring") && Flag(field, "IsExpiring"),
                    "direct engine Kill begins both bursts while leaving both drawable");
                Check(!summon.Projectile.minion && summon.Projectile.extraUpdates == 0 && !Inside(player.Hitbox),
                    "retiring summon releases minion slot and water physics immediately");
                for (int tick = 0; tick < 61; tick++)
                {
                    summon.Projectile.Kill();
                    field.Projectile.Kill();
                    summon.Projectile.Update(summon.Projectile.whoAmI);
                    field.Projectile.Update(field.Projectile.whoAmI);
                    if (tick == 0)
                    {
                        Console.WriteLine($"Dismissal engine tick: numUpdates={summon.Projectile.numUpdates}, extraUpdates={summon.Projectile.extraUpdates}, timer={typeof(WaterBall).GetField("expirationTimer", All).GetValue(summon)}");
                        Check((int)typeof(WaterBall).GetField("expirationTimer", All).GetValue(summon) == 1,
                            "native single-update tick advances the core expiration timer");
                    }
                }
                Check(summon.Projectile.active && field.Projectile.active && finalRemovals == 0 && spawns.Count == 0,
                    "repeated removal requests do not skip or restart burst, and pulses stop");
                summon.Projectile.Update(summon.Projectile.whoAmI);
                field.Projectile.Update(field.Projectile.whoAmI);
                Check(!summon.Projectile.active && !field.Projectile.active && finalRemovals == 2, "both finish removal only after sixty-two burst ticks");
                foreach (int slot in new[] { 4, 5, 6 }) GameMain.projectile[slot].Update(slot);
                Check(new[] { 4, 5, 6 }.All(slot => !GameMain.projectile[slot].active),
                    "all foreground and foam child projectiles retire after the core finishes");
                var early = Attach<WaterSummon>(21, 106);
                early.OnSpawn(null);
                early.Projectile.Kill();
                Check(!Flag(early, "IsStarting") && Flag(early, "IsExpiring"), "unsummon during formation cancels startup and starts burst");
                var remote = Attach<WaterSummon>(22, 106);
                RoundTrip(early, remote);
                Check(Flag(remote, "IsExpiring") && !Flag(remote, "IsStarting") && !remote.Projectile.minion && remote.Projectile.extraUpdates == 0,
                    "remote removal state stops startup, minion selection and double updates");
                for (int tick = 0; tick < 62; tick++)
                {
                    early.Projectile.Update(21);
                    remote.Projectile.Update(22);
                }
                Check(!early.Projectile.active && !remote.Projectile.active,
                    "early dismissal and received removal state finish under native updates");
                var plain = new Projectile { active = true };
                plain.Kill();
                Check(!plain.active, "ordinary projectile Kill stays immediate");
                var lostCore = Attach<WaterSummon>(23, 106);
                var lostField = Attach<WaterSummonField>(24, 108);
                lostField.Projectile.ai[0] = lostCore.Projectile.identity;
                lostField.OnSpawn(null);
                for (int tick = 0; tick < 14; tick++) lostField.AI();
                float lastScale = lostField.Projectile.scale;
                lostCore.Projectile.active = false;
                lostField.AI();
                Check(Flag(lostField, "IsExpiring") && lostField.Projectile.scale == lastScale, "unexpected parent loss preserves field size for its burst");
                for (int tick = 0; tick < 62; tick++) lostField.Projectile.Update(24);
                Check(!lostField.Projectile.active, "orphaned field finishes its own burst");
                var expired = Attach<WaterSummon>(25, 106);
                player.ownedProjectileCounts[100] = 0;
                expired.Projectile.timeLeft = 2;
                expired.Projectile.Update(25);
                Check(Flag(expired, "IsExpiring") && expired.Projectile.active, "natural lifetime expiration uses same unsummon");
                for (int tick = 0; tick < 62; tick++) expired.Projectile.Update(25);
                Check(!expired.Projectile.active, "natural lifetime expiration finishes under native updates");
                player.ownedProjectileCounts[100] = 1;
                foreach (bool disconnected in new[] { false, true })
                {
                    var ownerLost = Attach<WaterSummon>(26, 106);
                    player.dead = !disconnected;
                    player.active = !disconnected;
                    ownerLost.Projectile.Update(26);
                    Check(Flag(ownerLost, "IsExpiring"), "owner loss starts water burst, disconnected=" + disconnected);
                    for (int tick = 0; tick < 62; tick++) ownerLost.Projectile.Update(26);
                    Check(!ownerLost.Projectile.active, "owner loss finishes water burst, disconnected=" + disconnected);
                    player.active = true;
                    player.dead = false;
                }
                var formation = Attach<WaterSummon>(27, 106);
                formation.OnSpawn(null);
                spawns.Clear();
                for (int tick = 0; tick < 11; tick++) formation.Projectile.Update(27);
                Check(Flag(formation, "IsStarting"), "native double updates do not speed up core formation");
                formation.Projectile.Update(27);
                Check(!Flag(formation, "IsStarting") && spawns.Count == 0,
                    "native formation completes in twelve ticks without premature pulse");
                for (int tick = 0; tick < 149; tick++) formation.Projectile.Update(27);
                Check(spawns.Count == 0, "native pulse cadence waits for all three hundred AI updates");
                formation.Projectile.Update(27);
                Check(spawns.Count == 2 && spawns[0].Type == 101 && spawns[1].Type == 108,
                    "native double updates fire the damaging pulse before field creation");
                formation.Projectile.active = false;
            }
            finally
            {
                lifecycle.Unload();
                HookEndpointManager.Remove(aiMethod, modAi);
                HookEndpointManager.Remove(killMethod, finalKill);
            }
            var normalBall = Attach<WaterBall>(9, 107);
            normalBall.Projectile.ai[1] = 1;
            normalBall.OnSpawn(null);
            Check(Flag(normalBall, "IsStarting"), "ordinary water balls retain held startup");
            Console.WriteLine($"Passed {checks} WaterSummon runtime checks. Mod MVID={typeof(WaterSummon).Module.ModuleVersionId}");
        }
        finally
        {
            HookEndpointManager.Remove(lightMethod, light);
            HookEndpointManager.Remove(spawnMethod, spawn);
            HookEndpointManager.Remove(cloudMethod, cloud);
        }
        CheckNativeCenterLighting();
    }
}

