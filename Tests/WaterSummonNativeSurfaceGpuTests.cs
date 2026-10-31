using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.Graphics;
using Terraria.ModLoader;

internal static partial class WaterSummonFieldGpuTests
{
    private delegate void DrawNativeSurface(TileBatch batch, Texture2D texture, Vector2 position, Rectangle? source,
        VertexColors colors, Vector2 origin, float scale, SpriteEffects effects, Vector2 drawOffset, int liquidType, int frame);

    private static void CheckNativeSurfaceGpu(GraphicsDevice device, SpriteBatch batch, Texture2D nativeWater,
        RenderTarget2D target, Action<Projectile, bool> drawField)
    {
        Main.projectile = new Projectile[Main.maxProjectiles];
        Projectile Attach(ModProjectile mod, int slot, int identity)
        {
            var p = new Projectile { active = true, whoAmI = slot, identity = identity, owner = 0,
                Center = new Vector2(400, 310), scale = 250f / 28f };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, p);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, mod);
            Main.projectile[slot] = p;
            return p;
        }
        Projectile core = Attach(new WaterSummon(), 1, 901);
        core.scale = 1f;
        Projectile field = Attach(new WaterSummonField(), 2, 902); field.ai[0] = 901;
        new WaterBallLiquidSystem().OnWorldLoad();
        for (int y = 0; y < 128; y++)
        for (int x = 0; x < 128; x++)
        {
            Tile tile = Main.tile[x, y]; tile.LiquidType = 0; tile.LiquidAmount = y < 21 ? (byte)0 : (byte)255;
        }
        var drawNative = (DrawNativeSurface)typeof(WaterSummonLiquidSurface).GetMethod("DrawSurface", All).CreateDelegate(typeof(DrawNativeSurface));
        using var tiles = new TileBatch(device);
        string output = "Performance/Temporary/Reports/WaterFieldNativeSurface";
        Directory.CreateDirectory(output);
        Color[] Render(bool merge, bool showField, string name)
        {
            device.SetRenderTarget(target);
            device.Clear(new Color(56, 78, 116));
            if (showField)
            {
                batch.Begin(); drawField(field, false); batch.End();
            }
            tiles.Begin();
            for (int y = 336; y < 640; y += 16)
            for (int x = 0; x < 800; x += 16)
            {
                Rectangle source = new Rectangle(16, y == 336 ? 1280 : 48, 16, 16);
                var light = new VertexColors(Color.White * .6f);
                if (merge) drawNative(tiles, nativeWater, new Vector2(x, y), source, light, Vector2.Zero, 1f, SpriteEffects.None, Vector2.Zero, 0, 0);
                else tiles.Draw(nativeWater, new Vector2(x, y), source, light, Vector2.Zero, 1f, SpriteEffects.None);
            }
            tiles.End();
            if (showField)
            {
                batch.Begin(); drawField(field, true); batch.End();
            }
            device.SetRenderTarget(null);
            var pixels = new Color[800 * 640]; target.GetData(pixels);
            using var png = File.Create(Path.Combine(output, name + ".png")); target.SaveAsPng(png, 800, 640);
            return pixels;
        }
        Color[] original = Render(false, false, "NativeSurfaceBefore");
        Color[] merged = Render(true, false, "NativeSurfaceAfter");
        Check(Enumerable.Range(0, original.Length).Where(i => i % 800 < 140 || i % 800 > 665).All(i => original[i] == merged[i]),
            "GPU native waterline remains pixel-identical outside the field");
        Check(Enumerable.Range(250, 300).Count(x => original[337 * 800 + x] != merged[337 * 800 + x]) > 280,
            "GPU native surface stripe actually disappears beneath the field");
        Check(Enumerable.Range(352 * 800, (640 - 352) * 800).All(i => original[i] == merged[i]),
            "GPU native liquid below the transition keeps its exact original artwork and opacity");
        Color background = new Color(56, 78, 116);
        int Distance(Color color) => Math.Abs(color.R - background.R) + Math.Abs(color.G - background.G) + Math.Abs(color.B - background.B);
        int first = Distance(merged[336 * 800 + 400]), last = Distance(merged[350 * 800 + 400]);
        Console.WriteLine($"Native fill feather diagnostic: first-row contrast={first}, lower-row contrast={last}");
        Check(first < last / 3 && first < 8, "native liquid fill fades in at the join instead of leaving an opaque horizontal cut");
        Render(false, true, "CombinedBefore");
        Render(true, true, "CombinedAfter");
        field.active = false;
        Check(Render(true, false, "NativeSurfaceRestored").SequenceEqual(original),
            "GPU native waterline restores exactly after dismissing the field");
        core.active = false;
        new WaterSummonFieldOverlap().OnWorldUnload();
        typeof(Main).GetMethod("ConsumeAllMainThreadActions", All).Invoke(null, null);
    }
}
