using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Items.Ruby;
using SariaMod.TileGlow;
using Terraria.GameContent;
using Terraria.Graphics;
using GameMain = Terraria.Main;

internal static partial class RovaCoreVisualTests
{
    private static readonly Type HeatVisualType = typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.RovaCoreHeatVisual", true);
    private static readonly Func<float, float, Color> HeatTint = typeof(HeatHazardFogRenderer)
        .GetMethod("BandTintWithPulse", All).CreateDelegate<Func<float, float, Color>>();

    private static Color ReferenceHeatTint(float x, float y, int age, float opacity, float pulse)
    {
        float angle = MathF.Atan2(y, x);
        float radius = 56f + MathF.Sin(angle * 3f + age * 0.025f) * 2f;
        float distance = MathF.Sqrt(x * x + y * y) - radius;
        float width = distance < 0f ? 8f : 16f;
        float strength = Math.Clamp(1f - MathF.Abs(distance) / width, 0f, 1f);
        return HeatTint(strength * strength * (3f - 2f * strength) * opacity, pulse);
    }

    private static void CheckRovaAssetPreparation(GraphicsDevice device, GraphicsDeviceManager manager)
    {
        var dustAssets = (Asset<Texture2D>[])HeatVisualType.GetField("DustTextures", All).GetValue(null);
        var textures = new Texture2D[3];
        var previousGraphics = GameMain.graphics;
        GameMain.graphics = manager;
        try
        {
            string[] names = { "FlameDust", "SmokeDust6", "SmokeDust" };
            for (int i = 0; i < names.Length; i++)
            {
                using var file = File.OpenRead("Dusts/" + names[i] + ".png");
                textures[i] = Texture2D.FromStream(device, file);
                dustAssets[i] = Asset(textures[i]);
            }
            var prepare = Visual.GetMethod("PrepareAssets", All);
            prepare.Invoke(null, null);
            Type flicker = typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.RovaCoreFlameFlicker", true);
            var masks = (Texture2D[])flicker.GetField("Masks", All).GetValue(null);
            var soft = (Texture2D[])Visual.GetField("SoftenedLayers", All).GetValue(null);
            Check(masks.Skip(2).All(t => t != null && !t.IsDisposed) && soft.All(t => t != null && !t.IsDisposed),
                "all 13 shimmer masks and both softened rings exist before the first combat draw");
            var savedMasks = masks.ToArray(); var savedSoft = soft.ToArray();
            prepare.Invoke(null, null);
            Check(masks.SequenceEqual(savedMasks) && soft.SequenceEqual(savedSoft),
                "asset preparation is idempotent and reuses existing graphics resources");
            masks[3].Dispose();
            prepare.Invoke(null, null);
            Check(masks[3] != savedMasks[3] && !masks[3].IsDisposed,
                "asset preparation restores a disposed mask without changing other cached layers");
            GameMain.dedServ = true;
            try { new RovaVisualAssetSystem().PostSetupContent(); }
            finally { GameMain.dedServ = false; }
            Check(masks[2] == savedMasks[2], "the dedicated server skips client graphics preparation");
        }
        finally
        {
            GameMain.graphics = previousGraphics;
            HeatVisualType.GetMethod("Unload", All).Invoke(null, null);
            foreach (var texture in textures) texture?.Dispose();
            typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.RovaVisualAssets", true).GetMethod("Unload", All).Invoke(null, null);
        }
    }

    private delegate void EndBatch(SpriteBatch batch);
    private delegate void ObserveEndBatch(EndBatch original, SpriteBatch batch);

    private static void CheckRovaRenderPerformance(GraphicsDevice device, SpriteBatch batch, Texture2D texture)
    {
        var prepare = HeatVisualType.GetMethod("PrepareGlowColors", All).CreateDelegate<Func<int, float, float, Color[]>>();
        bool identical = true;
        foreach (int age in new[] { 0, 1, 60, 162, 195, 228, 377, 900, 3600, 1000000, int.MaxValue })
        foreach (float opacity in new[] { 0f, 0.03f, 0.3f, 0.66f, 1f })
        foreach (float pulse in new[] { 0.88f, 0.94f, 1f })
        {
            Color[] colors = prepare(age, opacity, pulse);
            int i = 0;
            for (int y = -80; y <= 80; y += 8)
            for (int x = -80; x <= 80; x += 8)
                identical &= colors[i++] == ReferenceHeatTint(x, y, age, opacity, pulse);
        }
        Check(identical, "72,765 heat-grid vertex colors exactly match the previous formula across charge, idle and fade");
        var referenceColors = new Color[1600];
        void Reference(int age)
        {
            int i = 0;
            for (int y = -80; y < 80; y += 8)
            for (int x = -80; x < 80; x += 8)
            {
                referenceColors[i++] = ReferenceHeatTint(x, y, age, 0.66f, 0.94f);
                referenceColors[i++] = ReferenceHeatTint(x + 8, y, age, 0.66f, 0.94f);
                referenceColors[i++] = ReferenceHeatTint(x + 8, y + 8, age, 0.66f, 0.94f);
                referenceColors[i++] = ReferenceHeatTint(x, y + 8, age, 0.66f, 0.94f);
            }
        }
        Action<int> optimized = age => prepare(age, 0.66f, 0.94f);
        for (int i = 0; i < 200; i++) { Reference(i); optimized(i); }
        double Median(Action<int> action)
        {
            double[] samples = new double[9];
            for (int trial = 0; trial < samples.Length; trial++)
            {
                long start = Stopwatch.GetTimestamp();
                for (int frame = 0; frame < 500; frame++) action(frame);
                samples[trial] = (Stopwatch.GetTimestamp() - start) * 1000000d / Stopwatch.Frequency / 500;
            }
            Array.Sort(samples); return samples[samples.Length / 2];
        }
        double oldMicros = Median(Reference), newMicros = Median(optimized);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) optimized(i);
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(allocated == 0, "heat-grid preparation allocates zero bytes over 1,000 frames");
        Console.WriteLine($"Heat-grid CPU benchmark: previous={oldMicros:F3} us/frame, cached={newMicros:F3} us/frame, ratio={oldMicros / newMicros:F2}x; 1600 to 441 color evaluations.");

