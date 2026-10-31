using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

internal static partial class NpcBodySpriteRuntimeTests
{
    private const int FrozenMaximumPieces = 256;
    private static readonly Type FrozenAttachmentType = Capture.Assembly.GetType("SariaMod.NpcIceBodyLayout", true)
        .GetNestedType("Attachment", All);
    private static readonly Type FrozenCoverageType = Capture.Assembly.GetType("SariaMod.NpcFrozenBodyLayout", true);
    private static readonly Type FrozenArtworkType = FrozenCoverageType.GetNestedType("Artwork", All);
    private static readonly MethodInfo CreateFrozenCoverage = FrozenCoverageType.GetMethods(All)
        .Single(method => method.Name == "Create" && method.GetParameters().Length == 9);
    private static readonly Type FrozenCoatingType = Capture.Assembly.GetType("SariaMod.NpcFrozenBodyCoating", true);
    private static readonly MethodInfo ComposeFrozenCoating = FrozenCoatingType.GetMethods(All)
        .Single(method => method.Name == "Compose" && method.GetParameters().Length == 12);
    private static readonly Color[] FrozenLargePixels = FrozenTestArtwork(true);
    private static readonly Color[] FrozenSmallPixels = FrozenTestArtwork(false);
    private static readonly object FrozenLargeArtwork = MakeFrozenArtwork(FrozenLargePixels, 48, 36);
    private static readonly object FrozenSmallArtwork = MakeFrozenArtwork(FrozenSmallPixels, 16, 20);

    private sealed class FrozenCanvasView
    {
        internal readonly Color[] Pixels;
        internal readonly int Width, Height;
        internal readonly Vector2 Origin, BodySize;

        internal FrozenCanvasView(object value)
        {
            if (value == null) throw new InvalidOperationException("Frozen Compose unexpectedly returned no canvas.");
            Type type = value.GetType();
            Pixels = (Color[])type.GetField("Pixels", All).GetValue(value);
            Width = (int)type.GetField("Width", All).GetValue(value);
            Height = (int)type.GetField("Height", All).GetValue(value);
            Origin = (Vector2)type.GetField("Origin", All).GetValue(value);
            BodySize = (Vector2)type.GetField("OriginalBodySize", All).GetValue(value);
        }
    }

    private readonly struct FrozenPiece
    {
        internal readonly Vector2 Position;
        internal readonly float Scale;
        internal readonly bool Large;
        internal readonly int Slot;
        internal readonly bool Coherent;
        internal readonly float FrozenRotation;
        internal readonly SpriteEffects FrozenEffects;

        internal FrozenPiece(Vector2 position, float scale, bool large, int slot, bool coherent = false,
            float frozenRotation = 0f, SpriteEffects frozenEffects = SpriteEffects.None)
        {
            Position = position; Scale = scale; Large = large; Slot = slot;
            Coherent = coherent; FrozenRotation = frozenRotation;
            FrozenEffects = frozenEffects;
        }

        internal bool Same(FrozenPiece other) => Position == other.Position && Scale == other.Scale
            && Large == other.Large && Slot == other.Slot && Coherent == other.Coherent
            && FrozenRotation == other.FrozenRotation && FrozenEffects == other.FrozenEffects;
    }

    private sealed class FrozenMask
    {
        internal readonly string Name;
        internal readonly int Width, Height;
        internal readonly byte[] Alpha;
        internal readonly Vector2 Scale;
        internal readonly List<Vector2> Opaque = new();

        internal FrozenMask(string name, int width, int height, float scaleX, float scaleY, Func<int, int, bool> shape)
        {
            Name = name; Width = width; Height = height; Scale = new Vector2(scaleX, scaleY);
            Alpha = new byte[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (!shape(x, y)) continue;
                Alpha[x + y * width] = 255;
                Opaque.Add(new Vector2(x + .5f, y + .5f));
            }
        }
    }

    private static object MakeFrozenArtwork(Color[] pixels, int width, int height)
        => Activator.CreateInstance(FrozenArtworkType, All, null, new object[] { pixels, width, height }, null);

