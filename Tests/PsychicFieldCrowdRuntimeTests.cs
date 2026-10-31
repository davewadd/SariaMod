using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Utilities;
using GameMain = Terraria.Main;

// Barrier crowd: the Testing Staff barrier spam from the 2026-10-31 test run
// (about 98 barriers, screenshots showed rims and bodies fading where they
// overlap). Eleven clicks of a 3x3 staff grid (spacing 900) at nearby cursor
// spots, so some barriers sit within the 224 px stack distance of others.
// Renders the crowd and one lone barrier, saves PNGs, and prints how bright
// the barrier bodies and rims are compared to the lone barrier.
// Run with SARIA_FIELD_VISUAL_TEST=1 and SARIA_FIELD_CROWD_ONLY=1;
// SARIA_FIELD_CROWD_LABEL names the output (for example Before / After).
internal static partial class PsychicFieldRuntimeTests
{
    private static void FieldCrowdVisualRules(RenderTarget2D target, Action<bool, bool, bool> render, PsychicFieldDrawSystem system)
    {
        string label = Environment.GetEnvironmentVariable("SARIA_FIELD_CROWD_LABEL") ?? "Current";
        string output = Path.Combine("Performance/Temporary/LiveCapture/BarrierCrowd", label);
        Directory.CreateDirectory(output);
        Color background = new Color(28, 34, 43);
        var pixels = new Color[target.Width * target.Height];
        const float radius = PsychicFieldSystem.FieldRadius;

        void Scene(List<Vector2> centers)
        {
            PelletReset(); clearReserves(); system.OnWorldLoad(); GameMain.dedServ = false;
            Authority.GetProperty("WorldSession", All).SetValue(null, 0x123456789ABCDEFUL);
            tick = 1000; typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, tick);
            for (int i = 0; i < centers.Count; i++)
            {
                var field = NewField(i % 3, centers[i]);
                Call(typeof(PsychicFieldProjectile), field, "InstallVisualAge", (byte)72);
            }
            Step();
            GameMain.GlobalTimeWrappedHourly = 12.5f;
        }

        Vector2 ToScreen(Vector2 world) => Vector2.Transform(world - GameMain.screenPosition, GameMain.GameViewMatrix.TransformationMatrix);
        int Brightness(Color c) => Math.Abs(c.R - background.R) + Math.Abs(c.G - background.G) + Math.Abs(c.B - background.B);

        // Mean brightness over body pixels (well inside some barrier) and rim
        // pixels (on some barrier's edge), plus the share of body pixels that
        // are nearly background, which is what a faded spot looks like.
        (double body, double rim, double faintShare) Measure(List<Vector2> centers)
        {
            target.GetData(pixels);
            float zoom = GameMain.GameViewMatrix.Zoom.X;
            var screenCenters = new Vector2[centers.Count];
            for (int i = 0; i < centers.Count; i++) screenCenters[i] = ToScreen(centers[i]);
            float bodyRadius = radius * .8f * zoom, rimInner = (radius - 20f) * zoom, rimOuter = (radius + 20f) * zoom;
            long bodySum = 0, rimSum = 0; int bodyCount = 0, rimCount = 0, faint = 0;
            for (int y = 0; y < target.Height; y += 2)
                for (int x = 0; x < target.Width; x += 2)
                {
                    var p = new Vector2(x, y);
                    bool body = false, rim = false;
                    foreach (Vector2 c in screenCenters)
                    {
                        float d = Vector2.Distance(p, c);
                        if (d < bodyRadius) body = true;
                        else if (d > rimInner && d < rimOuter) rim = true;
                    }
                    int b = Brightness(pixels[y * target.Width + x]);
                    if (body) { bodySum += b; bodyCount++; if (b < 12) faint++; }
                    else if (rim) { rimSum += b; rimCount++; }
                }
            return (bodyCount == 0 ? 0 : bodySum / (double)bodyCount, rimCount == 0 ? 0 : rimSum / (double)rimCount,
                bodyCount == 0 ? 0 : faint / (double)bodyCount);
        }

        void Save(string name) { using var file = File.Create(Path.Combine(output, name + ".png")); target.SaveAsPng(file, target.Width, target.Height); }

        // One lone barrier: the brightness the crowd should look like.
        var lone = new List<Vector2> { new Vector2(6000, 6000) };
        Scene(lone);
        GameMain.GameViewMatrix.Zoom = new Vector2(.3f);
        GameMain.screenPosition = lone[0] - new Vector2(960, 540);
        render(false, false, true); Save("LoneBarrier");
        var reference = Measure(lone);
        Console.WriteLine($"Crowd [{label}] lone barrier: body={reference.body:F1}, rim={reference.rim:F1}, faint body share={reference.faintShare:P1}");

        // The spam: 11 clicks of a 3x3 grid, spacing 900, cursor within 700 px of the middle.
        var random = new UnifiedRandom(31);
        var crowd = new List<Vector2>();
        Vector2 middle = new Vector2(6000, 6000);
        for (int click = 0; click < 11; click++)
        {
            Vector2 cursor = middle + new Vector2(random.NextFloat(-700f, 700f), random.NextFloat(-700f, 700f));
            for (int i = 0; i < 9; i++)
                crowd.Add(cursor + new Vector2(i % 3 - 1, i / 3 - 1) * 900f);
        }
        int stacked = 0;
        for (int i = 0; i < crowd.Count; i++)
            for (int j = 0; j < crowd.Count; j++)
                if (i != j && Vector2.Distance(crowd[i], crowd[j]) < radius * .35f) { stacked++; break; }
        Scene(crowd);
        foreach (float zoom in new[] { .3f, .65f })
        {
            GameMain.GameViewMatrix.Zoom = new Vector2(zoom);
            GameMain.screenPosition = middle - new Vector2(960, 540);
            render(false, false, true); Save($"Crowd{crowd.Count}Zoom{(int)(zoom * 100)}");
            var crowdLook = Measure(crowd);
            Console.WriteLine($"Crowd [{label}] {crowd.Count} barriers ({stacked} within 224 px of another), zoom {zoom}: "
                + $"body={crowdLook.body:F1} ({crowdLook.body / Math.Max(1e-6, reference.body):P0} of lone), "
                + $"rim={crowdLook.rim:F1} ({crowdLook.rim / Math.Max(1e-6, reference.rim):P0} of lone), faint body share={crowdLook.faintShare:P1}");
        }
        Console.WriteLine($"Crowd [{label}] images saved to {Path.GetFullPath(output)}");
        system.OnWorldUnload(); clearReserves();
    }
}
