using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.Core;
using GameMain = Terraria.Main;

internal static partial class LocatorPelletScalingTests
{
    private static void CheckAlchemistAlpha(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        string path = Environment.GetEnvironmentVariable("SARIA_ALCHEMIST_PACKAGE")
            ?? @"C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\AlchemistNPCLite.tmod";
        Type packageType = typeof(GameMain).Assembly.GetType("Terraria.ModLoader.Core.TmodFile", true);
        object package = Activator.CreateInstance(packageType, All, null, new object[] { path, null, null }, null);
        byte[] bytes;
        using ((IDisposable)packageType.GetMethod("Open", All).Invoke(package, null))
            bytes = (byte[])packageType.GetMethod("GetBytes", All, null, new[] { typeof(string) }, null)
                .Invoke(package, new object[] { "AlchemistNPCLite.dll" });
        Assembly assembly = AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(bytes));
        Type globalType = assembly.GetType("AlchemistNPCLite.Projectiles.AlchemistGlobalProjectile", true);
        var global = (GlobalProjectile)Activator.CreateInstance(globalType);
        MethodInfo method = globalType.GetMethod("GetAlpha", new[] { typeof(Projectile), typeof(Color) });
        var alpha = (Func<Projectile, Color, Color?>)method.CreateDelegate(typeof(Func<Projectile, Color, Color?>), global);
        Type buffType = assembly.GetType("AlchemistNPCLite.Buffs.GreaterDangersense", true);
        var buff = (ModBuff)Activator.CreateInstance(buffType);
        typeof(ModBuff).GetProperty("Type", All).SetValue(buff, 1);
        ContentInstance.Register(buff);
        Type compatibility = typeof(LocatorPellet).Assembly.GetType("SariaMod.Items.Strange.LocatorAlphaCompatibility", true);
        var install = (Func<MethodInfo, bool>)compatibility.GetMethod("TryInstall", All).CreateDelegate(typeof(Func<MethodInfo, bool>));
        var remove = (Action)compatibility.GetMethod("RemovePatch", All).CreateDelegate(typeof(Action));
        string Status() => (string)compatibility.GetProperty("Status", All).GetValue(null);

        if (Environment.GetEnvironmentVariable("SARIA_ALCHEMIST_BENCHMARK_ONLY") == "1")
        {
            BenchmarkPatchedAlpha(device, batch, target, global, method, install, remove);
            return;
        }

