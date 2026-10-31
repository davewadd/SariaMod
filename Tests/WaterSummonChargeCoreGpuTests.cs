using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

internal static partial class WaterSummonFieldGpuTests
{
    private static Asset<Texture2D> ChargeAsset(Texture2D texture)
    {
        var asset = (Asset<Texture2D>)Activator.CreateInstance(typeof(Asset<Texture2D>), All, null,
            new object[] { "charge-formation-fixture" }, null);
        foreach (var field in asset.GetType().GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(Texture2D)) field.SetValue(asset, texture);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        return asset;
    }

    private static void CheckChargeCoreFormation(GraphicsDevice device, SpriteBatch batch, Texture2D body, Texture2D pixel)
    {
        var oldBody = TextureAssets.Projectile[300];
        var oldPixel = TextureAssets.MagicPixel;
        var oldBatch = Main.spriteBatch;
        var oldScreen = Main.screenPosition;
        var oldRand = Main.rand;
        bool oldServer = Main.dedServ;
        Type registration = typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(WaterBall));
        object oldRegistration = registration.GetProperty("Instance", All).GetValue(null);
        var content = new WaterBall();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(content, new Projectile { type = 300 });
        Type type = typeof(WaterBall).Assembly.GetType("SariaMod.Items.Sapphire.WaterSummonChargeCore", true);
        object formation = Activator.CreateInstance(type, true);
        var update = type.GetMethod("Update", All);
        var drawBase = type.GetMethod("DrawBase", All);
        var drawFront = type.GetMethod("DrawForeground", All);
        using var target = new RenderTarget2D(device, 512, 512, false, SurfaceFormat.Color, DepthFormat.None);
        string directory = "Performance/Temporary/Reports/WaterSummonGradualFormation";
        Directory.CreateDirectory(directory);
        var charge = new Projectile { width = 86, height = 86, Center = new Vector2(64), identity = 71 };
        try
        {
            registration.GetProperty("Instance", All).SetValue(null, content);
            TextureAssets.Projectile[300] = ChargeAsset(body);
            TextureAssets.MagicPixel = ChargeAsset(pixel);
            Main.spriteBatch = batch; Main.screenPosition = Vector2.Zero;
            Main.rand = new Terraria.Utilities.UnifiedRandom(51); Main.dedServ = false;
            Color[] Capture(string name, bool foreground)
            {
                device.SetRenderTarget(target); device.Clear(Color.Transparent);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, Matrix.CreateScale(4f));
                drawBase.Invoke(formation, new object[] { charge, batch });
                if (foreground) drawFront.Invoke(formation, new object[] { charge, batch });
                batch.End(); device.SetRenderTarget(null);
                var pixels = new Color[512 * 512]; target.GetData(pixels);
                using var file = File.Create(Path.Combine(directory, name + ".png"));
                target.SaveAsPng(file, 512, 512);
                return pixels;
            }
            for (int stage = 1; stage <= 3; stage++)
            {
                long early = 0, middle = 0, late = 0;
                for (int tick = 1; tick <= 192; tick++)
                {
                    update.Invoke(formation, new object[] { stage });
                    if (stage == 1 && (tick == 32 || tick == 72 || tick == 112))
                    {
                        Color[] building = Capture("Buildup" + tick + "Body", false);
                        Capture("Buildup" + tick + "Formation", true);
                        long alpha = building.Sum(p => (long)p.A);
                        if (tick == 32) early = alpha;
                        else if (tick == 72) middle = alpha;
                        else late = alpha;
                    }
                }
                Color[] pixels = Capture("Stage" + stage + "Body", false);
                Capture("Stage" + stage + "Formation", true);
                if (stage == 1)
                {
                    long full = pixels.Sum(p => (long)p.A);
                    Console.WriteLine($"Gradual fill GPU: alpha at ticks 32/72/112/192 = {early}/{middle}/{late}/{full}.");
                    Check(early == 0 && middle > 0 && middle < late && late < full,
                        "actual PNG fill appears after the droplets arrive and grows through multiple intermediate states");
                }
                float radius = (0.4f + (stage - 1) * 0.3f) * 18f * 4f;
                int holes = 0, cyan = 0, dark = 0;
                for (int y = 128; y < 384; y++)
                for (int x = 128; x < 384; x++)
                {
                    if (Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(256)) > radius) continue;
                    Color color = pixels[y * 512 + x];
                    if (color.A < 250) holes++;
                    if (color.G > 120) cyan++;
                    if (color.G < 120 && color.A > 250) dark++;
                }
                Console.WriteLine($"Charge fill GPU: stage={stage}, holes={holes}, light pixels={cyan}, dark pixels={dark}.");
                Check(holes == 0 && cyan > 20 && dark > 20,
                    "actual WaterBall PNG fills the charging center with both colors and no holes, stage=" + stage);
                if (stage != 3) continue;
                float[] radii = new float[180];
                for (int i = 0; i < radii.Length; i++)
                {
                    Vector2 direction = (i * MathHelper.TwoPi / radii.Length).ToRotationVector2();
                    for (float distance = 70f; distance < 128f; distance += 0.5f)
                    {
                        Vector2 point = new Vector2(256) + direction * distance;
                        if (pixels[(int)point.Y * 512 + (int)point.X].A > 200) radii[i] = distance;
                    }
                }
                Console.WriteLine($"Charge edge GPU: min radius={radii.Min()/4f:F2}, max radius={radii.Max()/4f:F2}.");
                Check(radii.Min() > 88f && radii.Max() - radii.Min() > 8f,
                    "droplet lobes define the whole outer boundary instead of a smooth circular PNG edge");
                for (int tick = 0; tick < 24; tick++) update.Invoke(formation, new object[] { stage });
                Color[] later = Capture("Stage3LaterBody", false);
                Check(!pixels.Select(p => p.A).SequenceEqual(later.Select(p => p.A)),
                    "actual charging silhouette moves as its edge droplets change shape");
            }
        }
        finally
        {
            TextureAssets.Projectile[300] = oldBody; TextureAssets.MagicPixel = oldPixel;
            registration.GetProperty("Instance", All).SetValue(null, oldRegistration);
            Main.spriteBatch = oldBatch; Main.screenPosition = oldScreen; Main.rand = oldRand; Main.dedServ = oldServer;
            device.SetRenderTarget(null);
        }
    }
}