    private static Color[] FrozenTestArtwork(bool large)
    {
        int width = large ? 48 : 16, height = large ? 36 : 20;
        var pixels = new Color[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            // Representative asymmetric broad/tapered and triangular artwork.
            bool opaque = large ? y < 20 || y < 28 && x >= 8 && x < 40 || y >= 28 && x >= 12 && x < 20
                : y >= 2 && Math.Abs(x - 7.5f) <= (y - 1) * .38f;
            if (opaque) pixels[x + y * width] = new Color(64, 104, 128, 160);
        }
        return pixels;
    }

    private static void FrozenBodyCoverageChecks()
    {
        Check((int)FrozenCoverageType.GetField("MaximumPieces", All).GetRawConstantValue() == FrozenMaximumPieces,
            "intact frozen placement has the approved256-piece bound for large bodies");
        var shapes = new[]
        {
            new FrozenMask("broad", 96, 60, 1, 1, (x,y) => FrozenEllipse(x,y,48,30,45,27)),
            new FrozenMask("tall thin", 9, 160, 1, 1, (x,y) => x >= 3 && x <= 5),
            new FrozenMask("concave", 80, 100, 1, 1, (x,y) => x >= 4 && x < 76 && y >= 4 && y < 96 && (x < 20 || y < 20 || y >= 80)),
            new FrozenMask("ring", 96, 96, 1, 1, (x,y) => FrozenEllipse(x,y,48,48,44,44) && !FrozenEllipse(x,y,48,48,33,33)),
            new FrozenMask("disconnected", 140, 64, 1, 1, (x,y) => FrozenEllipse(x,y,23,32,18,27) || FrozenEllipse(x,y,116,32,19,20)),
            new FrozenMask("large", 320, 240, 1, 1, (x,y) => FrozenEllipse(x,y,160,120,156,116)),
            new FrozenMask("nonuniform", 90, 120, 1.8f, .35f, (x,y) => FrozenEllipse(x,y,45,60,40,54))
        };
        foreach (FrozenMask mask in shapes)
        {
            FrozenPiece[] seeds = {
                new FrozenPiece(mask.Opaque[mask.Opaque.Count / 5], .55f, true, 2),
                new FrozenPiece(mask.Opaque[mask.Opaque.Count / 2], .45f, false, 11, true, -.31f),
                new FrozenPiece(mask.Opaque[mask.Opaque.Count * 4 / 5], .60f, true, 27)
            };
            Array input = FrozenAttachments(seeds);
            var watch = Stopwatch.StartNew();
            Array output = BuildFrozen(mask.Alpha, mask.Width, mask.Height, mask.Scale.X, mask.Scale.Y, input);
            watch.Stop();
            FrozenPiece[] pieces = ReadFrozenAttachments(output);
            Check(!ReferenceEquals(input, output), mask.Name + " keeps a separate frozen array");
            CheckFrozenSeedPreservation(mask.Name, seeds, ReadFrozenAttachments(input), pieces);
            CheckFrozenFittingBounds(mask, seeds, pieces);
            CheckFrozenPreparationBounds(mask.Name, pieces.Count(p => p.Slot >= 32));
            Console.WriteLine("Frozen intact fitting " + mask.Name + ": seeds=" + seeds.Length + ", pieces=" + pieces.Length
                + ", large=" + pieces.Count(p => p.Large) + ", small=" + pieces.Count(p => !p.Large)
                + ", preparationMs=" + watch.Elapsed.TotalMilliseconds + ".");
        }
        FrozenDeterminismAndSeedBudget();
        FrozenCoverageInputGuards();
        FrozenWholeSpriteChecks();
        FrozenLayerOrderChecks();
        FrozenTemplateRasterChecks();
        Console.WriteLine("PASS: intact artwork fitting preserves all chilled seeds, fixed same-kind sizes, full sprites and ordered underlays.");
    }

    private static bool FrozenEllipse(int x, int y, float cx, float cy, float rx, float ry)
    {
        float dx = (x + .5f - cx) / rx, dy = (y + .5f - cy) / ry;
        return dx * dx + dy * dy <= 1;
    }

    private static Array FrozenAttachments(FrozenPiece[] pieces)
    {
        Array result = Array.CreateInstance(FrozenAttachmentType, pieces.Length);
        for (int i = 0; i < pieces.Length; i++)
            result.SetValue(Activator.CreateInstance(FrozenAttachmentType, All, null, new object[] {
                pieces[i].Position, pieces[i].Scale, pieces[i].Large, pieces[i].Slot, pieces[i].Coherent,
                pieces[i].FrozenRotation, pieces[i].FrozenEffects }, null), i);
        return result;
    }

