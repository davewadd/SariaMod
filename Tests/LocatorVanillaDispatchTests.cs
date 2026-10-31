using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour.HookGen;
using MonoMod.Utils;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class LocatorPelletScalingTests
{
    private static Type VanillaDispatchType => typeof(LocatorPellet).Assembly.GetType("SariaMod.Items.Strange.LocatorPelletVanillaAI", true);
    private static void InstallVanillaIdentityControl()
        => HookEndpointManager.Modify(typeof(Projectile).GetMethod("VanillaAI", All), (ILContext.Manipulator)(_ => { }));
    private static void InstallVanillaDispatchExperiment()
        => Check((bool)VanillaDispatchType.GetMethod("TryInstall", All).Invoke(null, new object[] { null }),
            "native zero-style AI optimization is active");

    private static void BenchmarkVanillaDispatch()
    {
        var vanilla = (Action<Projectile>)typeof(Projectile).GetMethod("VanillaAI", All).CreateDelegate(typeof(Action<Projectile>));
        var projectile = new Projectile { active = true, aiStyle = 0 };
        Action frame = () => { for (int i = 0; i < 999 * 2; i++) vanilla(projectile); };
        double milliseconds = Measure(frame, 1000);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        frame();
        Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "native inert AI allocates no memory");
        Console.WriteLine($"Native zero-style AI, 999 pellets/two subupdates: {milliseconds:F4} ms/update, optimized={Environment.GetEnvironmentVariable("SARIA_VANILLA_DISPATCH_OPT")}.");
        if (Environment.GetEnvironmentVariable("SARIA_DISPATCH_BENCHMARK_ONLY") != "1") CheckVanillaDispatchHooks();
    }

    private static void CheckVanillaDispatchHooks()
    {
        Type helper = VanillaDispatchType;
        var install = (Func<MethodInfo, bool>)helper.GetMethod("TryInstall", All).CreateDelegate(typeof(Func<MethodInfo, bool>));
        var remove = (Action)helper.GetMethod("RemovePatch", All).CreateDelegate(typeof(Action));
        MethodInfo method = typeof(Projectile).GetMethod("VanillaAI", All);
        var native = (Action<Projectile>)method.CreateDelegate(typeof(Action<Projectile>));
        var events = new List<string>();
        bool mutateStyle = false;
        int entries = 0, exits = 0, bodyCalls = 0;
        Action<Action<Projectile>, Projectile> observer = (original, p) =>
        {
            entries++; events.Add("vanilla before");
            if (mutateStyle) p.aiStyle = -1;
            original(p);
            exits++; events.Add("vanilla after");
        };
        HookEndpointManager.Add(method, observer);
        Action bodyProbe = () => bodyCalls++;
        ILContext.Manipulator earlier = il => new ILCursor(il).EmitDelegate(bodyProbe);
        Projectile[] originalProjectiles = GameMain.projectile;
        MethodInfo preAI = typeof(ProjectileLoader).GetMethod("PreAI", All), ai = typeof(ProjectileLoader).GetMethod("AI", All),
            postAI = typeof(ProjectileLoader).GetMethod("PostAI", All);
        Func<Func<Projectile, bool>, Projectile, bool> pre = (original, p) => { events.Add("pre"); return original(p); };
        Action<Action<Projectile>, Projectile> during = (original, p) => { events.Add("ai"); original(p); };
        Action<Action<Projectile>, Projectile> post = (original, p) => { events.Add("post"); original(p); };
        try
        {
            Check(install(null), "known zero-style path installs around existing native entry hooks");
            var p = new Projectile { aiStyle = 0, velocity = new Vector2(3, 4), damage = 81, timeLeft = 550 };
            native(p);
            Check(entries == 1 && exits == 1 && p.velocity == new Vector2(3, 4) && p.damage == 81 && p.timeLeft == 550,
                "zero-style native entry and after-original hooks run with unchanged state");
            mutateStyle = true; native(p); mutateStyle = false;
            Check(entries == 2 && exits == 2 && p.aiStyle == -1 && p.velocity == new Vector2(3, 4),
                "before-original style changes are visible to native fallback");

            HookEndpointManager.Add(preAI, pre); HookEndpointManager.Add(ai, during); HookEndpointManager.Add(postAI, post);
            var pellet = NewPellet(0, new Vector2(400, 250));
            pellet.Projectile.timeLeft = 550; pellet.Projectile.aiStyle = 0;
            object visuals = typeof(LocatorPellet).GetField("tailVisuals", All).GetValue(pellet);
            visuals.GetType().GetField("nextParticleTick", All).SetValue(visuals, ulong.MaxValue);
            foreach (Projectile other in GameMain.projectile) other.active = false;
            GameMain.projectile[0] = pellet.Projectile;
            events.Clear();
            ProjectileLoader.ProjectileAI(pellet.Projectile);
            Check(string.Join(",", events) == "pre,vanilla before,vanilla after,ai,post",
                "native loader preserves PreAI, VanillaAI entry/exit, mod AI and PostAI ordering");
            HookEndpointManager.Remove(preAI, pre); HookEndpointManager.Remove(ai, during); HookEndpointManager.Remove(postAI, post);

            remove();
            HookEndpointManager.Modify(method, earlier);
            Check(!install(null), "earlier native zero-style side effects reject the shortcut");
            p.aiStyle = 0; native(p);
            Check(bodyCalls == 1, "unrecognized zero-style body retains its original callback");
            remove(); HookEndpointManager.Unmodify(method, earlier);
            Check(!install(typeof(LocatorPelletScalingTests).GetMethod(nameof(UnknownVanillaAI), All)), "unknown module retains native behavior");
            Check(install(null), "known native zero-style proof reinstalls after rejection");
            Check((int)helper.GetProperty("VerifiedConditions", All).GetValue(null) == 188, "runtime validates all 188 native conditions");
            remove(); p.aiStyle = 0; native(p);
            Check(entries == exits && entries >= 5, "unload restores native body and retains external entry hooks");
            CheckVanillaProofGuards(method);
            Console.WriteLine("PASS: native AI entry/exit and loader callback ordering, live style mutation, proof rejection, unknown module and unload.");
        }
        finally
        {
            remove();
            HookEndpointManager.Unmodify(method, earlier);
            HookEndpointManager.Remove(preAI, pre); HookEndpointManager.Remove(ai, during); HookEndpointManager.Remove(postAI, post);
            HookEndpointManager.Remove(method, observer);
            GameMain.projectile = originalProjectiles;
        }
    }

    private static void UnknownVanillaAI() { }

    private static void CheckVanillaProofGuards(MethodInfo method)
    {
        using var definition = new DynamicMethodDefinition(method);
        using var context = new ILContext(definition.Definition);
        MethodInfo verify = VanillaDispatchType.GetMethod("VerifyZeroStylePath", All);
        bool Valid() => (bool)verify.Invoke(null, new object[] { context, 0 });
        Check(Valid(), "independent native body has the recognized zero-style path");
        bool initialization = context.Body.InitLocals;
        int localCount = context.Body.Variables.Count;
        var instructions = context.Body.Instructions;
        var reached = new ExceptionHandler(ExceptionHandlerType.Finally) { TryStart = instructions[0],
            TryEnd = instructions[4], HandlerStart = instructions[4], HandlerEnd = instructions[7] };
        context.Body.ExceptionHandlers.Add(reached);
        Check(!Valid(), "zero-style protected regions reject early return");
        context.Body.ExceptionHandlers.Remove(reached);
        object target = instructions[3].Operand;
        instructions[3].Operand = instructions[0];
        Check(!Valid(), "cyclic zero-style input rejects within the bounded proof");
        instructions[3].Operand = target;
        Check(Valid(), "proof guard fixtures restore the original native input");
        VanillaDispatchType.GetMethod("PatchVanillaAI", All).Invoke(null, new object[] { context });
        Check(context.Body.InitLocals == initialization && context.Body.Variables.Count == localCount,
            "zero-style prefix preserves the input local initialization and variables");
    }
}
