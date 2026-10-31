using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Gores;
using Terraria;

internal static class IceGoreLightRuntimeTests
{
    private static Vector3 captured;
    private static int calls;
    private static void Capture(Vector2 position, Vector3 color) { captured += color; calls++; }

    public static void Run()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        MethodInfo emit = typeof(FrozenGoreSystem).GetMethod("AddIceGoreLight", flags);
        MethodInfo bodyEmit = typeof(FrozenGoreSystem).GetMethod("AddFrozenGoreLight", flags);
        MethodInfo light = typeof(Lighting).GetMethod("AddLight", new[] { typeof(Vector2), typeof(Vector3) });
        Action<Vector2, Vector3> capture = Capture;
        int checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("FAIL: ice gore light: " + message);
            checks++;
        }
        HookEndpointManager.Add(light, capture);
        try
        {
            var gore = new Gore { active = true, scale = 2f, timeLeft = 300, velocity = new Vector2(2f, -1f) };
            foreach (int alpha in new[] { -5, 0, 64, 128, 254, 255, 300 })
            foreach (float strength in new[] { -1f, 0f, 0.25f, 1f, 10f })
            {
                gore.alpha = alpha;
                captured = Vector3.Zero; calls = 0;
                emit.Invoke(null, new object[] { gore, new Vector2(1600f), strength });
                float expected = Math.Clamp(strength, 0f, 1f) * Math.Clamp(1f - alpha / 255f, 0f, 1f);
                Check(Vector3.Distance(captured, new Vector3(0.0075f, 0.03f, 0.05f) * expected) < 0.000001f
                    && calls == (expected > 0f ? 1 : 0), $"bounded cyan emission alpha={alpha}, strength={strength}");
            }
            Check(gore.active && gore.scale == 2f && gore.timeLeft == 300 && gore.velocity == new Vector2(2f, -1f),
                "lighting does not change lifetime, scale or movement");
            gore.alpha = 0; captured = Vector3.Zero; calls = 0;
            emit.Invoke(null, new object[] { gore, Vector2.Zero, 0f });
            Check(calls == 0, "hidden setup opacity emits no light");
            emit.Invoke(null, new object[] { gore, Vector2.Zero, 10f });
            emit.Invoke(null, new object[] { gore, Vector2.Zero, 10f });
            Check(Vector3.Distance(captured, new Vector3(0.015f, 0.06f, 0.1f)) < 0.000001f,
                "combined update/draw contribution remains faint");
            captured = Vector3.Zero;
            bodyEmit.Invoke(null, new object[] { Vector2.Zero, 0.5f });
            Check(Vector3.Distance(captured, new Vector3(0.3f, 0.425f, 0.5f)) < 0.000001f,
                "shared body-effect lighting is unchanged");
            Console.WriteLine($"Completed {checks} ice gore light checks (managed light capture, no GPU rendering).");
        }
        finally { HookEndpointManager.Remove(light, capture); }
    }
}
