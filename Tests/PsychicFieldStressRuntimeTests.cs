using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private static void IndexedGeometryParity(GraphicsDevice device, RenderTarget2D target, Type atlas)
    {
        var edge = (FieldEdgeDraw)atlas.GetMethod("FieldEdge", All).CreateDelegate(typeof(FieldEdgeDraw));
        var tail = (FieldTailDraw)atlas.GetMethod("ClosedRibbon", All).CreateDelegate(typeof(FieldTailDraw));
        var points = new Vector2[6000]; var exposure = new float[points.Length];
        var reference = new Color[target.Width * target.Height]; var actual = new Color[reference.Length];
        for (int pattern = 0; pattern < 7; pattern++)
        {
            for (int i = 0; i < points.Length; i++)
            {
                float angle = i * MathHelper.TwoPi / points.Length;
                points[i] = new Vector2(960, 540) + angle.ToRotationVector2() * (360 + MathF.Sin(angle * 5) * 30);
                exposure[i] = pattern switch { 0 => 0, 1 => 1, 2 => i > 2000 && i < 4000 ? 1 : 0,
                    3 => i == 0 || i == 5999 ? 1 : 0, 4 => i % 2, 5 => Math.Max(0, MathF.Sin(angle) - .5f),
                    _ => i < 2 || i > 4 ? 1 : 0 };
            }
            foreach (bool useIndices in new[] { false, true })
            {
                device.SetRenderTarget(target); device.Clear(new Color(95, 150, 238));
                Call(atlas, null, "Begin", new Vector2(20.25f, 10.75f), .87f, .9f);
                if (useIndices) Call(atlas, null, "UseIndexedGeometry");
                Call(atlas, null, "SetTransform", Matrix.CreateScale(.91f));
                edge(points, exposure, .85f, 1f, .8f, .82f);
                for (int i = 0; i < 4500; i++)
                    Call(atlas, null, "Sprite", 5, new Vector2(20 + i % 80 * 22, 20 + i / 80 * 16),
                        .08f, Color.White, .7f, .3f, 1f, 0f, 0f, 0, 0f, false, false);
                Call(atlas, null, "Sprite", 6, new Vector2(960, 540), 2f, Color.Pink, .7f, .2f, 1f, .4f, .2f, 4, .13f, false, false);
                tail(points, exposure, .5f, .5f);
                Call(atlas, null, "Flush"); device.SetRenderTarget(null);
                target.GetData(useIndices ? actual : reference);
                Check((int)atlas.GetField("vertexCount", All).GetValue(null) == 0
                    && (int)atlas.GetField("indexCount", All).GetValue(null) == 0, "flush resets both geometry counters");
            }
            Check(reference.SequenceEqual(actual), "indexed strips preserve exact pixels across gaps, both capacity flushes and blend changes");
        }
        Call(atlas, null, "Begin", Vector2.Zero, 1f, 1f);
        Check(!(bool)atlas.GetField("indexed", All).GetValue(null), "normal Psychic Begin always restores expanded submission");
        Console.WriteLine("Indexed geometry:7 full pixel parity cases passed, including6000-point ribbons and4500 sprite quads.");
    }

    private static void FieldStressVisualRules(RenderTarget2D target, Action<bool, bool, bool> render,
        Action complete, PsychicFieldDrawSystem system)
    {
        const string output = "Performance/Temporary/Reports/PsychicFieldStress20261028";
        var pixels = new Color[target.Width * target.Height];
        var hashes = new System.Collections.Generic.List<string>();
        foreach (int bank in new[] { 70, 80 })
        {
            PelletReset(); clearReserves(); system.OnWorldLoad(); GameMain.dedServ = false;
            Authority.GetProperty("WorldSession", All).SetValue(null, 0x123456789ABCDEFUL);
            tick = 1000; typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, tick);
            for (int owner = 0; owner < 3; owner++)
            {
                GameMain.player[owner].Fairy().StoredPower = bank;
                for (int i = 0; i < 3; i++) NewField(owner, new Vector2(2500 + i * 900, 2500 + owner * 900));
            }
            Step(); for (int i = 0; i < 180; i++) AdvanceReserves();
            GameMain.screenPosition = new Vector2(3400 - 960, 3400 - 540);
            GameMain.GameViewMatrix.Zoom = new Vector2(.3f);
            GameMain.GlobalTimeWrappedHourly = 12.5f;
            foreach (bool closing in new[] { false, true })
            {
                if (closing) for (int owner = 0; owner < 3; owner++) for (int i = 0; i < 3; i++)
                {
                    var field = NewField(owner, new Vector2(2500 + i * 900, 2500 + owner * 900));
                    Call(typeof(PsychicFieldProjectile), field, "InstallVisualAge", (byte)72);
                    field.Kill(0); field.Projectile.active = false;
                }
                for (int i = 0; i < 45; i++) { render(true, false, true); complete(); }
                var cpu = new double[120]; var completed = new double[120]; long bytes = 0;
                for (int i = 0; i < cpu.Length; i++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    render(true, false, true); long drawn = Stopwatch.GetTimestamp(); complete();
                    cpu[i] = (drawn - start) * 1000d / Stopwatch.Frequency;
                    completed[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                    bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                }
                Array.Sort(cpu); Array.Sort(completed);
                Console.WriteLine($"Stress live9,closing{(closing ? 9 : 0)},spirits{bank * 3}: CPU median={cpu[60]:F3}ms p95={cpu[114]:F3}ms; completed median={completed[60]:F3}ms p95={completed[114]:F3}ms; allocation={bytes}");
                Check(ReserveCount("ActiveCount") == bank * 3 && ReserveCount("VisibleCount") == bank * 3
                    && RetirementCount == (closing ? 9 : 0) && bytes == 0,
                    "all requested spirits and nine live fields render with zero warm allocation");
                target.GetData(pixels);
                hashes.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()))));
            }
            int previousAge = 0;
            foreach (int age in new[] { 18, 35, 36, 54, 89 })
            {
                AdvanceLifecycle(age - previousAge); previousAge = age; system.PostUpdateEverything();
                foreach (float zoom in new[] { .3f, .65f, 1f })
                {
                    GameMain.GameViewMatrix.Zoom = new Vector2(zoom);
                    render(true, false, true); target.GetData(pixels);
                    hashes.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()))));
                }
            }
        }
        string path = output + "/BaselineHashes.csv";
        if (Environment.GetEnvironmentVariable("SARIA_FIELD_STRESS_BASELINE") == "1") File.WriteAllLines(path, hashes);
        else Check(File.ReadAllLines(path).SequenceEqual(hashes), "all34 stress/collapse/zoom frames exactly match baseline");
        system.OnWorldUnload(); clearReserves(); system.OnWorldLoad(); GameMain.dedServ = false;
        StaffFieldRules(spiritCount =>
        {
            if (spiritCount == 240) Check(RetirementCount == 9, "staff close action captures nine genuine field retirements");
            Step(); for (int i = 0; i < 180; i++) AdvanceReserves();
            GameMain.screenPosition = new Vector2(3400 - 960, 3400 - 540);
            GameMain.GameViewMatrix.Zoom = new Vector2(spiritCount == 240 ? .3f : .18f);
            render(true, false, true);
            Check(ReserveCount("ActiveCount") == spiritCount && ReserveCount("VisibleCount") == spiritCount,
                "staff-created virtual owners really update and draw every requested spirit");
            Check(LiveSpirits().All(s => Get<int>(s, "Owner") >= GameMain.maxPlayers), "test spirits use no real player storage slot");
            if (spiritCount == 512)
            {
                object firstTest = Get<object>(Fields.Values.Cast<object>().First(), "Test");
                ushort firstGroup = Get<ushort>(firstTest, "Group");
                Type settings = firstTest.GetType();
                foreach (object grant in Fields.Values)
                {
                    object test = Get<object>(grant, "Test");
                    if (Get<ushort>(test, "Group") != firstGroup) continue;
                    object highSlot = Activator.CreateInstance(settings, All, null,
                        new object[] { Get<byte>(test, "Team"), (ushort)GameMain.maxProjectiles, Get<byte>(test, "Spirits"), Get<ulong>(test, "Token") }, null);
                    Set(grant, "Test", highSlot); Call(typeof(PsychicFieldProjectile), Get<Projectile>(grant, "Field").ModProjectile, "InstallTest", highSlot);
                }
                AdvanceReserves();
                Check(ReserveCount("ActiveCount") == 512 && LiveSpirits().Any(s => Get<int>(s, "Owner") == GameMain.maxPlayers + GameMain.maxProjectiles - 1),
                    "highest virtual group slot remains valid with the full512 spirit budget");
            }
            long bytes = 0, ticks = 0;
            for (int i = 0; i < 1000; i++)
            {
                reserveTick.SetValue(null, ++tick);
                long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                updateReserves(); ticks += Stopwatch.GetTimestamp() - start;
                bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Console.WriteLine($"Staff{spiritCount} spirits: update={ticks * 1000d / Stopwatch.Frequency / 1000:F3}ms; allocation={bytes}");
            Check(bytes == 0, "virtual owner reserve updates allocate nothing after warmup");
        });
        AdvanceReserves();
        Check(ReserveCount("ActiveCount") == 0, "closing/resetting staff scene clears all spirits");
        system.OnWorldUnload(); clearReserves();
    }
}
