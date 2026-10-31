using System;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ModLoader;

internal static partial class WaterSummonDrawRuntimeTests
{
    private sealed class WaterfallStyleFixture : ModWaterfallStyle
    {
        public override void ColorMultiplier(ref float r, ref float g, ref float b, float alpha) { r *= .75f; }
    }

    private static void CheckFieldWaterfalls()
    {
        foreach (Projectile p in Main.projectile) if (p != null) p.active = false;
        Projectile ball = Attach(typeof(WaterBall), 65, 300, 910);
        ball.Center = new Vector2(1608, 1608); ball.scale = 304f / 28f;
        var system = new WaterBallWaterfalls();
        var reads = new WaterBallLiquidReads(); reads.OnWorldLoad();
        var renderer = Fake<WaterfallManager>();
        var waterfalls = new[] { new WaterfallManager.WaterfallData { x = 100, y = 75, stopAtStep = 40 } };
        typeof(WaterfallManager).GetField("waterfalls", All).SetValue(renderer, waterfalls);
        typeof(WaterfallManager).GetField("currentMax", All).SetValue(renderer, 1);
        typeof(WaterfallManager).GetField("waterfallDist", All).SetValue(renderer, 40);
        var textures = new Asset<Texture2D>[25];
        foreach (int style in new[] { 0, 1, 14, 24 }) textures[style] = Asset(Texture(140 + style, 1, 256, 64));
        typeof(WaterfallManager).GetField("waterfallTexture", All).SetValue(renderer, textures);
        MethodInfo draw = typeof(WaterfallManager).GetMethod("DrawWaterfall", All);
        MethodInfo color = typeof(Lighting).GetMethod("GetColor", All, null, new[] { typeof(int), typeof(int) }, null);
        Func<int, int, Color> white = (_, _) => Color.White;
        MethodInfo light = typeof(Lighting).GetMethod("AddLight", All, null,
            new[] { typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) }, null);
        Action<int, int, float, float, float> noLight = (_, _, _, _, _) => { };
        MethodInfo styleGet = typeof(WaterFallStylesLoader).GetMethod("Get", All);
        var modStyle = new WaterfallStyleFixture();
        Func<WaterFallStylesLoader, int, ModWaterfallStyle> getStyle = (_, _) => modStyle;
        Vector2 oldScreen = Main.screenPosition;
        bool oldLava = Main.drewLava;
        double oldSurface = Main.worldSurface;
        HookEndpointManager.Add(color, white); HookEndpointManager.Add(light, noLight); HookEndpointManager.Add(styleGet, getStyle);
        DrawCommand[] Render(int style)
        {
            waterfalls[0].type = style; waterfalls[0].stopAtStep = 40;
            Main.drewLava = false; commands.Clear();
            draw.Invoke(renderer, new object[] { Main.spriteBatch, 0, 1f });
            return commands.ToArray();
        }
        void Pool(byte amount)
        {
            for (int x = 98; x <= 102; x++)
            for (int y = 81; y <= 116; y++)
            {
                Tile tile = Main.tile[x, y]; tile.LiquidType = 0;
                tile.LiquidAmount = y == 81 && amount > 0 ? (byte)128 : amount;
            }
        }
        try
        {
            Main.screenPosition = Vector2.Zero; Main.worldSurface = 180;
            Pool(0);
            DrawCommand[] unadapted = Render(1);
            system.Load();
            foreach (int style in new[] { 0, 1, 14, 24 })
            {
                ball.active = true; reads.OnWorldLoad();
                DrawCommand[] field = Render(style);
                float fieldEnd = field.Max(c => c.Y + c.DestinationHeight);
                ball.active = false; reads.OnWorldLoad(); Pool(255);
                DrawCommand[] native = Render(style);
                Check(field.SequenceEqual(native), "real waterfall renderer ends at field water exactly as at a native pool, style=" + style);
                Check(fieldEnd <= 1305 && fieldEnd >= 1303, "waterfall retains its artwork up to the partially filled surface cell, style=" + style);
                Pool(0);
                DrawCommand[] dry = Render(style);
                Check(dry.Max(c => c.Y + c.DestinationHeight) > 1800, "dismissal immediately restores the entire native waterfall, style=" + style);
                Console.WriteLine($"Waterfall diagnostic: style={style}, fieldEnd={fieldEnd}, fieldSegments={field.Length}, drySegments={dry.Length}.");
            }
            ball.active = true; reads.OnWorldLoad();
            foreach (int x in new[] { 91, 105, 112 })
            {
                waterfalls[0].x = x;
                float dx = x * 16 + 8 - ball.Center.X;
                float surface = ball.Center.Y - MathF.Sqrt(304 * 304 - dx * dx);
                float end = Render(1).Max(c => c.Y + c.DestinationHeight);
                Check(end >= surface - .01f && end <= surface + 1.01f,
                    $"native waterfall clips to the curved surface within its one-pixel fill precision, x={x}, surface={surface}, end={end}");
            }
            waterfalls[0].x = 125;
            DrawCommand[] beside = Render(1);
            Check(beside.Length == unadapted.Length && beside.Max(c => c.Y + c.DestinationHeight) > 1800,
                "a waterfall beside the circular field keeps its full original length");
            Check(Main.tile[100, 81].LiquidAmount == 0 && !Main.tile[100, 81].HasTile,
                "decorative waterfall contact cannot write liquid or place reaction blocks");
            system.Unload();
            waterfalls[0].x = 100;
            Check(Render(1).SequenceEqual(unadapted), "unloading restores the exact native waterfall draw sequence");
        }
        finally
        {
            system.Unload(); reads.OnWorldUnload(); ball.active = false; Pool(0);
            HookEndpointManager.Remove(color, white); HookEndpointManager.Remove(light, noLight); HookEndpointManager.Remove(styleGet, getStyle);
            Main.screenPosition = oldScreen; Main.drewLava = oldLava; Main.worldSurface = oldSurface;
        }
    }
}