        int baseCalls = 0, lightCalls = 0, buffCalls = 0;
        Vector2 lightPosition = default;
        Vector3 lightColor = default;
        Func<GlobalProjectile, Projectile, Color, Color?> baseAlpha = (_, p, color) =>
        { baseCalls++; return new Color(color.B, color.R, color.G, color.A); };
        Action<Vector2, float, float, float> recordLight = (position, r, g, b) =>
        { lightCalls++; lightPosition = position; lightColor = new Vector3(r, g, b); };
        Func<Func<Player, int, bool>, Player, int, bool> recordBuff = (original, player, type) =>
        { buffCalls++; return original(player, type); };
        MethodInfo baseMethod = typeof(GlobalProjectile).GetMethod("GetAlpha", All);
        MethodInfo lightMethod = typeof(Lighting).GetMethod("AddLight", All, null,
            new[] { typeof(Vector2), typeof(float), typeof(float), typeof(float) }, null);
        MethodInfo loaderMethod = typeof(ProjectileLoader).GetMethod("GetAlpha", All);
        MethodInfo buffMethod = typeof(Player).GetMethod("HasBuff", All, null, new[] { typeof(int) }, null);
        bool trackingBuffs = false;
        void TrackBuffs(bool enabled)
        {
            if (enabled == trackingBuffs) return;
            if (enabled) HookEndpointManager.Add(buffMethod, recordBuff);
            else HookEndpointManager.Remove(buffMethod, recordBuff);
            trackingBuffs = enabled;
        }
        HookEndpointManager.Add(baseMethod, baseAlpha);
        HookEndpointManager.Add(lightMethod, recordLight);
        try
        {
            TrackBuffs(true);
            void Players(int scene)
            {
                for (int i = 0; i < 255; i++)
                {
                    GameMain.player[i].active = false;
                    Array.Clear(GameMain.player[i].buffType, 0, GameMain.player[i].buffType.Length);
                }
                if (scene != 0 && scene != 5) GameMain.player[0].active = GameMain.player[254].active = true;
                if (scene is 2 or 4 or 5) GameMain.player[0].buffType[0] = 1;
                if (scene is 3 or 4) GameMain.player[254].buffType[0] = 1;
                if (scene is 6 or 7)
                    for (int i = 0; i < 255; i++) GameMain.player[i].active = true;
                if (scene == 7) GameMain.player[254].buffType[0] = 1;
            }
            var projectile = new Projectile { width = 20, height = 20, position = new Vector2(400, 250) };
            var colors = new[] { Color.White, new Color(255, 75, 180, 0), new Color(25, 180, 255, 127) };
            var expected = new List<(Color? Color, int Base, int Lights, Vector2 Position, Vector3 Light)>();
            foreach (bool optimized in new[] { false, true })
            {
                if (optimized)
                {
                    bool installed = install(method);
                    if (!installed)
                    {
                        Type diagnostics = compatibility.Assembly.GetType("SariaMod.Diagnostics.LocatorAlphaCompatibilityDiagnostics", true);
                        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(diagnostics.GetMethod("CaptureState", All).Invoke(null, null)));
                    }
                    Check(installed, "known Alchemist IL accepts the guarded optimization: " + Status());
                }
                int index = 0;
                for (int scene = 0; scene < 8; scene++)
                foreach (bool hostile in new[] { false, true })
                foreach (bool friendly in new[] { false, true })
                foreach (Color color in colors)
                {
                    Players(scene); projectile.hostile = hostile; projectile.friendly = friendly;
                    baseCalls = lightCalls = 0; lightPosition = default; lightColor = default;
                    var actual = (alpha(projectile, color), baseCalls, lightCalls, lightPosition, lightColor);
                    if (!optimized) expected.Add(actual);
                    else Check(actual == expected[index], "all hostile/friendly/player/buff/tint/light/base-hook results remain exact, case " + index);
                    index++;
                }
            }
            remove();
            Check(!install(loaderMethod), "unrecognized modules are left untouched");
            ILContext.Manipulator altered = il =>
            { il.Body.Instructions[0].OpCode = OpCodes.Ldc_I4; il.Body.Instructions[0].Operand = 0; };
            HookEndpointManager.Modify(method, altered);
            try
            {
                Check(!install(method), "same-module and same-sized modified IL is left untouched");
                baseCalls = lightCalls = 0;
                Check(alpha(projectile, Color.White) == Color.White && baseCalls == 1 && lightCalls == 0,
                    "a pre-existing benign hook retains original behavior when compatibility is skipped");
            }
            finally { remove(); HookEndpointManager.Unmodify(method, altered); }
            Check(install(method), "the clean hook can be installed after an earlier IL change is removed");
            ILContext.Manipulator later = il =>
            {
                var zero = il.Body.Instructions.First(i => i.OpCode == OpCodes.Ldc_I4_0);
                zero.OpCode = OpCodes.Ldc_I4; zero.Operand = 0;
            };
            HookEndpointManager.Modify(method, later);
            try
            {
                baseCalls = lightCalls = 0;
                Check(alpha(projectile, Color.White) == Color.White && baseCalls == 1 && lightCalls == 0,
                    "a benign later IL hook composes without changing the original result");
            }
            finally { HookEndpointManager.Unmodify(method, later); remove(); }
            remove(); Players(1);
            GameMain.screenPosition = Vector2.Zero;
            int pelletCount = int.TryParse(Environment.GetEnvironmentVariable("SARIA_ALCHEMIST_PELLETS"), out int requested)
                ? Math.Clamp(requested, 1, 999) : 100;
            var pellets = Enumerable.Range(0, pelletCount).Select(i => NewPellet(i, new Vector2(400, 250))).ToArray();
            var hooks = (HookList<GlobalProjectile>)typeof(ProjectileLoader).GetField("HookGetAlpha", All).GetValue(null);
            FieldInfo indicesField = hooks.GetType().GetField("indices", All);
            object savedIndices = indicesField.GetValue(hooks);
            FieldInfo globalsField = typeof(Projectile).GetField("globalProjectiles", All);
            typeof(GlobalProjectile).GetProperty("Index", All).SetValue(global, (ushort)1);
            hooks.Update(new[] { global });
            foreach (LocatorPellet pellet in pellets)
                globalsField.SetValue(pellet.Projectile, new[] { new Instanced<GlobalProjectile>(0, new SariaMod.FairyProjectile()),
                    new Instanced<GlobalProjectile>(global.Index, global) });
            try
            {
                void Draw()
                {
                    device.SetRenderTarget(target); device.Clear(Color.Black);
                    batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                        DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
                    foreach (LocatorPellet pellet in pellets)
                        Check(drawFlight(pellet), "large pellet draw uses the current flight path");
                    batch.End(); device.SetRenderTarget(null);
                }
                baseCalls = buffCalls = 0; Draw();
                int originalBase = baseCalls;
                int originalBuffs = buffCalls;
                Check(originalBuffs > 0, "the baseline actually performs Alchemist player buff scans");
                var originalPixels = new Color[target.Width * target.Height]; target.GetData(originalPixels);
                TrackBuffs(false);
                HookEndpointManager.Remove(baseMethod, baseAlpha);
                double before = Measure(Draw, 3);
                HookEndpointManager.Add(baseMethod, baseAlpha);
                TrackBuffs(true);
                Check(install(method), "optimization can be reapplied after unload: " + Status());
                baseCalls = buffCalls = 0; Draw();
                Check(buffCalls == 0, "friendly pellets avoid every unnecessary player buff scan");
                Check(baseCalls == originalBase,
                    "large pellet rendering retains every original alpha and base-hook invocation");
                var currentPixels = new Color[originalPixels.Length]; target.GetData(currentPixels);
                Check(originalPixels.SequenceEqual(currentPixels), "overlapping pellet tails and heads retain exact native pixels with the real Alchemist hook");
                TrackBuffs(false);
                HookEndpointManager.Remove(baseMethod, baseAlpha);
                double after = Measure(Draw, 3);
                HookEndpointManager.Add(baseMethod, baseAlpha);
                Console.WriteLine($"{pelletCount} pellets with native ProjectileLoader and real Alchemist alpha hook: before={before:F3} ms, after={after:F3} ms, baseCalls/frame={originalBase}, reduction={100 * (1 - after / before):F1}%.");
                TrackBuffs(true);
                remove(); baseCalls = buffCalls = 0; Draw();
                Check(baseCalls == originalBase, "unload restores the original callback path");
                Check(buffCalls == originalBuffs, "unload restores every original player buff scan");
            }
            finally
            {
                indicesField.SetValue(hooks, savedIndices);
                foreach (LocatorPellet pellet in pellets) globalsField.SetValue(pellet.Projectile, null);
            }
            Console.WriteLine("PASS: actual Alchemist assembly, hostile highlights, all 255 players, base-hook behavior, exact pixels, callback counts and unload.");
        }
        finally
        {
            remove();
            TrackBuffs(false);
            HookEndpointManager.Remove(lightMethod, recordLight);
            HookEndpointManager.Remove(baseMethod, baseAlpha);
        }
    }

    private static void BenchmarkPatchedAlpha(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target,
        GlobalProjectile global, MethodInfo method, Func<MethodInfo, bool> install, Action remove)
    {
        var hooks = (HookList<GlobalProjectile>)typeof(ProjectileLoader).GetField("HookGetAlpha", All).GetValue(null);
        FieldInfo indicesField = hooks.GetType().GetField("indices", All);
        object savedIndices = indicesField.GetValue(hooks);
        FieldInfo globalsField = typeof(Projectile).GetField("globalProjectiles", All);
        try
        {
            typeof(GlobalProjectile).GetProperty("Index", All).SetValue(global, (ushort)1);
            hooks.Update(new[] { global });
            GameMain.screenPosition = Vector2.Zero;
            foreach (Player player in GameMain.player) player.active = false;
            GameMain.player[0].active = GameMain.player[254].active = true;
            bool spread = Environment.GetEnvironmentVariable("SARIA_ALCHEMIST_LAYOUT") == "spread";
            var pellets = Enumerable.Range(0, 999).Select(i => NewPellet(i, spread
                ? new Vector2(180 + i % 40 * 12, 90 + i / 40 * 12) : new Vector2(400, 250))).ToArray();
            foreach (LocatorPellet pellet in pellets)
            {
                globalsField.SetValue(pellet.Projectile, new[] { new Instanced<GlobalProjectile>(0, new SariaMod.FairyProjectile()),
                    new Instanced<GlobalProjectile>(global.Index, global) });
            }
            Check(install(method), "actual Alchemist eligibility guard is active for this timing fixture");
            if (Environment.GetEnvironmentVariable("SARIA_ALCHEMIST_TRAIL_ONLY") == "1")
            {
                var build = (Func<Projectile, bool, int>)typeof(LocatorTrailRenderer).GetMethod("BuildTrailCore", All)
                    .CreateDelegate(typeof(Func<Projectile, bool, int>));
                int samples = 0;
                void Build()
                {
                    samples = 0;
                    foreach (var pellet in pellets) samples += build(pellet.Projectile, false);
                }
                double elapsed = Measure(Build, 30);
                Console.WriteLine($"Native patched alpha tail CPU, pellets=999, samples={samples}, layout={(spread ? "spread" : "same origin")}, build={elapsed:F3} ms, module={typeof(LocatorPellet).Assembly.ManifestModule.ModuleVersionId}.");
                return;
            }
            void Draw()
            {
                device.SetRenderTarget(target); device.Clear(Color.Black);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
                foreach (var pellet in pellets) Check(drawFlight(pellet), "native timing uses the flight path");
                batch.End(); device.SetRenderTarget(null);
            }
            int iterations = int.TryParse(Environment.GetEnvironmentVariable("SARIA_ALCHEMIST_DRAW_ITERATIONS"), out int requestedIterations)
                ? Math.Clamp(requestedIterations, 10, 100) : 10;
            double milliseconds = Measure(Draw, iterations);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++) Draw();
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Console.WriteLine($"Native patched alpha, pellets=999, layout={(spread ? "all-visible spread" : "same origin")}, draw={milliseconds:F3} ms, allocation/10={allocated}, module={typeof(LocatorPellet).Assembly.ManifestModule.ModuleVersionId}.");
        }
        finally { remove(); indicesField.SetValue(hooks, savedIndices); }
    }
}
