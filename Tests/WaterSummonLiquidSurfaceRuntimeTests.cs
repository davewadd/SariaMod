using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Liquid;
using Terraria.Graphics;
using Terraria.ID;

internal static partial class WaterSummonDrawRuntimeTests
{
    private delegate void CornerLight(int x, int y, out VertexColors colors, float scale);
    private delegate void LiquidDraw(TileBatch batch, Texture2D texture, Vector2 position, Rectangle? source,
        VertexColors colors, Vector2 origin, float scale, SpriteEffects effects);

    private static void CheckNativeLiquidSurface()
    {
        foreach (Projectile projectile in Main.projectile) if (projectile != null) projectile.active = false;
        Projectile core = Attach(typeof(WaterSummon), 62, 300, 906);
        Projectile field = Attach(typeof(WaterSummonField), 63, 300, 907);
        core.Center = field.Center = new Vector2(1608, 1608);
        field.ai[0] = core.identity; field.scale = 250f / 28f;
        var liquids = new WaterBallLiquidSystem(); liquids.OnWorldLoad();
        var system = new WaterSummonLiquidSurface();
        TileBatch oldBatch = Main.tileBatch;
        var batch = Fake<TileBatch>(); Main.tileBatch = batch;
        var renderer = Fake<LiquidRenderer>();
        renderer._liquidTextures = Enumerable.Range(0, 15).Select(i => Asset(Texture(140 + i, 1, 48, 1296))).ToArray();
        var submissions = new List<(Texture2D Texture, Vector2 At, Rectangle Source, VertexColors Colors)>();
        MethodInfo drawMethod = typeof(TileBatch).GetMethod("Draw", new[] { typeof(Texture2D), typeof(Vector2), typeof(Rectangle?),
            typeof(VertexColors), typeof(Vector2), typeof(float), typeof(SpriteEffects) });
        LiquidDraw capture = (_, texture, position, source, colors, _, _, _) => submissions.Add((texture, position, source.Value, colors));
        MethodInfo begin = typeof(TileBatch).GetMethod("Begin", Type.EmptyTypes), end = typeof(TileBatch).GetMethod("End");
        Action<TileBatch> empty = _ => { };
        MethodInfo lighting = typeof(Lighting).GetMethod("GetCornerColors", All);
        CornerLight light = (int x, int y, out VertexColors color, float scale) => color = new VertexColors(Color.White);
        Type cacheType = typeof(LiquidRenderer).GetNestedType("LiquidDrawCache", All);
        void Cache(Rectangle area, Rectangle source, byte type = 0, bool surface = false, Vector2 offset = default)
        {
            object entry = Activator.CreateInstance(cacheType);
            foreach (var value in new (string Name, object Value)[] { ("IsVisible", true), ("SourceRectangle", source),
                ("Type", type), ("IsSurfaceLiquid", surface), ("Opacity", 1f), ("LiquidOffset", offset) })
                cacheType.GetField(value.Name, All).SetValue(entry, value.Value);
            Array data = Array.CreateInstance(cacheType, 2); data.SetValue(entry, 0);
            typeof(LiquidRenderer).GetField("_drawCache", All).SetValue(renderer, data);
            typeof(LiquidRenderer).GetField("_drawArea", All).SetValue(renderer, area);
            typeof(LiquidRenderer).GetField("_animationFrame", All).SetValue(renderer, 5);
        }
        Vector2 drawOffset = new Vector2(-1463, -1491);
        void Draw(int style = 0, bool background = false, float alpha = 1f)
        { submissions.Clear(); renderer.Draw(Main.spriteBatch, drawOffset, style, alpha, background); }
        HookEndpointManager.Add(drawMethod, capture); HookEndpointManager.Add(begin, empty);
        HookEndpointManager.Add(end, empty); HookEndpointManager.Add(lighting, light);
        try
        {
            system.Load();
            foreach (int style in new[] { 0, 13, 14 })
            foreach (bool background in new[] { false, true })
            {
                Cache(new Rectangle(100, 100, 1, 1), new Rectangle(16, 0, 16, 16), surface: true);
                Draw(style, background, .65f);
                Check(submissions.Count == 1 && submissions[0].Source == new Rectangle(16, 448, 16, 16)
                    && submissions[0].Texture == renderer._liquidTextures[style].Value,
                    $"actual native liquid draw replaces submerged surface with its own animated interior, style={style}, background={background}");
                Check(submissions[0].At == new Vector2(1600, 1600) + drawOffset
                    && submissions[0].Colors.TopLeftColor.A == 0
                    && submissions[0].Colors.BottomLeftColor.A == (byte)(255 * (background ? 1f : .6f) * .65f),
                    "native surface replacement preserves render-target offset, lighting and style transition opacity");
            }
            Cache(new Rectangle(100, 100, 1, 1), new Rectangle(0, 16, 12, 8), offset: new Vector2(4, 7)); Draw(14);
            Check(submissions.Count == 1 && submissions[0].Source == new Rectangle(16, 448, 12, 8)
                && submissions[0].At == new Vector2(1604, 1607) + drawOffset,
                "curved and partial-height native side edges retain their dimensions and liquid offsets");
            Cache(new Rectangle(100, 100, 1, 1), new Rectangle(16, 48, 16, 16)); Draw(14);
            Check(submissions.Count == 1 && submissions[0].Source.Y == 448, "ordinary liquid body pixels are not double drawn or faded");
            Cache(new Rectangle(100, 100, 1, 1), new Rectangle(16, 0, 16, 16), type: 1); Draw();
            Check(submissions.Count == 1 && submissions[0].Texture == renderer._liquidTextures[1].Value && submissions[0].Source.Y == 400,
                "actual lava type remains untouched even during a water-style draw pass");
            Cache(new Rectangle(100, 100, 1, 1), new Rectangle(16, 0, 16, 16), type: 2); Draw(14);
            Check(submissions.Count == 1 && submissions[0].Texture == renderer._liquidTextures[11].Value && submissions[0].Source.Y == 448,
                "honey surface blends using honey artwork rather than replacing it with blue water");

            field.Center = new Vector2(1830, 1608);
            Cache(new Rectangle(100, 100, 1, 1), new Rectangle(16, 0, 16, 16)); Draw(14);
            Check(submissions.Count == 2 && submissions[0].Colors.BottomLeftColor.A < submissions[0].Colors.BottomRightColor.A
                && submissions[1].Colors.TopLeftColor.A > submissions[1].Colors.TopRightColor.A,
                "circle crossing crossfades within the native tile rather than hiding whole tile columns");
            byte rightJoin = submissions[0].Colors.BottomRightColor.A;
            Cache(new Rectangle(101, 100, 1, 1), new Rectangle(16, 0, 16, 16)); Draw(14);
            Check(submissions[0].Colors.BottomLeftColor.A == rightJoin, "adjacent native tiles agree exactly on the blend at their shared edge");
            field.Center = new Vector2(1608, 1608);
            typeof(WaterBall).GetField("expirationStarted", All).SetValue(field.ModProjectile, true);
            typeof(WaterBall).GetField("expirationTimer", All).SetValue(field.ModProjectile, 21);
            Cache(new Rectangle(100, 100, 1, 1), new Rectangle(16, 0, 16, 16)); Draw();
            Check(submissions.Count == 2 && Math.Abs(submissions[0].Colors.BottomLeftColor.A - submissions[1].Colors.BottomLeftColor.A) <= 1,
                "native waterline returns gradually with the field dismissal opacity");
            field.active = false; Draw(14);
            Check(submissions.Count == 1 && submissions[0].Source.Y == 400, "dismissed field leaves no stale native-waterline suppression");
            field.active = true;
            typeof(WaterBall).GetField("expirationStarted", All).SetValue(field.ModProjectile, false);
            CheckLegacyLiquidSurface(field);
        }
        finally
        {
            system.Unload();
            HookEndpointManager.Remove(lighting, light); HookEndpointManager.Remove(end, empty);
            HookEndpointManager.Remove(begin, empty); HookEndpointManager.Remove(drawMethod, capture);
            Main.tileBatch = oldBatch; core.active = field.active = false; liquids.OnWorldUnload();
        }
    }

