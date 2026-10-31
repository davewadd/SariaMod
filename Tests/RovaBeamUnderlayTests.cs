using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Ruby;
using Terraria;

internal static partial class RovaCoreVisualTests
{
    private static void CheckBeamIntensity()
    {
        var beam = Beam();
        float Alpha(string name) => (float)typeof(RovaBeam).GetProperty(name, All).GetValue(beam);
        var main = new float[600]; var underlay = new float[600]; var outer = new float[600];
        for (int i = 0; i < main.Length; i++)
        {
            Set(beam, "BeamActiveTimer", i + 12);
            main[i] = Alpha("SpriteAlpha"); underlay[i] = Alpha("SpriteUnderlayAlpha");
            outer[i] = Alpha("SpriteOuterHeatAlpha");
        }
        Check(main.Min() >= 0.88f && main.Max() <= 1f && main.Max() - main.Min() > 0.07f,
            "the active beam gently varies in brightness without deep dips or black frames");
        Check(underlay.Min() >= 0.18f && underlay.Max() <= 0.25f && underlay.Max() - underlay.Min() > 0.04f,
            "the wider body copy stays faint at eighteen to twenty-five percent opacity throughout its flicker");
        Check(outer.Min() >= 0.057f && outer.Max() <= 0.08f && outer.Max() - outer.Min() > 0.01f,
            "the outermost heat band gently flickers at roughly six to eight percent opacity");
        int opposing = Enumerable.Range(1, main.Length - 1)
            .Count(i => (main[i] - main[i - 1]) * (underlay[i] - underlay[i - 1]) < 0f);
        Check(opposing > 150, "the main beam and its underlay brighten and dim at independently varying rates");
        Set(beam, "BeamActiveTimer", 0);
        Check(Alpha("SpriteAlpha") == 0f && Alpha("SpriteUnderlayAlpha") == 0f && Alpha("SpriteOuterHeatAlpha") == 0f,
            "both beam copies start hidden before the existing entrance fade");
        Set(beam, "BeamActiveTimer", 120); Set(beam, "BeamEnding", true);
        bool unchanged = true;
        for (int tick = 0; tick <= 24; tick++)
        {
            Set(beam, "BeamFadeTimer", tick);
            float expected = 1f - tick / 24f;
            if (tick % 5 == 2) expected *= 0.42f;
            else if (tick % 5 == 4) expected *= 0.18f;
            unchanged &= Alpha("SpriteAlpha") == expected && Alpha("SpriteUnderlayAlpha") <= expected * 0.25f;
        }
        Check(unchanged && Alpha("SpriteUnderlayAlpha") == 0f && Alpha("SpriteOuterHeatAlpha") == 0f,
            "the original strong death flicker is unchanged and the wider copy retires with it");
    }

    private static void CheckBeamUnderlayRendering(GraphicsDevice device, SpriteBatch batch)
    {
        using var target = new RenderTarget2D(device, 400, 400, false, SurfaceFormat.Color, DepthFormat.None);
        var beam = Beam(); beam.Projectile.Center = new Vector2(200);
        Set(beam, "BeamActiveTimer", 72);
        foreach (float angle in new[] { 0f, MathHelper.PiOver2, MathHelper.Pi, -MathHelper.PiOver2 })
        {
            beam.Projectile.rotation = angle;
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            float alpha = (float)typeof(RovaBeam).GetProperty("SpriteAlpha", All).GetValue(beam);
            typeof(RovaBeam).GetMethod("DrawSpriteBodyLayers", All).Invoke(beam,
                new object[] { 2, 20f, 140f, 0.65f, alpha });
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[400 * 400]; target.GetData(pixels);
            Color At(float along, float across)
            {
                Vector2 p = beam.Projectile.Center + angle.ToRotationVector2() * along
                    + (angle + MathHelper.PiOver2).ToRotationVector2() * across;
                return pixels[(int)Math.Round(p.Y) * 400 + (int)Math.Round(p.X)];
            }
            Console.WriteLine($"Beam underlay diagnostic: angle={angle}, center={At(60, 0)}, edge={At(60, 10)}, outside={At(60, 19)}");
            int outerAlpha = Enumerable.Range(18, 10).SelectMany(x => new[] { At(60, x).A, At(60, -x).A }).Max();
            Check(At(60, 0).A >= 220 && At(60, 10).A >= 35 && At(60, 10).A <= 85
                && outerAlpha > 0 && outerAlpha <= 22 && At(60, 31).A == 0,
                "the combined body has a bright center, faint heat, and an even wider softer outer band in every direction");
            Check(At(17, 0).A == 0 && At(143, 0).A == 0 && At(143, 10).A == 0,
                "widening the underlay never extends it past the body's source or head join");
        }
        CheckBeamHeatWarp(device, batch, target);
        CheckBeamDrawSubmissions(device, batch, target);
    }

