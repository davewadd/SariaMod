using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

internal static partial class RovaCoreVisualTests
{
    private static void CheckRestoredFireRing(GraphicsDevice device, SpriteBatch batch)
    {
        using var input = File.OpenRead("Items/Ruby/RovaRing.png");
        using var texture = Texture2D.FromStream(device, input);
        var previous = TextureAssets.Projectile[1];
        TextureAssets.Projectile[1] = Asset(texture);
        var ring = new RovaRing();
        var projectile = new Projectile { type = 1, active = true, width = 86, height = 86 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(ring, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, ring);
        projectile.Center = new Vector2(200);
        using var target = new RenderTarget2D(device, 400, 400, false, SurfaceFormat.Color, DepthFormat.None);
        Color[] Frame(int age, int burst)
        {
            Set(ring, "AnimationTimer", age);
            Set(ring, "ChargeFire2RingTimer", burst);
            Set(ring, "GlobBurstPlayed", burst >= 0);
            projectile.frame = age / 6 % 3;
            float p = MathHelper.Clamp(age / 150f, 0, 1);
            projectile.scale = MathHelper.Lerp(1.35f, 0.04f, p * p * (3 - 2 * p));
            projectile.rotation = age * 0.06f;
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            var color = Color.White;
            ring.PreDraw(ref color);
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[400 * 400]; target.GetData(pixels); return pixels;
        }
        Color[] startup = Frame(30, -1), collapse = Frame(125, -1), burstFrame = Frame(180, 18), ended = Frame(200, 36);
        Check(startup.Count(c => c.A > 0 && c.R > 80) > 1000,
            "the restored fire ring draws the original animated texture during its inward charge");
        Check(collapse.Count(c => c.A > 0) < startup.Count(c => c.A > 0),
            "the original fire ring contracts and fades as the first charge progresses");
        Check(burstFrame.Count(c => c.A > 0 && c.R > 60) > 500 && ended.All(c => c.A == 0),
            "the original second-charge fire ring expands outward and ends at its existing 36-tick boundary");
        var frames = new List<Texture2D>();
        try
        {
            foreach (var pixels in new[] { startup, collapse, burstFrame })
            {
                var frame = new Texture2D(device, 400, 400); frame.SetData(pixels); frames.Add(frame);
            }
            using var sheet = new RenderTarget2D(device, 1200, 400, false, SurfaceFormat.Color, DepthFormat.None);
            device.SetRenderTarget(sheet); device.Clear(new Color(24, 28, 35));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            for (int i = 0; i < frames.Count; i++) batch.Draw(frames[i], new Vector2(i * 400, 0), Color.White);
            batch.End(); device.SetRenderTarget(null);
            using var png = File.Create("Performance/Temporary/Reports/RovaLayeredCore/RestoredFireRingStages.png");
            sheet.SaveAsPng(png, 1200, 400);
        }
        finally
        {
            TextureAssets.Projectile[1] = previous;
            foreach (var frame in frames) frame.Dispose();
        }
    }
}