    private static void CheckLegacyLiquidSurface(Projectile field)
    {
        var oldAssets = TextureAssets.Liquid;
        Vector2 oldScreen = Main.screenPosition;
        int oldWidth = Main.screenWidth, oldHeight = Main.screenHeight;
        bool oldDirect = Main.drawToScreen;
        MethodInfo brightness = typeof(Lighting).GetMethod("Brightness", new[] { typeof(int), typeof(int) });
        MethodInfo getColor = typeof(Lighting).GetMethod("GetColor", new[] { typeof(int), typeof(int) });
        Func<int, int, float> bright = (_, _) => 1f;
        Func<int, int, Color> light = (_, _) => Color.White;
        HookEndpointManager.Add(brightness, bright); HookEndpointManager.Add(getColor, light);
        try
        {
            TextureAssets.Liquid = Enumerable.Range(0, 15).Select(i => Asset(Texture(180 + i, 1, 270, 20))).ToArray();
            Main.screenPosition = new Vector2(1552, 1552); Main.screenWidth = Main.screenHeight = 128; Main.drawToScreen = true;
            for (int x = 95; x < 112; x++)
            for (int y = 95; y < 112; y++) Main.tile[x, y].ClearEverything();
            for (int x = 97; x <= 105; x++)
            for (int y = 100; y <= 106; y++) Main.tile[x, y].LiquidAmount = 255;
            Main.wFrame = 1f; Main.gfxQuality = 1f;
            Main main = Fake<Main>();
            foreach (int style in new[] { 0, 13, 14 })
            {
                commands.Clear(); Main.drewLava = false;
                main.oldDrawWater(true, style, .65f);
                Check(commands.Count > 0 && commands.All(command => command.Kind == 180 + style && command.SourceY >= .2f),
                    "real legacy draw removes the covered waterline using the original style texture, style=" + style);
            }
            field.active = false; commands.Clear(); Main.drewLava = false;
            main.oldDrawWater(true, 14, 1f);
            Check(commands.Any(command => command.SourceY < .2f), "legacy waterline restores after field removal");
            Check(Main.tile[100, 100].LiquidAmount == 255 && !Main.tile[100, 100].HasTile,
                "native and modded surface blending preserves world liquid and tile data");
        }
        finally
        {
            HookEndpointManager.Remove(getColor, light); HookEndpointManager.Remove(brightness, bright);
            TextureAssets.Liquid = oldAssets; Main.screenPosition = oldScreen; Main.drawToScreen = oldDirect;
            Main.screenWidth = oldWidth; Main.screenHeight = oldHeight;
            for (int x = 95; x < 112; x++)
            for (int y = 95; y < 112; y++) Main.tile[x, y].ClearEverything();
        }
    }
}