    private static FrozenPiece[] ReadFrozenAttachments(Array values)
    {
        var result = new FrozenPiece[values.Length];
        for (int i = 0; i < result.Length; i++)
        {
            object value = values.GetValue(i);
            result[i] = new FrozenPiece((Vector2)FrozenAttachmentType.GetField("Position", All).GetValue(value),
                (float)FrozenAttachmentType.GetField("Scale", All).GetValue(value),
                (bool)FrozenAttachmentType.GetField("Large", All).GetValue(value),
                (int)FrozenAttachmentType.GetField("Slot", All).GetValue(value),
                (bool)FrozenAttachmentType.GetField("Coherent", All).GetValue(value),
                (float)FrozenAttachmentType.GetField("FrozenRotation", All).GetValue(value),
                (SpriteEffects)FrozenAttachmentType.GetField("FrozenEffects", All).GetValue(value));
        }
        return result;
    }

    private static Array BuildFrozen(byte[] alpha, int width, int height, float scaleX, float scaleY, Array seeds)
        => (Array)CreateFrozenCoverage.Invoke(null, new object[] { alpha, width, height, scaleX, scaleY, seeds,
            FrozenLargeArtwork, FrozenSmallArtwork, 13 });

    private static float FrozenReferenceScale(FrozenMask mask, FrozenPiece[] seeds, bool large)
    {
        float existing = seeds.Where(p => p.Large == large).Select(p => p.Scale).DefaultIfEmpty(0).Max();
        if (existing > 0) return existing;
        float extentX = (mask.Opaque.Max(p => p.X) - mask.Opaque.Min(p => p.X) + 1) * Math.Abs(mask.Scale.X);
        float extentY = (mask.Opaque.Max(p => p.Y) - mask.Opaque.Min(p => p.Y) + 1) * Math.Abs(mask.Scale.Y);
        return Math.Clamp(.42f + Math.Max(extentX, extentY) / 220, .48f, .95f);
    }

    private static void CheckFrozenPreparationBounds(string name, int added)
    {
        object diagnostics = FrozenCoverageType.GetProperty("LastDiagnostics", All).GetValue(null);
        Type type = diagnostics.GetType();
        int Read(string field) => (int)type.GetField(field, All).GetValue(diagnostics);
        Check(Read("CandidateCount") <= 192, name + " inspects at most192 candidate centers");
        Check(Read("GridWidth") <= 256 && Read("GridHeight") <= 256, name + " bounds its padded search grid");
        Check(Read("FootprintBytes") <= 131072 * 12, name + " bounds cached candidate footprint storage");
        Check(Read("SmallAdded") + Read("LargeAdded") == added, name + " diagnostics account for every added chunk");
        Check(Read("CoveredSamples") <= Read("BodySamples"), name + " separates body coverage from natural exterior overhang");
        Check(Read("OutsideSamples") <= Read("ExteriorBudget"), name + " underlays retain the shared exterior-union bound");
        Check(Read("TemplateRasters") <= 288 && Read("TranslatedFootprints") <= Read("CandidateCount") * 72,
            name + " bounds angle templates and translated candidate footprints");
        float sampleStep = (float)type.GetField("SampleStep", All).GetValue(diagnostics);
        Check(sampleStep >= 1f && sampleStep == MathF.Ceiling(sampleStep),
            name + " uses an integral production search grid without resizing artwork");
        Check(Read("TemplateRasters") > 0 && Read("TranslatedFootprints") > 0,
            name + " reuses rotated footprints on the production search grid");
        Check(Read("DepthMismatches") == 0, name + " cached coverage, two-layer and three-layer masks exactly match depth counts");
        Check(Read("RefinedPieces") <= 8, name + " bounds local refinements");
        Console.WriteLine("Frozen search " + name + ": step=" + sampleStep
            + ", templates=" + Read("TemplateRasters") + ", translations=" + Read("TranslatedFootprints") + ".");
    }

