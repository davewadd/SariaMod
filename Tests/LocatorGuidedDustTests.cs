using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class LocatorPelletScalingTests
{
    private static void CheckGuidanceOwnership()
    {
        T BindGuide<T>(string name) where T : Delegate => (T)shapeType.GetMethod(name, All).CreateDelegate(typeof(T));
        var begin = BindGuide<Func<Dust, object, Vector2, bool>>("BeginTriangleGuidance");
        var reset = BindGuide<Action<Dust, object>>("ResetGuidedTriangle");
        var move = BindGuide<Func<Dust, object, Vector2, Color, bool>>("MoveGuidedTriangle");
        var release = BindGuide<Action<Dust, object, bool>>("ReleaseGuidedTriangle");
        Vector2 center = new(1400, 1250);
        Reset();
        Dust carrier = spawnTriangle(center, Vector2.Zero, .7f, 3f, Color.Cyan);
        object guide = new();
        Check(begin(carrier, guide, center), "triangle guidance owns a single carrier");
        for (int i = 0; i < 100; i++) { reset(carrier, guide); move(carrier, guide, center, Color.Cyan); }
        var batchBytes = new long[4];
        for (int batch = 0; batch < batchBytes.Length; batch++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                reset(carrier, guide); move(carrier, guide, center, Color.Cyan);
            }
            batchBytes[batch] = GC.GetAllocatedBytesForCurrentThread() - allocated;
        }
        Console.WriteLine($"Guidance startup batch: {batchBytes[0]} bytes; subsequent10,000-update batches: {batchBytes[1]},{batchBytes[2]},{batchBytes[3]} bytes.");
        Check(batchBytes.Skip(1).All(bytes => bytes == 0), "three consecutive warm10,000-update batches allocate no managed memory");
        Array points = Field<Array>(carrier.customData, "Points");
        object dead = points.GetValue(0);
        dead.GetType().GetField("Active", All).SetValue(dead, false);
        points.SetValue(dead, 0);
        reset(carrier, guide); move(carrier, guide, center, Color.LimeGreen);
        Check(captureShapePoints(carrier) == 8, "guidance never resurrects a culled point");
        carrier.active = false; refresh();
        Dust replacement = spawnBolt(center, new Vector2(1, -.2f), .2f, 7f, 4, true);
        Check(ReferenceEquals(carrier, replacement), "reuse fixture exercises the exact same dust and shape objects");
        Vector2 position = Field<Vector2>(Field<Array>(replacement.customData, "Points").GetValue(0), "Position");
        reset(carrier, guide);
        Check(!move(carrier, guide, center + new Vector2(100), Color.Red), "an old guide cannot move a reused carrier");
        release(carrier, guide, true);
        Check(replacement.active && captureShapePoints(replacement) == 16
            && Field<Vector2>(Field<Array>(replacement.customData, "Points").GetValue(0), "Position") == position,
            "an old guide cannot absorb or retint a new bolt in its recycled slot");
        Reset();
        for (int i = 0; i < GameMain.maxDust / 2 - 1; i++) GameMain.dust[i].active = true;
        refresh();
        carrier = spawnTriangle(center, Vector2.Zero, .7f, 3f, Color.Cyan);
        Check(carrier != null && begin(carrier, guide, center) && captureShapePoints(carrier) == 9,
            "a complete guided triangle fits the final single slot below the shared half-pool limit");
        Check(spawnTriangle(center, Vector2.Zero, .7f, 3f, Color.Cyan) == null,
            "the shared dust budget still rejects another whole shape at its cap");
        Reset();
        Console.WriteLine("PASS: guided carrier reuse, no resurrection, zero allocation and one-slot budget.");
    }

    private static void WriteGuidedDustTrace(GraphicsDevice device, RenderTarget2D target, string path)
    {
        Type controller = typeof(Psychic).Assembly.GetType("SariaMod.Items.Strange.PsychicDustVisuals", true);
        var emit = (Action<Projectile, float, float, float, float, bool>)controller.GetMethod("Emit", All)
            .CreateDelegate(typeof(Action<Projectile, float, float, float, float, bool>));
        var before = (Action)controller.GetMethod("BeforeDustUpdate", All).CreateDelegate(typeof(Action));
        var after = (Action)controller.GetMethod("AfterDustUpdate", All).CreateDelegate(typeof(Action));
        var clear = (Action)controller.GetMethod("Clear", All).CreateDelegate(typeof(Action));
        bool grouped = shapeType.GetMethod("BeginTriangleGuidance", All) != null;
        var trace = new List<string>();
        var pixels = new Color[target.Width * target.Height];
        var invariant = CultureInfo.InvariantCulture;
        try
        {
            for (int scene = 0; scene < 6; scene++)
            {
                clear(); Reset(517 + scene);
                GameMain.screenPosition = new Vector2(1000, 1000);
                var owner = new Projectile { active = true, identity = 413, type = 582, width = 48, height = 48 };
                owner.Center = new Vector2(1400, 1250);
                if (scene == 3)
                {
                    var slowed = new SlowedPsychic();
                    typeof(ModProjectile).GetProperty("Entity", All).SetValue(slowed, owner);
                    typeof(Projectile).GetProperty("ModProjectile", All).SetValue(owner, slowed);
                }
                bool intake = scene is 0 or 4;
                emit(owner, intake ? .8f : 5f, intake ? .85f : 5.05f, 1f, 1f, true);
                Dust[] triangles = GameMain.dust.Where(d => d.active && (d.type == 267
                    || d.customData?.GetType().GetField("Guide", All)?.GetValue(d.customData) != null)).ToArray();
                Check(triangles.Length == (intake ? 1 : 6) * (grouped ? 1 : 9), "one carrier per guided triangle after conversion");
                for (int age = 0; age < 160; age++)
                {
                    if (age > 0)
                    {
                        owner.Center += new Vector2(.35f, -.2f);
                        if (scene == 2 && age == 7) owner.active = false;
                        if (scene == 4 && age == 7) GameMain.screenPosition += new Vector2(1500, 0);
                        if (scene == 5 && age == 7) clear();
                        tickField.SetValue(null, ++tick);
                        lights.Clear(); before(); Dust.UpdateDust(); after();
                    }
                    else lights.Clear();
                    int pointIndex = 0;
                    foreach (Dust dust in triangles)
                    {
                        if (grouped)
                        {
                            object shape = dust.customData;
                            foreach (object point in Field<Array>(shape, "Points").Cast<object>().Take(Field<int>(shape, "Count")))
                            {
                                bool active = dust.active && Field<bool>(point, "Active");
                                AddPoint(active, Field<Vector2>(point, "Position"), Field<Rectangle>(point, "Frame"),
                                    Field<Color>(point, "Color"), Field<float>(point, "Scale"), Field<float>(point, "FadeIn"),
                                    Field<float>(shape, "Rotation"), Field<Vector2>(shape, "Velocity"), Field<object>(shape, "Guide") != null);
                            }
                        }
                        else AddPoint(dust.active, dust.position, dust.frame, dust.color, dust.scale, dust.fadeIn,
                            dust.rotation, dust.velocity, dust.customData != null);
                    }
                    foreach (var light in lights)
                        trace.Add($"{scene},{age},light,{light.X},{light.Y},{F(light.R)},{F(light.G)},{F(light.B)}");
                    if (age < 20 || age % 10 == 0)
                    {
                        device.SetRenderTarget(target); device.Clear(new Color(18, 23, 34));
                        drawNativeDust(nativeMain); device.SetRenderTarget(null);
                        target.GetData(pixels);
                        trace.Add($"{scene},{age},pixels,{Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))}");
                    }
                    trace.Add($"{scene},{age},random,{GameMain.rand.Next()}");

                    void AddPoint(bool active, Vector2 position, Rectangle frame, Color color, float scale,
                        float fadeIn, float rotation, Vector2 velocity, bool guided)
                    {
                        string prefix = $"{scene},{age},point,{pointIndex++},{active}";
                        trace.Add(!active ? prefix : prefix + $",{F(position.X)},{F(position.Y)},{frame.X},{frame.Y},{frame.Width},{frame.Height},"
                            + $"{color.PackedValue},{F(scale)},{F(fadeIn)},{F(rotation)},{F(velocity.X)},{F(velocity.Y)},{guided}");
                    }
                }
            }
            File.WriteAllLines(path, trace);
            string reference = Environment.GetEnvironmentVariable("SARIA_GUIDED_REFERENCE");
            if (!string.IsNullOrEmpty(reference))
            {
                string[] expected = File.ReadAllLines(reference);
                Check(expected.Length == trace.Count, "guided lifecycle trace retains every native record");
                for (int i = 0; i < expected.Length; i++)
                    Check(expected[i] == trace[i], $"guided native parity at row {i + 1}: expected {expected[i]}, actual {trace[i]}");
                Console.WriteLine($"PASS: {trace.Count} exact guided point, frame, color, fade, light, native pixel, release and random records.");
            }
            else Console.WriteLine($"Saved native guided reference: {trace.Count} records.");
        }
        finally { clear(); clearShapes(); }

        string F(float value) => value.ToString("R", invariant);
    }
}
