using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class PsychicSpriteGpuTests
{
    private delegate int DepthMesh(Projectile projectile, Vector3[] points, int count, bool front, out int indexCount);
    private delegate void SetOrbit(Saria saria, Vector2 center, int slot, int total, float phase);
    private static Asset<Texture2D> OrbitAsset(Texture2D texture)
    {
        var asset = (Asset<Texture2D>)Activator.CreateInstance(typeof(Asset<Texture2D>), All, null, new object[] { "orbit-fixture" }, null);
        foreach (var field in asset.GetType().GetFields(All).Where(f => !f.IsStatic))
        {
            if (field.FieldType == typeof(Texture2D)) field.SetValue(asset, texture);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        return asset;
    }

    private static void CheckPsychicPelletOrbits(GraphicsDevice device, SpriteBatch batch, Texture2D body, Texture2D face, Texture2D horn)
    {
        const string output = "Performance/Temporary/Reports/PsychicManualOrbit";
        Directory.CreateDirectory(output);
        Type trail = typeof(LocatorTrailRenderer);
        var mesh = (DepthMesh)trail.GetMethod("BuildDepthTrail", All).CreateDelegate(typeof(DepthMesh));
        var indices = (short[])trail.GetField("indices", All).GetValue(null);
        var samples = (Vector3[])trail.GetField("depthSamples", All).GetValue(null);
        var testProjectile = new Projectile { width = 20, height = 20, scale = .5f };
        foreach (float shift in new[] { -.2f, 0f, .2f })
        {
            Vector3[] points = { new(140, 120, .6f + shift), new(125, 118, .2f + shift),
                new(110, 125, -.15f + shift), new(90, 120, -.7f + shift) };
            testProjectile.Center = new Vector2(153, 120);
            var ownedSegments = new HashSet<int>();
            int samplesInPass = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                bool front = pass == 1;
                int n = mesh(testProjectile, points, points.Length, front, out int used);
                Check(new Vector2(samples[0].X, samples[0].Y) == testProjectile.Center,
                    "a launched pellet's tail reaches its current head after the engine moves it");
                samplesInPass = n;
                Check(used > 0, "head and old trail can render on opposite sides of Saria");
                for (int i = 0; i < used; i += 48)
                {
                    int segment = indices[i] / 9;
                    Check((samples[segment].Z + samples[segment + 1].Z >= 0f) == front,
                        "tail segment uses its own stored depth, independent of head depth");
                    Check(ownedSegments.Add(segment), "a crossing segment is not drawn in both depth passes");
                    Check(samples[segment].Z * samples[segment + 1].Z >= 0f,
                        "segments crossing Saria's plane are cut at zero depth");
                }
            }
            Check(ownedSegments.Count == samplesInPass - 1, "the two tail halves cover the full curve without a gap");
        }

        using var nativeContent = new Microsoft.Xna.Framework.Content.ContentManager(
            new OrbitContentServices(device), "C:/Program Files (x86)/Steam/steamapps/common/Terraria/Content");
        var oldPixel = TextureAssets.MagicPixel; var oldDust = TextureAssets.Dust;
        TextureAssets.MagicPixel = OrbitAsset(nativeContent.Load<Texture2D>("Images/MagicPixel"));
        TextureAssets.Dust = OrbitAsset(nativeContent.Load<Texture2D>("Images/Dust"));
        var lightMethod = typeof(Lighting).GetMethod("AddLight", All, null, new[] { typeof(Vector2), typeof(Vector3) }, null);
        Action<Vector2, Vector3> ignoreLight = (_, _) => { };
        HookEndpointManager.Add(lightMethod, ignoreLight);
        GameMain.rand = new Terraria.Utilities.UnifiedRandom(712);
        var saria = new Saria();
        var owner = new Projectile { width = 48, height = 78, active = true, identity = 900, owner = 0, Center = new Vector2(100) };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, owner);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(owner, saria);
        var update = (Action)typeof(Saria).GetMethod("UpdatePsychicPelletOrbitVisuals", All).CreateDelegate(typeof(Action), saria);
        var draw = (Action<bool>)typeof(Saria).GetMethod("DrawPsychicPelletOrbits", All).CreateDelegate(typeof(Action<bool>), saria);
        var pellets = new LocatorPellet[6]; var orbit = new SetOrbit[6]; var capture = new Action[6]; var end = new Action[6];
        for (int i = 0; i < 6; i++)
        {
            pellets[i] = new LocatorPellet();
            var p = new Projectile { active = true, width = 20, height = 20, owner = 0, identity = 1000 + i,
                scale = .5f, Center = owner.Center, oldPos = new Vector2[30], timeLeft = 600 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(pellets[i], p);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, pellets[i]);
            typeof(LocatorPellet).GetField("psychicPhase", All).SetValue(pellets[i], (byte)1);
            orbit[i] = (SetOrbit)typeof(LocatorPellet).GetMethod("SetWaitingOrbit", All).CreateDelegate(typeof(SetOrbit), pellets[i]);
            capture[i] = (Action)typeof(LocatorPellet).GetMethod("UpdateOrbitTrail", All).CreateDelegate(typeof(Action), pellets[i]);
            end[i] = (Action)typeof(LocatorPellet).GetMethod("EndWaitingOrbit", All).CreateDelegate(typeof(Action), pellets[i]);
        }
        Texture2D Load(string path) { using var stream = File.OpenRead(path); return Texture2D.FromStream(device, stream); }
        using var feet = Load("Items/Strange/GlobalSariaAnimations/SariaFeetIdle.png");
        using var legs = Load("Items/Strange/1SariaAnimations/1SariaLegs.png");
        using var arm = Load("Items/Strange/1SariaAnimations/1SariaArmRight.png");
        using var eyes = Load("Items/Strange/GlobalSariaAnimations/IdleFaces/SariaNormalFaceIdle.png");
        using var palette = Load("Effects/Saria/Palettes/ColorsForSaria1-2-4Faces.png");
        Color[] eyeColors = new Color[eyes.Width * eyes.Height], paletteColors = new Color[palette.Width * palette.Height];
        eyes.GetData(eyeColors); palette.GetData(paletteColors);
        for (int i = 0; i < eyeColors.Length; i++) for (int y = 0; y < palette.Height; y++)
            if (eyeColors[i].A > 0 && eyeColors[i] == paletteColors[y * palette.Width])
            { eyeColors[i] = paletteColors[y * palette.Width + palette.Width / 2]; break; }
        eyes.SetData(eyeColors);
        using var target = new RenderTarget2D(device, 640, 640);
        Matrix transform = Matrix.CreateScale(3.2f);
        void Layer(Texture2D texture, int count, int frame, float y = 1f)
        {
            int h = texture.Height / count;
            batch.Draw(texture, owner.Center + new Vector2(0, y), new Rectangle(0, frame * h, texture.Width, h),
                Color.White, 0, new Vector2(texture.Width / 2f, h / 2f), 1f, SpriteEffects.None, 0);
        }
        // The legs sheet holds 5 poses: idle B1 to B4 are pose 1, moved down 0, 2, 2, 2 (SariaLegPoses).
        float[] legsY = { 1f, 3f, 3f, 3f };
        void Render(int frame, bool save)
        {
            device.SetRenderTarget(target); device.Clear(new Color(20, 25, 39));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, transform);
            draw(false);
            int pose = frame / 9 % 4;
            Layer(feet, feet.Height / 80, pose, 4); Layer(body, 99, pose); Layer(legs, legs.Height / 80, 0, legsY[pose]);
            Layer(arm, 16, pose); Layer(face, 99, pose); Layer(horn, 99, pose); Layer(eyes, 12, pose);
            draw(true);
            batch.End(); device.SetRenderTarget(null);
            if (save) { using var file = File.Create(output + $"/Frame{frame:000}.png"); target.SaveAsPng(file, 640, 640); }
        }
        FieldInfo tick = typeof(GameMain).GetField("_gameUpdateCount", All);
        uint firstTick = (uint)GameMain.GameUpdateCount + 100;
        for (int step = 0; step < 312; step++)
        {
            tick.SetValue(null, firstTick + (uint)step); update();
            for (int i = 0; i < 6; i++) orbit[i](saria, owner.Center, i, 6, step * MathHelper.TwoPi / 288f);
            for (int i = 0; i < 6; i++) { capture[i](); capture[i](); }
            if (step == 289)
            {
                var history = (Vector3[])typeof(LocatorPellet).GetField("orbitHistory", All).GetValue(pellets[0]);
                int count = (int)typeof(LocatorPellet).GetField("orbitHistoryCount", All).GetValue(pellets[0]);
                Check(history[0].Z > 0f && history.Take(count).Any(p => p.Z < 0f),
                    "the live orbit retains rear tail samples after its head crosses to the front");
            }
            if (step == 250)
            {
                var history = (Vector3[])typeof(LocatorPellet).GetField("orbitHistory", All).GetValue(pellets[0]);
                int count = (int)typeof(LocatorPellet).GetField("orbitHistoryCount", All).GetValue(pellets[0]);
                Vector3 oldest = history[count - 1];
                float oldestPhase = MathF.Atan2((oldest.Y - owner.Center.Y) / 18f, (oldest.X - owner.Center.X) / 58f);
                float arc = MathHelper.WrapAngle(step * MathHelper.TwoPi / 288f - oldestPhase) / MathHelper.TwoPi;
                Check(count == 31 && arc > .19f && arc < .205f,
                    "the waiting atom tail spans 19-20% of its orbit using the original 31 history slots");
                int revision = (int)typeof(LocatorPellet).GetProperty("OrbitTrailRevision", All).GetValue(pellets[0]);
                capture[0](); capture[0]();
                Check(revision == (int)typeof(LocatorPellet).GetProperty("OrbitTrailRevision", All).GetValue(pellets[0]),
                    "unchanged extra updates do not copy startup history or invalidate its mesh");
            }
            if (step == 0)
            {
                object visuals = typeof(Saria).GetField("psychicPelletOrbitVisuals", All).GetValue(saria);
                Check((int)visuals.GetType().GetField("count", All).GetValue(visuals) == 6,
                    "all six pellets are registered together on their first frame");
            }
            if (step >= 24 && step % 2 == 0) Render((step - 24) / 2, true);
        }
        for (int i = 0; i < 10; i++) Render(100, false);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++) Render(100, false);
        Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "six orbit heads, split tails and triangle dust allocate no steady managed draw memory");
        var timer = new Stopwatch();
        allocated = GC.GetAllocatedBytesForCurrentThread();
        timer.Start();
        for (int frame = 0; frame < 240; frame++)
        {
            tick.SetValue(null, firstTick + 312u + (uint)frame);
            for (int i = 0; i < 6; i++)
            {
                orbit[i](saria, owner.Center, i, 6, (312 + frame) * MathHelper.TwoPi / 288f);
                capture[i](); capture[i]();
            }
            Render(100, false);
        }
        timer.Stop();
        // Reflection boxes the uint clock once per iteration; renderer/update delegates do not.
        long movingAllocation = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(movingAllocation <= 240 * 24, "moving startup tails reuse their history and geometry without steady allocations");
        Console.WriteLine($"Six moving orbit pellets, complete heads and split tails: {timer.Elapsed.TotalMilliseconds / 240:F4} ms CPU/frame; fixture clock boxes={movingAllocation} bytes.");
        var fallback = (Action)typeof(Saria).GetMethod("DrawPsychicCursorOrbitIfOffscreen", All).CreateDelegate(typeof(Action), saria);
        Color[] CursorRender(bool useFallback)
        {
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, transform);
            if (useFallback) fallback(); else { draw(false); draw(true); }
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[640 * 640]; target.GetData(pixels); return pixels;
        }
        Check(CursorRender(true).All(c => c == Color.Transparent), "visible Saria owns the orbit draw without a second cursor copy");
        Vector2 ownerCenter = owner.Center;
        owner.Center = new Vector2(-5000, -5000);
        Color[] independent = CursorRender(false), fallbackPixels = CursorRender(true);
        Check(independent.Any(c => c != Color.Transparent) && independent.SequenceEqual(fallbackPixels),
            "an offscreen Saria leaves the complete cursor orbit visible with identical pixels");
        owner.Center = ownerCenter;
        for (int i = 0; i < 6; i++) end[i]();
        for (int step = 0; step < 43; step++)
        {
            tick.SetValue(null, firstTick + 312u + (uint)step); update();
            foreach (Action action in capture) { action(); action(); }
        }
        Check(pellets.All(p => !(bool)typeof(LocatorPellet).GetProperty("HasOrbitVisual", All).GetValue(p)),
            "leaving orbit retires its tail history after the older sections finish");
        object state = typeof(Saria).GetField("psychicPelletOrbitVisuals", All).GetValue(saria);
        var particles = (Array)state.GetType().GetField("triangles", All).GetValue(state);
        Check(particles.Cast<object>().All(p => !(bool)p.GetType().GetField("Active", All).GetValue(p)),
            "orbit triangle dust expires without building up after launch");

        for (int i = 1; i < pellets.Length; i++) pellets[i].Projectile.active = false;
        var incoming = (Action<Saria, Vector2, float>)typeof(LocatorPellet).GetMethod("SetIncomingOrbit", All)
            .CreateDelegate(typeof(Action<Saria, Vector2, float>), pellets[0]);
        for (int step = 0; step < 180; step++)
        {
            tick.SetValue(null, firstTick + 1000u + (uint)step);
            float phase = step * .035f;
            pellets[0].Projectile.Center = owner.Center + phase.ToRotationVector2() * 52f;
            incoming(saria, owner.Center, phase);
            capture[0](); capture[0](); update();
        }
        var incomingHistory = (Vector3[])typeof(LocatorPellet).GetField("orbitHistory", All).GetValue(pellets[0]);
        int incomingCount = (int)typeof(LocatorPellet).GetField("orbitHistoryCount", All).GetValue(pellets[0]);
        Vector3 endPoint = incomingHistory[incomingCount - 1];
        float incomingArc = MathHelper.WrapAngle(179 * .035f
            - MathF.Atan2(endPoint.Y - owner.Center.Y, endPoint.X - owner.Center.X)) / MathHelper.TwoPi;
        Check(incomingCount == 31 && incomingArc > .19f && incomingArc < .205f,
            "the initial formation circle also keeps its tail near one fifth of an orbit");
        Check(incomingHistory.Take(incomingCount).All(p => p.Z == 1f),
            "the initial circle keeps its original front plane for both head and tail");
        Vector2 incomingCenter = pellets[0].Projectile.Center;
        incoming(saria, owner.Center, 179 * .035f);
        Check(pellets[0].Projectile.Center == incomingCenter, "initial-tail registration does not change pellet movement");
        Render(101, true);
        Vector3 previousOldest = incomingHistory[incomingCount - 1];
        Vector3[] previousFormation = incomingHistory.Take(incomingCount).ToArray();
        Vector2 groupShift = new(240, -80);
        pellets[0].Projectile.Center += groupShift;
        incoming(saria, owner.Center + groupShift, 179 * .035f);
        capture[0]();
        Check(incomingHistory.Skip(1).Take(incomingCount - 1).SequenceEqual(previousFormation.Skip(1))
            && incomingHistory[0] == new Vector3(pellets[0].Projectile.Center, 1f),
            "a rapid formation-center move leaves every old world-space tail point behind and connects only its head");
        pellets[0].Projectile.Center -= groupShift;
        incoming(saria, owner.Center, 179 * .035f); capture[0]();
        for (int step = 0; step < 16; step++)
        {
            tick.SetValue(null, firstTick + 1180u + (uint)step);
            orbit[0](saria, owner.Center, 0, 1, MathHelper.Pi + .2f + step * MathHelper.TwoPi / 288f);
            capture[0](); capture[0]();
        }
        Check(incomingHistory[0].Z < 0f && incomingHistory.Take(incomingCount).Any(p => p.Z > 0f),
            "formation-to-atom handoff retains old front sections while the head enters behind Saria");
        Render(102, true);
        previousOldest = incomingHistory[incomingCount - 1];
        Vector3[] previousAtom = incomingHistory.Take(incomingCount).ToArray();
        float currentPhase = MathHelper.Pi + .2f + 15 * MathHelper.TwoPi / 288f;
        orbit[0](saria, owner.Center + groupShift, 0, 1, currentPhase); capture[0]();
        Check(incomingHistory.Skip(1).Take(incomingCount - 1).SequenceEqual(previousAtom.Skip(1))
            && new Vector2(incomingHistory[0].X, incomingHistory[0].Y) == pellets[0].Projectile.Center,
            "a rapid cursor move preserves old atom-tail positions and depth instead of moving the whole atom shape");
        orbit[0](saria, owner.Center, 0, 1, currentPhase); capture[0]();
        typeof(LocatorPellet).GetField("psychicPhase", All).SetValue(pellets[0], (byte)2);
        end[0]();
        pellets[0].Projectile.Center += new Vector2(8, 0); capture[0]();
        Check(incomingHistory.Skip(1).Any(p => p.Z < 0f), "launch keeps rear tail sections until their own history drains");
        for (int step = 0; step < 43; step++) { pellets[0].Projectile.Center += new Vector2(8, 0); capture[0](); }
        Check(!(bool)typeof(LocatorPellet).GetProperty("HasOrbitVisual", All).GetValue(pellets[0]),
            "startup tails retire on the existing flight handoff schedule");
        CheckStartupTailCost();
        CheckMovingOrbitHistory(saria);
        CheckWaitingPelletMotion(saria);
        CheckPelletOrbitLifetime();
        CheckPelletTailBounds();
        CheckDepthBatch(device);
        if (Environment.GetEnvironmentVariable("SARIA_CAPTURE_IDLE_MOTION") == "1")
        {
            const string motionOutput = "Performance/Temporary/Reports/PsychicIdleMotion";
            Directory.CreateDirectory(motionOutput);
            for (int i = 0; i < pellets.Length; i++)
            {
                end[i](); pellets[i].Projectile.active = true;
                typeof(LocatorPellet).GetField("psychicPhase", All).SetValue(pellets[i], (byte)1);
            }
            for (int frame = -120; frame < 180; frame++)
            {
                float offset = frame < 30 ? 0f : frame < 36 ? (frame - 29) * 4f
                    : frame < 90 ? 24f : frame < 96 ? 24f - (frame - 89) * 4f : 0f;
                owner.Center = new Vector2(100f + offset, 100f);
                tick.SetValue(null, firstTick + (uint)(2000 + frame)); update();
                for (int i = 0; i < pellets.Length; i++)
                {
                    orbit[i](saria, owner.Center, i, pellets.Length, (frame + 120) * MathHelper.TwoPi / 288f);
                    capture[i]();
                }
                if (frame >= 0 && frame % 2 == 0)
                {
                    Render(frame, false);
                    using var file = File.Create(motionOutput + $"/{frame / 2:000}.png");
                    target.SaveAsPng(file, 640, 640);
                }
            }
        }
        HookEndpointManager.Remove(lightMethod, ignoreLight);
        TextureAssets.MagicPixel = oldPixel; TextureAssets.Dust = oldDust;
    }

    private static void CheckPelletOrbitLifetime()
    {
        var saria = new Saria();
        var owner = new Projectile { active = true, identity = 950, owner = 0, Center = new Vector2(300) };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, owner);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(owner, saria);
        var slot = new Projectile { active = true, width = 20, height = 20, owner = 0, identity = 1200,
            scale = .5f, Center = owner.Center, oldPos = new Vector2[30], timeLeft = 600 };
        LocatorPellet Attach()
        {
            var pellet = new LocatorPellet();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(pellet, slot);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(slot, pellet);
            typeof(LocatorPellet).GetField("psychicPhase", All).SetValue(pellet, (byte)1);
            return pellet;
        }
        bool Visible(LocatorPellet pellet) => (bool)typeof(LocatorPellet).GetProperty("HasOrbitVisual", All).GetValue(pellet);
        void Seed(LocatorPellet pellet)
        {
            var orbit = (SetOrbit)typeof(LocatorPellet).GetMethod("SetWaitingOrbit", All).CreateDelegate(typeof(SetOrbit), pellet);
            var capture = (Action)typeof(LocatorPellet).GetMethod("UpdateOrbitTrail", All).CreateDelegate(typeof(Action), pellet);
            for (int i = 0; i < 40; i++)
            {
                orbit(saria, owner.Center, 0, 1, i * MathHelper.TwoPi / 288f);
                capture();
            }
            Check(Visible(pellet), "a live waiting pellet owns its captured orbit trail");
        }
        var old = Attach(); Seed(old);
        // Reuse the native entity before Saria's next visual update, including
        // the same identity to prove that identity/type checks alone cannot help.
        var replacement = Attach();
        slot.Center += new Vector2(0, 120);
        typeof(LocatorPellet).GetField("psychicPhase", All).SetValue(replacement, (byte)2);
        typeof(LocatorPellet).GetField("hitCount", All).SetValue(replacement, 1);
        typeof(LocatorPellet).GetField("flightAge", All).SetValue(replacement, 100);
        Console.WriteLine($"Reused pellet slot: oldTrailVisible={Visible(old)}, replacementOwnsEntity={ReferenceEquals(slot.ModProjectile, replacement)}.");
        Check(!Visible(old), "a reused falling pellet cannot draw the previous pellet's frozen tail back to Saria");
        object visuals = typeof(Saria).GetField("psychicPelletOrbitVisuals", All).GetValue(saria);
        var update = (Action)visuals.GetType().GetMethod("Update", All).CreateDelegate(typeof(Action), visuals);
        update();
        Check((int)visuals.GetType().GetField("count", All).GetValue(visuals) == 0,
            "the orbit registry releases stale instances on its next update");

        typeof(LocatorPellet).GetField("psychicPhase", All).SetValue(replacement, (byte)1);
        Seed(replacement);
        replacement.Kill(600);
        Check(!Visible(replacement), "Kill retires the orbit before the native slot becomes inactive or is reused");
        Check((int)typeof(LocatorPellet).GetProperty("OrbitHistoryCount", All).GetValue(replacement) == 0
            && typeof(LocatorPellet).GetProperty("OrbitOwner", All).GetValue(replacement) == null,
            "a retired pellet keeps no live orbit history or Saria attachment");
        var newest = Attach(); Seed(newest);
        Check((int)visuals.GetType().GetField("count", All).GetValue(visuals) == 1,
            "registering the replacement before the next update removes the retired pellet");

        var replacementSaria = new Saria();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(replacementSaria, owner);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(owner, replacementSaria);
        Check(!Visible(newest), "reusing Saria's slot cannot preserve a tail attached to her old instance");
        var captureNewest = (Action)typeof(LocatorPellet).GetMethod("UpdateOrbitTrail", All).CreateDelegate(typeof(Action), newest);
        captureNewest();
        Check((int)typeof(LocatorPellet).GetProperty("OrbitHistoryCount", All).GetValue(newest) == 0,
            "an invalid owner releases its history instead of continuing to collect points");
    }

    private static void CheckPelletTailBounds()
    {
        var pellet = new LocatorPellet();
        var p = new Projectile { active = true, width = 20, height = 20, scale = .5f,
            timeLeft = 600, Center = new Vector2(400, 200), oldPos = new Vector2[30] };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(pellet, p);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, pellet);
        FieldInfo phase = typeof(LocatorPellet).GetField("psychicPhase", All);
        phase.SetValue(pellet, (byte)1);
        Type renderer = typeof(LocatorTrailRenderer);
        var depth = (DepthMesh)renderer.GetMethod("BuildDepthTrail", All).CreateDelegate(typeof(DepthMesh));
        var flight = (Func<Projectile, int>)renderer.GetMethod("BuildTrail", All).CreateDelegate(typeof(Func<Projectile, int>));
        var history = Enumerable.Range(0, 31).Select(i => new Vector3(p.Center - new Vector2(i * 10f, 0), i < 3 ? 1f : -1f)).ToArray();
        Vector3[] original = (Vector3[])history.Clone();
        var samples = (Vector3[])renderer.GetField("depthSamples", All).GetValue(null);
        float Length(int n)
        {
            float length = 0;
            for (int i = 1; i < n; i++) length += Vector2.Distance(new Vector2(samples[i - 1].X, samples[i - 1].Y), new Vector2(samples[i].X, samples[i].Y));
            return length;
        }
        int count = depth(p, history, history.Length, false, out _);
        Check(Length(count) <= 54.001f && Length(count) > 53.9f,
            "waiting tails are slightly longer but stop at 54 pixels even when the cursor moves far away");
        Check(history.SequenceEqual(original), "distance clipping leaves the recorded world positions and depths untouched");
        for (int i = 0; i < p.oldPos.Length; i++) p.oldPos[i] = p.position - new Vector2((i + 1) * 10f, 0);
        var flightSamples = (Vector2[])renderer.GetField("samples", All).GetValue(null);
        float FlightLength()
        {
            int n = flight(p); float length = 0f;
            for (int i = 1; i < n; i++) length += Vector2.Distance(flightSamples[i - 1], flightSamples[i]);
            return length;
        }
        FieldInfo age = typeof(LocatorPellet).GetField("flightAge", All);
        FieldInfo fade = typeof(LocatorPellet).GetField("recallFade", All);
        phase.SetValue(pellet, (byte)3); age.SetValue(pellet, 90);
        Check(Math.Abs(Length(depth(p, history, history.Length, false, out _)) - 54f) < .01f
            && Math.Abs(FlightLength() - 54f) < .01f,
            "recalling pellets retain the short cap in both render paths even after a long flight");
        float previousRecall = 54f;
        for (int step = 1; step <= 10; step++)
        {
            fade.SetValue(pellet, step);
            float length = Length(depth(p, history, history.Length, false, out _));
            Check(length < previousRecall && Math.Abs(FlightLength() - length) < .01f,
                "absorption retracts both tail paths without regrowing their old flight history");
            previousRecall = length;
        }
        Check(previousRecall == 0f, "absorption fully removes the tail before the pellet disappears");
        fade.SetValue(pellet, 0);
        phase.SetValue(pellet, (byte)2);
        float previousGrowth = 0f;
        for (int step = 0; step <= 30; step++)
        {
            age.SetValue(pellet, step);
            float length = Length(depth(p, history, history.Length, false, out _));
            Check(length >= previousGrowth && length >= 54f && length <= 300.01f
                && Math.Abs(FlightLength() - length) < .01f,
                "launch smoothly grows the short tail to ordinary flight length in both render paths");
            if (step == 0) Check(Math.Abs(length - 54f) < .01f, "launch starts at the waiting length without a long-tail pop");
            if (step > 0) Check(length - previousGrowth < 13f, "launch tail length increases without an abrupt jump");
            previousGrowth = length;
        }
        count = depth(p, history, history.Length, false, out _);
        float full = Length(count);
        Check(full > 290f, "flight tails keep their ordinary length outside the final expiry window");
        float previous = full;
        for (int life = 59; life >= 4; life--)
        {
            p.timeLeft = life;
            count = depth(p, history, history.Length, false, out _);
            float next = Length(count);
            Check(next <= previous + .001f, "the tail tip pulls toward the head throughout natural expiry");
            previous = next;
        }
        Check(previous == 0f && p.timeLeft == 4 && p.active, "tail disappears before the projectile's unchanged natural expiration");
        for (int i = 0; i < p.oldPos.Length; i++) p.oldPos[i] = p.position - new Vector2((i + 1) * 10f, 0);
        p.timeLeft = 600; int fullFlight = flight(p);
        p.timeLeft = 32; int shorterFlight = flight(p);
        p.timeLeft = 4;
        Check(fullFlight > shorterFlight && shorterFlight > 0 && flight(p) == 0,
            "the ordinary flight rendering path also retracts before expiry");
    }

    private static void CheckMovingOrbitHistory(Saria saria)
    {
        var pellet = new LocatorPellet();
        var p = new Projectile { type = Terraria.ID.ProjectileID.Count + 200, width = 20, height = 20,
            active = true, owner = 0, identity = 420, scale = .5f, numUpdates = 1 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(pellet, p);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, pellet);
        typeof(LocatorPellet).GetField("psychicPhase", All).SetValue(pellet, (byte)1);
        var set = (SetOrbit)typeof(LocatorPellet).GetMethod("SetWaitingOrbit", All).CreateDelegate(typeof(SetOrbit), pellet);
        var capture = (Action)typeof(LocatorPellet).GetMethod("UpdateOrbitTrail", All).CreateDelegate(typeof(Action), pellet);
        Vector2 origin = new(100);
        float phase = 0f;
        for (int tick = 0; tick < 160; tick++)
        {
            phase += MathHelper.TwoPi / 288f;
            set(saria, origin, 0, 1, phase); capture();
        }
        var history = (Vector3[])typeof(LocatorPellet).GetField("orbitHistory", All).GetValue(pellet);
        Vector3 oldest = history[20];
        Vector2 moved = origin + new Vector2(420, -90);
        for (int tick = 0; tick < 8; tick++)
        {
            phase += MathHelper.TwoPi / 288f;
            set(saria, Vector2.Lerp(origin, moved, (tick + 1) / 8f), 0, 1, phase); capture();
            Check(history.Contains(oldest), "moving and rotating together keeps older trail sections at their original world position");
        }
        Check(history.Any(point => point.X > origin.X + 75f && point.X < moved.X - 75f),
            "the tail records the pellet's travel between orbit centers");
        for (int tick = 0; tick < 150; tick++)
        {
            phase += MathHelper.TwoPi / 288f;
            set(saria, moved, 0, 1, phase); capture();
        }
        Check(history.All(point => Vector2.Distance(new Vector2(point.X, point.Y), moved) < 62f),
            "the movement streak drains naturally and returns to an atom orbit after the cursor settles");
        Check(!history.Contains(oldest), "old world-space sections expire rather than remaining behind indefinitely");
        p.active = false;
    }

    private static void CheckWaitingPelletMotion(Saria saria)
    {
        var pellet = new LocatorPellet();
        var p = new Projectile { active = true, owner = 0, identity = 990, width = 20, height = 20,
            timeLeft = 600, scale = .5f, velocity = new Vector2(2, 3), damage = 18 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(pellet, p);
        typeof(LocatorPellet).GetField("psychicPhase", All).SetValue(pellet, (byte)1);
        var set = (SetOrbit)typeof(LocatorPellet).GetMethod("SetWaitingOrbit", All).CreateDelegate(typeof(SetOrbit), pellet);
        var end = (Action)typeof(LocatorPellet).GetMethod("EndWaitingOrbit", All).CreateDelegate(typeof(Action), pellet);
        var position = (Func<Vector2, int, float, Vector3>)typeof(LocatorPellet).GetMethod("OrbitPosition", All)
            .CreateDelegate(typeof(Func<Vector2, int, float, Vector3>));
        FieldInfo motion = typeof(LocatorPellet).GetField("orbitMotionOffset", All);
        Vector2 center = new(100);
        for (int tick = 0; tick < 24; tick++) set(saria, center, 0, 1, 0f);
        p.netUpdate = false;
        float bobMinimum = float.MaxValue, bobMaximum = float.MinValue;
        for (int tick = 0; tick <= 288; tick++)
        {
            float phase = tick * MathHelper.TwoPi / 288f;
            set(saria, center, 0, 1, MathHelper.WrapAngle(phase));
            Vector3 ideal = position(center, 0, phase);
            Vector2 difference = p.Center - new Vector2(ideal.X, ideal.Y);
            bobMinimum = Math.Min(bobMinimum, difference.Y); bobMaximum = Math.Max(bobMaximum, difference.Y);
            Check(difference.Length() < 1.65f, "idle bob stays close to the existing atom path across phase wrapping");
        }
        Check(bobMaximum > 1.4f && bobMinimum < -1.4f, "stationary pellets have a small continuing vertical bob");
        for (int tick = 0; tick < 8; tick++) { center.X += 4f; set(saria, center, 0, 1, 0f); }
        Check(((Vector2)motion.GetValue(pellet)).X < -.5f, "waiting pellets lean behind when their center starts moving");
        float overshoot = 0f;
        for (int tick = 0; tick < 90; tick++)
        {
            set(saria, center, 0, 1, 0f);
            overshoot = Math.Max(overshoot, ((Vector2)motion.GetValue(pellet)).X);
        }
        Check(overshoot > 1f && overshoot < 3f && ((Vector2)motion.GetValue(pellet)).Length() < .01f,
            "stopping produces one small overshoot and a damped return without ongoing drift");
        for (int tick = 0; tick < 120; tick++)
        {
            center += new Vector2(tick % 2 == 0 ? 100 : -100, 30);
            set(saria, center, 0, 1, tick * .1f);
            Check(((Vector2)motion.GetValue(pellet)).Length() <= 6.001f, "rapid input keeps the spring within six pixels");
        }
        center += new Vector2(1000, 1000); set(saria, center, 0, 1, 0f);
        Check((Vector2)motion.GetValue(pellet) == Vector2.Zero, "teleports reset the spring instead of flinging pellets");
        center.X += 4; set(saria, center, 0, 1, 0f);
        typeof(LocatorPellet).GetProperty("CursorOrbit", All).SetValue(pellet, true);
        set(saria, center, 0, 1, 0f);
        Check((Vector2)motion.GetValue(pellet) == Vector2.Zero, "switching orbit anchors clears obsolete spring momentum");
        Check(!p.netUpdate && p.damage == 18 && p.velocity == new Vector2(2, 3) && p.timeLeft == 600,
            "waiting motion does not request packets or alter damage, flight velocity or lifetime");
        for (int tick = 0; tick < 50; tick++) set(saria, center, 0, 1, tick * .1f);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int tick = 0; tick < 1000; tick++) set(saria, center + new Vector2(tick % 10, 0), 0, 1, tick * .1f);
        Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "waiting spring and bob reuse fixed state without managed allocations");
        Vector2 released = p.Center; end();
        Check(p.Center == released && !(bool)typeof(LocatorPellet).GetField("orbitMotionInitialized", All).GetValue(pellet),
            "leaving the orbit clears spring state without moving the release point");
        p.active = false;
    }

    private static void CheckStartupTailCost()
    {
        var orbitPosition = (Func<Vector2, int, float, Vector3>)typeof(LocatorPellet).GetMethod("OrbitPosition", All)
            .CreateDelegate(typeof(Func<Vector2, int, float, Vector3>));
        Type cacheType = typeof(LocatorTrailRenderer).GetNestedType("DepthTrailCache", All);
        object cache = Activator.CreateInstance(cacheType, true);
        var prepare = (Action<Projectile, Vector3[], int, int>)cacheType.GetMethod("Prepare", All)
            .CreateDelegate(typeof(Action<Projectile, Vector3[], int, int>), cache);
        var p = new Projectile { type = Terraria.ID.ProjectileID.Count + 200, width = 20, height = 20, scale = .5f };
        var shortHistory = new Vector3[31]; var startupHistory = new Vector3[31];
        Vector2 center = new(100);
        for (int i = 0; i < 31; i++)
        {
            shortHistory[i] = orbitPosition(center, 0, 1.5f - (i / 2) * MathHelper.TwoPi / 288f);
            startupHistory[i] = orbitPosition(center, 0, 1.5f - i * MathHelper.TwoPi * .20f / 30f);
        }
        p.Center = new Vector2(startupHistory[0].X, startupHistory[0].Y);
        int revision = 0;
        double Measure(Vector3[] history)
        {
            for (int i = 0; i < 100; i++) prepare(p, history, history.Length, ++revision);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < 2000; i++)
            {
                prepare(p, history, history.Length, ++revision);
                prepare(p, history, history.Length, revision);
            }
            long stopped = Stopwatch.GetTimestamp();
            Check(GC.GetAllocatedBytesForCurrentThread() == allocated,
                "both startup depth passes share reusable mesh buffers without allocation");
            return (stopped - started) * 1000.0 / Stopwatch.Frequency / 2000;
        }
        double previous = Measure(shortHistory), current = Measure(startupHistory);
        Console.WriteLine($"Trail geometry CPU per pellet, both depth passes: previous tiny arc={previous:F5}ms, startup arc={current:F5}ms; ten-pellet added CPU={(current-previous)*10:F5}ms/frame.");
    }

    private static void CheckDepthBatch(GraphicsDevice device)
    {
        Type renderer = typeof(LocatorTrailRenderer);
        Type cacheType = renderer.GetNestedType("DepthTrailCache", All);
        Type batchType = renderer.GetNestedType("DepthTrailBatch", All);
        object combined = Activator.CreateInstance(batchType, true);
        MethodInfo begin = batchType.GetMethod("Begin", All), add = batchType.GetMethod("Add", All);
        MethodInfo flush = batchType.GetMethod("Flush", All), draw = renderer.GetMethod("DrawDepthTrail", All);
        var fixtures = new (Projectile Projectile, Vector3[] Points, object Cache)[30];
        int totalVertices = 0;
        for (int pellet = 0; pellet < fixtures.Length; pellet++)
        {
            var p = new Projectile { type = Terraria.ID.ProjectileID.Count + 200, width = 20, height = 20,
                scale = .5f + pellet % 3 * .1f, alpha = pellet % 4 * 40 };
            var positions = new Vector3[100];
            for (int i = 0; i < positions.Length; i++)
                positions[i] = new Vector3(60 + i * 6f, 80 + pellet * 12 + MathF.Sin(i * .7f) * 28,
                    MathF.Sin(i * .2f + pellet));
            p.Center = new Vector2(positions[0].X, positions[0].Y);
            object cache = Activator.CreateInstance(cacheType, true);
            cacheType.GetMethod("Prepare", All).Invoke(cache, new object[] { p, positions, positions.Length, 1 });
            totalVertices += (int)cacheType.GetField("SampleCount", All).GetValue(cache) * 9;
            fixtures[pellet] = (p, positions, cache);
        }
        Check(totalVertices > 32760 * 2, "the combined-trail fixture crosses the short-index batch limit more than once");
        using var target = new RenderTarget2D(device, 800, 600, false, SurfaceFormat.Color, DepthFormat.None);
        foreach (bool front in new[] { false, true })
        {
            Color[] Render(bool batched)
            {
                device.SetRenderTarget(target); device.Clear(Color.Transparent);
                if (batched) begin.Invoke(combined, new object[] { Matrix.Identity });
                foreach (var fixture in fixtures)
                {
                    if (batched) add.Invoke(combined, new[] { fixture.Cache, (object)front });
                    else draw.Invoke(null, new object[] { fixture.Projectile, fixture.Points, fixture.Points.Length,
                        front, Matrix.Identity, fixture.Cache, 1 });
                }
                if (batched) flush.Invoke(combined, null);
                device.SetRenderTarget(null);
                var pixels = new Color[800 * 600]; target.GetData(pixels); return pixels;
            }
            Color[] individual = Render(false), together = Render(true);
            Check(individual.Any(c => c != Color.Transparent) && individual.SequenceEqual(together),
                "thirty overlapping tails retain identical pixels and draw order across batch flushes, front=" + front);
        }
    }

    private sealed class OrbitContentServices : IServiceProvider, IGraphicsDeviceService
    {
        public GraphicsDevice GraphicsDevice { get; }
        internal OrbitContentServices(GraphicsDevice device) => GraphicsDevice = device;
        public object GetService(Type serviceType) => serviceType == typeof(IGraphicsDeviceService) ? this : null;
        public event EventHandler<EventArgs> DeviceCreated { add { } remove { } }
        public event EventHandler<EventArgs> DeviceDisposing { add { } remove { } }
        public event EventHandler<EventArgs> DeviceReset { add { } remove { } }
        public event EventHandler<EventArgs> DeviceResetting { add { } remove { } }
    }
}
