using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

internal static class LocatorTrailPerformanceTests
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private delegate int DepthMesh(Projectile p, Vector3[] positions, int count, bool front, out int indices);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: trail parity: " + message);
    }
    internal static void Run()
    {
        var trail = typeof(LocatorTrailRenderer);
        var build = (Func<Projectile, int>)trail.GetMethod("BuildTrail", All).CreateDelegate(typeof(Func<Projectile, int>));
        var depth = (DepthMesh)trail.GetMethod("BuildDepthTrail", All).CreateDelegate(typeof(DepthMesh));
        var vertices = (VertexPositionColor[])trail.GetField("vertices", All).GetValue(null);
        var indices = (short[])trail.GetField("indices", All).GetValue(null);
        var p = new Projectile { width = 20, height = 20, scale = .5f, Center = new Vector2(700, 250), oldPos = new Vector2[100] };
        var points = new Vector3[31];
        for (int i = 0; i < 100; i++) p.oldPos[i] = p.position - new Vector2((i + 1) * 13f, MathF.Sin(i * .14f) * 32f);
        for (int i = 0; i < points.Length; i++) points[i] = new Vector3(700 - i * 5, 250 + MathF.Sin(i * .15f) * 18, MathF.Sin(i * .2f));
        void Equal(int count, int used)
        {
            for (int i = 0; i < count * 9; i++)
            {
                Vector3 actual = vertices[i].Position, expected = LocatorTrailReference.vertices[i].Position;
                Check(BitConverter.SingleToInt32Bits(actual.X) == BitConverter.SingleToInt32Bits(expected.X)
                    && BitConverter.SingleToInt32Bits(actual.Y) == BitConverter.SingleToInt32Bits(expected.Y)
                    && BitConverter.SingleToInt32Bits(actual.Z) == BitConverter.SingleToInt32Bits(expected.Z)
                    && vertices[i].Color == LocatorTrailReference.vertices[i].Color,
                    "every vertex float bit and color matches the original at " + i);
            }
            for (int i = 0; i < used; i++) Check(indices[i] == LocatorTrailReference.indices[i], "triangle topology is unchanged");
        }
        foreach (int type in new[] { 0, 25, ProjectileID.Count + 200 })
        foreach (int alpha in new[] { 0, 1, 63, 127, 254, 255 })
        {
            p.type = type; p.alpha = alpha;
            int n = build(p), expected = LocatorTrailReference.BuildTrail(p);
            Check(n == expected, "all original samples remain"); Equal(n, (n - 1) * 48);
            foreach (bool front in new[] { false, true })
            {
                n = depth(p, points, points.Length, front, out int used);
                expected = LocatorTrailReference.BuildDepthTrail(p, points, points.Length, front, out int oldUsed);
                Check(n == expected && used == oldUsed, "depth sample and segment counts are unchanged"); Equal(n, used);
            }
        }
        p.type = ProjectileID.Count + 200; p.alpha = 0;
        var getAlpha = typeof(ProjectileLoader).GetMethod("GetAlpha", All);
        Func<Projectile, Color, Color?> tintHook = (_, c) => new Color(c.B, c.R, c.G, c.A);
        HookEndpointManager.Add(getAlpha, tintHook);
        try
        {
            int n = build(p); LocatorTrailReference.BuildTrail(p); Equal(n, (n - 1) * 48);
        }
        finally { HookEndpointManager.Remove(getAlpha, tintHook); }

        int alphaCalls = 0;
        ulong alphaSequence = 0;
        Func<Projectile, Color, Color?> changingAlpha = (projectile, color) =>
        {
            alphaCalls++;
            alphaSequence = unchecked((alphaSequence ^ color.PackedValue) * 1099511628211UL);
            projectile.scale = alphaCalls % 3 == 0 ? -.71f : .43f;
            projectile.gfxOffY = alphaCalls % 11 - 5.25f;
            Main.screenPosition = new Vector2(alphaCalls % 17 * .73f, -alphaCalls % 13 * 1.19f);
            return new Color(color.B, color.R, color.G, (byte)(alphaCalls % 256));
        };
        Vector2 savedScreen = Main.screenPosition;
        void ResetCallbackState()
        {
            p.scale = .5f; p.gfxOffY = 0f; Main.screenPosition = savedScreen;
            alphaCalls = 0; alphaSequence = 14695981039346656037UL;
        }
        HookEndpointManager.Add(getAlpha, changingAlpha);
        try
        {
            ResetCallbackState();
            int n = build(p), calls = alphaCalls;
            ulong sequence = alphaSequence;
            ResetCallbackState();
            int expected = LocatorTrailReference.BuildTrail(p);
            Check(n == expected && calls == alphaCalls && sequence == alphaSequence,
                "live alpha callbacks retain their inputs, count and ordering");
            Equal(n, (n - 1) * 48);
            foreach (bool front in new[] { false, true })
            {
                ResetCallbackState();
                n = depth(p, points, points.Length, front, out int used);
                calls = alphaCalls; sequence = alphaSequence;
                ResetCallbackState();
                expected = LocatorTrailReference.BuildDepthTrail(p, points, points.Length, front, out int oldUsed);
                Check(n == expected && used == oldUsed && calls == alphaCalls && sequence == alphaSequence,
                    "depth alpha callbacks retain their inputs, count and ordering");
                Equal(n, used);
            }
        }
        finally
        {
            HookEndpointManager.Remove(getAlpha, changingAlpha);
            ResetCallbackState();
        }

        Type cacheType = trail.GetNestedType("DepthTrailCache", All);
        object cache = Activator.CreateInstance(cacheType, true);
        var prepare = (Action<Projectile, Vector3[], int, int>)cacheType.GetMethod("Prepare", All)
            .CreateDelegate(typeof(Action<Projectile, Vector3[], int, int>), cache);
        void CheckCached(int revision)
        {
            prepare(p, points, points.Length, revision);
            int count = (int)cacheType.GetField("SampleCount", All).GetValue(cache);
            var cachedVertices = (VertexPositionColor[])cacheType.GetField("Vertices", All).GetValue(cache);
            foreach (bool front in new[] { false, true })
            {
                int n = LocatorTrailReference.BuildDepthTrail(p, points, points.Length, front, out int used);
                int cachedUsed = (int)cacheType.GetField(front ? "FrontCount" : "BackCount", All).GetValue(cache);
                var cachedIndices = (short[])cacheType.GetField(front ? "FrontIndices" : "BackIndices", All).GetValue(cache);
                Check(count == n && cachedUsed == used, "cached depth passes keep every original segment");
                for (int i = 0; i < count * 9; i++)
                    Check(cachedVertices[i].Position == LocatorTrailReference.vertices[i].Position
                        && cachedVertices[i].Color == LocatorTrailReference.vertices[i].Color, "cached vertices match");
                for (int i = 0; i < used; i++) Check(cachedIndices[i] == LocatorTrailReference.indices[i], "cached depth split matches");
            }
        }
        CheckCached(0); CheckCached(0);
        p.Center += new Vector2(2, 1); CheckCached(0);
        p.alpha = 92; CheckCached(0);
        p.scale = .7f; CheckCached(0);
        Vector2 screen = Main.screenPosition; Main.screenPosition += new Vector2(3, 4); CheckCached(0); Main.screenPosition = screen;
        points[2].Z = -points[2].Z; CheckCached(1);
        p.alpha = 0; p.scale = .5f;
        // Changing lengths must invalidate a bounded profile without reusing
        // another curve's fade, colors or taper when its slot is evicted.
        foreach (int length in Enumerable.Range(2, 40).Concat(Enumerable.Range(2, 40).Reverse()))
        {
            p.oldPos = new Vector2[length];
            for (int i = 0; i < length; i++) p.oldPos[i] = p.position - new Vector2((i + 1) * 7f, MathF.Sin(i * .4f) * 8f);
            int n = build(p), expected = LocatorTrailReference.BuildTrail(p);
            Check(n == expected, "changing trail length preserves every sample"); Equal(n, (n - 1) * 48);
        }
        p.oldPos = new Vector2[100];
        for (int i = 0; i < 100; i++) p.oldPos[i] = p.position - new Vector2((i + 1) * 13f, MathF.Sin(i * .14f) * 32f);
        double Measure(Action action)
        {
            for (int i = 0; i < 200; i++) action();
            var measurements = new double[7];
            for (int pass = 0; pass < measurements.Length; pass++)
            {
                var timer = Stopwatch.StartNew();
                for (int i = 0; i < 500; i++) action();
                timer.Stop(); measurements[pass] = timer.Elapsed.TotalMilliseconds / 500;
            }
            Array.Sort(measurements); return measurements[3];
        }
        double oldTrail = Measure(() => LocatorTrailReference.BuildTrail(p));
        double newTrail = Measure(() => build(p));
        double oldOrbit = Measure(() => { LocatorTrailReference.BuildDepthTrail(p, points, points.Length, false, out _); LocatorTrailReference.BuildDepthTrail(p, points, points.Length, true, out _); });
        int version = 0;
        double newOrbit = Measure(() => { prepare(p, points, points.Length, ++version); prepare(p, points, points.Length, version); });
        long allocation = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) { build(p); prepare(p, points, points.Length, ++version); prepare(p, points, points.Length, version); }
        Check(GC.GetAllocatedBytesForCurrentThread() == allocation, "warmed trail construction allocates nothing");
        Console.WriteLine($"Trail CPU per pellet: original={oldTrail:F4} ms, optimized={newTrail:F4} ms, reduction={100*(1-newTrail/oldTrail):F1}%");
        Console.WriteLine($"Two orbit passes CPU per pellet: original={oldOrbit:F4} ms, optimized={newOrbit:F4} ms, reduction={100*(1-newOrbit/oldOrbit):F1}%");
        Console.WriteLine("PASS: exact trail vertices, colors, triangles, depth split, alpha hooks, cache invalidation and zero steady allocations.");
    }
}
