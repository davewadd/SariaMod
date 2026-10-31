using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static class RovaTargetingRuntimeLoader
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
        Console.WriteLine("Fixture loader: resolving Terraria dependencies from " + install);
        try { Run(); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run() => RovaTargetingRuntimeTests.Run();
}

internal static partial class RovaTargetingRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static int checks;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        checks++;
        Console.WriteLine("PASS: " + message);
    }

    private static object Call(object value, string method, params object[] args) => value.GetType().GetMethod(method, All).Invoke(value, args);
    private static T Get<T>(object value, string field) => (T)value.GetType().GetField(field, All).GetValue(value);
    private static void Set(object value, string field, object data) => value.GetType().GetField(field, All).SetValue(value, data);

    private static T Attach<T>(int slot, int owner, int type) where T : ModProjectile, new()
    {
        var state = new T();
        var projectile = new Projectile { whoAmI = slot, identity = slot, owner = owner, active = true,
            type = type, width = 20, height = 20, timeLeft = 600 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(state, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, state);
        projectile.Center = new Vector2(1000, 1000);
        GameMain.projectile[slot] = projectile;
        return state;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        GameMain.dedServ = true;
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();
        for (int i = 0; i < GameMain.npc.Length; i++) GameMain.npc[i] = new NPC();
        var player = new Player { whoAmI = 0, active = true };
        GameMain.player[0] = player;
        var guide = Attach<ZtargetReal>(1, 0, 501);
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(ZtargetReal)).GetProperty("Instance", All).SetValue(null, guide);
        CheckAim(player, guide.Projectile);
        CheckManualLaunchAim(player, guide.Projectile);
        CheckLiquidBlocking();
        CheckAutomaticIntercept();
        CheckTerrainSweep();
        CheckCommittedCharge();
        CheckSchedulePerformance();
        Console.WriteLine($"Passed {checks} Rova targeting checks.");
    }

    private static void CheckAim(Player player, Projectile guide)
    {
        var beam = Attach<RovaBeam>(0, 0, 500);
        beam.Projectile.ai[1] = 5f;
        Set(beam, "AutoSweepMode", true);
        Set(beam, "BeamActiveTimer", 240);
        Set(beam, "BeamStartupTimer", 180);
        guide.Center = beam.Projectile.Center + new Vector2(0, 2000);
        Call(beam, "UpdateAim", player);
        Check(beam.Projectile.ai[1] < 5f && Get<int>(beam, "AutoSweepTimer") == 1,
            "a guide at the range limit leaves a fresh automatic sweep running");
        guide.Center = beam.Projectile.Center + new Vector2(0, 100);
        guide.owner = 1;
        Call(beam, "UpdateAim", player);
        Check(Get<int>(beam, "AutoSweepTimer") == 2, "another player's guide cannot steer this beam");
        guide.owner = 0;
        guide.Center = beam.Projectile.Center;
        Call(beam, "UpdateAim", player);
        Check(Get<int>(beam, "AutoSweepTimer") == 3, "a guide at the beam origin does not force an arbitrary angle");
        beam.Projectile.rotation = 0f;
        guide.Center = beam.Projectile.Center + new Vector2(0, 1999);
        Call(beam, "UpdateAim", player);
        Check(Math.Abs(beam.Projectile.rotation - 0.026f) < 0.0001f, "nearby right-hold guide uses the existing slow turn speed");
        Check(beam.Projectile.ai[1] == 0f && Get<int>(beam, "AutoSweepTimer") == 3 && !Get<bool>(beam, "AutoSweepMode"),
            "right-hold guidance takes over this shot's sweep just like the red marker");
        Check(Get<int>(beam, "BeamActiveTimer") == 240 && Get<int>(beam, "BeamStartupTimer") == 180,
            "guidance does not restart the attack lifetime or startup");
        float heldAngle = beam.Projectile.rotation;
        guide.active = false;
        Call(beam, "UpdateAim", player);
        Check(beam.Projectile.rotation == heldAngle && Get<int>(beam, "AutoSweepTimer") == 3,
            "releasing right mouse keeps the last manual heading instead of restarting the sweep");
        guide.active = true;
        guide.Center = beam.Projectile.Center + new Vector2(0, 2001);
        Call(beam, "UpdateAim", player);
        Check(beam.Projectile.rotation == heldAngle && !Get<bool>(beam, "AutoSweepMode"),
            "an out-of-range guide cannot redirect a beam after manual takeover");
        Call(beam, "ResetPhaseForFreshAdmission", 5f);
        Check(beam.Projectile.timeLeft > 0 && Get<bool>(beam, "AutoSweepMode")
            && Get<int>(beam, "AutoSweepTimer") == 0 && Get<int>(beam, "BeamActiveTimer") == 0,
            "fresh beam admission resets the previous shot's manual takeover");
        beam.Projectile.ai[1] = 5f;
        Call(beam, "UpdateAim", player);
        Check(beam.Projectile.ai[1] < 5f && Get<int>(beam, "AutoSweepTimer") == 1,
            "the next automatic shot sweeps normally when no guide is in range");
        guide.active = false;
        var red = Attach<Ztarget4>(2, 0, 502);
        Set(beam, "BeamActiveTimer", 2);
        red.Projectile.Center = beam.Projectile.Center + new Vector2(0, -100);
        beam.Projectile.rotation = 0f;
        Call(beam, "UpdateAim", player);
        Check(Math.Abs(beam.Projectile.rotation + 0.026f) < 0.0001f,
            "the red marker retains its original slow manual aiming");
        Check(beam.Projectile.ai[1] == 0f && !Get<bool>(beam, "AutoSweepMode"),
            "the red marker retains its original automatic sweep override");
        guide.active = true;
        guide.Center = beam.Projectile.Center + new Vector2(0, 100);
        Call(beam, "UpdateAim", player);
        Check(Math.Abs(beam.Projectile.rotation) < 0.0001f,
            "nearby right-hold guidance takes priority while the red marker also exists");
        guide.Center = beam.Projectile.Center + new Vector2(0, 2001);
        Call(beam, "UpdateAim", player);
        Check(Math.Abs(beam.Projectile.rotation + 0.026f) < 0.0001f,
            "out-of-range right-hold guidance falls back to the red marker");
        guide.active = false;
        red.Projectile.owner = 1;
        beam.Projectile.rotation = 0f;
        Call(beam, "UpdateAim", player);
        Check(beam.Projectile.rotation == 0f, "another player's red marker cannot steer the beam");
        red.Projectile.active = false;
        beam.Projectile.ai[1] = 0f;
        beam.Projectile.rotation = 0f;
        player.MinionAttackTargetNPC = 0;
        GameMain.npc[0] = new NPC { active = true, position = new Vector2(1000, 800) };
        Call(beam, "UpdateAim", player);
        Check(beam.Projectile.rotation < 0f, "the selected-NPC fallback still works without guidance");
        guide.active = true;
        guide.Center = beam.Projectile.Center + new Vector2(0, 100);
        Call(beam, "UpdateAim", player);
        Check(Math.Abs(beam.Projectile.rotation) < 0.0001f, "right-hold guidance takes priority over a selected NPC");
        player.MinionAttackTargetNPC = -1;
        guide.active = false;
        beam.Projectile.rotation = 0.4f;
        Call(beam, "UpdateAim", player);
        Check(beam.Projectile.rotation == 0.4f, "a nonguided beam with no remaining sweep or NPC keeps its heading");
    }

    private static void CheckManualLaunchAim(Player player, Projectile guide)
    {
        var beam = Attach<RovaBeam>(0,0,500);
        var red = Attach<Ztarget4>(2,0,502);
        var center = Attach<RovaCenter>(3,0,503);
        foreach (bool useGuide in new[] { true, false })
        foreach (float angle in new[] { -2.8f, -MathHelper.PiOver2, 1.9f })
        {
            guide.active = useGuide; guide.owner = 0;
            red.Projectile.active = !useGuide;
            Vector2 point = beam.Projectile.Center + angle.ToRotationVector2()*400f;
            guide.Center = red.Projectile.Center = point;
            Set(center,"CurrentAngle",0.5f); Set(center,"NextBeamAutoRotates",true);
            Set(center,"AutoTargetNpcIndex",0); Set(center,"StateTimer",227);
            Call(center,"SetManualLaunchAim",point);
            Check(Math.Abs(MathHelper.WrapAngle(Get<float>(center,"CurrentAngle")-angle)) < 0.0001f
                && !Get<bool>(center,"NextBeamAutoRotates") && Get<int>(center,"AutoTargetNpcIndex") == -1
                && Get<int>(center,"StateTimer") == 227,
                "a pre-existing cursor sets the center's exact launch angle without restarting its charge");
            Set(beam,"BeamActiveTimer",1); Set(beam,"AutoSweepMode",true);
            beam.Projectile.ai[1] = 6.8f; beam.Projectile.rotation = 0.5f;
            Call(beam,"UpdateAim",player);
            Check(Math.Abs(MathHelper.WrapAngle(beam.Projectile.rotation-angle)) < 0.0001f
                && beam.Projectile.ai[1] == 0f && !Get<bool>(beam,"AutoSweepMode"),
                "a fresh beam fires directly at its existing "+(useGuide ? "Z-target" : "red marker")+" instead of sweeping to it");
            guide.Center = red.Projectile.Center = beam.Projectile.Center+(angle+0.8f).ToRotationVector2()*400f;
            Set(beam,"BeamActiveTimer",2); Call(beam,"UpdateAim",player);
            Check(Math.Abs(MathHelper.WrapAngle(beam.Projectile.rotation-angle)-0.026f) < 0.0001f,
                "cursor movement after launch retains the normal slow beam steering");
        }
        guide.active = red.Projectile.active = false;
        center.Projectile.active = beam.Projectile.active = false;
    }
}
