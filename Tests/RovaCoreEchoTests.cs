using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Items.Ruby;

internal static partial class RovaCoreVisualTests
{
    private static readonly Type RibbonType = typeof(RovaCenter).Assembly.GetType("SariaMod.Items.Ruby.RovaCoreRibbonMotion", true);
    private static readonly Type FlameType = typeof(RovaCenter).Assembly.GetType("SariaMod.Items.Ruby.RovaCoreFlameFlicker", true);
    private static float RibbonValue(object ribbons, string name) => (float)RibbonType.GetProperty(name, All).GetValue(ribbons);
    private static void ResetFlames() => FlameType.GetMethod("Unload", All).Invoke(null, null);

    private static void RibbonStep(object ribbons, int age, int chargeTimer, bool charging,
        bool forming, bool resting, int cooldown, int precharge)
        => RibbonType.GetMethod("Update", All).Invoke(ribbons,
            new object[] { age, chargeTimer, charging, forming, resting, cooldown, precharge });

    private static void SampleRibbons(object state, int age, int timer, bool forming)
    {
        object ribbons = Activator.CreateInstance(RibbonType, true);
        Set(state, "Ribbons", ribbons);
        for (int t = 1; t <= age; t++)
            RibbonStep(ribbons, t, Math.Max(0, timer - age + t), true, forming, false, 0, 0);
    }

    private static void CheckRibbonMotion()
    {
        object ribbons = Activator.CreateInstance(RibbonType, true);
        bool quiet = true;
        for (int tick = 1; tick < 120; tick++)
        {
            RibbonStep(ribbons, tick, tick, true, true, false, 0, 0);
            quiet &= RibbonValue(ribbons, "Pulse") == 0f;
        }
        for (int tick = 120; tick <= 145; tick++) RibbonStep(ribbons, tick, tick, true, true, false, 0, 0);
        Check(quiet && RibbonValue(ribbons, "BrightOpacity") > 0.1f,
            "layer 3 remains off during early formation and starts pulsing before the second charge cue");
        ribbons = Activator.CreateInstance(RibbonType, true);
        RibbonStep(ribbons, 30, 400, false, false, true, 320, -22);
        Check(RibbonValue(ribbons, "BrightOpacity") == 0f && RibbonValue(ribbons, "DarkOpacity") == 1f,
            "the resting core shows layer 3.5 between beam charges");
        float previousSpeed = 0.024f;
        bool increasing = true, decreasing = true, bounded = true, delayed = true, covered = true, ordered = true;
        var angles = new List<float> { RibbonValue(ribbons, "Rotation") };
        for (int tick = 0; tick <= 650; tick++)
        {
            int age = 30 + tick;
            RibbonStep(ribbons, age, Math.Max(0, tick - 30), tick >= 30, false, tick < 30,
                342 + tick, tick);
            float rotation = RibbonValue(ribbons, "Rotation");
            float speed = rotation - angles[^1];
            if (tick > 0 && tick <= 90) increasing &= speed >= previousSpeed - 0.00001f;
            if (tick > 225 && tick <= 300) decreasing &= speed <= previousSpeed + 0.00001f;
            bounded &= speed >= 0.02399f && speed <= 0.02801f;
            float bright = RibbonValue(ribbons, "BrightOpacity"), dark = RibbonValue(ribbons, "DarkOpacity");
            float brightScale = RibbonValue(ribbons, "BrightScale"), darkScale = RibbonValue(ribbons, "DarkScale");
            covered &= Math.Max(bright, dark) == 1f;
            ordered &= (brightScale == 1f || dark == 1f) && (darkScale == 1f || bright == 1f)
                && brightScale <= 1.12f && darkScale <= 1.12f;
            if (tick == 60) Check(bright > 0.6f && bright < 1f && dark == 1f && darkScale == 1f,
                "after one second the incoming layer 3 is still fading in and the old 3.5 has not started its exit");
            angles.Add(rotation);
            if (tick >= 12)
                delayed &= Math.Abs(RibbonValue(ribbons, "EchoRotation") - angles[angles.Count - 13]) < 0.00001f;
            previousSpeed = speed;
        }
        Check(increasing && decreasing,
            "the precharge pulse accelerates toward layer 3 and decelerates toward layer 3.5 without reversing");
        Check(bounded, "ribbon speed stays positive and bounded through the pulse");
        Check(delayed, "layer 3.5 replays layer 3's exact angle twelve ticks later");
        Check(covered && ordered,
            "each incoming ribbon is fully present before the outgoing ribbon grows and fades, in both directions");
        for (int tick = 0; tick < 500; tick++) RibbonStep(ribbons, tick, 700, false, false, true, 200, -100);
        Check(RibbonValue(ribbons, "BrightOpacity") == 0f && RibbonValue(ribbons, "DarkOpacity") == 1f
            && RibbonValue(ribbons, "DarkScale") == 1f,
            "cooldown finishes any active handoff smoothly and settles on layer 3.5");
        foreach (Color color in new[] { new Color(253, 99, 10), new Color(253, 204, 53), new Color(255, 251, 192) })
            Check((bool)FlameType.GetMethod("IsFlameColor", All).Invoke(null, new object[] { color }),
                "orange, gold and pale yellow receive the flame shimmer");
        foreach (Color color in new[] { new Color(146, 0, 0), new Color(255, 37, 7), Color.Transparent })
            Check(!(bool)FlameType.GetMethod("IsFlameColor", All).Invoke(null, new object[] { color }),
                "dark red, red and transparency stay outside the flame shimmer mask");
    }

