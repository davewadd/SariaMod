using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Dusts;
using SariaMod.Items.Ruby;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class LocatorPelletScalingTests
{
    private static void CheckPelletAllocations()
    {
        bool expectFix = Environment.GetEnvironmentVariable("SARIA_EXPECT_ALLOCATION_FIX") == "1";
        var global = new SariaMod.FairyProjectile();
        var pellet = NewPellet(0, new Vector2(400, 250));
        var projectile = pellet.Projectile;
        projectile.damage = 81;
        Action frame = () => { for (int i = 0; i < 999 * 2; i++) global.PostAI(projectile); };
        for (int i = 0; i < 10; i++) frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++) frame();
        long updateBytes = (GC.GetAllocatedBytesForCurrentThread() - before) / 60;
        double updateMs = Measure(frame, 100);
        Check(projectile.damage == 81 && projectile.active, "non-fire global PostAI preserves pellet state");
        if (expectFix) Check(updateBytes == 0, "999-pellet global PostAI has no warmed allocation");
        for (int i = 0; i < 100; i++) GC.KeepAlive(new LocatorPellet());
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 999; i++) GC.KeepAlive(new LocatorPellet());
        long spawnBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"999 pellets, two native global PostAI calls each: allocation/update={updateBytes} bytes, CPU/update={updateMs:F4} ms; constructors/999={spawnBytes} bytes.");
        CheckFireWarmthCallbacks();
        CheckLazyPelletRings(expectFix);
        CheckPelletSeparationOrdering();
    }

    private static void CheckFireWarmthCallbacks()
    {
        Type warmth = typeof(LocatorPellet).Assembly.GetType("SariaMod.SariaFireWarmth", true);
        var apply = (Action<Projectile>)warmth.GetMethod("ApplyAroundProjectile", All).CreateDelegate(typeof(Action<Projectile>));
        var fire = new Projectile { active = true, width = 20, height = 20 };
        var flame = new Flame();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(flame, fire);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(fire, flame);
        int netMode = GameMain.netMode, myPlayer = GameMain.myPlayer;
        Player[] players = GameMain.player;
        GameMain.player = new Player[GameMain.maxPlayers + 1];
        for (int i = 0; i < GameMain.player.Length; i++) GameMain.player[i] = new Player { whoAmI = i };
        GameMain.player[0].active = GameMain.player[1].active = true;
        GameMain.player[0].Center = new Vector2(1000, 1000);
        GameMain.player[1].Center = new Vector2(2200, 1000);
        var calls = new List<int>();
        MethodInfo addBuff = typeof(Player).GetMethod("AddBuff", All, null, new[] { typeof(int), typeof(int), typeof(bool), typeof(bool) }, null);
        Action<Action<Player, int, int, bool, bool>, Player, int, int, bool, bool> record =
            (_, player, type, duration, quiet, food) =>
            {
                Check(type == BuffID.Warmth && duration == 20 && player.resistCold, "native warmth buff arguments and resistance");
                calls.Add(player.whoAmI);
                fire.Center = GameMain.player[1].Center;
            };
        HookEndpointManager.Add(addBuff, record);
        try
        {
            GameMain.netMode = NetmodeID.SinglePlayer;
            fire.Center = GameMain.player[0].Center;
            apply(fire);
            Check(calls.Count == 2 && calls[0] == 0 && calls[1] == 1,
                "fire still visits players in order and re-reads live center after an earlier buff callback");
            calls.Clear();
            GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
            apply(fire);
            Check(calls.Count == 1 && calls[0] == 1, "client warmth applies only to the local player");
            calls.Clear();
            fire.active = false; apply(fire); apply(null);
            var nonFire = NewPellet(0, fire.Center).Projectile;
            GameMain.netMode = NetmodeID.SinglePlayer;
            apply(nonFire);
            Check(calls.Count == 0, "null, inactive and pellet warmth checks still produce no buffs");
            Console.WriteLine("PASS: warmth callback order, live projectile movement during buffs, client ownership and non-fire guards.");
        }
        finally
        {
            HookEndpointManager.Remove(addBuff, record);
            GameMain.player = players; GameMain.netMode = netMode; GameMain.myPlayer = myPlayer;
        }
    }

    private static void CheckLazyPelletRings(bool expectFix)
    {
        Type visualsType = typeof(LocatorPellet).Assembly.GetType("SariaMod.Items.Strange.LocatorShimmerVisuals", true);
        FieldInfo ringsField = visualsType.GetField("rings", All);
        Type handle = ringsField.FieldType.GetElementType();
        object fresh = Activator.CreateInstance(visualsType, true);
        var clearFresh = (Action)visualsType.GetMethod("Clear", All).CreateDelegate(typeof(Action), fresh);
        clearFresh();
        if (expectFix) Check(ringsField.GetValue(fresh) == null, "early Clear does not allocate disabled ring storage");
        foreach (int initialAge in new[] { 0, 200 })
        {
            string reference = Run(true, initialAge), actual = Run(false, initialAge);
            Check(reference == actual, "lazy ring state, pixels inputs, lights and random match eager handles at initial age " + initialAge);
        }
        Console.WriteLine("PASS: lazy ring storage matches eager handles through first enable, delayed age, same-tick toggles, repeated Clear and re-enable.");

        string Run(bool eager, int initialAge)
        {
            typeof(PsychicShimmerDust).GetMethod("ClearPattern", All).Invoke(null, null);
            Reset(7171); tick = 10000; tickField.SetValue(null, tick);
            var pellet = NewPellet(0, new Vector2(1400, 1200));
            pellet.Projectile.velocity = Vector2.Zero;
            object visuals = Activator.CreateInstance(visualsType, true);
            visualsType.GetField("DrawRings", All).SetValue(visuals, false);
            visualsType.GetField("EmitOriginalEffects", All).SetValue(visuals, false);
            visualsType.GetField("age", All).SetValue(visuals, initialAge);
            if (eager)
            {
                Array rings = Array.CreateInstance(handle, 2);
                for (int i = 0; i < 2; i++) rings.SetValue(Activator.CreateInstance(handle, true), i);
                ringsField.SetValue(visuals, rings);
            }
            var update = (Action<Projectile>)visualsType.GetMethod("Update", All).CreateDelegate(typeof(Action<Projectile>), visuals);
            var clear = (Action)visualsType.GetMethod("Clear", All).CreateDelegate(typeof(Action), visuals);
            var trace = new StringBuilder();
            for (int step = 0; step < 95; step++)
            {
                tickField.SetValue(null, ++tick);
                visualsType.GetField("DrawRings", All).SetValue(visuals, step > 0 && (step < 6 || step > 14));
                if (step is 10 or 11 or 50) clear();
                lights.Clear(); update(pellet.Projectile);
                if (step == 0)
                {
                    visualsType.GetField("DrawRings", All).SetValue(visuals, true);
                    update(pellet.Projectile);
                    if (expectFix && !eager) Check(ringsField.GetValue(visuals) == null, "same-tick enabling respects the original update gate");
                }
                trace.Append(step).Append(':');
                foreach (Dust dust in GameMain.dust)
                    if (dust.active) trace.Append(dust.dustIndex).Append(',').Append(BitConverter.SingleToInt32Bits(dust.position.X))
                        .Append(',').Append(BitConverter.SingleToInt32Bits(dust.position.Y)).Append(',')
                        .Append(dust.frame).Append(',').Append(dust.color.PackedValue).Append(',')
                        .Append(dust.scale.ToString("R")).Append(',').Append(dust.rotation.ToString("R")).Append(';');
                foreach (var light in lights) trace.Append(light);
                trace.Append('/').Append(GameMain.rand.Next()).Append('|');
            }
            clear();
            return trace.ToString();
        }
    }

    private static void CheckPelletSeparationOrdering()
    {
        Projectile[] original = GameMain.projectile;
        float negativeZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        float nan = BitConverter.Int32BitsToSingle(unchecked((int)0xFFC12345));
        try
        {
            foreach (Vector2 initial in new[] { Vector2.Zero, new Vector2(negativeZero), new Vector2(83.125f, -87.5f),
                new Vector2(nan, float.PositiveInfinity), new Vector2(float.NegativeInfinity, nan) })
            for (int scene = 0; scene < 7; scene++)
            {
                var pellet = NewPellet(3, new Vector2(400, 250));
                Projectile p = pellet.Projectile;
                p.velocity = initial; p.timeLeft = 550;
                object visuals = typeof(LocatorPellet).GetField("tailVisuals", All).GetValue(pellet);
                visuals.GetType().GetField("nextParticleTick", All).SetValue(visuals, ulong.MaxValue);
                Projectile[] slots = new Projectile[scene == 5 ? 13 : GameMain.maxProjectiles];
                for (int i = 0; i < slots.Length; i++) slots[i] = new Projectile { active = true, owner = 0,
                    position = scene == 0 ? new Vector2(9000, 9000) : p.position + new Vector2(i % 17 - 8, i % 13 - 6) };
                if (scene == 2)
                    for (int i = 0; i < slots.Length; i++) { slots[i].active = i % 3 != 0; slots[i].owner = i % 5 == 0 ? 1 : 0; }
                slots[3] = p;
                if (scene == 3) { slots[8] = p; slots[9] = p; }
                if (scene == 4) slots[13] = null;
                if (scene == 6) slots = null;
                var reference = new Projectile { velocity = initial };
                Type expectedError = null;
                try
                {
                    for (int i = 0; i < GameMain.maxProjectiles; i++)
                    {
                        Projectile other = slots[i];
                        if (i == p.whoAmI) continue;
                        float horizontal = Math.Abs(p.position.X - other.position.X);
                        if (horizontal < p.width && horizontal + Math.Abs(p.position.Y - other.position.Y) < p.width
                            && other.active && other.owner == p.owner)
                        {
                            if (p.position.X < other.position.X) reference.velocity.X -= .04f;
                            else reference.velocity.X += .04f;
                            if (p.position.Y < other.position.Y) reference.velocity.Y -= .04f;
                            else reference.velocity.Y += .04f;
                        }
                    }
                    reference.velocity *= .985f;
                }
                catch (Exception error) { expectedError = error.GetType(); }
                GameMain.projectile = slots;
                Type actualError = null;
                try { pellet.AI(); }
                catch (Exception error) { actualError = error.GetType(); }
                Check(expectedError == actualError
                    && BitConverter.SingleToInt32Bits(reference.velocity.X) == BitConverter.SingleToInt32Bits(p.velocity.X)
                    && BitConverter.SingleToInt32Bits(reference.velocity.Y) == BitConverter.SingleToInt32Bits(p.velocity.Y),
                    $"separation preserves raw float bits, slot order and partial exception state, scene {scene}, initial={initial}, expected={reference.velocity}/{expectedError}, actual={p.velocity}/{actualError}");
            }
        }
        finally { GameMain.projectile = original; }
        Console.WriteLine("PASS: native separation additions, signed zero/NaN/infinity, dense mixed owners, self aliases and partial exception state.");
    }
}
