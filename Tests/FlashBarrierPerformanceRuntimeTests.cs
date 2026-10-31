using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Security.Cryptography;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using MonoMod.RuntimeDetour.HookGen;
using MonoMod.Cil;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ReLogic.Content;
using SariaMod;
using SariaMod.Dusts;
using SariaMod.Items;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static IncrementalHash barrierTrace;
    private static MemoryStream barrierFrame;
    private static BinaryWriter barrierFrameWriter;
    private static int barrierTraceFrames;

    private static void CheckBarrierAudioPreload()
    {
        Type preloadType = typeof(FlashBarrier).Assembly.GetType("SariaMod.FlashBarrierAudio");
        if (preloadType == null) return; // The same fixture also measures the saved pre-optimization build.
        var setup = preloadType.GetMethod("PostSetupContent", All);
        var paths = new List<string>();
        Func<string, AssetRequestMode, Asset<SoundEffect>> record = (path, mode) =>
        {
            Check(mode == AssetRequestMode.ImmediateLoad, "barrier audio completes decoding during content setup");
            paths.Add(path);
            return null;
        };
        ILContext.Manipulator interceptRequests = il =>
        {
            var cursor = new ILCursor(il);
            while (cursor.TryGotoNext(MoveType.Before, instruction => instruction.OpCode == OpCodes.Call
                && instruction.Operand is MethodReference method && method.Name == "Request"
                && method.DeclaringType.FullName == typeof(ModContent).FullName))
            {
                cursor.Remove();
                cursor.EmitDelegate(record);
            }
        };
        HookEndpointManager.Modify(setup, interceptRequests);
        bool savedServer = GameMain.dedServ;
        try
        {
            var system = (ModSystem)Activator.CreateInstance(preloadType);
            GameMain.dedServ = true; system.PostSetupContent();
            Check(paths.Count == 0, "dedicated server does not request barrier audio");
            GameMain.dedServ = false; system.PostSetupContent();
            Check(paths.SequenceEqual(new[] { "SariaMod/Sounds/FlashBarrierLoop" }),
                "barrier loop is preloaded without requesting the removed finishing accent");
        }
        finally { GameMain.dedServ = savedServer; HookEndpointManager.Unmodify(setup, interceptRequests); }
        Console.WriteLine("PASS: barrier audio decodes in client content setup and is skipped on dedicated servers.");
    }

    private static void BeginBarrierTrace()
    {
        if (Environment.GetEnvironmentVariable("SARIA_BARRIER_BENCH") != "1") return;
        barrierTrace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        barrierFrame = new MemoryStream();
        barrierFrameWriter = new BinaryWriter(barrierFrame);
        barrierTraceFrames = 0;
    }

    private static void RecordBarrierLight(Vector2 position, float red, float green, float blue)
    {
        if (barrierTrace == null) return;
        barrierFrameWriter.Write((byte)1);
        barrierFrameWriter.Write(position.X); barrierFrameWriter.Write(position.Y);
        barrierFrameWriter.Write(red); barrierFrameWriter.Write(green); barrierFrameWriter.Write(blue);
    }

    private static void RecordBarrierFrame(PsychicShimmerDust shimmer, List<Dust> spawned)
    {
        if (barrierTrace == null) return;
        barrierFrameWriter.Write((byte)2);
        barrierFrameWriter.Write(barrierTraceFrames++);
        barrierFrameWriter.Write(spawned.Count);
        foreach (Dust dust in spawned)
        {
            barrierFrameWriter.Write(dust.active);
            if (!dust.active) continue;
            barrierFrameWriter.Write(dust.position.X); barrierFrameWriter.Write(dust.position.Y);
            barrierFrameWriter.Write(dust.velocity.X); barrierFrameWriter.Write(dust.velocity.Y);
            barrierFrameWriter.Write(dust.rotation); barrierFrameWriter.Write(dust.scale);
            barrierFrameWriter.Write(dust.frame.X); barrierFrameWriter.Write(dust.frame.Y);
            barrierFrameWriter.Write(dust.frame.Width); barrierFrameWriter.Write(dust.frame.Height);
            barrierFrameWriter.Write(shimmer.GetAlpha(dust, Color.White)?.PackedValue ?? 0u);
        }
        barrierTrace.AppendData(barrierFrame.GetBuffer(), 0, (int)barrierFrame.Length);
        barrierFrame.SetLength(0);
    }

    private static void CompleteBarrierTrace()
    {
        if (barrierTrace == null) return;
        barrierTrace.AppendData(barrierFrame.GetBuffer(), 0, (int)barrierFrame.Length);
        Console.WriteLine($"BARRIER VISUAL/LIGHT TRACE: frames={barrierTraceFrames}, sha256={Convert.ToHexString(barrierTrace.GetHashAndReset())}");
        barrierTrace.Dispose(); barrierTrace = null;
        barrierFrameWriter.Dispose(); barrierFrame.Dispose();
    }

    private static void BenchmarkBarrierWork(Action reset, Action advanceDust)
    {
        if (Environment.GetEnvironmentVariable("SARIA_BARRIER_BENCH") != "1") return;
        CompleteBarrierTrace();
        reset();
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        var owner = NewOwner();
        var saria = NewSaria(); GameMain.projectile[0] = saria.Projectile;
        var barrier = new FlashBarrier();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(barrier,
            new Projectile { owner = 0, active = true, type = 600 });
        barrier.SetDefaults(); barrier.Projectile.ai[1] = saria.Projectile.identity;
        for (int i = 0; i < 200; i++) { barrier.AI(); advanceDust(); }
        BenchmarkBarrierCase("ready barrier AI", barrier.AI, 10000);

        object pattern = typeof(PsychicShimmerDust).GetMethod("CreatePatternHandle", All).Invoke(null, null);
        Action Bind(string name, params object[] arguments)
        {
            var method = typeof(PsychicShimmerDust).GetMethod(name, All);
            var parameters = method.GetParameters();
            return Expression.Lambda<Action>(Expression.Call(method,
                arguments.Select((value, i) => Expression.Constant(value, parameters[i].ParameterType)))).Compile();
        }
        Action setup = Bind("UpdatePattern", pattern, owner.Player.Center, 130f, 1f, true);
        setup();
        Action orbit = Bind("UpdateOrbitPattern", pattern, owner.Player.Center, 130f, 70);
        BenchmarkBarrierCase("expanded setup placements", setup, 2000);
        BenchmarkBarrierCase("expanded orbit", orbit, 2000);
        Action closing = Bind("UpdateFinishPattern", pattern, owner.Player.Center, 130f, 12);
        closing();
        BenchmarkBarrierCase("closing placements", closing, 2000);

        bool savedServer = GameMain.dedServ;
        GameMain.dedServ = true;
        var friendly = new Projectile { active = true, friendly = true, owner = 0, whoAmI = 800 };
        var global = new FairyProjectile();
        BenchmarkBarrierCase("friendly projectile reflection path", () => global.AI(friendly), 2000);
        GameMain.dedServ = savedServer;
        barrier.Kill(0); reset();
    }

    private static void BenchmarkBarrierCase(string name, Action action, int iterations)
    {
        for (int i = 0; i < 1000; i++) action();
        var durations = new double[7];
        long allocations = 0;
        for (int sample = 0; sample < durations.Length; sample++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++) action();
            durations[sample] = (Stopwatch.GetTimestamp() - start) * 1000000d / Stopwatch.Frequency / iterations;
            allocations += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Array.Sort(durations);
        Console.WriteLine($"BARRIER BENCH: {name}; medianUs={durations[3]:F4}; allocatedBytesPerCall={allocations / (double)(iterations * 7):F3}");
    }
}
