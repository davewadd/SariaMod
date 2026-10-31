using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.TileGlow;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private delegate bool MergeTile(TileBatch batch, Texture2D texture, Vector2 position,
        Rectangle frame, int shape, bool native, ReadOnlySpan<Color> colors, out int submitted);
    private delegate ReadOnlySpan<Rectangle> TerrainRuns(int shape);
    private delegate Color TerrainSample(ReadOnlySpan<Color> colors, int x, int y);
    private delegate ReadOnlySpan<Terraria.Graphics.VertexColors> MaterialPattern(int shape, ReadOnlySpan<Color> colors);

    private static void TileMaterialGpuRules(GraphicsDevice device, RenderTarget2D target, ContentManager content)
    {
        Type heat = typeof(TileHeatManager);
        var epoch = (Func<uint>)heat.GetMethod("BeginMoltenVertexColors", All).CreateDelegate(typeof(Func<uint>));
        var vertex = (Func<float, int, int, int, uint, Color>)heat.GetMethod("MoltenTerrainVertex", All).CreateDelegate(typeof(Func<float, int, int, int, uint, Color>));
        var pigment = (Func<float, float, float, int, Color>)heat.GetMethod("MoltenTerrainPigment", All).CreateDelegate(typeof(Func<float, float, float, int, Color>));
        var fastQuad = (Action<Terraria.Graphics.TileBatch, Texture2D, Vector4, Rectangle, Terraria.Graphics.VertexColors>)typeof(TileMaterialBatch)
            .GetMethod("Draw", All).CreateDelegate(typeof(Action<Terraria.Graphics.TileBatch, Texture2D, Vector4, Rectangle, Terraria.Graphics.VertexColors>));
        MaterialColorRules();
        var buckets = new System.Collections.Generic.Dictionary<uint, int>();
        int first = 0, second = 0;
        for (int x = 1; x < 65538; x++)
        {
            uint hash = (uint)x * 73856093u ^ 19349663u ^ (uint)BitConverter.SingleToInt32Bits(.8f) * 83492791u;
            hash ^= hash >> 16; hash &= 65535;
            if (buckets.TryGetValue(hash, out first)) { second = x; break; }
            buckets.Add(hash, x);
        }
        Check(second > 0, "vertex collision fixture actually shares a cache slot");
        foreach (int tick in new[] { 1, 101, 3301 })
        {
            uint stamp = epoch();
            foreach (int x in new[] { first, second, first, second })
                Check(vertex(.8f, x * 8, 8, tick, stamp) == pigment(.8f, x * 8, 8, tick), "colliding vertex keys and fresh animation epoch preserve exact pigment");
        }
        heat.GetField("moltenVertexEpoch", All).SetValue(null, uint.MaxValue);
        uint wrapped = epoch();
        Check(wrapped == 1 && vertex(.8f, first * 8, 8, 9001, wrapped) == pigment(.8f, first * 8, 8, 9001), "vertex epoch wrap clears earlier values");
        Type helper = typeof(TileHeatManager).Assembly.GetType("SariaMod.TileGlow.TileMaterialDraw");
        var merge = (MergeTile)helper.GetMethod("TryDrawUniform", All).CreateDelegate(typeof(MergeTile));
        var runs = (TerrainRuns)typeof(TileHeatManager).GetMethod("MoltenTerrainRuns", All).CreateDelegate(typeof(TerrainRuns));
        var sample = (TerrainSample)typeof(TileHeatManager).GetMethod("SampleMoltenTerrainColor", All).CreateDelegate(typeof(TerrainSample));
        Type ice = helper.Assembly.GetType("SariaMod.TileGlow.IceFrostMaterial");
        using var frost = new Texture2D(device, 288, 108);
        frost.SetData((Color[])ice.GetMethod("CreatePixels", All).Invoke(null, null));
        var source = (Func<int, int, int, Rectangle>)ice.GetMethod("Source", All).CreateDelegate(typeof(Func<int, int, int, Rectangle>));
        using var batch = new TileBatch(device);
        Texture2D stone = content.Load<Texture2D>("Images/Tiles_1");
        var original = new Color[target.Width * target.Height]; var actual = new Color[original.Length];
        int[] masks = { 15, 13, 14, 7, 11, 12 };
        foreach (float zoom in new[] { .3f, .65f, 1f, 1.259f, 1.5f })
        foreach (Vector2 camera in new[] { new Vector2(.25f, .75f), new Vector2(.61f, .13f) })
        foreach (bool icy in new[] { false, true })
        {
            void Render(bool optimized)
            {
                device.SetRenderTarget(target); device.Clear(new Color(95, 150, 238));
                Matrix matrix = Matrix.CreateTranslation(-camera.X, -camera.Y, 0) * Matrix.CreateScale(zoom, zoom, 1);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, matrix);
                var colors = new Color[9];
                for (int mode = 0; mode < 6; mode++)
                for (int shape = 0; shape < 6; shape++)
                for (int layer = 0; layer < (icy ? 1 : 2); layer++)
                for (int copy = 0; copy < 8; copy++)
                {
                    int x = 20 + shape * 30 + copy * 200, y = 20 + mode * 35;
                    Vector2 position = new(x, y);
                    for (int i = 0; i < 9; i++) colors[i] = mode switch
                    {
                        0 => new Color(80, 30, 50, 120),
                        1 => new Color(70, 35, 50, 0),
                        2 => Color.Transparent,
                        3 => new Color(40 + i * 12, 25, 50, 70 + i * 8),
                        4 => i < 3 ? Color.White : new Color(80, 30, 50, 120),
                        _ => new Color(40 + (i % 3) * 60, 25, 50, 70 + (i % 3) * 40)
                    };
                    Texture2D texture = icy ? frost : layer == 0 ? TextureAssets.MagicPixel.Value : stone;
                    Rectangle frame = icy ? source(x, y, shape) : layer == 0 ? new Rectangle(0, 0, 1, 1) : new Rectangle(18 * (copy % 6), 18 * mode, 16, 16);
                    if (!icy && optimized && merge(batch, texture, position, frame, shape, layer != 0, colors, out _)) continue;
                    if (icy)
                    {
                        for (int q = 0; q < 4; q++)
                        {
                            if (optimized && (masks[shape] & (1 << q)) == 0) continue;
                            Submit(new Rectangle(q % 2 * 8, q / 2 * 8, 8, 8));
                        }
                    }
                    else foreach (Rectangle run in runs(shape)) Submit(run);

                    void Submit(Rectangle run)
                    {
                        // The independently retained four-quarter path is the ice oracle.
                        Color a = sample(colors, run.Left, run.Top), b = sample(colors, run.Right, run.Top);
                        Color c = sample(colors, run.Right, run.Bottom), d = sample(colors, run.Left, run.Bottom);
                        if (optimized && (a.PackedValue | b.PackedValue | c.PackedValue | d.PackedValue) == 0) return;
                        Rectangle uv = icy || layer != 0 ? new Rectangle(frame.X + run.X, frame.Y + run.Y, run.Width, run.Height) : frame;
                        var destination = new Vector4(position.X + run.X, position.Y + run.Y, run.Width, run.Height);
                        if (optimized) fastQuad(batch, texture, destination, uv, new VertexColors(a, b, c, d));
                        else batch.Draw(texture, destination, uv, new VertexColors(a, b, c, d));
                    }
                }
                batch.End(); device.SetRenderTarget(null);
            }
            Render(false); target.GetData(original); Render(true); target.GetData(actual);
            Check(original.SequenceEqual(actual), $"native {(icy ? "frost" : "heat/pink")} quad reduction preserves every pixel at zoom {zoom}, camera {camera}");
        }
        Console.WriteLine("40 native tile image comparisons passed, including all six shapes, additive relief, fractional cameras and zoom 1.259.");
        foreach (SpriteSortMode mode in new[] { SpriteSortMode.Deferred, SpriteSortMode.Texture })
        {
            void Many(bool optimized)
            {
                device.SetRenderTarget(target); device.Clear(Color.CornflowerBlue);
                batch.Begin(mode, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
                for (int i = 0; i < 24000; i++)
                {
                    var destination = new Vector4(10.25f + i % 300 * 3, 10.75f + i / 300 * 3, 4, 4);
                    Texture2D texture = i % 7 == 0 ? stone : TextureAssets.MagicPixel.Value;
                    var frame = new Rectangle(0, 0, 1, 1);
                    var tint = new VertexColors(new Color(12, 6, 3, i % 2 == 0 ? 0 : 15));
                    if (optimized && i % 11 != 0) fastQuad(batch, texture, destination, frame, tint);
                    else batch.Draw(texture, destination, frame, tint);
                }
                batch.End(); device.SetRenderTarget(null);
            }
            Many(false); target.GetData(original); Many(true); target.GetData(actual);
            Check(original.SequenceEqual(actual), "native/fast interleaving, texture changes and repeated native batch rollover preserve pixels: " + mode);
        }
        Check(typeof(TileMaterialBatch).GetField("queue", All).GetValue(null) != null, "native quad comparison exercised compiled fast queue");
    }

    private static void MaterialColorRules()
    {
        Type math = typeof(TileMaterialBatch).Assembly.GetType("SariaMod.TileGlow.TileMaterialColorMath", true);
        var scale = (Func<Color, float, Color>)math.GetMethod("Scale", All).CreateDelegate(typeof(Func<Color, float, Color>));
        var pattern = (MaterialPattern)typeof(TileMaterialColors).GetMethod("ForRuns", All).CreateDelegate(typeof(MaterialPattern));
        var sample = (TerrainSample)typeof(TileHeatManager).GetMethod("SampleMoltenTerrainColor", All).CreateDelegate(typeof(TerrainSample));
        var runs = (TerrainRuns)typeof(TileHeatManager).GetMethod("MoltenTerrainRuns", All).CreateDelegate(typeof(TerrainRuns));
        int compared = 0;
        for (int channel = 0; channel < 256; channel++)
        for (int step = 0; step <= 1024; step++)
        {
            var color = new Color(channel, 255 - channel, channel / 2, (channel * 13) & 255); float factor = step / 1024f;
            if (scale(color, factor) != color * factor) throw new Exception("packed color scaling differs from FNA");
            compared++;
        }
        foreach (float factor in new[] { -.5f, 1.5f, float.NaN, float.PositiveInfinity, .78f, .076f })
        for (int channel = 0; channel < 256; channel++)
        {
            Color color = new(channel, 255 - channel, channel / 2, channel);
            if (scale(color, factor) != color * factor) throw new Exception("packed color fallback differs from FNA");
            compared++;
        }
        var random = new Random(719); var colors = new Color[9];
        for (int grid = 0; grid < 4096; grid++)
        {
            for (int i = 0; i < 9; i++) colors[i] = new Color(random.Next(256), random.Next(256), random.Next(256), random.Next(256));
            for (int shape = 0; shape < 6; shape++)
            {
                pattern(shape, colors);
                ReadOnlySpan<VertexColors> cached = pattern(shape, colors); ReadOnlySpan<Rectangle> geometry = runs(shape);
                Check(cached.Length == geometry.Length, "pattern cache covers every existing shape run");
                for (int i = 0; i < geometry.Length; i++)
                {
                    Rectangle r = geometry[i]; VertexColors c = cached[i];
                    if (c.TopLeftColor != sample(colors, r.Left, r.Top) || c.TopRightColor != sample(colors, r.Right, r.Top)
                        || c.BottomRightColor != sample(colors, r.Right, r.Bottom) || c.BottomLeftColor != sample(colors, r.Left, r.Bottom))
                        throw new Exception("cached shape color differs after collision/reuse");
                    compared += 4;
                }
            }
        }
        new TileMaterialColors().OnWorldUnload();
        Check(((bool[])typeof(TileMaterialColors).GetField("valid", All).GetValue(null)).All(v => !v), "world unload invalidates entire bounded color cache");
        Console.WriteLine("Packed color and material-pattern oracle: " + compared + " exact RGBA comparisons passed.");
    }
}
