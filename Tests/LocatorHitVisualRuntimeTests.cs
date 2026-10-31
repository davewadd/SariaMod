using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Utilities;
using SariaMod.Dusts;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private delegate SlotId ImpactSound(in SoundStyle sound, Vector2? position);
    private static LocatorHitVisual NewImpact(int slot, Vector2 center, int owner = 0)
    {
        var effect = new LocatorHitVisual();
        var p = new Projectile { active = true, whoAmI = slot, identity = slot + 1000, owner = owner, type = 992 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(effect, p);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, effect);
        effect.SetDefaults(); p.Center = center; GameMain.projectile[slot] = p;
        return effect;
    }

    private static void ImpactBudgetRules()
    {
        Reset(); GameMain.dedServ = false;
        var budget = typeof(LocatorHitVisualBudget);
        var clear = (Action)budget.GetMethod("Clear", All).CreateDelegate(typeof(Action));
        var admit = (Func<LocatorHitVisual, bool>)budget.GetMethod("Admit", All).CreateDelegate(typeof(Func<LocatorHitVisual, bool>));
        Vector2 center = new(4000, 4000);
        try
        {
            clear();
            for (int i = 0; i < 200; i++)
                Check(admit(NewImpact(100 + i, center + new Vector2(i % 5, i % 7), i % 3)) == (i < 3),
                    "same-tick impacts from all owners share three nearby visual slots");
            clear();
            var a = NewImpact(100, center); var b = NewImpact(101, center + new Vector2(190, 0));
            var c = NewImpact(102, center - new Vector2(190, 0));
            Check(admit(a) && admit(b) && admit(c), "overlapping local neighborhoods admit up to three effects");
            Check(!admit(NewImpact(103, center + new Vector2(0, 100))),
                "new effect cannot overfill an older center even when it sees only one neighbor");
            Check(admit(NewImpact(104, center + new Vector2(0, 500))), "separate impact area has independent allowance");
            b.Projectile.active = false;
            Check(admit(NewImpact(105, center + new Vector2(0, 100))), "expired effect frees its nearby allowance");
            clear();
            var reused = NewImpact(110, center);
            Check(admit(reused), "initial carrier admits");
            NewImpact(110, center + new Vector2(900, 0));
            Check(admit(NewImpact(111, center)) && admit(NewImpact(112, center)) && admit(NewImpact(113, center)),
                "native slot replacement releases old visual reservation");
            clear(); GameMain.netMode = NetmodeID.MultiplayerClient;
            Check(admit(NewImpact(100, center, 1)) && admit(NewImpact(101, center, 2))
                && admit(NewImpact(102, center, 0)) && !admit(NewImpact(103, center, 2)),
                "client counts replicated other-owner impacts together with local impacts");
            clear(); GameMain.dedServ = true;
            Check(!admit(NewImpact(100, center)), "dedicated server allocates no presentation slot");
            GameMain.dedServ = false;
            Check(!admit(NewImpact(100, new Vector2(float.NaN, 0)))
                && !admit(NewImpact(101, new Vector2(0, float.PositiveInfinity))), "invalid centers cannot poison neighborhood counts");
        }
        finally { clear(); Reset(); GameMain.dedServ = true; }
    }

    private static void HitVisualRules(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        var shape = new LocatorLightShapeDust();
        int dustType = (int)typeof(DustLoader).GetMethod("ReserveDustID", All).Invoke(null, null);
        Set(shape, "Type", dustType); Register(shape);
        var dustTypes = (System.Collections.Generic.IList<ModDust>)typeof(DustLoader).GetField("dusts", All).GetValue(null);
        dustTypes.Add(shape);
        typeof(ModDust).GetProperty("Texture2D", All).SetValue(shape, TextureAssets.Dust);
        shape.Load();
        using var pixelEffect = new BasicEffect(device);
        var previousPixelShader = GameMain.PixelShaderRef;
        GameMain.PixelShaderRef = new Ref<Effect>(pixelEffect);
        var nativeMain = (GameMain)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GameMain));
        var nativeDraw = (Action<GameMain>)typeof(GameMain).GetMethod("DrawDust", All).CreateDelegate(typeof(Action<GameMain>));
        TimeLogger.Initialize(); Lighting.Initialize();
        var clear = (Action)typeof(LocatorHitVisualBudget).GetMethod("Clear", All).CreateDelegate(typeof(Action));
        var drawing = typeof(LocatorLightShapeDust).GetField("drawingDust", All);
        var soundMethod = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        int sounds = 0;
        ImpactSound sound = (in SoundStyle style, Vector2? position) => { sounds++; return default; };
        HookEndpointManager.Add(soundMethod, sound);
        GameMain.GameViewMatrix.Zoom = Vector2.One;
        GameMain.maxDustToDraw = 6000; Dust.dCount = 0;
        GameMain.screenPosition = new Vector2(2500, 2500);
        GameMain.dedServ = GameMain.gameMenu = GameMain.gamePaused = false;
        new global::SariaMod.Diagnostics.LocatorVisualDiagnostics().OnWorldLoad();
        var fence = new Color[1];
        try
        {
            if (Environment.GetEnvironmentVariable("SARIA_IMPACT_CONTOUR_PREVIEW") == "1")
            {
                const string output = "Performance/Temporary/Reports/PsychicUnderground20261029";
                Directory.CreateDirectory(output);
                foreach (float zoom in new[] { 3f, 1f, .3f })
                {
                    clear(); foreach (Dust dust in GameMain.dust) dust.active = false;
                    GameMain.GameViewMatrix.Zoom = new Vector2(zoom);
                    GameMain.GlobalTimeWrappedHourly = 12.75f;
                    device.SetRenderTarget(target); device.Clear(new Color(28, 36, 62));
                    int column = 0;
                    foreach (int frame in new[] { 10, 28, 52 })
                    {
                        Vector2 left = GameMain.screenPosition + new Vector2(960, 540)
                            + (new Vector2(220 + column * 620, 540) - new Vector2(960, 540)) / zoom;
                        Vector2 right = left + new Vector2(200 / zoom, 0);
                        var current = NewImpact(100 + column, right);
                        var original = new LocatorHitVisualReference();
                        var projectile = new Projectile { active = true };
                        typeof(ModProjectile).GetProperty("Entity", All).SetValue(original, projectile);
                        original.SetDefaults(); projectile.Center = left;
                        for (int age = 0; age <= frame; age++)
                        {
                            current.Projectile.timeLeft = projectile.timeLeft = 60 - age;
                            original.AI(); current.AI();
                        }
                        Dust bolt = Get<Dust>(Get<object>(current, "lightning"), "Dust");
                        if (bolt != null) bolt.active = false;
                        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                            DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
                        Call(typeof(LocatorHitVisualReference), original, "DrawHexagon"); batch.End();
                        column++;
                    }
                    Dust.UpdateDust(); nativeDraw(nativeMain); device.SetRenderTarget(null);
                    using var file = File.Create(output + "/ContinuousHexagonsZoom" + zoom + ".png");
                    target.SaveAsPng(file, target.Width, target.Height);
                }
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_IMPACT_PRIME_NATIVE") == "1")
            {
                Vector2 warm = GameMain.screenPosition + new Vector2(100, 100);
                Call(typeof(LocatorLightShapeDust), null, "SpawnTriangle", warm, Vector2.Zero, 0f, 4f, Color.Cyan);
                Call(typeof(LocatorLightShapeDust), null, "SpawnLightning", warm, Vector2.Zero, 0f, 20f, 4, false);
                Dust.UpdateDust();
                foreach (Dust dust in GameMain.dust) dust.active = false;
                Console.WriteLine("Separate initialization probe: existing triangle/lightning helpers used before measuring first new impact.");
            }
            foreach (var scenario in new[] { (false, false), (true, false), (true, false), (false, true), (true, true), (true, true) })
            {
                bool optimized = scenario.Item1, dispersed = scenario.Item2;
                GameMain.GameViewMatrix.Zoom = new Vector2(dispersed ? .3f : 1f);
                clear(); foreach (Dust dust in GameMain.dust) dust.active = false;
                GameMain.rand = new UnifiedRandom(7134); sounds = 0;
                var effects = new ModProjectile[200];
                for (int i = 0; i < effects.Length; i++)
                {
                    Vector2 center = dispersed ? new Vector2(610 + i % 20 * 300, 1690 + i / 20 * 300)
                        : new Vector2(3460 + i % 10 * 6, 3040 + i / 10 * 4);
                    if (optimized) effects[i] = NewImpact(100 + i, center, i % 3);
                    else
                    {
                        var effect = new LocatorHitVisualReference();
                        var p = new Projectile { active = true, whoAmI = 100 + i, identity = 1000 + i, owner = i % 3 };
                        typeof(ModProjectile).GetProperty("Entity", All).SetValue(effect, p);
                        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, effect);
                        effect.SetDefaults(); p.Center = center; effects[i] = effect;
                    }
                }
                long bytesBefore = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                foreach (ModProjectile effect in effects) effect.AI();
                Console.WriteLine($"200 impacts {(optimized ? "bounded dust" : "old")}, dispersed={dispersed}, first AI: {(Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency:F3}ms, bytes={GC.GetAllocatedBytesForCurrentThread() - bytesBefore}");
                Check(sounds == 200, "visual suppression preserves all original first-update sound requests");
                if (optimized)
                {
                    Check(effects.Count(e => Get<bool>(e, "HasVisual")) == (dispersed ? 200 : 3), "nearby cap preserves separate impact areas");
                    Check(GameMain.dust.Count(d => d.active) == (dispersed ? 600 : 9), "each accepted burst uses three dust carriers at visible zoom edges");
                    Check(effects.All(e => !e.Projectile.friendly && e.CanHitNPC(GameMain.npc[0]) == false
                        && e.CanCutTiles() == false), "impact admission never creates damage or tile-cutting behavior");
                }
                var updates = new double[30]; long updateBytes = 0;
                for (int age = 1; age <= 30; age++)
                {
                    reserveTick.SetValue(null, ++tick);
                    long before = GC.GetAllocatedBytesForCurrentThread(); start = Stopwatch.GetTimestamp();
                    foreach (ModProjectile effect in effects) { effect.Projectile.timeLeft--; effect.AI(); }
                    Dust.UpdateDust();
                    updates[age - 1] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                    updateBytes += GC.GetAllocatedBytesForCurrentThread() - before;
                    if (optimized) Check(GameMain.dust.Count(d => d.active) <= (dispersed ? 600 : 9), "bolt refresh never stacks multiple live bolts per burst");
                }
                Array.Sort(updates);
                Console.WriteLine($"200 impacts {(optimized ? "bounded dust" : "old")}, dispersed={dispersed}, AI plus native dust update: {updates[15]:F3}/{updates[28]:F3}ms median/p95, bytes/tick={updateBytes / 30}");
                void Render()
                {
                    device.SetRenderTarget(target); device.Clear(new Color(28, 36, 62));
                    batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                        DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
                    Color color = Color.White;
                    foreach (ModProjectile effect in effects) effect.PreDraw(ref color);
                    batch.End(); nativeDraw(nativeMain); device.SetRenderTarget(null);
                }
                Render();
                if (optimized)
                {
                    Check(GameMain.dust.Count(d => d.active) == (dispersed ? 600 : 9), "native update and drawing retain visible impact carriers at low zoom");
                    var pixels = new Color[target.Width * target.Height]; target.GetData(pixels);
                    Check(pixels.Any(p => p != new Color(28, 36, 62)), "impact image contains visible authored dust pixels");
                    if (dispersed)
                        Check(pixels.Skip(target.Width * (target.Height - 160)).Any(p => p != new Color(28, 36, 62)),
                            "low-zoom lower edge impacts survive native culling");
                    using var file = File.Create("Performance/Temporary/Reports/PsychicFieldProfiles20261029/" + (dispersed ? "DispersedImpact" : "BoundedImpact") + ".png");
                    target.SaveAsPng(file, target.Width, target.Height);
                }
                for (int i = 0; i < 30; i++) Render();
                var times = new double[120]; long allocations = 0;
                for (int i = 0; i < times.Length; i++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread(); start = Stopwatch.GetTimestamp();
                    Render(); times[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                    allocations += GC.GetAllocatedBytesForCurrentThread() - before;
                    target.GetData(0, new Rectangle(0, 0, 1, 1), fence, 0, 1);
                }
                Array.Sort(times);
                Console.WriteLine($"200 impacts {(optimized ? "bounded dust" : "old")}, dispersed={dispersed}, native draw: CPU={times[60]:F3}/{times[114]:F3}ms median/p95, bytes/frame={allocations / times.Length}");
                if (optimized)
                {
                    for (int age = 31; age <= 60; age++)
                        foreach (ModProjectile effect in effects) { effect.Projectile.timeLeft--; effect.AI(); }
                    Check(!GameMain.dust.Any(d => d.active), "impact expiry releases every owned dust carrier");
                    clear(); Check((int)typeof(LocatorHitVisualBudget).GetField("count", All).GetValue(null) == 0, "impact registry clears");
                }
            }
            clear(); foreach (Dust dust in GameMain.dust) dust.active = false;
            GameMain.GameViewMatrix.Zoom = Vector2.One;
            var recycled = NewImpact(100, new Vector2(3460, 3040)); recycled.AI();
            var staleHandle = Get<object>(recycled, "outer");
            Dust retired = Get<Dust>(staleHandle, "Dust");
            retired.active = false;
            Call(typeof(LocatorLightShapeDust), null, "ReleaseGuidedTriangle", retired, recycled, true);
            Check(retired.customData.GetType().GetField("Guide", All).GetValue(retired.customData) == null,
                "inactive exact-owner dust releases its guide reference");
            for (int age = 1; age < 21; age++) { recycled.Projectile.timeLeft--; recycled.AI(); }
            Dust replacement = Get<Dust>(Get<object>(recycled, "lightning"), "Dust");
            Check(ReferenceEquals(retired, replacement), "test reuses expired hexagon slot for the next lightning carrier");
            Check(staleHandle.GetType().GetProperty("Dust", All).GetValue(staleHandle) == null,
                "old generation cannot access replacement bolt in the same native dust slot");
            Array points = Get<Array>(replacement.customData, "Points");
            Vector2 first = Get<Vector2>(points.GetValue(0), "Position");
            recycled.Projectile.timeLeft--; recycled.AI();
            Check(Get<Vector2>(points.GetValue(0), "Position") == first, "stale outer handle cannot transform newly spawned lightning");
            clear(); Check(!GameMain.dust.Any(d => d.active), "world cleanup releases impact-owned dust");
        }
        finally
        {
            clear(); drawing.SetValue(null, false);
            HookEndpointManager.Remove(soundMethod, sound);
            shape.Unload(); GameMain.PixelShaderRef = previousPixelShader;
            dustTypes.Remove(shape);
        }
    }
}
