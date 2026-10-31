using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.GameContent;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private static void FieldShaderParity(GraphicsDevice device, RenderTarget2D target, Type atlas)
    {
        var original = atlas.GetField("defaultTechnique", All).GetValue(null);
        var specialized = atlas.GetField("unblurredTechnique", All).GetValue(null);
        var reference = new Color[target.Width * target.Height]; var candidate = new Color[reference.Length];
        var edge = (FieldEdgeDraw)atlas.GetMethod("FieldEdge", All).CreateDelegate(typeof(FieldEdgeDraw));
        var points = new Vector2[80]; var exposure = new float[80];
        for (int i = 0; i < points.Length; i++) { points[i] = new Vector2(960 + i * 6, 440 + MathF.Sin(i * .1f) * 150); exposure[i] = 1; }
        for (int mask = 0; mask <= 4; mask++)
        for (int phase = 0; phase < 8; phase++)
        {
            foreach (bool optimize in new[] { false, true })
            {
                atlas.GetField("defaultTechnique", All).SetValue(null, optimize ? specialized : original);
                atlas.GetField("unblurredTechnique", All).SetValue(null, optimize ? specialized : original);
                device.SetRenderTarget(target); device.Clear(new Color(95, 150, 238));
                Call(atlas, null, "Begin", new Vector2(13.37f, 7.49f), 1f, 1f); Call(atlas, null, "UseIndexedGeometry");
                Call(atlas, null, "SetTransform", Matrix.Identity);
                if (mask == 3) edge(points, exposure, .85f, .6f, phase * .3f, .82f);
                else for (int i = 0; i < 4; i++)
                    Call(atlas, null, "Sprite", mask == 4 ? 22 : mask == 2 ? 2 : mask == 1 ? 6 : 21,
                        new Vector2(480 + i % 2 * 900, 270 + i / 2 * 520), 3f + i * 4f,
                        i == 0 ? Color.White : i == 1 ? Color.Purple : i == 2 ? new Color(24, 3, 43) : new Color(232, 18, 118),
                        .2f + i * .1f, phase * .4f + i * .37f, i % 2 == 0 ? 1f : .87f,
                        0f, 0f, mask, phase / 8f, false, false);
                Call(atlas, null, "Flush"); device.SetRenderTarget(null); target.GetData(optimize ? candidate : reference);
            }
            int max = 0, changed = 0, over1 = 0, alpha = 0;
            for (int i = 0; i < candidate.Length; i++)
            {
                int error = Math.Max(Math.Abs(candidate[i].R - reference[i].R), Math.Max(Math.Abs(candidate[i].G - reference[i].G), Math.Abs(candidate[i].B - reference[i].B)));
                max = Math.Max(max, error); if (error != 0) changed++; if (error > 1) over1++;
                if (candidate[i].A != reference[i].A) alpha++;
            }
            Console.WriteLine($"Shader mask{mask} phase{phase}: max={max}, changed={changed}, over1={over1}, alpha={alpha}");
            Check(max == 0 && alpha == 0, "source-built unblurred shader preserves exact colors and alpha for every mask");
        }
        atlas.GetField("defaultTechnique", All).SetValue(null, original);
        atlas.GetField("unblurredTechnique", All).SetValue(null, specialized);
    }

    private static void FieldMotionRules(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target,
        PsychicFieldDrawSystem system)
    {
        bool twelve = Environment.GetEnvironmentVariable("SARIA_FIELD_TWELVE_ONLY") == "1";
        string output = twelve ? "Performance/Temporary/Reports/PsychicFieldProfiles20261029"
            : "Performance/Temporary/Reports/PsychicFieldMotion20261028";
        Directory.CreateDirectory(output);
        bool extended = Environment.GetEnvironmentVariable("SARIA_FIELD_MOTION_EXTENDED_ONLY") == "1";
        string referenceLabel = Environment.GetEnvironmentVariable("SARIA_FIELD_MOTION_REFERENCE_LABEL") ?? (extended ? "BaselineExtended" : "Baseline");
        string baselineHashes = output + "/" + referenceLabel + "Hashes.csv";
        var world = (Action<bool, bool>)FieldDraw.GetMethod("DrawWorldLayer", All).CreateDelegate(typeof(Action<bool, bool>));
        var foreground = (Action<bool>)FieldDraw.GetMethod("DrawForegroundWorldLayer", All).CreateDelegate(typeof(Action<bool>));
        var runtime = (Action)typeof(PsychicFieldSystem).GetMethod("UpdateRuntime", All).CreateDelegate(typeof(Action));
        var move = (Action<Projectile, Vector2>)Authority.GetMethod("MoveField", All).CreateDelegate(typeof(Action<Projectile, Vector2>));
        var smooth = (Action<PsychicFieldProjectile>)typeof(PsychicFieldProjectile).GetMethod("UpdateNetworkVisual", All)
            .CreateDelegate(typeof(Action<PsychicFieldProjectile>));
        Type settings = Authority.Assembly.GetType("SariaMod.Netcode.PsychicFieldTestSettings", true);
        var pixels = new Color[target.Width * target.Height]; var one = new Color[1];
        var referencePixels = new Color[pixels.Length];
        Type spriteBatch = Authority.Assembly.GetType("SariaMod.Items.Strange.PsychicSpriteBatch", true);
        bool diagnose = Environment.GetEnvironmentVariable("SARIA_FIELD_MOTION_COMPARE") == "1";
        object originalShader = diagnose ? spriteBatch.GetField("defaultTechnique", All).GetValue(null) : null;
        object optimizedShader = diagnose ? spriteBatch.GetField("unblurredTechnique", All).GetValue(null) : null;
        var hashes = new List<string>(); var rows = new List<string> { "scene,zoom,frame,live,closing,spirits,visible,update_ms,draw_ms,completed_ms,draw_bytes" };
        void Render()
        {
            device.SetRenderTarget(target); device.Clear(new Color(95, 150, 238));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
            batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(150, 200, 50, 80), Color.CornflowerBlue);
            world(true, true);
            batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(160, 240, 70, 40), Color.Pink); batch.End();
            world(false, false); drawReserves();
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
            batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(700, 500, 55, 100), Color.Gray);
            foreground(true);
            batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(740, 530, 40, 25), Color.LightGreen); batch.End();
            device.SetRenderTarget(null);
        }
        void Complete() => target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
        foreach (string scene in twelve ? new[] { "twelve", "movingTwelve" } : extended ? new[] { "moving45" } : new[] { "nine", "movingNine", "moving27" })
        foreach (float zoom in new[] { .3f, .65f, 1f, 1.5f })
        {
            PelletReset(); clearReserves(); system.OnWorldLoad(); GameMain.dedServ = false; GameMain.gameMenu = false;
            Authority.GetProperty("WorldSession", All).SetValue(null, 0x123456789ABCDEFUL);
            tick = 1000; reserveTick.SetValue(null, tick); GameMain.GlobalTimeWrappedHourly = 12.5f;
            int count = twelve ? 12 : scene == "moving45" ? 45 : scene == "moving27" ? 27 : 9, groups = count / 3;
            int spiritCount = twelve ? 320 : count == 9 ? 240 : 512;
            bool moving = scene != "nine" && scene != "twelve";
            var fields = new PsychicFieldProjectile[count]; var starts = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                int group = i / 3, owner = group % 3;
                GameMain.player[owner].Fairy().StoredPower = 80;
                // Repeated uses place overlapping grids, exercising real group separation.
                starts[i] = new Vector2(2500 + i % 3 * 900 + i / 9 * 70, 2500 + group % 3 * 900 + i / 9 * 60);
                fields[i] = NewField(owner, starts[i]);
                if (count > 9)
                {
                    byte bank = (byte)(spiritCount / groups + (group < spiritCount % groups ? 1 : 0));
                    object test = Activator.CreateInstance(settings, All, null, new object[] { (byte)0, (ushort)(group + 1), bank, (ulong)(group + 1) }, null);
                    Call(typeof(PsychicFieldProjectile), fields[i], "InstallTest", test);
                    Set(Fields[Get<ulong>(fields[i], "FieldId")], "Test", test);
                }
                smooth(fields[i]);
            }
            runtime(); updateReserves();
            GameMain.GameViewMatrix.Zoom = new Vector2(zoom);
            GameMain.screenPosition = new Vector2(3400 - 960, 3400 - 540);
            // Warm the graphics pipeline without advancing this reproducible scene.
            for (int i = 0; i < 20; i++) { Render(); Complete(); }
            var cpu = new double[240]; var completed = new double[240]; var update = new double[240];
            for (int frame = 0; frame < cpu.Length; frame++)
            {
                reserveTick.SetValue(null, ++tick);
                GameMain.GlobalTimeWrappedHourly = 12.5f + frame / 60f;
                if (frame == 120)
                {
                    for (int i = 0; i < (twelve ? 12 : 9); i++)
                    {
                        var closing = NewField(i / 3 % 3, fields[i].Projectile.Center);
                        Call(typeof(PsychicFieldProjectile), closing, "InstallVisualAge", (byte)72);
                        closing.Kill(0); closing.Projectile.active = false;
                    }
                }
                long start = Stopwatch.GetTimestamp();
                if (moving)
                    for (int i = 0; i < count; i++)
                    {
                        Vector2 drift = new Vector2(2f + MathF.Sin(frame * .03f + i / 3) * 1.2f, MathF.Cos(frame * .02f + i / 3) * .7f);
                        move(fields[i].Projectile, fields[i].Projectile.Center + drift);
                    }
                runtime(); foreach (var field in fields) smooth(field);
                updateReserves(); system.PostUpdateEverything();
                update[frame] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                if (moving) GameMain.screenPosition = new Vector2(3400 - 960 + frame * 1.1f, 3400 - 540 + MathF.Sin(frame * .018f) * 220);
                long bytes = GC.GetAllocatedBytesForCurrentThread(); start = Stopwatch.GetTimestamp();
                Render(); long drawn = Stopwatch.GetTimestamp(); Complete();
                cpu[frame] = (drawn - start) * 1000d / Stopwatch.Frequency;
                completed[frame] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                rows.Add(FormattableString.Invariant($"{scene},{zoom},{frame},{count},{RetirementCount},{ReserveCount("ActiveCount")},{ReserveCount("VisibleCount")},{update[frame]:F6},{cpu[frame]:F6},{completed[frame]:F6},{bytes}"));
                if (frame is 0 or 18 or 35 or 71 or 119 or 120 or 138 or 155 or 156 or 174 or 209 or 239)
                {
                    target.GetData(pixels);
                    hashes.Add($"{scene}/{zoom}/{frame}:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()))));
                    if (diagnose)
                    {
                        spriteBatch.GetField("unblurredTechnique", All).SetValue(null, originalShader);
                        Render(); target.GetData(referencePixels);
                        spriteBatch.GetField("unblurredTechnique", All).SetValue(null, optimizedShader);
                        int max = 0, changed = 0, over1 = 0, alpha = 0;
                        for (int p = 0; p < pixels.Length; p++)
                        {
                            int error = Math.Max(Math.Abs(pixels[p].R - referencePixels[p].R), Math.Max(Math.Abs(pixels[p].G - referencePixels[p].G), Math.Abs(pixels[p].B - referencePixels[p].B)));
                            max = Math.Max(max, error); if (error != 0) changed++; if (error > 1) over1++;
                            if (pixels[p].A != referencePixels[p].A) alpha++;
                        }
                        string genericHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                            System.Runtime.InteropServices.MemoryMarshal.AsBytes(referencePixels.AsSpan())));
                        bool genericMatches = File.ReadAllLines(baselineHashes).Contains($"{scene}/{zoom}/{frame}:" + genericHash);
                        Console.WriteLine($"Pixel comparison {scene}/{zoom}/{frame}: max={max}, changed={changed}, over1={over1}, alpha={alpha}, genericMatches={genericMatches}");
                    }
                }
            }
            Check(ReserveCount("ActiveCount") == spiritCount && RetirementCount == 0,
                "advancing scene retains every requested spirit and expires every retirement effect");
            if (moving) Check(fields.Where((field, i) => field.Projectile.Center != starts[i]).Count() == count,
                "all moving fields really change position through authority and visual smoothing");
            Array.Sort(cpu); Array.Sort(completed); Array.Sort(update);
            Console.WriteLine($"Motion {scene} zoom{zoom}: update={update[120]:F3}/{update[228]:F3}; CPU={cpu[120]:F3}/{cpu[228]:F3}; completed={completed[120]:F3}/{completed[228]:F3}ms (median/p95)");
        }
        bool baseline = Environment.GetEnvironmentVariable("SARIA_FIELD_MOTION_BASELINE") == "1";
        string label = Environment.GetEnvironmentVariable("SARIA_FIELD_MOTION_LABEL") ?? (baseline ? "Baseline" : "Candidate");
        File.WriteAllLines(output + "/" + label + "Frames.csv", rows);
        File.WriteAllLines(output + "/" + label + "Hashes.csv", hashes);
        if (!baseline) Check(File.ReadAllLines(baselineHashes).SequenceEqual(hashes),
            "all advancing motion, camera, zoom and lifecycle images exactly match the original renderer");
        Console.WriteLine("Motion image checks: " + hashes.Count);
        system.OnWorldUnload(); clearReserves();
    }
}