    private delegate void SpriteQuad(SpriteBatch batch, Texture2D texture, Vector2 position, Rectangle? source,
        Color color, float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float depth);
    private delegate void CountSpriteQuad(SpriteQuad original, SpriteBatch batch, Texture2D texture, Vector2 position,
        Rectangle? source, Color color, float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float depth);

    private static void CheckBeamDrawSubmissions(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        int submissions = 0;
        var method = typeof(SpriteBatch).GetMethod("Draw", new[] { typeof(Texture2D), typeof(Vector2), typeof(Rectangle?),
            typeof(Color), typeof(float), typeof(Vector2), typeof(Vector2), typeof(SpriteEffects), typeof(float) });
        using var hook = new MonoMod.RuntimeDetour.Hook(method,
            (CountSpriteQuad)((original, caller, texture, position, source, color, rotation, origin, scale, effects, depth) =>
            {
                submissions++;
                original(caller, texture, position, source, color, rotation, origin, scale, effects, depth);
            }));
        var combined = typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.RovaBeamHeatWarp").GetMethod("DrawBody", All);
        device.SetRenderTarget(target);
        foreach (int index in new[] { 1, 2 })
        {
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            submissions = 0;
            BeamVisual.GetMethod("DrawBody", All).Invoke(null,
                new object[] { index, new Vector2(80, 180), 0f, 0f, 90f, 0.65f, 1f, 72, 2 });
            int baseline = submissions;
            submissions = 0;
            combined.Invoke(null,
                new object[] { index, new Vector2(80, 180), 0f, 0f, 90f, 0.65f, 1f, 0.25f, 0.08f, 72, 72, 2 });
            int current = submissions;
            batch.End();
            Console.WriteLine($"Beam sprite submissions: body={index}, previous single layer={baseline}, combined three layers={current}");
            Check(current == 1 && baseline >= 5,
                "the body, both warped heat layers and all shimmer copies share one sprite submission per body section");
        }
        device.SetRenderTarget(null);
    }

    private static void CheckBeamHeatWarp(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        Type warp = typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.RovaBeamHeatWarp", true);
        var draw = warp.GetMethod("DrawBody", All);
        Color[] Render(int age, bool split = false)
        {
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            Matrix transform = Matrix.CreateScale(1.1f) * Matrix.CreateTranslation(3, 5, 0);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, transform);
            void Body(float from, float to) => draw.Invoke(null,
                new object[] { 2, new Vector2(80, 180), 0f, from, to, 0.65f, 0f, 0.25f, 0.08f, age, age, 2 });
            if (split) { Body(20, 81); Body(81, 220); }
            else Body(20, 220);
            Check(Field<Matrix>(batch, "transformMatrix") == transform
                && Field<SamplerState>(batch, "samplerState") == SamplerState.PointClamp
                && Field<Effect>(batch, "customEffect") == null,
                "the heat underlay restores the caller's transform, point sampling and effect before drawing the main beam");
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[400 * 400]; target.GetData(pixels); return pixels;
        }
        Color[] first = Render(72), repeated = Render(72), moved = Render(96), split = Render(72, true);
        int silhouetteChanges = first.Zip(moved).Count(p => p.First.A != p.Second.A);
        int joinChanges = first.Zip(split).Count(p => Math.Abs(p.First.A - p.Second.A) > 1);
        Console.WriteLine($"Beam heat diagnostic: moving edge pixels={silhouetteChanges}, split-pass alpha differences={joinChanges}");
        Check(first.SequenceEqual(repeated) && silhouetteChanges > 100,
            "the faint heat silhouette moves over time rather than only changing its color or opacity");
        Check(joinChanges == 0, "the heat wave remains continuous across separate body and liquid-contact draw ranges");
        using var sheet = new RenderTarget2D(device, 800, 400, false, SurfaceFormat.Color, DepthFormat.None);
        using var left = new Texture2D(device, 400, 400); left.SetData(first);
        using var right = new Texture2D(device, 400, 400); right.SetData(moved);
        device.SetRenderTarget(sheet); device.Clear(new Color(24, 28, 35));
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone);
        batch.Draw(left, Vector2.Zero, Color.White); batch.Draw(right, new Vector2(400, 0), Color.White);
        batch.End(); device.SetRenderTarget(null);
        using var file = System.IO.File.Create("Performance/Temporary/Reports/RovaLayeredCore/BeamHeatWarpStages.png");
        sheet.SaveAsPng(file, 800, 400);
    }
}
