using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria;
using GameMain = Terraria.Main;

// What her mind costs: time for one tick and garbage, in the situations that make her think the most.
internal static partial class SariaFreeRoamRuntimeTests
{
    private delegate void Think(Saria saria, Player owner, Player followed, FairyPlayer controls, bool authority, bool paused, bool enemyInAim, Vector2 enemyAim);

    private static readonly Think ThinkNow = (Think)typeof(Saria).GetMethod("UpdateFreeRoam", All).CreateDelegate(typeof(Think));

    private static void Costs()
    {
        Begin("cost", "Her mind stays small next to a frame of 16,700 microseconds, never causes a hitch and makes next to no garbage.");
        CostOf("standing beside her owner", () => { Flat(); Together(200, 197, 100); }, _ => OwnerKeys(0));
        CostOf("walking along over flat ground", () => { Flat(1600); Together(200, 197, 100); }, _ => OwnerKeys(1));
        CostOf("following through David's course", () => { BuildCourse(); Together(336, 334, 230); }, Tour());
        CostOf("on her own", () => { Flat(700); Together(300, 297, 100); Order("OnHerOwn"); }, _ => OwnerKeys(0));
        CostOf("twelve enemies after her", () =>
        {
            Flat(700); Together(300, 297, 100);
            for (int i = 0; i < 12; i++) Creature(i, i % 2 == 0 ? 318 + i * 2 : 282 - i * 2, 100);
        }, _ => { for (int i = 0; i < 12; i++) Hunts(GameMain.npc[i], 1f + i * 0.12f); });
    }

    private static Action<int> Tour()
    {
        int index = 3;
        Action<int> lead = null;
        return tick =>
        {
            if (lead == null || tick % 420 == 0)
            {
                object exercise = Exercises[4 + index++ % 80];
                var to = (Vector2)Course.GetMethod("Point", All).Invoke(null, new object[] { Get<int>(exercise, "X"), Get<int>(exercise, "Y") });
                try { lead = Lead(Footing(to)); } catch (InvalidOperationException) { lead = _ => { }; }
            }
            if (Apart < 20f) lead(tick);
        };
    }

    private static void CostOf(string name, Action scene, Action<int> script) => Task(name, () =>
    {
        scene();
        var times = new List<double>(12000);
        long garbage = 0;
        for (int tick = 0; tick < 6000; tick++)
        {
            script(tick);
            NextTick();
            long bytes = GC.GetAllocatedBytesForCurrentThread(), before = Stopwatch.GetTimestamp();
            ThinkNow(saria, player, followed, fairy, true, false, enemyInAim, enemyAim);
            double time = (Stopwatch.GetTimestamp() - before) * 1e6 / Stopwatch.Frequency;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (tick > 1200) { times.Add(time); garbage += bytes; }
            if (Details && time > 300)
            {
                object plan = Get<object>(Get<object>(Mind, "travel"), "planner");
                Console.WriteLine($"      {time:F0} us at tick {tick}, {Wish}, flying {Get<bool>(plan, "flying")}, work {Get<int>(plan, "work")}, state {Get<object>(plan, "State")}, moves {Get<int>(Get<object>(Get<object>(Mind, "travel"), "hands"), "count")}, collections {GC.CollectionCount(0)}");
            }
            MoveBody();
        }
        times.Sort();
        double At(double share) => times[(int)((times.Count - 1) * share)];
        string numbers = $"average {times.Average():F1}, half below {At(0.5):F1}, 99 % below {At(0.99):F0}, 99.9 % below {At(0.999):F0}, worst {times[^1]:F0} microseconds, {garbage / (double)times.Count:F1} bytes a tick";
        Console.WriteLine($"    {name}: {numbers}");
        return times.Average() > 60 || At(0.999) > 600 || garbage / (double)times.Count > 40 ? numbers : null;
    });
}
