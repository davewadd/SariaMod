using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;

internal static class IceObjectFrostMathRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly Type MathType = typeof(TileGlowManager).Assembly.GetType("SariaMod.TileGlow.IceObjectFrostMath");
    private static readonly Func<Vector4, Vector4, bool, Vector4> Shade = MathType.GetMethod("Shade", Hidden).CreateDelegate<Func<Vector4, Vector4, bool, Vector4>>();
    private static int passed;
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: object frost math: " + message);
        passed++; Console.WriteLine("PASS: object frost math: " + message);
    }
    public static void Run()
    {
        passed = 0;
        if (Environment.GetEnvironmentVariable("SARIA_OBJECT_CAMERA_BASELINE") == "1")
        {
            CameraNegativeControl();
            return;
        }
        var encode = MathType.GetMethod("EncodeDepth", Hidden).CreateDelegate<Func<float, float>>();
        var decode = MathType.GetMethod("DecodeDepth", Hidden).CreateDelegate<Func<float, float>>();
        foreach (float depth in new[] { 0, float.Epsilon, 0.0001f, 0.1f, 0.4f, 0.6f, 1f })
            Assert(encode(depth) < 0 && BitConverter.SingleToInt32Bits(decode(encode(depth))) == BitConverter.SingleToInt32Bits(depth), "lossless depth tag " + depth);
        var project = MathType.GetMethod("Projection", Hidden).CreateDelegate<Func<Matrix, int, int, Matrix>>();
        var native = MathType.GetMethod("Native2D", Hidden).CreateDelegate<Func<Matrix, bool>>();
        Matrix transform = Matrix.CreateScale(1.5f, 0.8f, 1) * Matrix.CreateRotationZ(0.3f) * Matrix.CreateTranslation(23.5f, -17.25f, 0);
        Assert(native(transform) && !native(Matrix.CreateTranslation(0, 0, 1)), "only native affine2D transforms preserve the reserved clipped depths");
        foreach (int width in new[] { 1280, 1920, 2304 })
        {
            Matrix m = project(transform, width, 1080);
            foreach (Vector4 position in new[] { new Vector4(0, 0, 0, 1), new Vector4(127.25f, 331.5f, 0.6f, 1) })
            {
                Vector4 p = Vector4.Transform(position, transform);
                Vector4 expected = new Vector4((float)(2.0 / width) * p.X - p.W, (float)(-2.0 / 1080) * p.Y + p.W, p.Z, p.W);
                Assert(Vector4.Distance(Vector4.Transform(position, m), expected) < 0.000002f, "native FNA projection at width " + width);
            }
        }
        foreach (Vector4 source in new[] { Vector4.Zero, Vector4.One, new Vector4(.5f, .3f, .1f, 1), new Vector4(.2f, .1f, .05f, .4f), new Vector4(.3f, .2f, .1f, 0) })
        foreach (Vector4 color in new[] { Vector4.One, new Vector4(.4f), new Vector4(.3f, .4f, .5f, 0) })
            Assert(Shade(source, color, false) == source * color, "ordinary mixed-batch pixels remain texture times vertex color");
        Assert(Shade(Vector4.Zero, Vector4.One, true) == Vector4.Zero, "transparent artwork holes stay empty");
        foreach (Vector4 source in new[] { new Color(110, 110, 110).ToVector4(), new Color(135, 89, 51).ToVector4(), Vector4.One })
        foreach (float light in new[] { 0.15f, 1f })
        {
            Vector4 original = source * new Vector4(light, light, light, 1);
            Vector4 frost = Shade(source, new Vector4(.66f), true);
            Vector3 changed = new Vector3(frost.X, frost.Y, frost.Z) + new Vector3(original.X, original.Y, original.Z) * (1 - frost.W);
            float difference = Vector3.Distance(changed, new Vector3(original.X, original.Y, original.Z));
            Assert(difference > .025f, $"alpha-composited frost is visible on {source} at light {light}, distance={difference:F3}");
        }
        CrystalMaterial();
        TextureAnchoring();
        Console.WriteLine($"Completed {passed} object frost shader-math checks (CPU equation/projection, not GPU verification).");
    }

    private static void CrystalMaterial()
    {
        var shadeAt = MathType.GetMethod("ShadeAt", Hidden).CreateDelegate<Func<Vector4, Vector4, bool, Vector2, Vector4>>();
        bool premultiplied = true, empty = true, ordinary = true;
        float minimum = 1f, maximum = 0f, blueGap = 0f, retainedContrast = 1f;
        int highlights = 0;
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            Vector2 position = new Vector2(x + 1600, y + 1600);
            Vector4 source = new Vector4(0.30f, 0.22f, 0.12f, 0.5f);
            Vector4 shade = shadeAt(source, new Vector4(0.66f), true, position);
            premultiplied &= shade.X <= shade.W && shade.Y <= shade.W && shade.Z <= shade.W;
            empty &= shadeAt(Vector4.Zero, Vector4.One, true, position) == Vector4.Zero;
            ordinary &= shadeAt(source, new Vector4(0.4f), false, position) == source * 0.4f;
            Vector4 opaque = shadeAt(new Vector4(0.6f, 0.44f, 0.24f, 1f), Vector4.One, true, position);
            float red = opaque.X / opaque.W;
            minimum = Math.Min(minimum, red); maximum = Math.Max(maximum, red);
            blueGap += (opaque.Z - opaque.X) / opaque.W;
            retainedContrast = Math.Min(retainedContrast, 1f - opaque.W * 0.66f);
            if (red > 0.85f) highlights++;
        }
        Assert(premultiplied && empty, "crystal pattern remains premultiplied and clips to translucent artwork/holes");
        Assert(ordinary, "texture crystal pattern leaves ordinary sprite pixels exact");
        Assert(maximum - minimum > 0.38f && blueGap / 4096 > 0.30f,
            "sparse pale facets contrast with blue ice recesses instead of a uniform white silhouette");
        Assert(highlights > 0 && highlights < 4096 / 10 && retainedContrast > 0.36f,
            "bright crystal pixels cover less than ten percent and retain at least36percent base contrast at peak");
        Vector2 recess = new Vector2(1604, 1606);
        Vector4 dark = shadeAt(new Vector4(0.1f, 0.1f, 0.1f, 1f), Vector4.One, true, recess);
        Vector4 light = shadeAt(new Vector4(0.9f, 0.9f, 0.9f, 1f), Vector4.One, true, recess);
        Assert(Vector3.Distance(new Vector3(dark.X, dark.Y, dark.Z), new Vector3(light.X, light.Y, light.Z)) > 0.25f,
            "ice recess shading retains the source artwork's light/dark relief");
        Vector4 additive = shadeAt(new Vector4(0.2f, 0.3f, 0.4f, 0), Vector4.One, true, recess);
        Assert(additive.W == 0 && additive.X > 0 && additive.Y > additive.X && additive.Z > additive.Y,
            "visible zero-alpha texture emission remains visible and cold colored");
        Console.WriteLine($"Diagnostic: object ice red-range={minimum:F3}..{maximum:F3}, mean blue separation={blueGap / 4096:F3}, facets={highlights}/4096, retained contrast={retainedContrast:F3}.");
    }

    private static void CameraNegativeControl()
    {
        var shadeAt = MathType.GetMethod("ShadeAt", Hidden).CreateDelegate<Func<Vector4, Vector4, bool, Vector2, Vector4>>();
        Vector2 camera = new Vector2(317.75f, 209.25f);
        Vector2 integerCamera = new Vector2((int)camera.X, (int)camera.Y);
        int shifted = 0;
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
        {
            Vector2 point = new Vector2(1600.2f + x, 1600.2f + y);
            Vector4 tree = shadeAt(Vector4.One, Vector4.One, true, point - integerCamera + integerCamera);
            Vector4 pylon = shadeAt(Vector4.One, Vector4.One, true, point - camera + integerCamera);
            if (tree != pylon) shifted++;
        }
        Console.WriteLine($"Diagnostic: prior integer-camera crystal anchoring disagrees for{shifted}/1024tree/pylon texture points at fractional camera.");
        Assert(shifted > 0, "negative control reproduces different native camera conventions with the prior pattern equation");
    }

    private static void TextureAnchoring()
    {
        var coordinates = MathType.GetMethod("TextureCoordinates", Hidden)
            .CreateDelegate<Func<Vector2, Vector2, Vector2, Vector2, Vector2, Vector2>>();
        var shadeAt = MathType.GetMethod("ShadeAt", Hidden).CreateDelegate<Func<Vector4, Vector4, bool, Vector2, Vector4>>();
        int cases = 0;
        float maxError = 0f;
        foreach (Vector2 dimensions in new[] { new Vector2(32, 48), new Vector2(128, 256), new Vector2(2048, 4096) })
        {
            bool exactCoordinates = true, attachedPattern = true;
            foreach (Vector2 scale in new[] { Vector2.One, new Vector2(1.3f, 0.7f) })
            foreach (float angle in new[] { 0f, 0.47f })
            foreach (Vector2 viewScale in new[] { Vector2.One, new Vector2(1.7f, 1.2f) })
            foreach (Vector2 flip in new[] { Vector2.One, new Vector2(-1, 1), new Vector2(1, -1), new Vector2(-1, -1) })
            foreach (bool integerCamera in new[] { false, true })
            foreach (Vector2 camera in new[] { new Vector2(317.75f, 209.25f), new Vector2(317.99f, 209.87f), new Vector2(318.01f, 210.01f) })
            {
                // Independently construct raster gradients by moving one output
                // pixel through inverse view and native sprite transforms. Camera
                // offsets use the observed tree/grass and pylon conventions.
                Matrix sprite = Matrix.CreateScale(scale.X * flip.X, scale.Y * flip.Y, 1) * Matrix.CreateRotationZ(angle);
                Matrix inverseSprite = Matrix.Invert(sprite);
                Matrix inverseView = Matrix.Invert(Matrix.CreateScale(viewScale.X, viewScale.Y, 1) * Matrix.CreateRotationZ(0.19f));
                Vector2 cameraUsed = integerCamera ? new Vector2((int)camera.X, (int)camera.Y) : camera;
                Vector2 texel = new Vector2(5.25f, 7.75f), anchor = new Vector2(1600.125f, 800.875f);
                Vector2 position = Vector2.Transform(texel, sprite) + anchor - cameraUsed;
                Vector2 dx = Vector2.TransformNormal(Vector2.UnitX, inverseView);
                Vector2 dy = Vector2.TransformNormal(Vector2.UnitY, inverseView);
                Vector2 UvAt(Vector2 p) => Vector2.Transform(p + cameraUsed - anchor, inverseSprite) / dimensions;
                Vector2 uv = UvAt(position), uvDx = UvAt(position + dx) - uv, uvDy = UvAt(position + dy) - uv;
                Vector2 result = coordinates(uv, dx, dy, uvDx, uvDy);
                Vector2 expected = texel * scale;
                float error = Vector2.Distance(result, expected);
                maxError = Math.Max(maxError, error);
                exactCoordinates &= error < 0.01f;
                attachedPattern &= shadeAt(Vector4.One, Vector4.One, true, result)
                    == shadeAt(Vector4.One, Vector4.One, true, expected);
                cases++;
            }
            Assert(exactCoordinates && attachedPattern, "UV grain follows artwork across fractional/integer cameras, transforms and atlas " + dimensions);
        }
        Vector2 fallback = coordinates(new Vector2(0.5f), Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero);
        Assert(float.IsFinite(fallback.X) && float.IsFinite(fallback.Y), "degenerate gradients remain finite without a camera fallback");
        Console.WriteLine($"Diagnostic: texture-anchored frost checks {cases} atlas/camera/transform cases, maximum coordinate error={maxError:F6}.");
    }
}