    private static void CheckEchoAndFlicker(GraphicsDevice device, SpriteBatch batch, RovaCenter center,
        Asset<Texture2D>[] assets, IDictionary states, MethodInfo draw)
    {
        using var target = new RenderTarget2D(device, 160, 160, false, SurfaceFormat.Color, DepthFormat.None);
        using var empty = new Texture2D(device, 1, 1);
        empty.SetData(new[] { Color.Transparent });
        using var blue = new Texture2D(device, 64, 64);
        blue.SetData(Enumerable.Repeat(Color.Blue, 4096).ToArray());
        using var green = new Texture2D(device, 32, 32);
        green.SetData(Enumerable.Repeat(Color.Lime, 1024).ToArray());
        var saved = assets.ToArray();
        var edges = (Texture2D[])Visual.GetField("SoftenedLayers", All).GetValue(null);
        var savedEdges = edges.ToArray();
        for (int i = 0; i < assets.Length; i++) assets[i] = Asset(empty);
        for (int i = 0; i < edges.Length; i++) edges[i] = empty;
        assets[2] = Asset(green); assets[5] = Asset(blue);
        ResetFlames();
        Set(center, "BeamFired", true); Set(center, "BeamCooldownTimer", 0);
        Set(states[0], "Age", 0); Set(states[0], "BeamFadeStartAge", -1);
        object ribbons = Activator.CreateInstance(RibbonType, true);
        Set(states[0], "Ribbons", ribbons);
        Color[] EchoFrame(float pulse)
        {
            RibbonType.GetProperty("BrightOpacity", All).SetValue(ribbons, pulse);
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            draw.Invoke(null, new object[] { center.Projectile, new Vector2(80), null });
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[160 * 160]; target.GetData(pixels); return pixels;
        }
        Color[] dim = EchoFrame(0), bright = EchoFrame(1), between = EchoFrame(0.5f);
        Check(dim[80 * 160 + 80] == Color.Blue && bright[80 * 160 + 80] == Color.Lime
            && bright[80 * 160 + 104] == Color.Blue,
            "GPU draw order places the new 3.5 sprite below layer 3 and reveals it as layer 3 fades");
        Color blend = between[80 * 160 + 80];
        Check(blend.R == 0 && blend.G >= 126 && blend.G <= 129 && blend.B >= 126 && blend.B <= 129,
            "the half pulse blends layer 3 smoothly over the echo without flattening the two sprites");
        for (int i = 0; i < assets.Length; i++) assets[i] = saved[i];
        for (int i = 0; i < edges.Length; i++) edges[i] = savedEdges[i];
        ResetFlames();

        using var colors = new Texture2D(device, 24, 16);
        var source = new Color[24 * 16];
        for (int y = 2; y < 14; y++)
        for (int x = 1; x < 23; x++)
            source[y * 24 + x] = x < 9 ? new Color(255, 37, 7) : x > 14 ? new Color(253, 204, 53) : Color.Transparent;
        colors.SetData(source);
        object pose = Activator.CreateInstance(Animation.GetNestedType("LayerPose", All), All, null,
            new object[] { 0f, 1f, 1f }, null);
        Color[] FlickerFrame(int age)
        {
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            batch.Draw(colors, new Vector2(68, 72), Color.White);
            FlameType.GetMethod("Draw", All).Invoke(null, new object[] { batch, colors, new Vector2(80), pose, 2, 1, age });
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[160 * 160]; target.GetData(pixels); return pixels;
        }
        Color[] flame0 = FlickerFrame(0), flame5 = FlickerFrame(5), flame6 = FlickerFrame(6);
        Check(flame0.SequenceEqual(flame5) && !flame0.SequenceEqual(flame6),
            "the actual flame renderer uses Saria's six-tick shimmer cadence");
        Check(flame0[80 * 160 + 72] == new Color(255, 37, 7) && flame0[80 * 160 + 86].G > 204,
            "GPU shimmer brightens the gold region while preserving the red region exactly");
        ResetFlames();

        using var sheet = new RenderTarget2D(device, 960, 640, false, SurfaceFormat.Color, DepthFormat.None);
        device.SetRenderTarget(sheet); device.Clear(new Color(24, 28, 35));
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone, null, Matrix.CreateScale(2f));
        int[] ages = { 0, 45, 90, 135, 180, 256 };
        Set(center, "BeamFired", true); Set(center, "BeamShotSequence", 1); Set(center, "StateTimer", 700);
        for (int i = 0; i < ages.Length; i++)
        {
            Set(states[0], "Age", 300 + ages[i]); Set(center, "BeamCooldownTimer", 200);
            object previewRibbons = Activator.CreateInstance(RibbonType, true);
            Set(states[0], "Ribbons", previewRibbons);
            for (int tick = 0; tick <= ages[i]; tick++)
                RibbonStep(previewRibbons, tick, 700, true, false, false, 0, 0);
            draw.Invoke(null, new object[] { center.Projectile, new Vector2(80 + i % 3 * 160, 80 + i / 3 * 160), null });
        }
        batch.End(); device.SetRenderTarget(null);
        using var file = File.Create("Performance/Temporary/Reports/RovaLayeredCore/RibbonHandoffStages.png");
        sheet.SaveAsPng(file, 960, 640);
    }
}