    private static void CheckFrozenSeedPreservation(string name, FrozenPiece[] seeds, FrozenPiece[] input, FrozenPiece[] output)
    {
        Check(seeds.Length == input.Length, name + " retains the complete chilled input");
        for (int i = 0; i < seeds.Length; i++)
        {
            Check(seeds[i].Same(input[i]), name + " never mutates chilled input " + i);
            foreach (FrozenPiece retained in output.Where(piece => piece.Slot == seeds[i].Slot))
                Check(seeds[i].Same(retained), name + " preserves exact retained Small/Large size, position, slot and transform " + i);
        }
    }

    private static void CheckFrozenFittingBounds(FrozenMask mask, FrozenPiece[] seeds, FrozenPiece[] pieces)
    {
        Check(pieces.Length <= FrozenMaximumPieces, mask.Name + " respects the fixed preparation count bound");
        var slots = new HashSet<int>();
        foreach (FrozenPiece piece in pieces)
        {
            Check(float.IsFinite(piece.Position.X) && float.IsFinite(piece.Position.Y) && float.IsFinite(piece.Scale)
                && piece.Scale > 0 && float.IsFinite(piece.FrozenRotation), mask.Name + " retains finite rigid sprite transforms");
            Check(piece.Slot >= 0 && piece.Slot < FrozenMaximumPieces + 32 && slots.Add(piece.Slot), mask.Name + " has bounded unique slot identities");
            Check(piece.Position.X >= 0 && piece.Position.X <= mask.Width && piece.Position.Y >= 0 && piece.Position.Y <= mask.Height,
                mask.Name + " keeps attachment centers in the captured source canvas");
        }
        foreach (FrozenPiece piece in pieces.Where(piece => piece.Slot >= 32))
        {
            Check(seeds.Any(seed => seed.Large == piece.Large && seed.Scale == piece.Scale),
                mask.Name + " added chunks use an exact existing same-kind chilled size");
            Check(piece.Coherent, mask.Name + " added chunks use their selected explicit rigid transform");
            float angleSteps = piece.FrozenRotation / MathHelper.PiOver2 * 3f;
            Check(Math.Abs(angleSteps - MathF.Round(angleSteps)) < .0001f, mask.Name + " uses only the bounded twelve-orientation search");
        }
    }

    private static void FrozenDeterminismAndSeedBudget()
    {
        var mask = new FrozenMask("32-seed preservation", 200, 150, 1.3f, .8f, (_,_) => true);
        var seeds = new FrozenPiece[32];
        for (int i = 0; i < seeds.Length; i++)
            seeds[i] = new FrozenPiece(new Vector2(12.5f + i % 8 * 24, 18.5f + i / 8 * 36), .2f, i % 2 == 0, i);
        Array input = FrozenAttachments(seeds);
        FrozenPiece[] pieces = ReadFrozenAttachments(BuildFrozen(mask.Alpha, mask.Width, mask.Height, mask.Scale.X, mask.Scale.Y, input));
        CheckFrozenSeedPreservation(mask.Name, seeds, ReadFrozenAttachments(input), pieces);
        CheckFrozenFittingBounds(mask, seeds, pieces);
        FrozenPiece[] repeat = ReadFrozenAttachments(BuildFrozen(mask.Alpha, mask.Width, mask.Height, mask.Scale.X, mask.Scale.Y, input));
        FrozenPiece[] mirror = ReadFrozenAttachments(BuildFrozen(mask.Alpha, mask.Width, mask.Height, -mask.Scale.X, -mask.Scale.Y, input));
        Check(pieces.Length == repeat.Length && pieces.Where((p,i) => !p.Same(repeat[i])).Count() == 0, "frozen fitting is deterministic for identical captured input");
        Check(pieces.Length == mirror.Length && pieces.Where((p,i) => !p.Same(mirror[i])).Count() == 0, "mirrored body drawing retains identical frozen source data");
        Console.WriteLine("Frozen32-seed case: pieces=" + pieces.Length + ", original tiny sizes retained without promotion.");
    }