        using var target = new RenderTarget2D(device, 360, 360, false, SurfaceFormat.Color, DepthFormat.None);
        Color[] Render(Action action)
        {
            device.SetRenderTarget(target); device.Clear(new Color(24, 28, 35));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.CreateScale(0.93f));
            action(); batch.End(); device.SetRenderTarget(null);
            Color[] result = new Color[360 * 360]; target.GetData(result); return result;
        }
        Type warp = typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.RovaCoreLayerWarp", true);
        var draw = warp.GetMethod("Draw", All); var grouped = warp.GetMethod("DrawOuterRing", All);
        int flushes = 0, oldFlushes = 0, newFlushes = 0;
        using var hook = new MonoMod.RuntimeDetour.Hook(typeof(SpriteBatch).GetMethod("End"),
            (ObserveEndBatch)((original, caller) => { flushes++; original(caller); }));
        bool ringPixelsMatch = true;
        for (int age = 0; age < 720; age += 11)
        {
            object pose = Pose(0, age, age < 228);
            object transition = Animation.GetMethod("GetOuterRingTransition", All).Invoke(null, new[] { (object)age, pose });
            object backdrop = Animation.GetMethod("GetOuterRingBackdrop", All).Invoke(null, new[] { pose });
            var oldPixels = Render(() =>
            {
                int before = flushes;
                foreach (object copy in new[] { backdrop, transition.GetType().GetField("Outgoing", All).GetValue(transition),
                    transition.GetType().GetField("Incoming", All).GetValue(transition) })
                    if (Field<float>(copy, "Opacity") > 0)
                        draw.Invoke(null, new object[] { batch, texture, new Vector2(180), copy, age, 0 });
                oldFlushes += flushes - before;
            });
            var newPixels = Render(() =>
            {
                int before = flushes;
                grouped.Invoke(null, new object[] { batch, texture, new Vector2(180), pose, age });
                newFlushes += flushes - before;
            });
            ringPixelsMatch &= oldPixels.SequenceEqual(newPixels);
        }
        Check(ringPixelsMatch, "batched outer-ring copies are pixel-identical through 66 startup and handoff states");
        Check(newFlushes < oldFlushes, "the identical outer-ring composite uses fewer SpriteBatch flushes");
        Console.WriteLine($"Outer-ring batch endings across 66 states: previous={oldFlushes}, grouped={newFlushes}.");
        var previousTiles = GameMain.tileBatch;
        using var tiles = new TileBatch(device); GameMain.tileBatch = tiles;
        try
        {
            var glow = HeatVisualType.GetMethod("DrawGlow", All);
            var pulseMethod = typeof(HeatHazardFogRenderer).GetMethod("HeatBandPulse", All).CreateDelegate<Func<uint, float>>();
            bool glowPixelsMatch = true;
            foreach (int age in new[] { 0, 162, 228, 377 })
            foreach (float scale in new[] { 0.5f, 1f, 1.7f })
            {
                var oldPixels = Render(() =>
                {
                    batch.End();
                    tiles.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                        DepthStencilState.None, RasterizerState.CullNone, null, Matrix.CreateScale(0.93f));
                    float pulse = pulseMethod(GameMain.GameUpdateCount);
                    for (int y = -80; y < 80; y += 8)
                    for (int x = -80; x < 80; x += 8)
                    {
                        Color tl = ReferenceHeatTint(x, y, age, 0.66f, pulse), tr = ReferenceHeatTint(x + 8, y, age, 0.66f, pulse);
                        Color br = ReferenceHeatTint(x + 8, y + 8, age, 0.66f, pulse), bl = ReferenceHeatTint(x, y + 8, age, 0.66f, pulse);
                        if (tl.R + tr.R + br.R + bl.R == 0) continue;
                        tiles.Draw(TextureAssets.MagicPixel.Value, new Vector4(180 + x * scale, 180 + y * scale, 8 * scale, 8 * scale),
                            new Rectangle(0, 0, 1, 1), new VertexColors(tl, tr, br, bl));
                    }
                    tiles.End();
                    batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                        DepthStencilState.None, RasterizerState.CullNone, null, Matrix.CreateScale(0.93f));
                });
                var newPixels = Render(() => glow.Invoke(null, new object[] { new Vector2(180), scale, 0.66f, age }));
                glowPixelsMatch &= oldPixels.SequenceEqual(newPixels);
            }
            Check(glowPixelsMatch, "the cached heat glow is pixel-identical at every tested age, zoom and scale");
        }
        finally { GameMain.tileBatch = previousTiles; }
    }
}
