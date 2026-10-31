using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using SariaMod.Dusts;
using Terraria;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class PsychicSpriteGpuTests
{
    private static void InitializeRingDustTestRuntime()
    {
        GameMain.dedServ = GameMain.gameMenu = GameMain.gamePaused = false;
        GameMain.maxDustToDraw = 6000; Dust.dCount = 0;
        GameMain.rand = new Terraria.Utilities.UnifiedRandom(517);
        Lighting.Initialize();
        GameMain.dust = new Dust[6001];
        for (int i = 0; i < GameMain.dust.Length; i++) GameMain.dust[i] = new Dust { dustIndex = i };
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();
        var dust = new PsychicRingShapeDust();
        int type = (int)typeof(DustLoader).GetMethod("ReserveDustID", All).Invoke(null, null);
        typeof(ModDust).GetProperty("Type", All).SetValue(dust, type);
        ((System.Collections.Generic.IList<ModDust>)typeof(DustLoader).GetField("dusts", All).GetValue(null)).Add(dust);
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(PsychicRingShapeDust)).GetProperty("Instance", All).SetValue(null, dust);
    }

    private static void CheckPsychicRingDust(GraphicsDevice device, SpriteBatch batch, Type renderer)
    {
        const string output = "Performance/Temporary/Reports/PsychicDustRings";
        Directory.CreateDirectory(output);
        var begin = (Action<Vector2, float, float>)renderer.GetMethod("Begin", All).CreateDelegate(typeof(Action<Vector2, float, float>));
        var transform = (Action<Matrix>)renderer.GetMethod("SetTransform", All).CreateDelegate(typeof(Action<Matrix>));
        var flush = (Action)renderer.GetMethod("Flush", All).CreateDelegate(typeof(Action));
        var ring = (Action<Vector2, Vector2, float, float, float, float, float, float>)renderer.GetMethod("DrawRingDustArc", All)
            .CreateDelegate(typeof(Action<Vector2, Vector2, float, float, float, float, float, float>));
        using var target = new RenderTarget2D(device, 256, 160);
        using var solid = new Texture2D(device, 1, 1); solid.SetData(new[] { Color.White });
        Color background = new(35, 40, 49);
        Color[] Read() { device.SetRenderTarget(null); var data = new Color[256 * 160]; target.GetData(data); return data; }
        Color[] Render(Vector2 radius, bool split, float start, float phase = 1.2f, float rotation = 0f, float opacity = .7f)
        {
            device.SetRenderTarget(target); device.Clear(background);
            begin(new Vector2(128,80), 2f, 1f); transform(Matrix.Identity);
            if (split)
            {
                ring(Vector2.Zero, radius, phase, .9f, opacity, start, MathHelper.Pi, rotation);
                ring(Vector2.Zero, radius, phase, .9f, opacity, start + MathHelper.Pi, MathHelper.Pi, rotation);
            }
            else ring(Vector2.Zero, radius, phase, .9f, opacity, 0f, MathHelper.TwoPi, rotation);
            flush(); return Read();
        }
        var radii = new[] { new Vector2(5.5f,18), new Vector2(44,10), new Vector2(42,8), new Vector2(42,8), new Vector2(42,5.48f) };
        for (int row = 0; row < radii.Length; row++)
        {
            float start = row == 0 ? MathHelper.PiOver2 : MathHelper.Pi;
            foreach (float rotation in new[] { 0f, -.35f, .65f })
            {
                Color[] full = Render(radii[row], false, start, rotation:rotation);
                Color[] halves = Render(radii[row], true, start, rotation:rotation);
                int difference = full.Zip(halves, (x,y) => Math.Max(Math.Abs(x.R-y.R), Math.Max(Math.Abs(x.G-y.G),Math.Abs(x.B-y.B)))).Max();
                Check(difference <= 1, "dust halves join into one complete ring without duplicate points, row " + row);
                Check(full.Any(c => c.R > background.R + 25), "dust ring remains visible, row " + row);
                Check((int)renderer.GetProperty("SubmittedBatches", All).GetValue(null) == 1, "both dust halves share one existing batch");
            }
            Color[] first = Render(radii[row], true, start);
            Check(!first.SequenceEqual(Render(radii[row], true, start, 3.7f)), "highlights and rim ripple travel along the ring");
            Check(Render(radii[row], true, start, opacity:0f).All(c => c == background), "ring fully fades away");
            Render(radii[row], true, start);
            using var file = File.Create(output + $"/DustRing{row+1}.png"); target.SaveAsPng(file, 256, 160);
        }
        // Test the real jump/support controller, including shared front/back dust.
        var back = new PsychicJumpPlatformProjectile(); var front = new PsychicJumpPlatformProjectile();
        var rear = new Projectile { active = true, identity = 11, Center = new Vector2(128,60), timeLeft = 14 };
        var fore = new Projectile { active = true, identity = 12, Center = rear.Center, timeLeft = 14 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(back, rear);
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(front, fore);
        fore.ai[0] = 1f;
        typeof(PsychicJumpPlatformProjectile).GetField("ringSource", All).SetValue(front, back);
        typeof(PsychicJumpPlatformProjectile).GetField("backIdentity", All).SetValue(front, rear.identity);
        foreach (int flags in new[] { 0, 2, 6 })
        {
            rear.ai[1] = fore.ai[1] = flags + 1; rear.localAI[0] = fore.localAI[0] = 14;
            back.AI(); front.AI();
            Check(GameMain.dust.Count(d => d.active) == 3, "three nested rings use three dust slots total across both halves");
            device.SetRenderTarget(target); device.Clear(background);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
            Color light = Color.White;
            back.PreDraw(ref light);
            batch.Draw(solid, new Rectangle(111,30,34,65), Color.Teal);
            front.PreDraw(ref light); batch.End(); Read();
            using var capture = File.Create(output + $"/FeetDepth{flags}.png"); target.SaveAsPng(capture,256,160);
        }
        // A packet reconstructs which rear projectile owns the single carrier set.
        using (var packet = new MemoryStream())
        {
            using (var writer = new BinaryWriter(packet, System.Text.Encoding.UTF8, true)) front.SendExtraAI(writer);
            packet.Position = 0;
            using var reader = new BinaryReader(packet);
            front.ReceiveExtraAI(reader);
            GameMain.projectile[3] = rear;
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(rear, back);
            front.AI();
            Check(ReferenceEquals(typeof(PsychicJumpPlatformProjectile).GetField("ringSource", All).GetValue(front), back), "remote front half resolves the exact rear identity");
            Check(GameMain.dust.Count(d => d.active) == 3, "remote front never creates duplicate dust carriers");
        }
        var dustLogic = new PsychicRingShapeDust();
        for (int i = 0; i < 2; i++) foreach (Dust dust in GameMain.dust.Where(d => d.active)) dustLogic.Update(dust);
        Check(GameMain.dust.Count(d => d.active) == 3, "carrier survives between owner updates");
        foreach (Dust dust in GameMain.dust.Where(d => d.active)) dustLogic.Update(dust);
        Check(GameMain.dust.All(d => !d.active), "abandoned carriers expire within three ticks");
        back.AI();
        Check(GameMain.dust.Count(d => d.active) == 3, "expired pool entries can be reused");
        rear.active = false;
        foreach (Dust dust in GameMain.dust.Where(d => d.active)) dustLogic.Update(dust);
        Check(GameMain.dust.All(d => !d.active), "losing the owner removes every ring carrier immediately");
        rear.active = true; back.AI();
        // Reusing native dust slots must not let an older ring kill their new owner.
        for (int tick = 0; tick < 3; tick++)
            foreach (Dust dust in GameMain.dust.Where(d => d.active)) dustLogic.Update(dust);
        var replacement = new PsychicJumpPlatformProjectile();
        var replacementOwner = new Projectile { active = true, identity = 18, Center = rear.Center, timeLeft = 14 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(replacement, replacementOwner);
        replacementOwner.ai[1] = 1f;
        replacement.AI();
        back.Kill(0);
        Check(GameMain.dust.Count(d => d.active) == 3, "old ring handles cannot kill newer rings reusing the same dust slots");
        replacement.Kill(0);
        back.AI();
        back.Kill(0);
        Check(GameMain.dust.All(d => !d.active), "normal platform expiry releases its three carriers");
        Action geometry = () => { begin(Vector2.Zero,1f,1f); ring(Vector2.Zero,radii[0],1.2f,.9f,.7f,MathHelper.PiOver2,MathHelper.Pi,0f); };
        int previousCount = 0;
        for (int size = 18; size <= 120; size += 2)
        {
            begin(Vector2.Zero,1f,1f);
            ring(Vector2.Zero,new Vector2(size,size*.4f),1.2f,.9f,.7f,0f,MathHelper.TwoPi,0f);
            int count = (int)renderer.GetProperty("SubmittedSprites", All).GetValue(null);
            Check(count >= previousCount && count <= 256, "growing rings select fuller saved outlines with a bounded sample count");
            previousCount = count;
        }
        Check(previousCount > 48, "large rings add internal dust samples instead of just stretching the small outline");
        for (int i = 0; i < 300; i++) geometry();
        long allocation = GC.GetAllocatedBytesForCurrentThread(), started = Stopwatch.GetTimestamp();
        for (int i = 0; i < 5000; i++) geometry();
        double elapsed = (Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency/5000;
        Check(GC.GetAllocatedBytesForCurrentThread() == allocation, "dust ring geometry has zero steady managed allocations");
        Check((int)renderer.GetField("vertexCount", All).GetValue(null) == 144, "half ring uses 144 vertices, one sixth of the original seven-band rim");
        Console.WriteLine($"Half-ring CPU geometry: {elapsed:F6} ms; native dust slots per whole ring: 1.");
        begin(Vector2.Zero,1f,0f); flush();
    }
}
