using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.Utils;
using SariaMod;
using SariaMod.Buffs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static Action<Player, int> NativeFloorCalculation(bool patched)
    {
        using var method = new DynamicMethodDefinition(typeof(Player).GetMethod("Update", new[] { typeof(int) }));
        var body = method.Definition.Body;
        var instructions = body.Instructions;
        int start = Enumerable.Range(0, instructions.Count - 2).Single(i =>
            instructions[i].MatchLdarg(0) && instructions[i + 1].MatchLdfld<Player>("sticky")
            && (instructions[i + 2].OpCode == OpCodes.Brfalse || instructions[i + 2].OpCode == OpCodes.Brfalse_S));
        int end = Enumerable.Range(start + 1, instructions.Count - start - 2).First(i =>
            instructions[i].MatchLdarg(0) && instructions[i + 1].MatchLdfld<Player>("sandStorm"));
        var exit = instructions[end];
        var region = instructions.Skip(start).Take(end - start).ToArray();
        Console.WriteLine($"Native floor fixture: start={start}, end={end}, branchOperand={instructions[start + 2].Operand.GetType().Name}, capture={patched}.");
        Check(region.Any(i => i.MatchLdfld<Player>("slippy"))
            && region.Any(i => i.MatchLdfld<Player>("slippy2")), "installed floor calculation contains both ice branches");
        var finish = Instruction.Create(OpCodes.Ret);
        foreach (var instruction in region)
        {
            if (instruction.Operand is Instruction target && !region.Contains(target))
            {
                Check(target == exit, "native floor branch leaves only at its common exit");
                instruction.Operand = finish;
            }
        }
        instructions.Clear();
        foreach (var instruction in region) instructions.Add(instruction);
        instructions.Add(finish);
        body.ExceptionHandlers.Clear();
        if (patched)
        {
            using var context = new ILContext(method.Definition);
            context.Invoke((ILContext.Manipulator)typeof(SariaLinkCableRunStatsSystem)
                .GetMethod("CaptureBeforeFloorMovement", All).CreateDelegate(typeof(ILContext.Manipulator)));
        }
        return (Action<Player, int>)method.Generate().CreateDelegate(typeof(Action<Player, int>));
    }

    private static void CheckIceAndBlizzard()
    {
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        var system = new SariaLinkCableRunStatsSystem();
        system.Load(); system.Unload();
        var native = NativeFloorCalculation(false);
        var captured = NativeFloorCalculation(true);
        ResetTiles(); Tick(100);
        int oldSlidingTicks = 0, fixedSlidingTicks = 0;
        foreach (bool iceSkates in new[] { false, true })
        foreach (int terrain in new[] { 0, 1, 2, 3, 4, 5 })
        foreach (float acceleration in new[] { .08f, .19f })
        foreach (float speed in new[] { 3f, 5f })
        {
            var owner = NewOwner(); var player = owner.Player;
            player.maxRunSpeed = speed; player.accRunSpeed = 6.75f;
            player.runAcceleration = acceleration; player.runSlowdown = .2f;
            player.slippy = terrain == 1; player.slippy2 = terrain == 2;
            player.sticky = terrain == 3; player.powerrun = terrain == 4;
            player.runningOnSand = terrain == 5; player.desertBoots = true;
            player.iceSkate = iceSkates;
            var baseline = new Player { maxRunSpeed = speed, accRunSpeed = 6.75f,
                runAcceleration = acceleration, runSlowdown = .2f, slippy = player.slippy,
                slippy2 = player.slippy2, sticky = player.sticky, powerrun = player.powerrun,
                runningOnSand = player.runningOnSand, desertBoots = true, iceSkate = iceSkates };
            native(baseline, 0); captured(player, 0);
            Near(player.maxRunSpeed, baseline.maxRunSpeed, "capture preserves native player speed");
            Near(player.runAcceleration, baseline.runAcceleration, "capture preserves native player acceleration");
            Near(player.runSlowdown, baseline.runSlowdown, "capture preserves native player slipperiness");
            var run = Call(owner, "GetLinkCableRunStats");
            Near(Get<float>(run, "Speed"), speed, "Saria keeps equipment speed before owner floor changes");
            Near(Get<float>(run, "AccessorySpeed"), 6.75f, "Saria keeps accessory maximum");
            Near(Get<float>(run, "Acceleration"), acceleration, "Saria keeps equipment acceleration");
            Near(Get<float>(run, "Slowdown"), .2f, "Saria retains normal braking on owner ice or slime");
            var saria = NewSaria();
            Capture(owner, right: true); Call(saria, "ApplyLinkCableManualMovement", player, owner, true);
            Near(saria.Projectile.velocity.X, acceleration, "manual right movement consumes separate stats");
            saria.Projectile.velocity = new Vector2(1, 1);
            Capture(owner); Call(saria, "ApplyLinkCableManualMovement", player, owner, true);
            Near(saria.Projectile.velocity.X, .8f, "horizontal release ignores owner ice");
            Near(saria.Projectile.velocity.Y, .8f, "vertical release ignores owner ice");
            saria.Projectile.velocity = Vector2.Zero;
            Capture(owner, down: true); Call(saria, "ApplyLinkCableManualMovement", player, owner, true);
            Near(saria.Projectile.velocity.Y, acceleration, "downward acceleration ignores owner tile");
            if (terrain == 1 && !iceSkates && speed == 3f && acceleration == .08f)
            {
                float old = 3f, current = 3f;
                for (int tick = 0; tick < 150; tick++)
                {
                    old = (float)Motion.GetMethod("RunVelocity", All).Invoke(null,
                        new object[] { old, 0, speed, 6.75f, player.runAcceleration, player.runSlowdown, false });
                    current = (float)Motion.GetMethod("RunVelocity", All).Invoke(null,
                        new object[] { current, 0, speed, 6.75f, acceleration, .2f, false });
                    if (old > .001f) oldSlidingTicks++;
                    if (current > .001f) fixedSlidingTicks++;
                }
            }
        }
        Check(oldSlidingTicks > fixedSlidingTicks * 5, "native ice reproduces the inherited long slide");
        var lifetime = NewOwner();
        Tick(uint.MaxValue); captured(lifetime.Player, 0);
        lifetime.Player.runAcceleration = .001f;
        Tick(0); Near(Get<float>(Call(lifetime, "GetLinkCableRunStats"), "Acceleration"), .08f,
            "snapshot survives player/projectile counter increment and wrap");
        Tick(2); Near(Get<float>(Call(lifetime, "GetLinkCableRunStats"), "Acceleration"), .001f,
            "stale snapshot expires");
        lifetime.LinkCable = false; captured(lifetime.Player, 0);
        Check(!Get<bool>(lifetime, "hasLinkCableRunStats"), "leaving Link Cable invalidates the snapshot");
        var remote = NewOwner(); GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
        captured(remote.Player, 0); Check(!Get<bool>(remote, "hasLinkCableRunStats"), "observer cannot capture owner stats");
        GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 0;
        captured(remote.Player, 0); Check(!Get<bool>(remote, "hasLinkCableRunStats"), "server does not integrate manual movement");
        GameMain.netMode = NetmodeID.SinglePlayer;

        EnvironmentBuff(new StatLower(), 301);
        var climate = NewOwner().Player;
        bool savedRain = GameMain.raining;
        int climateCases = 0;
        foreach (int layer in Enumerable.Range(0, 5))
        foreach (bool snow in new[] { false, true })
        foreach (bool rain in new[] { false, true })
        foreach (bool immune in new[] { false, true })
        foreach (bool warm in new[] { false, true })
        foreach (bool weak in new[] { false, true })
        {
            climate.ZoneSkyHeight = layer == 0; climate.ZoneOverworldHeight = layer == 1;
            climate.ZoneDirtLayerHeight = layer == 2; climate.ZoneRockLayerHeight = layer == 3;
            climate.ZoneUnderworldHeight = layer == 4; climate.ZoneSnow = snow; GameMain.raining = rain;
            climate.buffType[0] = weak ? 301 : 0; climate.buffTime[0] = weak ? 10 : 0;
            Check(HasNativeBlizzardExposure(climate, immune, warm)
                == (layer < 2 && snow && rain && (!immune || (weak && !warm))),
                "blizzard cold respects depth and existing immunity/shelter rules");
            climateCases++;
        }
        GameMain.raining = savedRain;
        Console.WriteLine($"Ice isolation: original slide={oldSlidingTicks} ticks, isolated slide={fixedSlidingTicks} ticks; blizzard cases={climateCases}.");
        Console.WriteLine("PASS: installed native floor calculation, read-only equipment snapshot, separate horizontal/vertical motion, lifecycle/authority and blizzard depth.");
    }
}
