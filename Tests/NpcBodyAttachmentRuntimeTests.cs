using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;

internal static class NpcBodyAttachmentRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault() ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes") && !path.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(candidate => Path.GetFileNameWithoutExtension(candidate) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { RunTests(); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunTests() => NpcBodyAttachmentRuntimeTests.Run();
}

internal static class NpcBodyAttachmentRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private delegate object CreateDelegate(Vector2[] points, int width, int height);
    private delegate bool ResolveDelegate(object tracker, byte[] alpha, int width, int height, int slot, out Vector2 position);
    private static CreateDelegate create;
    private static ResolveDelegate resolve;
    private static int checks;

    internal static void Run()
    {
        BindProductionAPI();
        CheckChangingBodyMasses();
        CheckLocalSearchAndRestoration();
        CheckThresholdAndMalformedInputs();
        CheckCanvasScaling();
        CheckAllocations();
        Console.WriteLine($"Passed {checks} NPC body attachment checks.");
    }

    private static void BindProductionAPI()
    {
        Type trackerType = Assembly.Load("SariaMod").GetType("SariaMod.NpcBodyAttachmentTracker", true);
        var factory = new DynamicMethod("CreateBodyAttachmentTracker", typeof(object),
            new[] { typeof(Vector2[]), typeof(int), typeof(int) }, typeof(NpcBodyAttachmentRuntimeTests).Module, true);
        ILGenerator il = factory.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Newobj, typeof(ReadOnlySpan<Vector2>).GetConstructor(new[] { typeof(Vector2[]) }));
        il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Newobj, trackerType.GetConstructor(All, null,
            new[] { typeof(ReadOnlySpan<Vector2>), typeof(int), typeof(int) }, null));
        il.Emit(OpCodes.Ret);
        create = (CreateDelegate)factory.CreateDelegate(typeof(CreateDelegate));

        var resolver = new DynamicMethod("ResolveBodyAttachment", typeof(bool),
            new[] { typeof(object), typeof(byte[]), typeof(int), typeof(int), typeof(int), typeof(Vector2).MakeByRefType() },
            typeof(NpcBodyAttachmentRuntimeTests).Module, true);
        il = resolver.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Castclass, trackerType);
        il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Ldarg_3);
        il.Emit(OpCodes.Ldarg_S, (byte)4); il.Emit(OpCodes.Ldarg_S, (byte)5);
        il.Emit(OpCodes.Callvirt, trackerType.GetMethod("TryResolve", All));
        il.Emit(OpCodes.Ret);
        resolve = (ResolveDelegate)resolver.CreateDelegate(typeof(ResolveDelegate));
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: NPC body attachment: " + description);
        checks++;
    }

    private static byte[] Mask(int width, int height, Func<int, int, bool> opaque)
    {
        var alpha = new byte[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            if (opaque(x, y)) alpha[x + y * width] = 255;
        return alpha;
    }

    private static void CheckChangingBodyMasses()
    {
        const int width = 96, height = 48;
        Vector2 left = new Vector2(18.5f, 24.5f), right = new Vector2(76.5f, 24.5f);
        var points = new[] { left, right };
        object tracker = create(points, width, height);
        points[0] = right;
        byte[] leftBroad = Mask(width, height, (x, y) =>
            (Math.Abs(x - 18) <= 14 && Math.Abs(y - 24) <= 15) ||
            (Math.Abs(x - 76) <= 5 && Math.Abs(y - 24) <= 9));
        byte[] rightBroad = Mask(width, height, (x, y) =>
            (Math.Abs(x - 18) <= 5 && Math.Abs(y - 24) <= 9) ||
            (Math.Abs(x - 76) <= 14 && Math.Abs(y - 24) <= 15));

        Vector2 firstPoseRankZero = FirstLayoutPoint(leftBroad, width, height);
        Vector2 secondPoseRankZero = FirstLayoutPoint(rightBroad, width, height);
        Check(firstPoseRankZero.X < width / 2 && secondPoseRankZero.X > width / 2,
            "fixture reproduces per-frame layout rank zero switching to the opposite body mass");
        object rankedTracker = create(new[] { firstPoseRankZero }, width, height);
        Check(resolve(rankedTracker, rightBroad, width, height, 0, out Vector2 stableRankZero) && stableRankZero.X < width / 2,
            "tracking the original ranked anchor keeps it on the same body mass after the rank swap");

        for (int pose = 0; pose < 8; pose++)
        {
            byte[] alpha = pose % 2 == 0 ? leftBroad : rightBroad;
            Check(resolve(tracker, alpha, width, height, 0, out Vector2 first) && first == left,
                "slot 0 stays on the initial left body mass when broadness swaps, pose " + pose);
            Check(resolve(tracker, alpha, width, height, 1, out Vector2 second) && second == right,
                "slot 1 stays on the initial right body mass when broadness swaps, pose " + pose);
        }
        Console.WriteLine("Body mass swap: slot 0 remains (18.5, 24.5), slot 1 remains (76.5, 24.5) across 8 poses.");
    }

    private static Vector2 FirstLayoutPoint(byte[] alpha, int width, int height)
    {
        Type layoutType = Assembly.Load("SariaMod").GetType("SariaMod.NpcIceBodyLayout", true);
        object layout = layoutType.GetMethod("Create", All).Invoke(null, new object[] { alpha, width, height, (byte)48 });
        Array anchors = (Array)layoutType.GetField("anchors", All).GetValue(layout);
        object first = anchors.GetValue(0);
        return (Vector2)first.GetType().GetField("Position", All).GetValue(first);
    }

    private static void CheckLocalSearchAndRestoration()
    {
        const int width = 100, height = 100;
        Vector2 seed = new Vector2(20.5f, 50.5f);
        object tracker = create(new[] { seed }, width, height);
        byte[] alpha = new byte[width * height];
        alpha[22 + 50 * width] = 255;
        Check(resolve(tracker, alpha, width, height, 0, out Vector2 position) && position == new Vector2(22.5f, 50.5f),
            "nearby pose movement follows the closest visible pixel");
        alpha[18 + 50 * width] = 255;
        Check(resolve(tracker, alpha, width, height, 0, out position) && position == new Vector2(22.5f, 50.5f),
            "equal-distance choices retain the previous side");
        Array.Clear(alpha, 0, alpha.Length);
        alpha[26 + 50 * width] = 255;
        Check(resolve(tracker, alpha, width, height, 0, out position) && position == new Vector2(26.5f, 50.5f),
            "local motion can reach the six-pixel bound");
        Array.Clear(alpha, 0, alpha.Length);
        alpha[27 + 50 * width] = 255;
        alpha[80 + 50 * width] = 255;
        Check(!resolve(tracker, alpha, width, height, 0, out position),
            "motion does not drift beyond the original seed or jump to a distant limb");
        alpha[20 + 50 * width] = 255;
        Check(resolve(tracker, alpha, width, height, 0, out position) && position == seed,
            "restored body returns to the original seed");

        object small = create(new[] { new Vector2(5.5f, 5.5f) }, 10, 10);
        byte[] smallAlpha = new byte[100];
        smallAlpha[7 + 5 * 10] = 255;
        Check(resolve(small, smallAlpha, 10, 10, 0, out position), "small sprites retain a two-pixel search radius");
        smallAlpha[7 + 5 * 10] = 0;
        smallAlpha[7 + 7 * 10] = 255;
        Check(!resolve(small, smallAlpha, 10, 10, 0, out position), "local search uses a circular bound");
    }

    private static void CheckThresholdAndMalformedInputs()
    {
        object tracker = create(new[] { new Vector2(4.5f, 4.5f) }, 10, 10);
        byte[] alpha = new byte[100];
        alpha[44] = 47;
        Check(!resolve(tracker, alpha, 10, 10, 0, out _), "alpha 47 cannot carry an attachment");
        alpha[44] = 48;
        Check(resolve(tracker, alpha, 10, 10, 0, out _), "alpha 48 can carry an attachment");
        Check(!resolve(tracker, null, 10, 10, 0, out _), "null mask is rejected");
        Check(!resolve(tracker, alpha, 11, 10, 0, out _), "truncated mask is rejected");
        Check(!resolve(tracker, alpha, int.MaxValue, int.MaxValue, 0, out _), "overflowing mask dimensions are rejected");
        Check(!resolve(tracker, alpha, 0, 10, 0, out _), "zero width is rejected");
        Check(!resolve(tracker, alpha, 10, -1, 0, out _), "negative height is rejected");
        Check(!resolve(tracker, alpha, 10, 10, -1, out _), "negative slot is rejected");
        Check(!resolve(tracker, alpha, 10, 10, 1, out _), "missing slot is rejected");
        object invalidSize = create(new[] { Vector2.Zero }, 0, 10);
        Check(!resolve(invalidSize, alpha, 10, 10, 0, out _), "invalid initial dimensions cannot resolve");
        object invalidPoints = create(new[] { new Vector2(float.NaN, 4), new Vector2(4, float.PositiveInfinity),
            new Vector2(-0.5f, 4), new Vector2(10, 4) }, 10, 10);
        for (int slot = 0; slot < 4; slot++)
            Check(!resolve(invalidPoints, alpha, 10, 10, slot, out _), "invalid source point is rejected, slot " + slot);
    }

    private static void CheckCanvasScaling()
    {
        Vector2 seed = new Vector2(4.5f, 6.5f);
        object tracker = create(new[] { seed }, 20, 20);
        byte[] wide = new byte[40 * 60];
        wide[9 + 19 * 40] = 255;
        Check(resolve(tracker, wide, 40, 60, 0, out Vector2 position) && position == new Vector2(9f, 19.5f),
            "canvas resizing scales the immutable seed independently on each axis");
        byte[] original = new byte[400];
        original[4 + 6 * 20] = 255;
        Check(resolve(tracker, original, 20, 20, 0, out position) && position == seed,
            "returning to initial dimensions returns to the exact seed");
    }

    private static void CheckAllocations()
    {
        const int width = 64, height = 64;
        object tracker = create(new[] { new Vector2(16.5f, 32.5f), new Vector2(48.5f, 32.5f) }, width, height);
        byte[] alpha = new byte[width * height];
        alpha[17 + 32 * width] = 255;
        alpha[48 + 32 * width] = 255;
        for (int i = 0; i < 10000; i++) resolve(tracker, alpha, width, height, i % 2, out _);
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool allResolved = true;
        for (int i = 0; i < 10000; i++)
            allResolved &= resolve(tracker, alpha, width, height, i % 2, out _);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(allResolved, "both direct and nearby anchors resolve during the allocation probe");
        Check(allocated == 0, "warmed attachment resolution allocates zero bytes, observed " + allocated);
        Console.WriteLine("Warmed attachment resolution: " + allocated + " bytes across 10,000 direct/local resolutions.");
    }
}
