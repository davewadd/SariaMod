using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ModLoader;

internal static partial class WaterSummonFieldGpuTests
{
    private static void CheckAccentLightsGpu(GraphicsDevice device, Vector2 center, Func<Projectile, float, Color[]> capture,
        Func<Projectile, ulong, Color[]> captureScene)
    {
        for (int y = 0; y < 128; y++)
        for (int x = 0; x < 128; x++) Main.tile[x, y].ClearEverything();
        var field = new WaterSummonField();
        var source = new Projectile { active = true, whoAmI = 3, identity = 906, owner = 0,
            Center = center, scale = 250f / 28f };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(field, source);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(source, field);
        Main.projectile[3] = source;
        object lights = typeof(WaterSummonField).GetField("AccentLights", All).GetValue(field);
        var accents = (Array)lights.GetType().GetField("accents", All).GetValue(lights);
        Type accentType = accents.GetType().GetElementType();
        object Add(int index, Vector2 offset, bool calm)
        {
            object accent = Activator.CreateInstance(accentType, true);
            void Set(string name, object value) => accentType.GetField(name, All).SetValue(accent, value);
            Set("Field", field); Set("Offset", offset); Set("Anchor", offset); Set("Radius", 86f);
            Set("Calm", calm); Set("Age", 120); Set("Lifetime", 420); Set("Period", 120f); Set("Phase", MathHelper.Pi);
            accents.SetValue(accent, index); return accent;
        }
        Color[] baseline = capture(source, 1f);
        object pink = Add(0, new Vector2(-96, -36), true);
        object blue = Add(1, new Vector2(96, 36), false);
        Color[] lit = capture(source, 1f);
        int changed = 0, outside = 0, peak = 0;
        bool alphaUnchanged = true;
        int blendedMiddle = 0;
        for (int i = 0; i < lit.Length; i++)
        {
            alphaUnchanged &= lit[i].A == baseline[i].A;
            if (lit[i] == baseline[i]) continue;
            changed++;
            Vector2 local = new Vector2(i % 800, i / 800) - center;
            if (local.Length() >= 250f || baseline[i].A == 0) outside++;
            if (Math.Abs(local.X) < 9f && Math.Abs(local.Y) < 60f) blendedMiddle++;
            peak = Math.Max(peak, Math.Max(lit[i].R - baseline[i].R, lit[i].B - baseline[i].B));
        }
        int pinkIndex = (int)(center.Y - 36) * 800 + (int)(center.X - 96);
        int blueIndex = (int)(center.Y + 36) * 800 + (int)(center.X + 96);
        Vector3 pinkDelta = lit[pinkIndex].ToVector3() - baseline[pinkIndex].ToVector3();
        Vector3 blueDelta = lit[blueIndex].ToVector3() - baseline[blueIndex].ToVector3();
        Console.WriteLine($"Accent GPU diagnostic: changed={changed}, escaped={outside}, peakChannel={peak}, pinkDelta={pinkDelta}, blueDelta={blueDelta}.");
        Check(changed > 60000 && peak >= 30 && peak <= 140 && alphaUnchanged,
            "compiled accent shader visibly colors existing water highlights without increasing field opacity");
        Check(pinkDelta.X > pinkDelta.Y && pinkDelta.Z > pinkDelta.Y
            && blueDelta.Z > blueDelta.X * 5f, "compiled shader retains candle-lilac and deep-blue light hues");
        Check(outside == 0 && blendedMiddle > 1000, "broad light tails blend across the former gap while remaining clipped to water");
        string directory = "Performance/Temporary/Reports/WaterSummonAccentLights";
        Directory.CreateDirectory(directory);
        using (var texture = new Texture2D(device, 800, 640))
        {
            texture.SetData(lit);
            using var file = File.Create(Path.Combine(directory, "AccentSurface.png")); texture.SaveAsPng(file, 800, 640);
        }
        accentType.GetField("Age", All).SetValue(pink, 60);
        accentType.GetField("Age", All).SetValue(blue, 60);
        Check(capture(source, 1f).SequenceEqual(baseline), "pulse trough restores the exact original field pixels");
        accentType.GetField("Age", All).SetValue(pink, 120);
        accentType.GetField("Age", All).SetValue(blue, 120);
        Check(capture(source, 0f).All(p => p == Color.Transparent), "field dismissal opacity removes all colored light pixels");
        // Deliberately force an invalid edge position to verify the final shader
        // boundary independently of the normal inset placement.
        accentType.GetField("Offset", All).SetValue(pink, new Vector2(247, 0));
        Color[] edge = capture(source, 1f);
        Check(Enumerable.Range(0, edge.Length).Where(i => baseline[i].A == 0).All(i => edge[i] == baseline[i]),
            "even a forced edge light is clipped by the animated water mask");
        source.active = false;
        Check(capture(source, 1f).SequenceEqual(baseline), "retired source cannot retain shader light uniforms");
        Check(capture(null, 1f).SequenceEqual(baseline), "drawing an unaccented field clears the previous field's light uniforms");
        source.active = true;
        accents.SetValue(null, 1);
        accentType.GetField("Offset", All).SetValue(pink, Vector2.Zero);
        accentType.GetField("Radius", All).SetValue(pink, 100f);
        accentType.GetField("Persistent", All).SetValue(pink, true);
        accentType.GetField("Period", All).SetValue(pink, 180f);
        accentType.GetField("Phase", All).SetValue(pink, 0f);
        accentType.GetField("Age", All).SetValue(pink, 90);
        Color[] reefPeak = captureScene(source, 0);
        accents.SetValue(null, 0);
        Color[] reefBaseline = captureScene(source, 0);
        accents.SetValue(pink, 0);
        accentType.GetField("Age", All).SetValue(pink, 180);
        Color[] reefDim = captureScene(source, 0);
        int visiblePink = 0;
        for (int i = 0; i < reefPeak.Length; i++)
        {
            float radius = Vector2.Distance(new Vector2(i % 800, i / 800), center);
            if (radius > 32f && radius < 80f && reefPeak[i].R - reefBaseline[i].R >= 10
                && reefPeak[i].R > reefDim[i].R) visiblePink++;
        }
        Console.WriteLine($"Reef scene diagnostic: visible pulsing pink pixels outside core={visiblePink}.");
        using (var texture = new Texture2D(device, 800, 640))
        {
            foreach (var frame in new[] { ("ReefPeak", reefPeak), ("ReefDim", reefDim), ("ReefBaseline", reefBaseline) })
            {
                texture.SetData(frame.Item2);
                using var file = File.Create(Path.Combine(directory, frame.Item1 + ".png")); texture.SaveAsPng(file, 800, 640);
            }
        }
        Check(visiblePink > 2000, "candle color remains visible beyond the core over the actual water layers and a lit scene");
        CheckReefFoamPixels(device, directory);
        new WaterSummonFieldOverlap().OnWorldUnload();
        typeof(Main).GetMethod("ConsumeAllMainThreadActions", All).Invoke(null, null);
    }

