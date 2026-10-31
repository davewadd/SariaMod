using System;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;

internal static partial class PsychicFieldRuntimeTests
{
    private delegate void PrepareGap(ReadOnlySpan<Vector2> centers);
    private static void GapRules()
    {
        Type type = Authority.Assembly.GetType("SariaMod.Items.Strange.PsychicFieldGapGeometry", true);
        object geometry = Activator.CreateInstance(type, true);
        var prepare = (PrepareGap)type.GetMethod("Prepare", All).CreateDelegate(typeof(PrepareGap), geometry);
        var contains = (Func<Vector2, bool>)type.GetMethod("Contains", All).CreateDelegate(typeof(Func<Vector2, bool>), geometry);
        Vector2 origin = new(8000, 8000);
        Vector2[] Polygon(int n, float side, float rotation = .13f)
        {
            var positions = new Vector2[n];
            float radius = side / (2 * MathF.Sin(MathF.PI / n));
            for (int i = 0; i < n; i++) positions[i] = origin + (i * MathHelper.TwoPi / n + rotation).ToRotationVector2() * radius;
            return positions;
        }
        foreach (int n in new[] { 3, 4, 5, 6 })
        {
            var positions = Polygon(n, 1270);
            prepare(positions);
            Check(contains(origin) == (n <= 4), "only enclosed holes up to half a circle are filled");
            Check(!contains(origin + new Vector2(3000, 0)), "outside concavities are never filled");
            prepare(positions.AsSpan(0, n - 1));
            Check(!contains(origin), "removing a boundary member opens the gap");
        }
        prepare(Polygon(3, 1280.1f)); Check(!contains(origin), "tiny open channels do not close by proximity");
        prepare(new[] { origin, origin, origin }); Check(!contains(origin), "duplicate centers do not create holes");
        var duplicateTriangle = Polygon(3, 1270);
        prepare(new[] { duplicateTriangle[0], duplicateTriangle[1], duplicateTriangle[2], duplicateTriangle[0] });
        Check(contains(origin), "a coincident fourth field preserves the three-circle hole");
        foreach (float rotation in new[] { 0f, MathHelper.PiOver2, MathHelper.Pi })
        {
            prepare(Polygon(3, 1270, rotation));
            if (!contains(origin))
            {
                Console.WriteLine($"Gap seam rotation={rotation}, holes={Get<int>(geometry, "HoleCount")}, arcs={Get<int>(geometry, "arcCount")}");
                Array arcs = Get<Array>(geometry, "arcs");
                for (int i = 0; i < Get<int>(geometry, "arcCount"); i++)
                {
                    object arc = arcs.GetValue(i);
                    Console.WriteLine($"Arc{i} field={Get<int>(arc, "Field")} keys={Get<int>(arc, "FirstKey")}->{Get<int>(arc, "LastKey")} angles={Get<double>(arc, "Start"):R}+{Get<double>(arc, "Sweep"):R}");
                }
            }
            Check(contains(origin), "circle seams do not break enclosed holes");
        }
        Vector2[] square = { origin + new Vector2(-640, -640), origin + new Vector2(640, -640),
            origin + new Vector2(640, 640), origin + new Vector2(-640, 640) };
        prepare(square); Check(contains(origin), "exact tangent square fills its enclosed hole");
        prepare(square.AsSpan(0, 2)); Check(!contains(origin), "two tangent circles create no hole");
        square[3].Y += .125f; prepare(square); Check(!contains(origin), "tiny opening in tangent square stays open");
        prepare(new[] { origin, origin + Vector2.One, new Vector2(float.NaN) });
        Check(!contains(origin), "invalid centers clear previous hole coverage");
        var triangle = Polygon(3, 1270);
        prepare(triangle);
        long allocation = GC.GetAllocatedBytesForCurrentThread(); var timer = Stopwatch.StartNew();
        for (int frame = 0; frame < 1000; frame++)
        {
            for (int i = 0; i < 3; i++) triangle[i] += new Vector2(.5f, .25f);
            prepare(triangle); contains(origin + new Vector2(frame * .5f, frame * .25f));
        }
        timer.Stop(); allocation = GC.GetAllocatedBytesForCurrentThread() - allocation;
        Check(allocation <= 40, "moving gap geometry uses fixed storage");
        Console.WriteLine($"Moving three-field gap: {timer.Elapsed.TotalMilliseconds / 1000:F5}ms/update, allocation={allocation}");
        Reset(); triangle = Polygon(3, 1270);
        for (int i = 0; i < 3; i++) NewField(i, triangle[i]);
        NPC npc = NewNpc(0, origin, 1); Step();
        Check((bool)Call(typeof(PsychicFieldSystem), null, "IsInsideField", origin), "player containment includes filled gap");
        Check(Power(npc, 0) == 3, "enemy in filled gap receives all three barrier origins");
        Terraria.Main.player[2].team = 1; Step();
        Check(!(bool)Call(typeof(PsychicFieldSystem), null, "IsInsideField", origin), "team split removes old gap coverage");
        Reset(NetmodeID.MultiplayerClient);
        for (int i = 0; i < 3; i++) NewField(i, triangle[i]);
        Step();
        Check(!(bool)Call(typeof(PsychicFieldSystem), null, "IsInsideField", origin), "unacknowledged client group cannot fill gap");
        for (int i = 10; i < 13; i++) Call(typeof(PsychicFieldProjectile), Terraria.Main.projectile[i].ModProjectile, "InstallLink", 73UL, (byte)3);
        Call(typeof(PsychicFieldSystem), null, "InvalidateFields"); Step();
        Check((bool)Call(typeof(PsychicFieldSystem), null, "IsInsideField", origin), "complete accepted client group fills hole");
        Call(typeof(PsychicFieldProjectile), Terraria.Main.projectile[12].ModProjectile, "InstallLink", 73UL, (byte)2);
        Call(typeof(PsychicFieldSystem), null, "InvalidateFields"); Step();
        Check(!(bool)Call(typeof(PsychicFieldSystem), null, "IsInsideField", origin), "partial replacement group drops cached client hole");
        Reset();
        Type profiler = Authority.Assembly.GetType("SariaMod.Performance.PerformanceProfiler", true);
        Type counters = Authority.Assembly.GetType("SariaMod.Performance.PerformanceCounter", true);
        string[] labels = (string[])profiler.GetField("CounterNames", All).GetValue(null);
        Check(labels.Length == (int)Enum.Parse(counters, "Count"), "all profiler counters have labels and initialization cannot fail on count mismatch");
    }
}
