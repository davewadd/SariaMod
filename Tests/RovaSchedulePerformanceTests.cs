using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;

internal static partial class RovaTargetingRuntimeTests
{
    private static void CheckSchedulePerformance()
    {
        var travel = typeof(RovaBeam).GetMethod("GetTravelTicksToDistance", All).CreateDelegate<Func<float, float>>();
        var lead = typeof(RovaBeam).GetMethod("GetClockwiseAutoLead", All).CreateDelegate<Func<float, float>>();
        var length = typeof(RovaBeam).GetMethod("GetUnobstructedLengthAtTick", All).CreateDelegate<Func<int, float>>();
        var speed = typeof(RovaBeam).GetMethod("GetExtensionSpeed", All).CreateDelegate<Func<int, float>>();
        var turn = typeof(RovaBeam).GetMethod("GetAutoTurnSpeedForTick", All).CreateDelegate<Func<int, float>>();
        float OriginalTravel(float distance)
        {
            distance = MathHelper.Clamp(distance, 0f, 2000f);
            float reach = 0;
            for (int tick = 0; tick < 600; tick++)
            {
                reach += speed(tick);
                if (reach >= distance) return tick + 1;
            }
            return 600;
        }
        bool exact = true;
        for (int i = -100; i <= 8100; i++)
        {
            float distance = i * 0.25f;
            int tick = (int)OriginalTravel(distance);
            float rotation = 0;
            for (int j = 0; j < tick; j++) rotation += turn(j);
            exact &= travel(distance) == tick && lead(distance) == rotation;
        }
        float reach = 0;
        for (int tick = 0; tick <= 700; tick++)
        {
            exact &= length(tick) == Math.Min(2000, reach);
            if (reach < 2000) reach += speed(tick);
        }
        Check(exact && length(-1) == 0 && travel(float.NaN) == 600,
            "cached beam schedules match exact original extension ticks, angles and lengths across 8,201 distances");
        float checksum = 0;
        double Measure(Func<float, float> function)
        {
            for (int i = 0; i < 1000; i++) checksum += function(i % 2001);
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < 50000; i++) checksum += function(i % 2001);
            return timer.Elapsed.TotalMilliseconds / 50000;
        }
        Console.WriteLine($"Rova extension schedule CPU per query: before={Measure(OriginalTravel):F6}ms, after={Measure(travel):F6}ms, checksum={checksum}");
    }
}