    private static void CheckReefFoamPixels(GraphicsDevice device, string directory)
    {
        using var file = File.OpenRead("Items/Sapphire/WaterBall Foam.png");
        using var foam = Texture2D.FromStream(device, file);
        using var target = new RenderTarget2D(device, 256, 256, false, SurfaceFormat.Color, DepthFormat.None);
        using var batch = new SpriteBatch(device);
        var draw = typeof(WaterBall).GetMethod("DrawEdgeWave", All);
        var clock = typeof(Main).GetField("_gameUpdateCount", All);
        object oldClock = clock.GetValue(null);
        try
        {
            Color[] Capture(float strength)
            {
                device.SetRenderTarget(target); device.Clear(Color.Transparent);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                    DepthStencilState.None, RasterizerState.CullNone);
                draw.Invoke(null, new object[] { foam, new Rectangle(0, 2 * 88, 88, 88), new Vector2(128),
                    Color.White * .4f, 2f, MathHelper.Pi, 17, 0f, batch, 0f, 0f, strength });
                batch.End(); device.SetRenderTarget(null);
                var result = new Color[256 * 256]; target.GetData(result); return result;
            }
            clock.SetValue(null, (uint)90);
            Color[] plain = Capture(0f), reef = Capture(.7f);
            int visible = 0, alphaDifference = 0;
            for (int i = 0; i < reef.Length; i++)
            {
                if (plain[i].A > 15 && Math.Abs(reef[i].G - plain[i].G) >= 4) visible++;
                alphaDifference = Math.Max(alphaDifference, Math.Abs(reef[i].A - plain[i].A));
            }
            Console.WriteLine($"Reef foam diagnostic: visibly colored real sprite pixels={visible}, largest alpha difference={alphaDifference}.");
            using (var preview = new Texture2D(device, 256, 256))
            {
                preview.SetData(reef);
                using var image = File.Create(Path.Combine(directory, "ReefFoam.png")); preview.SaveAsPng(image, 256, 256);
            }
            Check(visible > 100 && alphaDifference <= 1,
                "reef colors reach opaque pixels of the actual faint-ring sprite while preserving its shape and opacity");
        }
        finally { clock.SetValue(null, oldClock); }
    }

    private static void CheckInnerAuroraGpu(GraphicsDevice device, Effect effect, Texture2D caustic,
        Vector2 center, Func<ulong, bool, Color[]> baseline)
    {
        using var target = new RenderTarget2D(device, 800, 640, false, SurfaceFormat.Color, DepthFormat.None);
        using var batch = new SpriteBatch(device);
        string directory = "Performance/Temporary/Reports/WaterSummonAurora";
        Directory.CreateDirectory(directory);
        string previousShader = "Performance/Temporary/Builds/WaterSummonLowerDrips/WaterSummonField.fxb.before";
        using var referenceEffect = File.Exists(previousShader) ? new Effect(device, File.ReadAllBytes(previousShader)) : null;
        Color[] Capture(ulong tick, bool front, float intensity, Effect supplied = null)
        {
            baseline(tick, front); // Populate the real renderer's matrix, textures and uniforms.
            effect.Parameters["InnerAuroraIntensity"].SetValue(intensity);
            Effect shader = supplied ?? effect;
            if (supplied != null)
            {
                foreach (EffectParameter parameter in effect.Parameters)
                {
                    EffectParameter copy = supplied.Parameters[parameter.Name]
                        ?? throw new InvalidOperationException("Previous shader is missing uniform " + parameter.Name);
                    if (parameter.ParameterClass == EffectParameterClass.Matrix) copy.SetValue(parameter.GetValueMatrix());
                    else if (parameter.ParameterType == EffectParameterType.Texture || parameter.ParameterType == EffectParameterType.Texture2D)
                        copy.SetValue(parameter.GetValueTexture2D());
                    else if ((parameter.Elements?.Count ?? 0) > 0) copy.SetValue(parameter.GetValueVector4Array(parameter.Elements.Count));
                    else if (parameter.ColumnCount == 4) copy.SetValue(parameter.GetValueVector4());
                    else copy.SetValue(parameter.GetValueSingle());
                }
            }
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone, shader);
            batch.Draw(caustic, center, null, Color.White, 0f, new Vector2(caustic.Width, caustic.Height) * .5f,
                new Vector2(500f / caustic.Width, 500f / caustic.Height), SpriteEffects.None, 0f);
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[800 * 640]; target.GetData(pixels); return pixels;
        }
        float minimumRadius = float.MaxValue, maximumRadius = 0f;
        int minimumVisible = int.MaxValue;
        double edgeEnergy = 0, oldEdgeEnergy = 0;
        foreach (ulong tick in new ulong[] { 0, 120, 240, 360, 480, 600, 720 })
        {
            Color[] plain = Capture(tick, false, 0f), aurora = Capture(tick, false, 1f);
            Color[] previous = referenceEffect == null ? null : Capture(tick, false, 1f, referenceEffect);
            int visible = 0, escaped = 0; double weightedRadius = 0, weight = 0;
            for (int i = 0; i < aurora.Length; i++)
            {
                CheckAlpha(aurora[i].A == plain[i].A);
                float distance = Vector2.Distance(new Vector2(i % 800, i / 800), center);
                int change = Math.Max(0, aurora[i].R - plain[i].R) + Math.Max(0, aurora[i].B - plain[i].B);
                if (change > 4) visible++;
                if (distance > 136f && change > 0) escaped++;
                weightedRadius += distance * change; weight += change;
                if (previous != null && distance > 25f && distance < 134f && i % 800 < 799)
                {
                    int gradient = (aurora[i + 1].R - plain[i + 1].R) - (aurora[i].R - plain[i].R);
                    int oldGradient = (previous[i + 1].R - plain[i + 1].R) - (previous[i].R - plain[i].R);
                    edgeEnergy += gradient * gradient;
                    oldEdgeEnergy += oldGradient * oldGradient;
                }
            }
            float meanRadius = (float)(weightedRadius / Math.Max(1, weight));
            minimumRadius = Math.Min(minimumRadius, meanRadius); maximumRadius = Math.Max(maximumRadius, meanRadius);
            minimumVisible = Math.Min(minimumVisible, visible);
            Console.WriteLine($"Inner aurora GPU: tick={tick}, visible={visible}, radius={meanRadius:F2}, escaped={escaped}.");
            Check(escaped == 0, "inner aurora stays within its small center region, tick=" + tick);
            using var preview = new Texture2D(device, 800, 640);
            preview.SetData(aurora);
            using var file = File.Create(Path.Combine(directory, "InnerAurora-" + tick + ".png")); preview.SaveAsPng(file, 800, 640);
        }
        Check(minimumVisible > 500 && maximumRadius - minimumRadius > 5f,
            "overlapping texture-shaped aurora layers visibly expand and never vanish between cycles");
        if (referenceEffect != null)
        {
            Console.WriteLine($"Inner aurora soft-edge comparison: current={edgeEnergy:F0}, previous={oldEdgeEnergy:F0}, ratio={edgeEnergy / oldEdgeEnergy:F3}.");
            Check(edgeEnergy < oldEdgeEnergy * .75,
                "filtered inner pink edges blend into the water with less high-frequency contrast than the previous shader");
        }
        foreach (ulong boundary in new ulong[] { 360, 720 })
        {
            Color[] before = Capture(boundary - 1, false, 1f), after = Capture(boundary, false, 1f);
            int jump = before.Zip(after).Max(pair => Math.Max(Math.Abs(pair.First.R - pair.Second.R), Math.Abs(pair.First.B - pair.Second.B)));
            Console.WriteLine($"Inner aurora wrap: tick={boundary}, largest RGB step={jump}.");
            Check(jump < 12, "aurora phase wrap crossfades without a color pop, tick=" + boundary);
        }
        Check(Capture(120, true, 0f).SequenceEqual(Capture(120, true, 1f)),
            "inner aurora remains in the back layer and does not add a foreground veil");
        void CheckAlpha(bool same)
        {
            if (!same) throw new InvalidOperationException("Aurora changed existing water alpha.");
        }
    }
}
