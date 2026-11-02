using System;
using System.Diagnostics;
using System.Text.Json;
using SariaMod.Performance;
using Terraria.ID;

internal static partial class PerformanceProfilerRuntimeTests
{
    private static Type ProjectileCosts => Profiler.Assembly.GetType("SariaMod.Performance.PerformanceProjectileCosts");

    private static void CheckProjectileCosts()
    {
        Reset();
        var observe = Profiler.Assembly.GetType("SariaMod.Performance.PerformanceFrameDiagnostics").GetMethod("ObserveEntity", All);
        void Observe(bool drawing, bool projectile, int type, double milliseconds)
        {
            long start = Stopwatch.GetTimestamp();
            Busy(milliseconds);
            observe.Invoke(null, new object[] { drawing, projectile, type, 0, 1, 0, start, false });
        }
        T Field<T>(object value, string name) => (T)value.GetType().GetProperty(name, All).GetValue(value);

        Set(ProjectileCosts, "SariaForm", 1);
        Call(ProjectileCosts, "TakeFrame"); Call(ProjectileCosts, "ClearSecond");
        // Forty cheap arrows cost more together than one slower bullet.
        for (int i = 0; i < 40; i++) Observe(false, true, ProjectileID.WoodenArrowFriendly, 0.05);
        Observe(false, true, ProjectileID.Bullet, 0.5);
        Observe(true, true, ProjectileID.Bullet, 0.3);
        Observe(false, true, ProjectileID.FallingStar, 0.1);
        Observe(false, false, NPCID.BlueSlime, 0.4);
        object frame = Call(ProjectileCosts, "TakeFrame");
        object arrows = Field<object>(frame, "Update1"), bullet = Field<object>(frame, "Update2");
        object star = Field<object>(frame, "Update3"), drawn = Field<object>(frame, "Draw1");
        Check(Field<string>(frame, "SariaForm") == "Water" && Field<int>(frame, "Updates") == 42 && Field<int>(frame, "Draws") == 1,
            "a frame's projectile costs carry Saria's form and count only projectile updates and draws");
        Check(Field<int>(arrows, "Type") == ProjectileID.WoodenArrowFriendly && Field<int>(arrows, "Count") == 40
            && Field<double>(arrows, "Milliseconds") >= 2.0 && Field<int>(bullet, "Type") == ProjectileID.Bullet
            && Field<int>(star, "Type") == ProjectileID.FallingStar,
            "many cheap projectiles of one type rank above one slower projectile");
        Check(Field<int>(drawn, "Type") == ProjectileID.Bullet && Field<int>(drawn, "Count") == 1
            && Field<double>(drawn, "Milliseconds") >= 0.3 && Field<object>(frame, "Draw2").Equals(Activator.CreateInstance(drawn.GetType())),
            "draw time is ranked separately from update time");
        string json = JsonSerializer.Serialize(frame, frame.GetType(), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        Check(json.Contains("\"content\":\"Terraria/WoodenArrowFriendly\"") && json.Contains("\"sariaForm\":\"Water\""),
            "spike frames name each costly projectile type and Saria's form: " + json.Substring(0, Math.Min(160, json.Length)));
        object empty = Call(ProjectileCosts, "TakeFrame");
        Check(Field<int>(empty, "Updates") == 0 && Field<double>(empty, "UpdateMs") == 0d
            && Field<object>(empty, "Update1").Equals(Activator.CreateInstance(arrows.GetType())),
            "each frame starts with fresh projectile totals");

        string line = (string)Call(ProjectileCosts, "TakeSecondLine");
        string[] columns = line.Split(',');
        string[] types = columns[4].Split(';');
        Check(columns.Length == 5 && columns[1] == "Water" && double.Parse(columns[2]) >= 2.6 && double.Parse(columns[3]) >= 0.3
            && types.Length == 3 && types[0].StartsWith("Terraria/WoodenArrowFriendly:40:0:")
            && types[1].StartsWith("Terraria/Bullet:1:1:") && types[2].StartsWith("Terraria/FallingStar:1:0:"),
            "the second line lists Saria's form, total projectile time and the costliest types first: " + line);
        Set(ProjectileCosts, "SariaForm", 0);
        string next = (string)Call(ProjectileCosts, "TakeSecondLine");
        Check(next.EndsWith(",Psychic,0,0,"), "the next second starts empty and shows the Psychic form by name: " + next);
        Set(ProjectileCosts, "SariaForm", -1);
    }
}