    private static void FrozenCoverageInputGuards()
    {
        Check(BuildFrozen(new byte[100],10,10,1,1,null).Length == 0, "empty silhouette does not fabricate frozen pieces");
        Check(BuildFrozen(null,10,10,1,1,null).Length == 0, "null frozen mask is rejected");
        Check(BuildFrozen(new byte[3],2,2,1,1,null).Length == 0, "truncated frozen mask is rejected");
        Check(BuildFrozen(new byte[1],int.MaxValue,int.MaxValue,1,1,null).Length == 0, "overflowing frozen dimensions are rejected");
        Check(BuildFrozen(new byte[100],0,10,1,1,null).Length == 0, "zero frozen width is rejected");
        foreach (Vector2 scale in new[] { new Vector2(0,1), new Vector2(1,float.NaN), new Vector2(float.PositiveInfinity,1) })
            Check(BuildFrozen(new byte[100],10,10,scale.X,scale.Y,null).Length == 0, "malformed frozen scale is rejected");
        byte[] alpha = new byte[100]; alpha[44] = 47;
        Check(BuildFrozen(alpha,10,10,1,1,null).Length == 0, "alpha47 remains below body support threshold");
        alpha[44] = 48;
        // A single pixel may legitimately reject ordinary whole artwork for insufficient support.
        Check(BuildFrozen(alpha,10,10,1,1,null).Length <= FrozenMaximumPieces, "minimum-alpha body input stays bounded without resizing to fill");
        Array seed = FrozenAttachments(new[] { new FrozenPiece(new Vector2(4.5f), .25f, false, 0) });
        Array fallback = (Array)CreateFrozenCoverage.Invoke(null, new object[] { alpha,10,10,1f,1f,seed,null,null,13 });
        Check(ReadFrozenAttachments(fallback)[0].Same(ReadFrozenAttachments(seed)[0]), "unavailable artwork retains the original chilled seed as fallback");
    }

    private static object ComposeFrozen(Array pieces, int width, int height, Vector2 scale,
        Color[] large, int largeWidth, int largeHeight, Color[] small, int smallWidth, int smallHeight, byte[] bodyAlpha = null)
        => ComposeFrozenCoating.Invoke(null, new object[] { pieces,width,height,scale,13,large,largeWidth,largeHeight,
            small,smallWidth,smallHeight,bodyAlpha });

    private static void FrozenWholeSpriteChecks()
    {
        const int bodyWidth = 30, bodyHeight = 36;
        var body = new byte[bodyWidth * bodyHeight];
        for (int y = 8; y < 28; y++)
        for (int x = 11; x < 19; x++) body[x + y * bodyWidth] = x < 15 ? (byte)128 : (byte)255;
        byte[] originalBody = (byte[])body.Clone();
        foreach (bool large in new[] { true, false })
        foreach (float angle in new[] { 0f, MathHelper.PiOver4, -MathHelper.PiOver2 })
        foreach (SpriteEffects effects in new[] { SpriteEffects.None, SpriteEffects.FlipHorizontally,
            SpriteEffects.FlipVertically, SpriteEffects.FlipHorizontally | SpriteEffects.FlipVertically })
        {
            var piece = new FrozenPiece(new Vector2(14.5f,18.5f), .65f, large, 32, true, angle, effects);
            Array input = FrozenAttachments(new[] { piece });
            Vector2 bodyScale = new Vector2(1.3f,.8f);
            var plain = new FrozenCanvasView(ComposeFrozen(input,bodyWidth,bodyHeight,bodyScale,FrozenLargePixels,48,36,FrozenSmallPixels,16,20));
            var masked = new FrozenCanvasView(ComposeFrozen(input,bodyWidth,bodyHeight,bodyScale,FrozenLargePixels,48,36,FrozenSmallPixels,16,20,body));
            Check(plain.Width == masked.Width && plain.Height == masked.Height && plain.Origin == masked.Origin
                && plain.Pixels.SequenceEqual(masked.Pixels), "bodyAlpha never cuts, fades or reshapes an intact ice sprite");
            Color[] source = large ? FrozenLargePixels : FrozenSmallPixels;
            int artWidth = large ? 48 : 16, artHeight = large ? 36 : 20;
            Vector2 padding = plain.Origin - plain.BodySize / 2;
            Vector2 center = piece.Position * bodyScale + padding;
            float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
            int alphaMismatches = 0, overhang = 0, visible = 0;
            for (int y = 0; y < plain.Height; y++)
            for (int x = 0; x < plain.Width; x++)
            {
                float dx = x + .5f - center.X, dy = y + .5f - center.Y;
                float sourceX = (cos * dx + sin * dy) / piece.Scale + artWidth / 2f;
                float sourceY = (-sin * dx + cos * dy) / piece.Scale + artHeight / 2f;
                int u = (int)MathF.Floor((effects & SpriteEffects.FlipHorizontally) != 0 ? artWidth - sourceX : sourceX);
                int v = (int)MathF.Floor((effects & SpriteEffects.FlipVertically) != 0 ? artHeight - sourceY : sourceY);
                byte expected = u >= 0 && u < artWidth && v >= 0 && v < artHeight ? source[u + v * artWidth].A : (byte)0;
                Color actual = plain.Pixels[x + y * plain.Width];
                if (actual.A != expected) alphaMismatches++;
                Check(actual.R <= actual.A && actual.G <= actual.A && actual.B <= actual.A, "intact coating remains premultiplied");
                if (actual.A == 0) continue;
                visible++;
                int bx = (int)MathF.Floor((x + .5f - padding.X) / bodyScale.X), by = (int)MathF.Floor((y + .5f - padding.Y) / bodyScale.Y);
                if (bx < 0 || bx >= bodyWidth || by < 0 || by >= bodyHeight || body[bx + by * bodyWidth] == 0) overhang++;
            }
            Check(visible > 0 && alphaMismatches == 0, "isolated frozen chunk retains the complete independently transformed source alpha");
            if (large) Check(overhang > 0, "whole large chunk preserves natural overhang beyond the narrow body");
            Check(body.SequenceEqual(originalBody), "whole-sprite composition does not mutate the body mask");
            Console.WriteLine("Whole frozen sprite: kind=" + (large ? "Large" : "Small") + ", angle=" + angle
                + ", visible=" + visible + ", overhang=" + overhang + ", alphaMismatches=" + alphaMismatches + ".");
        }
    }

