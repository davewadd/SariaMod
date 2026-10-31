using System;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;

internal static class IceFrostMaterialRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Type Material = typeof(TileGlowManager).Assembly.GetType("SariaMod.TileGlow.IceFrostMaterial");
    private static readonly Func<int, int, int, bool> Contains = Material.GetMethod("Contains", Hidden).CreateDelegate<Func<int, int, int, bool>>();
    private static readonly Func<int, int, int, int, int, Color> Pixel = Material.GetMethod("Pixel", Hidden).CreateDelegate<Func<int, int, int, int, int, Color>>();
    private static readonly Func<int, int, Color> Pattern = Material.GetMethod("Pattern", Hidden).CreateDelegate<Func<int, int, Color>>();
    private static readonly Func<float, float, float> Opacity = Material.GetMethod("Opacity", Hidden).CreateDelegate<Func<float, float, float>>();
    private static readonly Func<int, int, int, Rectangle> Source = Material.GetMethod("Source", Hidden).CreateDelegate<Func<int, int, int, Rectangle>>();
    private static int passed;
    private static void Assert(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + message);
        passed++; Console.WriteLine("PASS: " + message);
    }

    // The real AlphaBlend premultiplied equation, not a light multiplier.
    private static Vector3 Composite(Vector3 ground, Color frost, float opacity)
    {
        Vector4 ink = frost.ToVector4() * opacity;
        return new Vector3(ink.X, ink.Y, ink.Z) + ground * (1f - ink.W);
    }

    private static bool NativeSlope(int shape, int x, int y)
    {
        if (shape == 0) return true;
        if (shape == 5) return y >= 8;
        if (shape <= 2 && y >= 14 || shape >= 3 && y < 2) return true;
        for (int strip = 0; strip < 8; strip++)
        {
            int left = shape == 1 || shape == 3 ? strip * 2 : 14 - strip * 2;
            int top = shape <= 2 ? strip * 2 : 0;
            int height = shape <= 2 ? 14 - strip * 2 : 16 - strip * 2;
            if (x >= left && x < left + 2 && y >= top && y < top + height) return true;
        }
        return false;
    }

    public static void Run()
    {
        var light = typeof(IceTileLighting).GetMethod("FrostLight", Hidden).CreateDelegate<Func<Color, Vector4, float, Color>>();
        Assert(light(Color.White, Vector4.One, 1f) == Color.White,
            "negative control: the prior white-light adjustment cannot show frost in daylight");
        Color[] backgrounds = { new Color(110, 110, 110), new Color(135, 89, 51), Color.White };
        foreach (Color background in backgrounds)
        {
            float difference = 0, contrast = 0;
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                Color ink = Pixel(100, 100, 0, x, y);
                Vector3 peak = Composite(background.ToVector3(), ink, Opacity(1f, 1f));
                difference += Vector3.Distance(peak, background.ToVector3());
                contrast += Vector3.Distance(peak, Composite(background.ToVector3(), ink, Opacity(1f, 0f)));
            }
            Console.WriteLine($"Diagnostic: full-light material {background}, mean RGB distance={difference / 256:F3}, traveling contrast={contrast / 256:F3}.");
            Assert(difference / 256 > 0.025f && contrast / 256 > 0.012f,
                "actual frost pixels alter the lit background and show a moving crest: " + background);
        }
        for (int shape = 0; shape < 6; shape++)
        {
            bool correct = true;
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                correct &= Contains(shape, x, y) == NativeSlope(shape, x, y)
                    && (Pixel(0, 0, shape, x, y).A != 0) == NativeSlope(shape, x, y);
            Assert(correct, "material shape " + shape + " matches installed native strip occupancy without spill");
        }
        Assert(!Contains(0, -1, 0) && !Contains(0, 16, 0) && !Contains(0, 0, -1) && !Contains(0, 0, 16),
            "material never extends outside its sixteen-pixel tile");
        bool continuous = true, premultiplied = true;
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
        {
            Color ink = Pixel(x / 16, y / 16, 0, x % 16, y % 16);
            continuous &= ink == Pattern(x, y) && Pattern(x + 64, y + 64) == ink;
            premultiplied &= ink.R <= ink.A && ink.G <= ink.A && ink.B <= ink.A;
        }
        Assert(continuous, "world pattern continues across adjacent tile frames with no phase restart");
        Assert(premultiplied, "frost texture uses premultiplied alpha, including its cyan facets");
        Color center = Pixel(0, 0, 0, 8, 8);
        Assert(Composite(Vector3.One, center, Opacity(0, 1)) == Vector3.One
            && Opacity(0.5f, 1) == Opacity(1, 1) * 0.5f,
            "temporal opacity fades smoothly to the unmodified tile without a cutoff");
        Assert(1f - center.A / 255f * Opacity(1, 1) >= 0.36f,
            "even peak frost preserves at least36percent of underlying texture contrast");
        int facets = 0;
        float blueGap = 0f;
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            Color ink = Pattern(x, y);
            blueGap += (ink.B - ink.R) / (float)ink.A;
            if (ink.R / (float)ink.A > 0.86f) facets++;
        }
        Assert(blueGap / 4096 > 0.30f && facets > 0 && facets < 4096 / 10,
            "terrain frost has blue recesses with sparse pale branches instead of full-surface white");

        Color[] atlas = (Color[])Material.GetMethod("CreatePixels", Hidden).Invoke(null, null);
        int width = (int)Material.GetField("AtlasWidth", Hidden).GetRawConstantValue();
        int height = (int)Material.GetField("AtlasHeight", Hidden).GetRawConstantValue();
        bool exact = true, gutters = true;
        for (int shape = 0; shape < 6; shape++)
        for (int phase = 0; phase < 16; phase++)
        {
            Rectangle src = Source(phase % 4, phase / 4, shape);
            for (int y = -1; y <= 16; y++)
            for (int x = -1; x <= 16; x++)
            {
                Color value = atlas[(src.Y + y) * width + src.X + x];
                if (x < 0 || x >= 16 || y < 0 || y >= 16) gutters &= value == Color.Transparent;
                else exact &= value == Pixel(phase % 4, phase / 4, shape, x, y);
            }
        }
        Assert(exact && gutters, "all96atlas frames match material pixels and have transparent gutters");
        Assert(atlas.Length == width * height && atlas.Length * 4 < 128 * 1024,
            "single shared material atlas stays below128KiB, independent of tile count");
        string proof = Environment.GetEnvironmentVariable("SARIA_FROST_PROOF");
        if (!string.IsNullOrEmpty(proof)) WriteProof(proof, backgrounds);
        Console.WriteLine($"Completed {passed} frost material/compositing checks (CPU raster proof, not a game screenshot).");
    }

    private static void WriteProof(string path, Color[] backgrounds)
    {
        const int width = 800, height = 240;
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0x4D42); writer.Write(54 + width * height * 3); writer.Write(0); writer.Write(54);
        writer.Write(40); writer.Write(width); writer.Write(height); writer.Write((ushort)1); writer.Write((ushort)24);
        writer.Write(0); writer.Write(width * height * 3); writer.Write(2835); writer.Write(2835); writer.Write(0); writer.Write(0);
        for (int y = height - 1; y >= 0; y--)
        for (int x = 0; x < width; x++)
        {
            int row = y / 80, localY = y % 80 - 8;
            bool coated = x >= 400;
            int localX = x % 400 - 8, shape = localX / 64;
            Color result = new Color(30, 34, 40);
            if (localX >= 0 && localX < 384 && localY >= 0 && localY < 64)
            {
                int px = localX % 64 / 4, py = localY / 4;
                if (Contains(shape, px, py))
                {
                    float detail = ((px * 7 + py * 11) % 9) / 90f;
                    Vector3 ground = Vector3.Max(Vector3.Zero, backgrounds[row].ToVector3() - new Vector3(detail));
                    result = new Color(coated ? Composite(ground, Pixel(shape, row, shape, px, py), Opacity(1, 1)) : ground);
                }
            }
            writer.Write(result.B); writer.Write(result.G); writer.Write(result.R);
        }
        Console.WriteLine("Diagnostic: material proof saved to " + path);
    }
}
