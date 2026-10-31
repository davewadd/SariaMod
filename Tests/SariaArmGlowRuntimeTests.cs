using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckArmGlowLifetime()
    {
        int id = 70;
        foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.MultiplayerClient })
        foreach (int form in new[] { 0, 1, 2, 3, 4, 5, 6 })
        {
            GameMain.netMode = mode;
            GameMain.myPlayer = mode == NetmodeID.MultiplayerClient ? 1 : 0;
            var saria = NewSaria();
            saria.Transform = form;
            saria.Projectile.whoAmI = id++;
            saria.Projectile.frameCounter = 17;
            saria.Projectile.netUpdate = false;
            Vector2 position = saria.Projectile.position, velocity = saria.Projectile.velocity;
            uint sendSequence = Get<uint>(saria, "_followDiagnosticSendSequence");
            byte[] packet = Send(saria);
            float Arm() => Get<float>(saria, "PsychicArmGlowOpacity");
            void Step(int charge = 0, bool setup = false) => SariaPsychicEyes.UpdateOpacity(saria.Projectile, charge, form, setup);
            try
            {
                Near(Arm(), 0f, "new Saria starts without stale arm glow");
                saria.Projectile.frame = 44;
                for (int tick = 0; tick < 15; tick++) Step();
                Near(Arm(), 1f, "attack activation retains its existing fifteen-tick rise");
                saria.Projectile.frame = 0;
                for (int tick = 0; tick < 120; tick++)
                {
                    Step();
                    Near(Arm(), SariaPsychicEyes.GetOpacity(saria.Projectile.whoAmI), "ordinary attack fade timing remains shared");
                }
                Step(setup: true);
                Near(Arm(), 1f, "barrier activation still restores full arm glow immediately");
                Step();
                Near(SariaPsychicEyes.GetOpacity(saria.Projectile.whoAmI), 0f, "barrier completion keeps its existing eye-only cutoff");
                Check(Arm() > 0.99f, "barrier completion cannot abruptly remove the arm glow");
                for (int tick = 0; tick < 362; tick++)
                {
                    float previous = Arm();
                    Step();
                    Check(Arm() >= 0f && Arm() <= previous, "arm glow decreases continuously to zero");
                    Check(previous - Arm() <= 1f / 360f + 0.000001f, "arm glow cannot skip the end of its fade");
                }
                Near(Arm(), 0f, "arm glow fully expires after its existing fade duration");
                Step(setup: true);
                Step(1);
                Check(Arm() > 0.99f, "starting another charge does not dim an existing glow abruptly");
                for (int charge = 2; charge <= 30; charge++) Step(charge);
                Near(Arm(), 1f, "charge activation still reaches full opacity at thirty ticks");
                Check(saria.Projectile.position == position && saria.Projectile.velocity == velocity
                    && saria.Projectile.frameCounter == 17 && saria.CanMove == 1 && !saria.Projectile.netUpdate,
                    "visual fade does not change movement, animation clocks or network requests");
                // Sending normally increments this diagnostic sequence itself.
                Set(saria, "_followDiagnosticSendSequence", sendSequence);
                Check(packet.AsSpan().SequenceEqual(Send(saria)), "arm glow adds no fields or changes to the existing network packet");
            }
            finally
            {
                saria.Projectile.active = false;
                Step();
            }
        }
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        Console.WriteLine("PASS: all-form owner/observer arm fade, unchanged eye and activation timing, reactivation and unchanged gameplay/network state.");
    }

    private delegate void ArmGlowDraw(SpriteBatch batch, Texture2D texture, Vector2 position,
        Rectangle? frame, Color color, float rotation, Vector2 origin, float scale,
        SpriteEffects effects, float depth);

    private static void CheckArmGlowTrailFade()
    {
        NewOwner();
        var saria = NewSaria();
        var projectile = saria.Projectile;
        projectile.type = 3100;
        projectile.oldPos = new Vector2[30];
        for (int i = 0; i < projectile.oldPos.Length; i++)
            projectile.oldPos[i] = projectile.position - new Vector2(i * 2f, 0f);
        int[] oldFrames = GameMain.projFrames;
        SpriteBatch oldBatch = GameMain.spriteBatch;
        var texture = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        GC.SuppressFinalize(texture);
        typeof(Texture2D).GetField("<Width>k__BackingField", All).SetValue(texture, 48);
        typeof(Texture2D).GetField("<Height>k__BackingField", All).SetValue(texture, 78 * 99);
        var batch = (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));
        GC.SuppressFinalize(batch);
        var colors = new List<Color>();
        ArmGlowDraw capture = (b, t, p, f, c, r, o, s, e, d) => colors.Add(c);
        var draw = typeof(SpriteBatch).GetMethod("Draw", All, null, new[] {
            typeof(Texture2D), typeof(Vector2), typeof(Rectangle?), typeof(Color),
            typeof(float), typeof(Vector2), typeof(float), typeof(SpriteEffects), typeof(float) }, null);
        HookEndpointManager.Add(draw, capture);
        try
        {
            GameMain.spriteBatch = batch;
            GameMain.projFrames = new int[3101];
            GameMain.projFrames[3100] = 99;
            Color[] Render(float opacity, bool trail)
            {
                colors.Clear();
                projectile.velocity = trail ? Vector2.UnitX : Vector2.Zero;
                SariaDrawingExtensions.SariaMaindraw(projectile, texture, true, false, trail,
                    1, 30, Color.White, alphaScale: opacity);
                return colors.ToArray();
            }
            foreach (bool trail in new[] { false, true })
            {
                Color[] full = Render(1f, trail);
                Check(full.Length > 0, "actual arm renderer submits its body/trail draws");
                foreach (float opacity in new[] { 0.5f, 0.1f, 0.01f, 0.001f, 0f })
                {
                    Color[] faded = Render(opacity, trail);
                    Check(full.Length == faded.Length, "fading preserves arm geometry and trail segment count");
                    for (int i = 0; i < faded.Length; i++)
                    {
                        Color expected = full[i] * opacity;
                        Check(Math.Abs(faded[i].R - expected.R) <= 2 && Math.Abs(faded[i].G - expected.G) <= 2
                            && Math.Abs(faded[i].B - expected.B) <= 2 && Math.Abs(faded[i].A - expected.A) <= 2,
                            $"every arm draw follows the fade: trail={trail}, opacity={opacity}, segment={i}, actual={faded[i]}, expected={expected}");
                    }
                }
            }
        }
        finally
        {
            HookEndpointManager.Remove(draw, capture);
            ((Dictionary<int, float>)typeof(SariaDrawingExtensions).GetField("_trailDecayTimers", All)
                .GetValue(null)).Remove(projectile.whoAmI);
            GameMain.spriteBatch = oldBatch;
            GameMain.projFrames = oldFrames;
        }
        Console.WriteLine("PASS: native arm body/trail draw colors fade completely, without graphics windows or image files.");
    }
}
