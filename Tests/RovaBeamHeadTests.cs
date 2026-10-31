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
using GameMain = Terraria.Main;

internal static partial class RovaCoreVisualTests
{
    private static void CheckBeamSurfaceHead(GraphicsDevice device, SpriteBatch batch)
    {
        using var target = new RenderTarget2D(device, 400, 400, false, SurfaceFormat.Color, DepthFormat.None);
        var beam = Beam();
        beam.Projectile.whoAmI = 1;
        beam.Projectile.Center = new Vector2(200);
        GameMain.projectile[1] = beam.Projectile;
        Set(beam, "BeamTravelLength", 120f);
        Set(beam, "SurfaceContactReached", true);
        Set(beam, "SurfaceContactTileX", -1); Set(beam, "SurfaceContactTileY", -1);
        var endpoint = new RovaBeamEndpoint();
        var projectile = new Projectile { owner = 0, active = true, whoAmI = 2 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(endpoint, projectile);
        projectile.ai[0] = 1;
        Set(endpoint, "ParentOwner", 0); Set(endpoint, "BeamProjectileIndex", 1);
        var captures = new List<Texture2D>();
        Color[] Render(Action draw)
        {
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            draw(); batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[400 * 400]; target.GetData(pixels); return pixels;
        }
        try
        {
            foreach (bool liquid in new[] { false, true })
            foreach (float angle in new[] { 0f, MathHelper.PiOver2, MathHelper.Pi, -0.22f })
            {
                Vector2 direction = angle.ToRotationVector2(), tangent = new Vector2(-direction.Y, direction.X);
                Vector2 collision = beam.Projectile.Center + direction * 120f;
                Vector2 normal = liquid ? (-direction + tangent * 0.6f).SafeNormalize(-direction) : -direction;
                beam.Projectile.rotation = angle;
                Set(beam, "SurfaceContactPosition", collision);
                Set(beam, "SurfaceContactIsLiquid", liquid);
                Set(beam, "LiquidContactPosition", collision + tangent * 8.45f);
                Set(beam, "SurfaceNormal", normal);
                Vector2 anchor = (Vector2)typeof(RovaBeam).GetMethod("GetBeamEndpointPosition", All).Invoke(beam, null);
                projectile.Center = anchor;
                Field<System.Collections.IList>(endpoint, "CapGlobs").Clear();
                Field<System.Collections.IList>(endpoint, "FlyingGlobs").Clear();
                Set(endpoint, "CapGlobsInitialized", false);
                Set(endpoint, "CapGlobSpawnTimer", 0); Set(endpoint, "FlyingGlobSpawnTimer", 0);
                for (int tick = 0; tick < 36; tick++)
                    typeof(RovaBeamEndpoint).GetMethod("UpdateCapGlobs", All).Invoke(endpoint,
                        new object[] { beam, Vector2.Zero });
                float distance = Vector2.Dot(anchor - beam.Projectile.Center, direction);
                float lateral = Vector2.Dot(anchor - beam.Projectile.Center, tangent);
                Check(Math.Abs(lateral) < 0.001f, "the surface head stays on the beam axis instead of following the water-width contact sideways");
                for (int frame = 0; frame < 3; frame++)
                {
                    Set(beam, "BeamActiveTimer", 120 + frame * 4);
                    Color[] head = Render(() => typeof(RovaBeam).GetMethod("DrawSpriteHead", All).Invoke(beam, null));
                    Color[] cover = Render(() => typeof(RovaBeamEndpoint).GetMethod("DrawSurfaceCover", All).Invoke(endpoint,
                        new object[] { TextureAssets.MagicPixel.Value, anchor, normal.RotatedBy(MathHelper.PiOver2), normal,
                            0.65f, 1f, (float)(120 + frame * 4) }));
                    int headPixels = 0, covered = 0, beyond = 0;
                    for (int y = 0; y < 400; y++)
                    for (int x = 0; x < 400; x++)
                    {
                        int i = y * 400 + x;
                        if (head[i].A < 200) continue;
                        headPixels++;
                        if (cover[i].A >= 160) covered++;
                        if (Vector2.Dot(new Vector2(x + 0.5f, y + 0.5f) - anchor, direction) > 3f) beyond++;
                    }
                    float coverage = covered / (float)headPixels;
                    Console.WriteLine($"Contact head diagnostic: liquid={liquid}, angle={angle:0.00}, frame={frame}, side={lateral:0.000}, splashCoverage={coverage:P1}, forwardPixels={beyond}");
                    Check(headPixels > 200 && beyond > 100, "the contact head straddles the impact point instead of resting its tip on the surface");
                    Check(coverage >= 0.7f, "the molten splash covers most of every head frame at surface contact");
                    Color[] full = Render(() =>
                    {
                        typeof(RovaBeam).GetMethod("DrawBodyUnderLayerFour", All).Invoke(beam, null);
                        Color white = Color.White; endpoint.PreDraw(ref white);
                        typeof(RovaBeam).GetMethod("DrawCoreConnectorOverCore", All).Invoke(beam, null);
                    });
                    int holes = 0;
                    for (float along = 4; along < distance; along += 0.5f)
                    {
                        Vector2 pixel = beam.Projectile.Center + direction * along;
                        if (full[(int)pixel.Y * 400 + (int)pixel.X].A < 200) holes++;
                    }
                    Check(holes == 0, "body, head and surface splash form a continuous beam without a gap at their joins");
                    if (frame == 0)
                    {
                        var capture = new Texture2D(device, 400, 400); capture.SetData(full); captures.Add(capture);
                    }
                }
            }
            using var sheet = new RenderTarget2D(device, 1600, 800, false, SurfaceFormat.Color, DepthFormat.None);
            device.SetRenderTarget(sheet); device.Clear(new Color(24, 28, 35));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            for (int i = 0; i < captures.Count; i++) batch.Draw(captures[i], new Vector2(i % 4 * 400, i / 4 * 400), Color.White);
            batch.End(); device.SetRenderTarget(null);
            using var file = File.Create("Performance/Temporary/Reports/RovaLayeredCore/BeamSurfaceHead.png");
            sheet.SaveAsPng(file, 1600, 800);
        }
        finally { foreach (var capture in captures) capture.Dispose(); beam.Projectile.active = false; }
    }
}
