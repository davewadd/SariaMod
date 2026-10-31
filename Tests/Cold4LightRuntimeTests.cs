using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Dusts;
using Terraria;

// Calls the compiled Cold4.OnSpawn/Update against real engine Dust instances.
// Only Lighting.AddLight is intercepted, through the managed hook convention.
// Run from the initialized engine harness; no dust registration or GPU is needed.
internal static class Cold4LightRuntimeTests
{
    private static readonly Cold4 Cold = new Cold4();
    private static int passed, lightCalls;
    private static Vector2 lightPosition;
    private static Vector3 lightColor;

    private static void Capture(Vector2 position, float red, float green, float blue)
    {
        lightCalls++;
        lightPosition = position;
        lightColor = new Vector3(red, green, blue);
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + name);
        passed++;
        Console.WriteLine("PASS: " + name);
    }

    private static bool Close(float actual, float expected) => Math.Abs(actual - expected) < 0.00001f;
    private static bool Close(Vector2 actual, Vector2 expected) =>
        Close(actual.X, expected.X) && Close(actual.Y, expected.Y);
    private static bool Finite(Vector3 color) =>
        float.IsFinite(color.X) && float.IsFinite(color.Y) && float.IsFinite(color.Z);

    private static Dust Spawn(float scale = 1f)
    {
        var dust = new Dust { active = true, scale = scale, position = new Vector2(1600f, 1600f),
            velocity = new Vector2(2f, -5f), rotation = 0.3f, alpha = 73, noLight = true };
        Cold.OnSpawn(dust);
        return dust;
    }

    private static bool Tick(Dust dust)
    {
        lightCalls = 0;
        lightColor = Vector3.Zero;
        lightPosition = Vector2.Zero;
        return Cold.Update(dust);
    }

    private static void CheckLifetime(float initialScale)
    {
        Dust dust = Spawn(initialScale);
        Vector2 position = dust.position, velocity = dust.velocity;
        float rotation = dust.rotation, scale = dust.scale;
        float peak = 0f;
        Vector3 previous = Vector3.Zero, first = Vector3.Zero, halfway = Vector3.Zero, last = Vector3.Zero;
        bool customUpdate = true, physics = true, activeLifetime = true, calls = true;
        bool bounded = true, fadesAfterCap = true, followsPosition = true, smoothTail = true;
        for (int age = 1; age <= 300; age++)
        {
            position += velocity;
            rotation += velocity.X * 0.15f;
            scale *= 1.01f;
            velocity.Y *= 0.95f;
            velocity.X *= 0.98f;
            customUpdate &= !Tick(dust);
            physics &= Close(dust.position, position) && Close(dust.velocity, velocity)
                && Close(dust.rotation, rotation) && dust.scale == scale && dust.alpha == age;
            activeLifetime &= dust.active == (age < 300);
            calls &= lightCalls == (age < 300 ? 1 : 0);
            followsPosition &= lightCalls == 0 || lightPosition == dust.position;
            bounded &= Finite(lightColor) && lightColor.X >= 0f && lightColor.Y >= 0f && lightColor.Z >= 0f
                && lightColor.X <= 0.060001f && lightColor.Y <= 0.070001f && lightColor.Z <= 0.080001f;
            if (age > 1 && scale / 1.01f >= 1f)
                fadesAfterCap &= lightColor.X <= previous.X && lightColor.Y <= previous.Y && lightColor.Z <= previous.Z;
            if (age >= 270)
                smoothTail &= Math.Abs(lightColor.X - previous.X) < 0.00015f
                    && Math.Abs(lightColor.Y - previous.Y) < 0.00015f
                    && Math.Abs(lightColor.Z - previous.Z) < 0.00015f;
            peak = Math.Max(peak, lightColor.Z);
            if (age == 1) first = lightColor;
            if (age == 150) halfway = lightColor;
            if (age == 299) last = lightColor;
            if (age == 1 || age == 150 || age == 270 || age == 299 || age == 300)
                Console.WriteLine($"Cold4 diagnostic: initialScale={initialScale}, age={age}, scale={dust.scale:R}, "
                    + $"active={dust.active}, calls={lightCalls}, RGB={lightColor}.");
            previous = lightColor;
        }

        string sample = $"Cold4 initial scale {initialScale}: ";
        Assert(customUpdate, sample + "all updates keep vanilla dust processing disabled");
        Assert(physics, sample + "all 300 updates preserve position, rotation, velocity damping, growth and age");
        Assert(activeLifetime, sample + "survives update 299 and retires exactly on update 300");
        Assert(calls, sample + "one light submission per active update and none on retirement");
        Assert(followsPosition, sample + "light follows the updated position");
        Assert(bounded, sample + "all light channels stay finite, nonnegative and within the subtle RGB cap");
        Assert(first.X > 0f && first.Y > first.X && first.Z > first.Y,
            sample + "birth retains the original cool white tint");
        Assert(fadesAfterCap, sample + "light only decreases once visual scale reaches one");
        Assert(Close(halfway.X, 0.03f) && Close(halfway.Y, 0.035f) && Close(halfway.Z, 0.04f),
            sample + "all channels, including the green offset, reach half brightness at age 150");
        Assert(last.X > 0f && last.Y > 0f && last.Z > 0f
            && last.X < 0.000003f && last.Y < 0.000003f && last.Z < 0.000003f && last.Z < peak * 0.0001f,
            sample + "all channels approach zero while the particle is still active at age 299");
        Assert(smoothTail, sample + "final 31 steps, including retirement, have no abrupt light drop");
    }

    private static void CheckSuppression()
    {
        Dust dust = Spawn();
        dust.noLight = true;
        bool silent = true, unchanged = true;
        for (int age = 1; age <= 300; age++)
        {
            silent &= !Tick(dust) && lightCalls == 0;
            unchanged &= dust.noLight && dust.alpha == age && dust.active == (age < 300);
        }
        Assert(silent, "Cold4 noLight suppresses every light call through the entire lifetime");
        Assert(unchanged, "Cold4 noLight remains set without changing age or retirement");

        dust = Spawn();
        dust.active = false;
        Tick(dust);
        Assert(lightCalls == 0 && !dust.active, "Cold4 does not light or reactivate an inactive particle");

        dust = Spawn(0.1f);
        Tick(dust);
        Assert(lightCalls == 0 && !dust.active && dust.alpha == 1,
            "Cold4 small-scale retirement suppresses light on the same update");

        dust = Spawn();
        dust.alpha = 299;
        Tick(dust);
        Assert(lightCalls == 0 && !dust.active && dust.alpha == 300,
            "Cold4 pre-aged retirement cannot leave a final light submission");

        dust = Spawn();
        dust.alpha = 192;
        Tick(dust);
        Assert(dust.active && dust.alpha == 193 && lightCalls == 1 && lightColor.Z > 0f && lightColor.Z < 0.025f,
            "Cold4 pre-aged particles use their existing lifetime phase immediately");

        dust = Spawn();
        dust.alpha = 297;
        dust.noLight = true;
        Tick(dust);
        Assert(lightCalls == 0 && dust.active && dust.alpha == 298,
            "Cold4 temporary noLight suppression still advances the existing age");
        dust.noLight = false;
        Tick(dust);
        Assert(lightCalls == 1 && dust.active && lightColor.Z > 0f && lightColor.Z < 0.000003f,
            "Cold4 restored light resumes the faded phase without resetting brightness");

        dust = Spawn(float.MaxValue);
        Tick(dust);
        Assert(dust.active && lightCalls == 1 && Finite(lightColor)
            && lightColor.X <= 0.06f && lightColor.Y <= 0.07f && lightColor.Z <= 0.08f,
            "Cold4 light remains finite and capped even if visual scale overflows");
    }

    public static void Run()
    {
        passed = 0;
        MethodInfo addLight = typeof(Lighting).GetMethod("AddLight", BindingFlags.Public | BindingFlags.Static,
            null, new[] { typeof(Vector2), typeof(float), typeof(float), typeof(float) }, null);
        if (addLight == null) throw new MissingMethodException("Lighting.AddLight(Vector2, float, float, float)");
        Action<Vector2, float, float, float> capture = Capture;
        Console.WriteLine($"Cold4 fixture assemblies: mod={typeof(Cold4).Assembly.Location}, engine={typeof(Dust).Assembly.Location}.");
        HookEndpointManager.Add(addLight, capture);
        try
        {
            Dust dust = Spawn();
            Assert(dust.active && dust.alpha == 0 && dust.scale == 1f && dust.noGravity && !dust.noLight
                && Close(dust.velocity, new Vector2(0.4f, -1f)), "Cold4 OnSpawn retains its existing setup");
            foreach (float initialScale in new[] { 0.8f, 1f, 1.2f, 100f }) CheckLifetime(initialScale);
            CheckSuppression();
            Console.WriteLine($"Completed {passed} Cold4 light checks (actual Update, managed light capture, no GPU rendering).");
        }
        finally
        {
            HookEndpointManager.Remove(addLight, capture);
            lightCalls = 0;
            lightPosition = Vector2.Zero;
            lightColor = Vector3.Zero;
        }
    }
}
