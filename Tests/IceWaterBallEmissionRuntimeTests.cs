using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour;
using SariaMod.Gores;
using SariaMod.Dusts;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;

// Real Projectile.Update scheduling and compiled WaterBall emission, with an
// isolated SnowfallDust spawn result. The real dust allocator, weighted pool and
// collision are exercised separately by SnowfallDustRuntimeTests.
internal static class IceWaterBallEmissionRuntimeTests
{
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly MethodInfo Emit = typeof(IceImbuedWaterBall)
        .GetMethod("SpawnFlightSnowDust", PrivateInstance);
    private static IceImbuedWaterBall waterBall;
    private static readonly List<Dust> pieces = new List<Dust>();
    private static readonly List<int> updateIndices = new List<int>();
    private static int allocationCalls;
    private static bool failAllocation;
    private static int checks;

    private sealed class SuccessfulRolls : UnifiedRandom
    {
        public int Rolls;
        public override int Next(int maxValue)
        {
            if (maxValue == 7) { Rolls++; return 0; }
            return base.Next(maxValue);
        }
    }

    private sealed class EndOfTick : Exception { }

    private static void AtAI(Projectile projectile)
    {
        updateIndices.Add(projectile.numUpdates);
        Emit.Invoke(waterBall, null);
        // Stop after the final AI entry, avoiding unrelated post-AI gameplay.
        if (projectile.numUpdates < 0) throw new EndOfTick();
    }

    private static bool Allocate(Vector2 position, out Dust dust, float spreadRadius)
    {
        allocationCalls++;
        dust = null;
        if (failAllocation) return false;
        dust = new Dust { active = true, position = position, velocity = new Vector2(0f, -7f),
            type = ModContent.DustType<SnowfallDust>(), scale = 0.8f, alpha = 255 };
        pieces.Add(dust);
        return true;
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + name);
        checks++;
        Console.WriteLine("PASS: " + name);
    }

    private static int Counter(string name) => (int)typeof(IceImbuedWaterBall)
        .GetField(name, PrivateInstance).GetValue(waterBall);

    private static void NextTick()
    {
        typeof(Main).GetField("_gameUpdateCount", BindingFlags.NonPublic | BindingFlags.Static)
            .SetValue(null, (uint)(Main.GameUpdateCount + 1));
    }

    private static void RunEngineTick(Projectile projectile)
    {
        NextTick();
        try { projectile.Update(0); }
        catch (EndOfTick) { return; }
        throw new InvalidOperationException($"Engine did not reach final AI entry: active={projectile.active}, "
            + $"numUpdates={projectile.numUpdates}, timeLeft={projectile.timeLeft}, "
            + $"AI entries={updateIndices.Count}.");
    }

    public static void Run()
    {
        Console.WriteLine($"Emission engine: {typeof(Projectile).Assembly.FullName}, "
            + $"MVID={typeof(Projectile).Module.ModuleVersionId}");
        Console.WriteLine($"Emission mod: {typeof(IceImbuedWaterBall).Assembly.Location}, "
            + $"MVID={typeof(IceImbuedWaterBall).Module.ModuleVersionId}");
        var timer = Stopwatch.StartNew();
        Main.player[0] = new Player { active = true };
        var random = new SuccessfulRolls();
        UnifiedRandom originalRandom = Main.rand;
        Main.rand = random;
        using var aiHook = new Hook(typeof(Projectile).GetMethod("AI"),
            typeof(IceWaterBallEmissionRuntimeTests).GetMethod(nameof(AtAI), BindingFlags.NonPublic | BindingFlags.Static));
        using var allocationHook = new Hook(typeof(SnowfallDust).GetMethod("TrySpawn"),
            typeof(IceWaterBallEmissionRuntimeTests).GetMethod(nameof(Allocate), BindingFlags.NonPublic | BindingFlags.Static));
        try
        {
            foreach (int extraUpdates in new[] { 0, 1, 2 })
            {
                FrozenGoreSystem.ClearAllTrackedGores();
                pieces.Clear();
                updateIndices.Clear();
                allocationCalls = random.Rolls = 0;
                waterBall = new IceImbuedWaterBall();
                var projectile = new Projectile { active = true, position = new Vector2(1600f),
                    owner = 0, type = 0, extraUpdates = extraUpdates, timeLeft = 2000,
                    ignoreWater = true, tileCollide = false, penetrate = -1, width = 88, height = 88 };
                typeof(ModProjectile).GetProperty("Entity", PrivateInstance | BindingFlags.Public)
                    .SetValue(waterBall, projectile);
                Main.projectile[0] = projectile;
                for (int tick = 0; tick < 120; tick++)
                {
                    if (timer.Elapsed.TotalSeconds > 30) throw new TimeoutException("Emission probe exceeded 30 seconds.");
                    RunEngineTick(projectile);
                    Emit.Invoke(waterBall, null); // An additional call in the same tick must not emit.
                }
                Assert(updateIndices.Count == 120 * (extraUpdates + 1)
                    && updateIndices[extraUpdates] == -1,
                    $"real engine AI scheduling with extraUpdates={extraUpdates}");
                if (extraUpdates == 0)
                    Assert(updateIndices.TrueForAll(index => index != 0),
                        "previous numUpdates==0 guard rejects every normal WaterBall AI call");
                Assert(random.Rolls == 240 && Counter("flightSnowDustRolls") == 240,
                    $"exactly two rolls per tick, including duplicate-call suppression, extraUpdates={extraUpdates}");
                Assert(allocationCalls == 240 && pieces.Count == 240
                    && Counter("flightSnowDustsSpawned") == 240 && pieces.TrueForAll(g => g.active),
                    $"240 live allocations coexist without the old 24-piece cap, extraUpdates={extraUpdates}");
                Assert(pieces.TrueForAll(g => g.type == ModContent.DustType<SnowfallDust>()
                    && g.velocity.Y == -7f && g.scale == 0.8f && g.alpha == 255),
                    $"emitter preserves snowfall helper's launch and hidden state, extraUpdates={extraUpdates}");

                Main.netMode = NetmodeID.Server;
                RunEngineTick(projectile);
                Assert(random.Rolls == 240 && allocationCalls == 240,
                    $"server performs no emission rolls or allocations, extraUpdates={extraUpdates}");
                Main.netMode = NetmodeID.SinglePlayer;
                failAllocation = true;
                RunEngineTick(projectile);
                Assert(Counter("flightSnowDustSpawnFailures") == 2
                    && Counter("flightSnowDustsSpawned") == 240,
                    $"failed allocations are diagnosed, not counted as live pieces, extraUpdates={extraUpdates}");
                failAllocation = false;
            }
        }
        finally
        {
            Main.rand = originalRandom;
            Main.netMode = NetmodeID.SinglePlayer;
            failAllocation = false;
            FrozenGoreSystem.ClearAllTrackedGores();
        }
        Console.WriteLine($"Completed {checks} emission regression checks.");
    }
}
