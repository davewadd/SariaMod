using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;

// Pure data/palette checks against the compiled mod. No world, renderer or
// manager state is needed. Reflection only reproduces the caller's internal
// ramp-field copy, since this harness is compiled as a separate assembly.
internal static class IceTileVisualTransitionRuntimeTests
{
    private const int StartTick = 1000;
    private const float Radius = 64f;
    private const float Tolerance = 0.000002f;
    private static readonly Color FrostWhite = new Color(245, 252, 255);
    private static readonly FieldInfo RampStart = typeof(TileGlowData)
        .GetField("RampUpStartTick", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo RampDuration = typeof(TileGlowData)
        .GetField("RampUpDuration", BindingFlags.Instance | BindingFlags.NonPublic);
    private static int passed;

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + name);
        passed++;
        Console.WriteLine("PASS: " + name);
    }

    private static float MaxComponent(Vector4 value) =>
        Math.Max(Math.Max(value.X, value.Y), Math.Max(value.Z, value.W));

    private static float Difference(Vector4 first, Vector4 second) => MaxComponent(new Vector4(
        Math.Abs(first.X - second.X), Math.Abs(first.Y - second.Y),
        Math.Abs(first.Z - second.Z), Math.Abs(first.W - second.W)));

    private static bool Bounded(Vector4 value) =>
        value.X >= 0f && value.X <= 1f && value.Y >= 0f && value.Y <= 1f
        && value.Z >= 0f && value.Z <= 1f && value.W >= 0f && value.W <= 1f;

    private static void AssertNear(Vector4 actual, Vector4 expected, float tolerance, string name)
    {
        Assert(Difference(actual, expected) <= tolerance,
            $"{name}: actual={actual}, expected={expected}, tolerance={tolerance}");
    }

    private static Vector4 PeakVisual(TileGlowData data, int depth)
    {
        float depthWeight = depth >= 3 ? 0f : depth == 2 ? 0.18f : depth == 1 ? 0.55f : 1f;
        float edge = MathHelper.Clamp((data.NormalizedDistance - 0.75f) / 0.25f, 0f, 1f);
        float radial = 1f - 3f * edge * edge + 2f * edge * edge * edge;
        return FrostWhite.ToVector4() * (MathHelper.Lerp(1f, 0.7f, data.NormalizedDistance) * depthWeight * radial);
    }

    private static TileGlowData Refresh(TileGlowData previous, int tick, int depth,
        int duration, float distance, float radius)
    {
        object boxed = new TileGlowData(tick, duration, distance, radius);
        RampStart.SetValue(boxed, RampStart.GetValue(previous));
        RampDuration.SetValue(boxed, RampDuration.GetValue(previous));
        var refreshed = (TileGlowData)boxed;
        refreshed.ContinueVisualFrom(previous, tick, depth);
        return refreshed;
    }

    private static void FreshAndDepthPalette(int depth, float distance)
    {
        var data = new TileGlowData(StartTick, TileGlowManager.DefaultGlowDuration, distance, Radius);
        string location = $"depth={depth}, distance={distance}";
        Assert(data.AdvanceVisual(StartTick, depth) == Vector4.Zero,
            $"fresh tile starts transparent, {location}");
        Vector4 first = data.AdvanceVisual(StartTick + 1, depth);
        Assert(depth >= 3 || distance >= Radius ? first == Vector4.Zero
            : Bounded(first) && first.X > 0f && first.Y > 0f && first.Z > 0f
                && first.W > 0f && first.W < 0.1f,
            $"first tick only partially reveals color and opacity, {location}, visual={first}");

        int settleTick = StartTick + (int)Math.Ceiling(data.Duration
            * MathHelper.Lerp(0.5f, 0.1f, data.NormalizedDistance) * 0.15f) + 84;
        Vector4 visual = first;
        bool bounded = true;
        float largestStep = 0f;
        for (int tick = StartTick + 2; tick <= settleTick; tick++)
        {
            Vector4 next = data.AdvanceVisual(tick, depth);
            largestStep = Math.Max(largestStep, Difference(next, visual));
            bounded &= Bounded(next);
            visual = next;
        }
        Assert(bounded && largestStep < 0.081f,
            $"fresh brightening stays bounded and gradual, {location}, maxStep={largestStep}");
        AssertNear(visual, PeakVisual(data, depth), 0.002f,
            $"fresh tile settles to the requested frost palette and depth/distance strength, {location}");
    }

    private static void RefreshContinuity(int depth, float distance)
    {
        var previous = new TileGlowData(StartTick, TileGlowManager.DefaultGlowDuration, distance, Radius);
        int refreshTick = StartTick + 1350;
        for (int tick = StartTick; tick <= refreshTick - 10; tick++)
            previous.AdvanceVisual(tick, depth);

        // Leave ten ticks unprocessed so ContinueVisualFrom must advance the old
        // target before adopting it, even if recharge happens before the update.
        TileGlowData expectedPrevious = previous;
        Vector4 before = expectedPrevious.AdvanceVisual(refreshTick, depth);
        TileGlowData refreshed = Refresh(previous, refreshTick, depth,
            TileGlowManager.DefaultGlowDuration, distance, Radius);
        string location = $"depth={depth}, distance={distance}";
        AssertNear(refreshed.AdvanceVisual(refreshTick, depth), before, 0f,
            $"refresh preserves color and opacity after advancing the previous entry, {location}");

        Vector4 next = refreshed.AdvanceVisual(refreshTick + 1, depth);
        Assert((depth >= 3 || distance >= Radius ? next == Vector4.Zero : next.W > before.W)
            && Difference(next, before) < 0.081f && Bounded(next),
            $"recharge starts a gradual recovery on the following tick, {location}, before={before}, next={next}");
        for (int tick = refreshTick + 2; tick <= refreshTick + 84; tick++)
            next = refreshed.AdvanceVisual(tick, depth);
        AssertNear(next, PeakVisual(refreshed, depth), 0.002f,
            $"recharged fading tile settles at peak without a new intro, {location}");
        Assert(refreshed.StartTick == refreshTick && refreshed.GetProgress(refreshTick) == 0f
            && !refreshed.IsExpired(refreshTick + refreshed.Duration)
            && refreshed.IsExpired(refreshTick + refreshed.Duration + 1),
            $"visual continuation preserves the full recharge lifetime, {location}");
    }

    private static void FrequentRecharges(int depth, float distance)
    {
        var data = new TileGlowData(StartTick, TileGlowManager.DefaultGlowDuration, distance, Radius);
        bool continuous = true;
        bool bounded = true;
        Vector4 visual = Vector4.Zero;
        for (int tick = StartTick; tick <= StartTick + 600; tick++)
        {
            visual = data.AdvanceVisual(tick, depth);
            bounded &= Bounded(visual);
            if (tick > StartTick && (tick - StartTick) % 10 == 0)
            {
                data = Refresh(data, tick, depth, data.Duration, distance, Radius);
                continuous &= data.AdvanceVisual(tick, depth) == visual;
            }
        }
        string location = $"depth={depth}, distance={distance}";
        Assert(continuous && bounded,
            $"every ten-tick refresh preserves its current visual state, {location}");
        AssertNear(visual, PeakVisual(data, depth), 0.00001f,
            $"frequent refreshes eventually settle without restarting transitions, {location}");

        int expiresAt = data.StartTick + data.Duration;
        for (int tick = StartTick + 601; tick <= expiresAt; tick++)
            visual = data.AdvanceVisual(tick, depth);
        Assert(MaxComponent(visual) < 0.01f && !data.IsExpired(expiresAt)
            && data.IsExpired(expiresAt + 1),
            $"stopping frequent recharge restores final fading and last-hit expiry, {location}, visual={visual}");
    }

    private static void FinalFade(int depth, float distance)
    {
        var data = new TileGlowData(StartTick, TileGlowManager.DefaultGlowDuration, distance, Radius);
        int fadeTick = StartTick + (int)Math.Ceiling(data.Duration
            * MathHelper.Lerp(0.75f, 0.35f, data.NormalizedDistance));
        int expiresAt = StartTick + data.Duration;
        Vector4 visual = Vector4.Zero;
        bool bounded = true;
        float largestIncrease = 0f;
        for (int tick = StartTick; tick <= expiresAt; tick++)
        {
            Vector4 next = data.AdvanceVisual(tick, depth);
            bounded &= Bounded(next);
            if (tick > fadeTick)
                largestIncrease = Math.Max(largestIncrease, MaxComponent(next - visual));
            visual = next;
        }
        string location = $"depth={depth}, distance={distance}";
        Assert(bounded && largestIncrease <= Tolerance,
            $"final RGB and opacity fade monotonically, {location}, maxIncrease={largestIncrease}");
        Assert(MaxComponent(visual) < 0.01f,
            $"default-lifetime expiry removes only a near-zero contribution, {location}, visual={visual}");
        Assert(!data.IsExpired(expiresAt) && data.IsExpired(expiresAt + 1)
            && data.GetProgress(expiresAt) == 1f && data.Intensity == 1f,
            $"visual fading leaves progress, expiry and the public intensity field intact, {location}");
    }

    private static void SameTickAndLargeElapsed()
    {
        var data = new TileGlowData(StartTick, 1500, 0f, Radius);
        Vector4 first = data.AdvanceVisual(StartTick + 1, 0);
        TileGlowData once = data;
        bool unchanged = true;
        for (int call = 0; call < 100; call++)
            unchanged &= data.AdvanceVisual(StartTick + 1, call % 3) == first;
        unchanged &= data.AdvanceVisual(StartTick, 2) == first;
        Assert(unchanged, "same-tick and older calls cannot double-advance or change the depth palette");
        AssertNear(data.AdvanceVisual(StartTick + 2, 0), once.AdvanceVisual(StartTick + 2, 0), 0f,
            "duplicate reads do not affect the following tick");

        var longGap = new TileGlowData(StartTick, int.MaxValue, 0f, Radius);
        var boundedGap = longGap;
        Vector4 afterGap = longGap.AdvanceVisual(StartTick + 1000000, 2);
        Vector4 afterCap = boundedGap.AdvanceVisual(StartTick + 60, 2);
        AssertNear(afterGap, afterCap, 0f, "a large elapsed interval is capped at sixty smoothing ticks");
        Assert(Bounded(afterGap) && afterGap.W > 0.99f * 0.18f && afterGap.W < 0.18f,
            $"large elapsed intervals remain finite without snapping exactly to target, visual={afterGap}");
        Assert(longGap.AdvanceVisual(StartTick + 1000000, 2) == afterGap,
            "a capped update consumes its timestamp without leaving same-tick catch-up work");
        AssertNear(longGap.AdvanceVisual(StartTick + 1000001, 2),
            boundedGap.AdvanceVisual(StartTick + 61, 2), 0f,
            "the tick following a long gap resumes normal single-tick smoothing");
        Assert(default(TileGlowData).AdvanceVisual(1, 2) == Vector4.Zero
            && new TileGlowData(0, 0, 0f, 0f).AdvanceVisual(1, 0) == Vector4.Zero,
            "default and zero-duration data cannot generate invalid visual components");
    }

    private static void ChangedFootprintAndDuration(int depth, bool edgeToCenter)
    {
        float originalDistance = edgeToCenter ? Radius : 0f;
        float nextDistance = edgeToCenter ? 0f : 128f;
        int refreshTick = StartTick + (edgeToCenter ? 25 : 40);
        var previous = new TileGlowData(StartTick, 1500, originalDistance, Radius);
        Vector4 before = Vector4.Zero;
        for (int tick = StartTick; tick <= refreshTick; tick++)
            before = previous.AdvanceVisual(tick, depth);

        TileGlowData refreshed = Refresh(previous, refreshTick, depth, 3000, nextDistance, 128f);
        string scenario = $"{(edgeToCenter ? "edge to center" : "center to edge")}, depth={depth}";
        AssertNear(refreshed.AdvanceVisual(refreshTick, depth), before, 0f,
            $"changed footprint and duration preserve both color and opacity at refresh, {scenario}");
        Assert(refreshed.StartTick == refreshTick && refreshed.Duration == 3000
            && refreshed.DistanceFromCenter == nextDistance && refreshed.MaxRadius == 128f
            && RampStart.GetValue(refreshed).Equals(RampStart.GetValue(previous))
            && RampDuration.GetValue(refreshed).Equals(RampDuration.GetValue(previous)),
            $"changed footprint retains the original ramp and adopts the new lifetime, {scenario}");
        Vector4 next = refreshed.AdvanceVisual(refreshTick + 1, depth);
        Assert(Difference(next, before) < 0.081f && Bounded(next),
            $"changed footprint approaches the new target smoothly, {scenario}, before={before}, next={next}");
        for (int tick = refreshTick + 2; tick <= StartTick + 250; tick++)
            next = refreshed.AdvanceVisual(tick, depth);
        AssertNear(next, PeakVisual(refreshed, depth), 0.002f,
            $"changed duration cannot restart or stretch initial brightening, {scenario}");

        int shorterStart = StartTick + 250;
        TileGlowData shorter = Refresh(refreshed, shorterStart, depth, 600, 32f, Radius);
        AssertNear(shorter.AdvanceVisual(shorterStart, depth), next, 0f,
            $"a shorter recharge is also visually continuous, {scenario}");
        Assert(shorter.Duration == 600 && shorter.NormalizedDistance == 0.5f
            && shorter.GetProgress(shorterStart + 300) == 0.5f
            && !shorter.IsExpired(shorterStart + 600) && shorter.IsExpired(shorterStart + 601),
            $"shorter duration and changed radius retain their requested progress and expiry, {scenario}");
    }

    private static void ContinuationCopiesOnlyVisualState()
    {
        var previous = new TileGlowData(StartTick, 1500, Radius, Radius) { Intensity = 0.25f };
        for (int tick = StartTick; tick < StartTick + 40; tick++) previous.AdvanceVisual(tick, 1);
        var refreshed = new TileGlowData(StartTick + 40, 2100, 32f, 128f) { Intensity = 0.75f };
        object rampStart = RampStart.GetValue(refreshed);
        object rampDuration = RampDuration.GetValue(refreshed);
        TileGlowData expected = previous;
        Vector4 before = expected.AdvanceVisual(StartTick + 40, 1);
        refreshed.ContinueVisualFrom(previous, StartTick + 40, 1);
        AssertNear(refreshed.AdvanceVisual(StartTick + 40, 1), before, 0f,
            "continuation copies the previous contribution and its advanced visual timestamp");
        Assert(refreshed.StartTick == StartTick + 40 && refreshed.Duration == 2100
            && refreshed.DistanceFromCenter == 32f && refreshed.MaxRadius == 128f
            && refreshed.Intensity == 0.75f && RampStart.GetValue(refreshed).Equals(rampStart)
            && RampDuration.GetValue(refreshed).Equals(rampDuration),
            "ContinueVisualFrom copies no lifetime, footprint, public intensity or ramp fields");
        AssertNear(previous.AdvanceVisual(StartTick + 40, 1), before, 0f,
            "continuation advances a value copy without mutating the supplied previous entry");
    }

    private static void WhitePaletteAndDepthCutoff()
    {
        foreach (int depth in new[] { 0, 1, 2 })
        {
            var data = new TileGlowData(StartTick, TileGlowManager.DefaultGlowDuration, 0f, Radius);
            bool pale = true;
            Vector4 peak = Vector4.Zero;
            Vector4 late = Vector4.Zero;
            int lateTick = StartTick + (int)(data.Duration * 0.95f);
            for (int tick = StartTick + 1; tick <= StartTick + data.Duration; tick++)
            {
                Vector4 visual = data.AdvanceVisual(tick, depth);
                pale &= visual.W > 0f && visual.X / visual.W >= 216f / 255f - Tolerance
                    && visual.Y / visual.W >= 242f / 255f - Tolerance
                    && Math.Abs(visual.Z / visual.W - 1f) <= Tolerance
                    && visual.X <= visual.Y && visual.Y <= visual.Z;
                if (tick == StartTick + 200) peak = visual;
                if (tick == lateTick) late = visual;
            }
            Assert(pale, $"the entire lifetime stays pale white/cyan without a deep-blue stage, depth={depth}");
            AssertNear(peak, PeakVisual(data, depth), 0.00001f,
                $"settled near-white peak uses the requested layer weight, depth={depth}");
            Assert(late.W < peak.W && late.X / late.W < peak.X / peak.W
                && late.Y / late.W < peak.Y / peak.W,
                $"late fading moves gently toward very light cyan, depth={depth}");
        }

        var buried = new TileGlowData(StartTick, 1500, 0f, Radius);
        Vector4 before = buried.AdvanceVisual(StartTick + 200, 0);
        Assert(buried.AdvanceVisual(StartTick + 200, 3) == before,
            "same-tick burial does not snap the existing visual state");
        Vector4 next = buried.AdvanceVisual(StartTick + 201, 3);
        AssertNear(next, before * (float)Math.Exp(-1f / 12f), Tolerance,
            "depth three targets zero through the unchanged twelve-tick smoothing");
        bool decreasing = true;
        for (int tick = StartTick + 202; tick <= StartTick + 321; tick++)
        {
            Vector4 following = buried.AdvanceVisual(tick, 3);
            decreasing &= Bounded(following) && MaxComponent(following - next) <= 0f;
            next = following;
        }
        Assert(decreasing && MaxComponent(next) < 0.00005f,
            "newly buried terrain smoothly loses every contribution at depth three");
        Assert(buried.AdvanceVisual(StartTick + 322, 0).W > next.W,
            "exposing buried terrain resumes gradual brightening");
    }

    private static void VisualCacheAccess()
    {
        PropertyInfo state = typeof(TileGlowData).GetProperty("VisualState",
            BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo depth = typeof(TileGlowData).GetField("CachedDepth",
            BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo nextTick = typeof(TileGlowData).GetField("NextDepthTick",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert(state != null && state.SetMethod == null && depth != null && nextTick != null,
            "manager cache exposes read-only visual state and internal geometry fields");
        var data = new TileGlowData(StartTick, 1500, 0f, Radius);
        Assert((Vector4)state.GetValue(data) == Vector4.Zero
            && (int)depth.GetValue(data) == 0 && (int)nextTick.GetValue(data) == 0,
            "new entries initialize visual state and both geometry cache fields to zero");
        Vector4 visual = data.AdvanceVisual(StartTick + 20, 1);
        AssertNear((Vector4)state.GetValue(data), visual, 0f,
            "visual cache reads the stored contribution without advancing it");
        object boxed = data;
        depth.SetValue(boxed, 2);
        nextTick.SetValue(boxed, StartTick + 60);
        data = (TileGlowData)boxed;
        data.ContinueVisualFrom(new TileGlowData(StartTick, 3000, Radius, Radius), StartTick + 21, 0);
        Assert((int)depth.GetValue(data) == 2 && (int)nextTick.GetValue(data) == StartTick + 60,
            "visual continuation leaves the receiving manager geometry cache untouched");
    }

    public static void Run()
    {
        passed = 0;
        Assert(RampStart != null && RampDuration != null,
            "the visual fixture can preserve the caller's existing ramp fields");
        foreach (int depth in new[] { 0, 1, 2, 3, 5 })
        {
            foreach (float distance in new[] { 0f, 32f, Radius })
            {
                FreshAndDepthPalette(depth, distance);
                RefreshContinuity(depth, distance);
                FrequentRecharges(depth, distance);
                FinalFade(depth, distance);
            }
            ChangedFootprintAndDuration(depth, true);
            ChangedFootprintAndDuration(depth, false);
        }
        SameTickAndLargeElapsed();
        ContinuationCopiesOnlyVisualState();
        WhitePaletteAndDepthCutoff();
        VisualCacheAccess();
        Console.WriteLine($"Completed {passed} ice-tile visual transition checks.");
    }
}