    private static void FrozenLayerOrderChecks()
    {
        Color[] large = Enumerable.Repeat(new Color(128,0,0,128),48 * 36).ToArray();
        Color[] small = Enumerable.Repeat(new Color(0,0,128,128),16 * 20).ToArray();
        var center = new Vector2(40,24);
        var underlay = new FrozenPiece(center,.5f,true,35,true);
        var edge = new FrozenPiece(center,.5f,false,33,true);
        var first = new FrozenCanvasView(ComposeFrozen(FrozenAttachments(new[] { edge,underlay }),80,48,Vector2.One,large,48,36,small,16,20));
        var reverse = new FrozenCanvasView(ComposeFrozen(FrozenAttachments(new[] { underlay,edge }),80,48,Vector2.One,large,48,36,small,16,20));
        Check(first.Pixels.SequenceEqual(reverse.Pixels), "added Large and Small layers do not depend on input or old slot-bucket order");
        int index = (int)first.Origin.X + (int)first.Origin.Y * first.Width;
        Check(first.Pixels[index].R > first.Pixels[index].B, "Small gap artwork tucks underneath the Large covering");
        var original = new FrozenPiece(center,.5f,true,2,true);
        var anchored = new FrozenCanvasView(ComposeFrozen(FrozenAttachments(new[] { original,edge,underlay }),80,48,Vector2.One,large,48,36,small,16,20));
        var anchorLast = new FrozenCanvasView(ComposeFrozen(FrozenAttachments(new[] { underlay,edge,original }),80,48,Vector2.One,large,48,36,small,16,20));
        Check(anchored.Pixels.SequenceEqual(anchorLast.Pixels), "original confirmed seeds remain the last layer regardless of array order");
        Check(anchored.Pixels[index].R > anchored.Pixels[index].B, "the original seed stays visible above both added layers");
    }

