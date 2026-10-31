using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class RovaCoreVisualTests
{
    private static void CheckHeatAndBeamLayers(GraphicsDevice device, SpriteBatch batch, RovaCenter center,
        Asset<Texture2D>[] assets, IDictionary states, MethodInfo draw)
    {
        using var target = new RenderTarget2D(device, 480, 300, false, SurfaceFormat.Color, DepthFormat.None);
        var previousTiles = GameMain.tileBatch;
        using var tiles = new TileBatch(device); GameMain.tileBatch = tiles;
        Type heatType = typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.RovaCoreHeatVisual", true);
        var textures = (Asset<Texture2D>[])heatType.GetField("DustTextures", All).GetValue(null);
        var loaded = new List<Texture2D>();
        int index = 0;
        foreach (string name in new[] { "FlameDust", "SmokeDust6", "SmokeDust" })
        {
            using var file = File.OpenRead("Dusts/" + name + ".png");
            Texture2D texture = Texture2D.FromStream(device, file); loaded.Add(texture); textures[index++] = Asset(texture);
        }
        Color[] Render(Action action)
        {
            device.SetRenderTarget(target); device.Clear(new Color(24, 28, 35));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            action(); batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[480 * 300]; target.GetData(pixels); return pixels;
        }
        try
        {
            Set(center, "BeamFired", true); Set(center, "BeamCooldownTimer", 0);
            Set(states[0], "Age", 300); Set(states[0], "BeamFadeStartAge", -1);
            object heat = states[0].GetType().GetField("Heat", All).GetValue(states[0]);
            int maxParticles = 0;
            for (int tick = 0; tick < 600; tick++)
            {
                heatType.GetMethod("Update", All).Invoke(heat, new object[] { center.Projectile.Center, 1f, 1f });
                maxParticles = Math.Max(maxParticles, ((IList)heatType.GetField("particles", All).GetValue(heat)).Count);
            }
            Check(maxParticles > 0 && maxParticles <= 24, "center heat reuses normal dust in a bounded, sparse local particle set");
            var isolated = Render(() => heatType.GetMethod("Draw", All).Invoke(heat,
                new object[] { center.Projectile.Center, new Vector2(150), 1f, 1f, 300 }));
            Check(isolated[150 * 480 + 207].R > isolated[150 * 480 + 150].R,
                "the existing heated-tile emission forms a soft band around the center");
            Render(() =>
            {
                draw.Invoke(null, new object[] { center.Projectile, new Vector2(130, 150), null });
                heatType.GetMethod("Draw", All).Invoke(heat, new object[] { center.Projectile.Center, new Vector2(350, 150), 1f, 1f, 300 });
            });
            using (var file = File.Create("Performance/Temporary/Reports/RovaLayeredCore/CenterHeatLayers.png")) target.SaveAsPng(file, 480, 300);

            using var green = new Texture2D(device, 160, 160); green.SetData(Enumerable.Repeat(Color.Lime, 160 * 160).ToArray());
            using var empty = new Texture2D(device, 1, 1); empty.SetData(new[] { Color.Transparent });
            var saved = assets.ToArray();
            var ribbons = states[0].GetType().GetField("Ribbons", All).GetValue(states[0]);
            float opacity = (float)RibbonType.GetProperty("BrightOpacity", All).GetValue(ribbons);
            try
            {
                assets[2] = Asset(green); assets[3] = assets[4] = Asset(empty);
                RibbonType.GetProperty("BrightOpacity", All).SetValue(ribbons, 1f);
                ResetFlames();
                var pixels = Render(() => draw.Invoke(null, new object[] { center.Projectile, new Vector2(150), null }));
                Check(pixels[150 * 480 + 207] == Color.Lime && pixels[150 * 480 + 150] == Color.Lime,
                    "layer 3 covers both the heat glow and its particles in the actual GPU composite");
            }
            finally
            {
                Array.Copy(saved, assets, saved.Length);
                RibbonType.GetProperty("BrightOpacity", All).SetValue(ribbons, opacity); ResetFlames();
            }

            var beam = Beam(); beam.Projectile.whoAmI = 1; beam.Projectile.Center = new Vector2(60, 150);
            GameMain.projectile[1] = beam.Projectile; Set(beam, "BeamActiveTimer", 72); Set(beam, "BeamTravelLength", 300f);
            var endpoint = new RovaBeamEndpoint();
            var projectile = new Projectile { active = true, owner = 0, whoAmI = 2 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(endpoint, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, endpoint);
            projectile.ai[0] = 1; GameMain.projectile[2] = projectile;
            Set(endpoint, "ParentOwner", 0); Set(endpoint, "BeamProjectileIndex", 1);
            foreach (bool liquid in new[] { false, true })
            {
                Set(beam, "SurfaceContactReached", true); Set(beam, "SurfaceContactIsLiquid", liquid);
                Set(beam, "SurfaceContactPosition", new Vector2(360, 150)); Set(beam, "LiquidContactPosition", new Vector2(360, 150));
                Set(beam, "SurfaceNormal", -Vector2.UnitX); Set(beam, "SurfaceContactTileX", -1); Set(beam, "SurfaceContactTileY", -1);
                var visible = Render(() => typeof(RovaBeam).GetMethod("DrawBodyUnderLayerFour", All).Invoke(beam, null));
                Check(visible[150 * 480 + 200].R > 200 && visible[150 * 480 + 356].R > 200,
                    "body and attached head are both present in the core draw pass, liquid=" + liquid);
                var covered = Render(() =>
                {
                    typeof(RovaBeam).GetMethod("DrawBodyUnderLayerFour", All).Invoke(beam, null);
                    batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(100, 90, 320, 120), Color.Purple);
                    Color light = Color.White; endpoint.PreDraw(ref light);
                });
                Check(covered[150 * 480 + 200] == Color.Purple && covered[150 * 480 + 356] == Color.Purple,
                    "a later smoke layer covers the body and head equally without endpoint repainting, liquid=" + liquid);
            }
            projectile.active = beam.Projectile.active = false;
        }
        finally { GameMain.tileBatch = previousTiles; foreach (var texture in loaded) texture.Dispose(); heatType.GetMethod("Unload", All).Invoke(null, null); }
    }
}
