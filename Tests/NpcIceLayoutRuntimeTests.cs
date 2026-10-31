using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Xna.Framework;

internal static class NpcIceLayoutRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault(arg => !arg.StartsWith("--")) ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes") && !path.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(candidate => Path.GetFileNameWithoutExtension(candidate) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { InitializePaths(); RunTests(args.Contains("--dump-layout")); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunTests(bool dumpLayout) => NpcIceLayoutRuntimeTests.Run(dumpLayout);
}

// Synthetic masks deliberately contain no NPC identifiers, textures, or behavior.
// These checks exercise the rebuilt mod's shared layout with no graphics device.
internal static class NpcIceLayoutRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const byte AlphaThreshold = 48;
    private static int checks;
    private delegate int WriteDelegate(object layout, float scaleX, float scaleY, Array attachments, byte[] variants);
    private static Type layoutType, attachmentType;
    private static WriteDelegate write;
    private static Func<Array, int, Vector2> position;
    private static Func<Array, int, float> scale;
    private static Func<Array, int, bool> large;
    private static Func<Array, int, int> slot;
    private static int maximumAttachments;

    private sealed class Layout
    {
        internal readonly object Value;
        internal readonly Array Attachments;
        internal readonly byte[] Variants;
        internal int Count;

        internal Layout(Mask mask, byte[] variants = null, int pattern = 0)
        {
            Value = pattern == 0
                ? layoutType.GetMethod("Create", All).Invoke(null,
                    new object[] { mask.Alpha, mask.Width, mask.Height, AlphaThreshold })
                : layoutType.GetMethod("CreatePattern", All).Invoke(null,
                    new object[] { mask.Alpha, mask.Width, mask.Height, pattern, AlphaThreshold });
            Attachments = Array.CreateInstance(attachmentType, maximumAttachments);
            Variants = variants ?? new byte[maximumAttachments];
        }

        internal int Write(float scaleX = 1f, float scaleY = 1f) =>
            Count = write(Value, scaleX, scaleY, Attachments, Variants);
        internal Vector2 Point(int index) => position(Attachments, index);
        internal float Scale(int index) => scale(Attachments, index);
        internal bool Large(int index) => large(Attachments, index);
        internal int Slot(int index) => slot(Attachments, index);
        internal int OpaquePixels => (int)layoutType.GetProperty("OpaquePixelCount", All).GetValue(Value);
    }

    private sealed class Mask
    {
        internal readonly int Width, Height;
        internal readonly byte[] Alpha;
        internal readonly Rectangle Bounds;
        internal readonly List<Vector2> Samples = new List<Vector2>();

        internal Mask(int width, int height, Func<int, int, byte> pixel)
        {
            Width = width;
            Height = height;
            Alpha = new byte[width * height];
            int minX = width, minY = height, maxX = -1, maxY = -1;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                byte alpha = pixel(x, y);
                Alpha[x + y * width] = alpha;
                if (alpha < AlphaThreshold) continue;
                Samples.Add(new Vector2(x + 0.5f, y + 0.5f));
                minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
            }
            Bounds = maxX >= minX ? new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1) : Rectangle.Empty;
        }

        internal bool Opaque(Vector2 point)
        {
            int x = (int)Math.Floor(point.X), y = (int)Math.Floor(point.Y);
            return x >= 0 && y >= 0 && x < Width && y < Height && Alpha[x + y * Width] >= AlphaThreshold;
        }
    }

    private static bool InEllipse(int x, int y, float centerX, float centerY, float radiusX, float radiusY)
    {
        float dx = (x + 0.5f - centerX) / radiusX;
        float dy = (y + 0.5f - centerY) / radiusY;
        return dx * dx + dy * dy <= 1f;
    }

    private static Mask Ellipse(int width, int height, int padding = 0) =>
        new Mask(width + padding * 2, height + padding * 2, (x, y) =>
            InEllipse(x, y, padding + width / 2f, padding + height / 2f, width / 2f, height / 2f) ? (byte)255 : (byte)0);

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: NPC ice layout: " + description);
        checks++;
    }

    public static void Run(bool dumpLayout = false)
    {
        BindProductionAPI();
        CheckShapes();
        CheckPaddingAndAlpha();
        CheckAreaAndDrawScale();
        CheckDeterminismAndAllocations();
        CheckSavedPatterns();
        PrintCoverageMetrics(dumpLayout);
        Console.WriteLine($"Passed {checks} synthetic NPC ice layout checks.");
    }

    private static void BindProductionAPI()
    {
        layoutType = Assembly.Load("SariaMod").GetType("SariaMod.NpcIceBodyLayout", true);
        attachmentType = layoutType.GetNestedType("Attachment", All);
        maximumAttachments = (int)layoutType.GetField("MaximumAttachments", All).GetRawConstantValue();
        Type arrayType = attachmentType.MakeArrayType();
        Type spanType = typeof(Span<>).MakeGenericType(attachmentType);
        var method = new DynamicMethod("WriteIceAttachments", typeof(int),
            new[] { typeof(object), typeof(float), typeof(float), typeof(Array), typeof(byte[]) },
            typeof(NpcIceLayoutRuntimeTests).Module, true);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Castclass, layoutType);
        il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Ldarg_3); il.Emit(OpCodes.Castclass, arrayType);
        il.Emit(OpCodes.Newobj, spanType.GetConstructor(new[] { arrayType }));
        il.Emit(OpCodes.Ldarg_S, (byte)4);
        il.Emit(OpCodes.Newobj, typeof(Span<byte>).GetConstructor(new[] { typeof(byte[]) }));
        il.Emit(OpCodes.Callvirt, layoutType.GetMethod("WriteAttachments", All));
        il.Emit(OpCodes.Ret);
        write = (WriteDelegate)method.CreateDelegate(typeof(WriteDelegate));
        position = FieldReader<Vector2>("Position");
        scale = FieldReader<float>("Scale");
        large = FieldReader<bool>("Large");
        slot = FieldReader<int>("Slot");
    }

    private static Func<Array, int, T> FieldReader<T>(string name)
    {
        ParameterExpression array = Expression.Parameter(typeof(Array), "attachments");
        ParameterExpression index = Expression.Parameter(typeof(int), "index");
        Expression element = Expression.ArrayIndex(Expression.Convert(array, attachmentType.MakeArrayType()), index);
        return Expression.Lambda<Func<Array, int, T>>(
            Expression.Field(element, attachmentType.GetField(name, All)), array, index).Compile();
    }

    private static void CheckShapes()
    {
        var shapes = new (string Name, Mask Mask, bool SpreadX, bool SpreadY)[]
        {
            ("tiny ellipse", Ellipse(12, 10), true, false),
            ("broad oval", Ellipse(84, 36), true, false),
            ("tall thin ellipse", Ellipse(10, 100), false, true),
            ("diagonal strip", new Mask(80, 80, (x, y) => Math.Abs(x - y) <= 4 ? (byte)255 : (byte)0), true, true),
            ("hollow ring", new Mask(64, 64, (x, y) =>
                InEllipse(x, y, 32, 32, 30, 30) && !InEllipse(x, y, 32, 32, 20, 20) ? (byte)255 : (byte)0), true, true),
            ("disconnected lobes", new Mask(96, 36, (x, y) =>
                InEllipse(x, y, 17, 18, 15, 16) || InEllipse(x, y, 79, 18, 15, 16) ? (byte)255 : (byte)0), true, false),
        };
        foreach (var shape in shapes)
        for (int pattern = 0; pattern < 3; pattern++)
        {
            string name = shape.Name + " pattern " + pattern;
            var layout = new Layout(shape.Mask, pattern: pattern);
            layout.Write();
            var drawnSlots = new HashSet<int>();
            int largeCount = 0;
            Check(layout.Count > 0 && layout.Count <= AttachmentLimit(shape.Mask, 1f, 1f), name + " respects the existing visible-area and extent quota");
            Check(layout.OpaquePixels == shape.Mask.Samples.Count, name + " counts actual visible pixels");
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < layout.Count; i++)
            {
                Vector2 point = layout.Point(i);
                Check(drawnSlots.Add(layout.Slot(i)), name + " uses a unique stable slot per attachment");
                if (layout.Large(i)) largeCount++;
                Check(shape.Mask.Opaque(point), name + " anchor is on visible body pixels");
                Check(float.IsFinite(layout.Scale(i)) && layout.Scale(i) > 0f, name + " attachment has a finite positive size");
                minX = Math.Min(minX, point.X); maxX = Math.Max(maxX, point.X);
                minY = Math.Min(minY, point.Y); maxY = Math.Max(maxY, point.Y);
                for (int j = 0; j < i; j++)
                    Check(Vector2.DistanceSquared(point, layout.Point(j)) >= 4f, name + " attachments do not collapse onto adjacent pixels");
            }
            if (layout.Count > 1 && shape.SpreadX)
                Check(maxX - minX >= shape.Mask.Bounds.Width * 0.25f, name + " covers its horizontal extent");
            if (layout.Count > 1 && shape.SpreadY)
                Check(maxY - minY >= shape.Mask.Bounds.Height * 0.25f, name + " covers its vertical extent");
            if (shape.Name == "disconnected lobes")
                Check(minX < 32 && maxX > 64, name + " covers both separate body regions");
            Check(largeCount <= Math.Max(1, layout.Count / 3), name + " limits large shards according to drawn coverage");
            if (shape.Name == "broad oval") Check(largeCount > 0, name + " can display a large shard");
            for (int i = 0; i < maximumAttachments; i++)
                if (!drawnSlots.Contains(i))
                    Check(layout.Variants[i] == 0, name + " does not assign texture choices to undrawn anchors");
            CheckFitting(name, shape.Mask, layout, 1f, 1f);
            var repeated = new Layout(shape.Mask, pattern: pattern);
            for (int draw = 0; draw < 20; draw++) repeated.Write();
            Check(SameAttachments(layout, repeated), name + " has deterministic positions, sizes, slots, and artwork across independent creation and repeated draws");
        }

        for (int pattern = 0; pattern < 3; pattern++)
        {
            var empty = new Layout(new Mask(32, 32, (_, _) => 0), pattern: pattern);
            Check(empty.Write() == 0 && empty.OpaquePixels == 0, "fully transparent frames draw no ice for pattern " + pattern);
        }
    }

    private static int AttachmentLimit(Mask mask, float scaleX, float scaleY)
    {
        double area = mask.Samples.Count * (double)Math.Abs(scaleX) * Math.Abs(scaleY);
        float extent = Math.Max(mask.Bounds.Width * Math.Abs(scaleX), mask.Bounds.Height * Math.Abs(scaleY));
        return (int)Math.Min(maximumAttachments,
            Math.Max(3d, Math.Max(2d + Math.Ceiling(area / 1500d), 2d + Math.Ceiling(extent / 80d))));
    }

    private static void CheckSavedPatterns()
    {
        var shapes = new (string Name, Mask Mask)[]
        {
            ("broad rectangle", new Mask(128, 96, (_, _) => 255)),
            ("broad ellipse", Ellipse(120, 84)),
        };
        foreach (var shape in shapes)
        {
            Layout[] patterns = Enumerable.Range(0, 3).Select(pattern => new Layout(shape.Mask, pattern: pattern)).ToArray();
            foreach (Layout layout in patterns) layout.Write();
            for (int first = 0; first < patterns.Length; first++)
            for (int second = first + 1; second < patterns.Length; second++)
            {
                var firstPoints = new HashSet<Vector2>(Enumerable.Range(0, patterns[first].Count).Select(patterns[first].Point));
                var secondPoints = new HashSet<Vector2>(Enumerable.Range(0, patterns[second].Count).Select(patterns[second].Point));
                Check(!firstPoints.SetEquals(secondPoints),
                    $"{shape.Name} patterns {first} and {second} differ in actual occupied positions, not just slot order");
            }
            foreach (Vector2 drawScale in new[] { new Vector2(.5f), new Vector2(1.5f), new Vector2(.2f, 1f) })
            for (int pattern = 0; pattern < patterns.Length; pattern++)
            {
                string name = $"{shape.Name} pattern {pattern} scale {drawScale}";
                var scaled = new Layout(shape.Mask, pattern: pattern);
                scaled.Write(drawScale.X, drawScale.Y);
                Check(scaled.Count > 0 && scaled.Count <= AttachmentLimit(shape.Mask, drawScale.X, drawScale.Y),
                    name + " preserves the existing count formula under drawn scale changes");
                for (int i = 0; i < scaled.Count; i++)
                    Check(shape.Mask.Opaque(scaled.Point(i)), name + " keeps each attachment on visible artwork");
                CheckFitting(name, shape.Mask, scaled, drawScale.X, drawScale.Y);
            }
        }
        Console.WriteLine("PASS: all three saved patterns fit opaque bodies, keep original count limits, remain deterministic, and occupy distinct positions on broad bodies.");
    }

    private static void CheckPaddingAndAlpha()
    {
        Mask plain = Ellipse(72, 34);
        const int padding = 29;
        Mask padded = Ellipse(72, 34, padding);
        var original = new Layout(plain);
        var translated = new Layout(padded);
        original.Write(); translated.Write();
        Check(original.Count == translated.Count && original.OpaquePixels == translated.OpaquePixels,
            "transparent padding cannot inflate ice count");
        for (int i = 0; i < original.Count; i++)
            Check(Vector2.DistanceSquared(original.Point(i) + new Vector2(padding), translated.Point(i)) < 0.01f &&
                original.Scale(i) == translated.Scale(i) && original.Large(i) == translated.Large(i),
                "transparent padding preserves relative placement and fitting");

        var translucent = new Layout(new Mask(plain.Width, plain.Height, (x, y) =>
            plain.Alpha[x + y * plain.Width] >= AlphaThreshold ? (byte)255 : (byte)(AlphaThreshold - 1)));
        translucent.Write();
        Check(SameAttachments(original, translucent), "sub-threshold halo does not pull attachments outside the visible silhouette");
        var threshold = new Layout(new Mask(plain.Width, plain.Height, (x, y) =>
            plain.Alpha[x + y * plain.Width] >= AlphaThreshold ? AlphaThreshold : (byte)0));
        threshold.Write();
        Check(SameAttachments(original, threshold), "minimum opaque alpha is treated consistently with fully opaque pixels");
    }

    private static void CheckAreaAndDrawScale()
    {
        var tiny = new Layout(Ellipse(12, 10));
        var broad = new Layout(Ellipse(120, 84));
        tiny.Write(); broad.Write();
        Check(broad.Count > tiny.Count, "larger visible bodies receive more coverage");
        var reduced = new Layout(Ellipse(120, 84));
        var enlarged = new Layout(Ellipse(120, 84));
        reduced.Write(0.5f, 0.5f); enlarged.Write(1.5f, 1.5f);
        Check(reduced.Count < enlarged.Count, "actual drawn scale changes coverage density");
        var reflected = new Layout(Ellipse(120, 84));
        reflected.Write(-1.5f, -1.5f);
        Check(SameAttachments(enlarged, reflected), "mirrored draw dimensions preserve source-space placement and fitting");
        Mask largeMask = Ellipse(120, 84);
        var narrow = new Layout(largeMask);
        narrow.Write(0.2f, 1f);
        Check(narrow.Count <= broad.Count, "nonuniform draw compression cannot inflate the visible-area quota");
        for (int i = 0; i < narrow.Count; i++)
            Check(float.IsFinite(narrow.Scale(i)) && narrow.Scale(i) > 0f, "nonuniformly scaled geometry stays drawable");
        CheckFitting("drawn compression", largeMask, narrow, 0.2f, 1f);
        CheckFitting("drawn enlargement", largeMask, enlarged, 1.5f, 1.5f);
    }

    private static void CheckDeterminismAndAllocations()
    {
        Mask shape = Ellipse(120, 84);
        var first = new Layout(shape);
        var second = new Layout(shape);
        first.Write(); second.Write();
        Check(SameAttachments(first, second), "independent layout creation has deterministic placement and variants");
        byte[] stable = (byte[])first.Variants.Clone();
        var alteredFrame = new Layout(new Mask(shape.Width, shape.Height, (x, y) =>
            InEllipse(x, y, shape.Width / 2f + 0.5f, shape.Height / 2f, shape.Width / 2f, shape.Height / 2f) ? (byte)255 : (byte)0), first.Variants);
        alteredFrame.Write(1.01f, 0.99f);
        for (int i = 0; i < maximumAttachments; i++)
            if (stable[i] != 0 && first.Variants[i] != 0)
                Check(first.Variants[i] == stable[i], "minor animation and scale changes preserve selected texture variants");

        first.Write();
        for (int i = 0; i < 10000; i++) first.Write();
        long start = GC.GetAllocatedBytesForCurrentThread();
        int total = 0;
        for (int i = 0; i < 10000; i++) total += first.Write();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(allocated == 0 && total == first.Count * 10000, "warm attachment updates allocate no managed memory");
        Check(SameAttachments(first, second), "repeated updates keep placement, size, and texture choice stable");
        foreach (var dimensions in new[] { (20, 14), (40, 28), (120, 80), (240, 160), (400, 240) })
        {
            var fresh = new Layout(Ellipse(dimensions.Item1, dimensions.Item2));
            var repeated = new Layout(Ellipse(dimensions.Item1, dimensions.Item2));
            fresh.Write();
            for (int draw = 0; draw < 20; draw++) repeated.Write();
            Check(SameAttachments(fresh, repeated), "first and subsequent draws retain identical shard sizes across coverage levels");
        }
    }

    private static bool SameAttachments(Layout first, Layout second)
    {
        if (first.Count != second.Count) return false;
        for (int i = 0; i < first.Count; i++)
            if (first.Point(i) != second.Point(i) || first.Scale(i) != second.Scale(i) || first.Large(i) != second.Large(i)
                || first.Slot(i) != second.Slot(i)) return false;
        return true;
    }

    private static void CheckFitting(string name, Mask mask, Layout layout, float scaleX, float scaleY)
    {
        for (int i = 0; i < layout.Count; i++)
        {
            Vector2 point = layout.Point(i);
            float nearestTransparent = float.MaxValue;
            // Independent brute-force clearance, including outside the canvas.
            // This intentionally does not reuse the production distance transform.
            for (int y = -1; y <= mask.Height; y++)
            for (int x = -1; x <= mask.Width; x++)
            {
                if (x >= 0 && y >= 0 && x < mask.Width && y < mask.Height && mask.Alpha[x + y * mask.Width] >= AlphaThreshold)
                    continue;
                nearestTransparent = Math.Min(nearestTransparent, Vector2.DistanceSquared(point, new Vector2(x + 0.5f, y + 0.5f)));
            }
            float localClearance = MathF.Sqrt(nearestTransparent) - 0.5f;
            float fittedMaximum = localClearance * Math.Min(Math.Abs(scaleX), Math.Abs(scaleY)) / (layout.Large(i) ? 18f : 6f);
            Check(layout.Scale(i) <= fittedMaximum + 0.0001f, name + " fits shard size to local visible body thickness");
            for (int j = 0; j < i; j++)
            {
                Vector2 offset = (point - layout.Point(j)) * new Vector2(scaleX, scaleY);
                float radii = (layout.Large(i) ? 24f : 10f) * layout.Scale(i) + (layout.Large(j) ? 24f : 10f) * layout.Scale(j);
                Check(offset.Length() + 0.0001f >= 0.72f * radii, name + " separates the actual selected shard sizes");
            }
        }
    }

    private static void PrintCoverageMetrics(bool dumpLayout)
    {
        var dump = new List<object>();
        foreach (var size in new[] { (20, 14), (40, 28), (120, 80), (240, 160) })
        {
            var layout = new Layout(Ellipse(size.Item1, size.Item2));
            layout.Write();
            int largeCount = 0;
            float minimumScale = float.MaxValue, maximumScale = 0f, minimumSpacing = float.MaxValue;
            var attachments = new List<object>();
            for (int i = 0; i < layout.Count; i++)
            {
                if (layout.Large(i)) largeCount++;
                minimumScale = Math.Min(minimumScale, layout.Scale(i));
                maximumScale = Math.Max(maximumScale, layout.Scale(i));
                Vector2 point = layout.Point(i);
                for (int j = 0; j < i; j++) minimumSpacing = Math.Min(minimumSpacing, Vector2.Distance(point, layout.Point(j)));
                attachments.Add(new { x = point.X, y = point.Y, scale = layout.Scale(i), large = layout.Large(i), slot = layout.Slot(i) });
            }
            Console.WriteLine(FormattableString.Invariant(
                $"LAYOUT {size.Item1}x{size.Item2}: count={layout.Count}, large={largeCount}, scale={minimumScale:0.000}..{maximumScale:0.000}, minimum center spacing={minimumSpacing:0.00}px"));
            dump.Add(new { width = size.Item1, height = size.Item2, count = layout.Count, largeCount, attachments });
        }
        if (dumpLayout) Console.WriteLine("LAYOUT_JSON=" + JsonSerializer.Serialize(dump));
    }
}