    private static void FrozenTemplateRasterChecks()
    {
        Type gridType = FrozenCoverageType.GetNestedType("Grid", All);
        MethodInfo createTemplate = FrozenCoverageType.GetMethod("CreateOrientedTemplate", All);
        MethodInfo rasterCandidate = FrozenCoverageType.GetMethod("RasterOrientedCandidate", All);
        MethodInfo raster = FrozenCoverageType.GetMethod("Raster", All);
        MethodInfo createSet = FrozenCoverageType.GetMethod("CreateTemplateSet", All);
        MethodInfo center = gridType.GetMethod("Center", All);
        const int width = 93, height = 101;
        int reference = width / 2 + height / 2 * width;
        int[] targets = { reference, reference + 1, reference - 1, reference + 63, reference - 64,
            32 + 30 * width, 78 + 67 * width, 0, width - 1, (height - 1) * width, width * height - 1 };
        int compared = 0, translated = 0, boundaryFallback = 0, nonintegralFallback = 0;
        foreach (float step in new[] { 1f, 2f, 1.25f })
        foreach (object artwork in new[] { FrozenLargeArtwork, FrozenSmallArtwork })
        foreach (float scale in new[] { .2f, .48f, .65f, .95f })
        foreach (int angle in Enumerable.Range(0,12))
        foreach (SpriteEffects effects in new[] { SpriteEffects.None, SpriteEffects.FlipHorizontally,
            SpriteEffects.FlipVertically, SpriteEffects.FlipHorizontally | SpriteEffects.FlipVertically })
        {
            object grid = Activator.CreateInstance(gridType, All, null,
                new object[] { width,height,step,new Vector2(-31,-27) }, null);
            var scratch = (ulong[])gridType.GetField("Scratch", All).GetValue(grid);
            float rotation = angle * MathHelper.TwoPi / 12f;
            object template = createTemplate.Invoke(null, new object[] { grid,artwork,scale,rotation,reference,effects });
            Array templateSet = (Array)createSet.Invoke(null, new object[] { grid,artwork,scale,reference });
            object groupedTemplate = templateSet.GetValue((int)effects * 12 + angle);
            Check((template == null) == (groupedTemplate == null), "shared flip traversal preserves template eligibility");
            if (template != null)
            {
                Type templateType = template.GetType();
                foreach (string field in new[] { "MinX", "MinY", "MaxX", "MaxY", "ReferenceIndex", "Effects" })
                    Check(Equals(templateType.GetField(field, All).GetValue(template), templateType.GetField(field, All).GetValue(groupedTemplate)),
                        "shared flip traversal preserves exact template bounds and identity");
                Check(((int[])templateType.GetField("Indices", All).GetValue(template)).SequenceEqual(
                    (int[])templateType.GetField("Indices", All).GetValue(groupedTemplate)), "shared flip traversal preserves sparse word indices");
                Check(((ulong[])templateType.GetField("Words", All).GetValue(template)).SequenceEqual(
                    (ulong[])templateType.GetField("Words", All).GetValue(groupedTemplate)), "shared flip traversal preserves every footprint bit");
            }
            foreach (int target in targets)
            {
                object[] candidateArgs = { grid,artwork,scale,rotation,template,target,effects,0,0 };
                bool usedTemplate = (bool)rasterCandidate.Invoke(null, candidateArgs);
                ulong[] optimized = (ulong[])scratch.Clone();
                var point = (Vector2)center.Invoke(grid,new object[] { target });
                object[] nativeArgs = { grid,artwork,point,scale,rotation,effects,0,0 };
                raster.Invoke(null, nativeArgs);
                Check(optimized.SequenceEqual(scratch), "translated frozen footprint exactly matches inverse raster: step="
                    + step + ", scale=" + scale + ", angle=" + angle + ", target=" + target);
                compared++;
                if (step == 1.25f)
                {
                    Check(!usedTemplate, "nonintegral sampling retains the original inverse raster");
                    nonintegralFallback++;
                }
                else if (usedTemplate) translated++;
                else if (target == 0 || target == width - 1 || target == (height - 1) * width || target == width * height - 1)
                    boundaryFallback++;
                if (step != 1.25f && target == reference)
                    Check(usedTemplate, "integral interior candidate uses the exact cached angle template");
            }
        }
        Check(translated > 0 && boundaryFallback > 0 && nonintegralFallback > 0,
            "template proof exercises translated candidates, boundary guards and nonintegral fallback");
        Console.WriteLine("Frozen footprint equivalence: compared=" + compared + ", translated=" + translated
            + ", boundaryFallback=" + boundaryFallback + ", nonintegralFallback=" + nonintegralFallback + ".");
    }
}
