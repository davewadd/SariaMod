using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.Graphics;
using Terraria.Graphics.Light;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class WaterSummonRuntimeTests
{
    private static void CheckNativeCenterLighting()
    {
        var oldTiles = GameMain.tile;
        int oldHeight = GameMain.maxTilesY;
        bool oldServer = GameMain.dedServ, oldMenu = GameMain.gameMenu, oldMap = GameMain.mapEnabled;
        var oldMain = GameMain.instance;
        var oldView = GameMain.GameViewMatrix;
        var oldMetrics = GameMain.SceneMetrics;
        double oldSurface = GameMain.worldSurface;
        Vector2 oldScreen = GameMain.screenPosition;
        int oldWidth = GameMain.screenWidth, oldScreenHeight = GameMain.screenHeight;
        try
        {
            GameMain.dedServ = false; GameMain.gameMenu = false; GameMain.mapEnabled = false;
            GameMain.maxTilesY = 512;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
                new object[] { (ushort)256, (ushort)512 }, null);
            GameMain.worldSurface = 120;
            GameMain.screenWidth = 800; GameMain.screenHeight = 600;
            GameMain.instance = (GameMain)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GameMain));
            GameMain.GameViewMatrix = new SpriteViewMatrix(null);
            GameMain.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 800, 600));
            foreach (Type loader in new[] { typeof(TileLoader), typeof(WallLoader) })
            {
                var hook = loader.GetField("HookModifyLight", All);
                if (hook != null && hook.GetValue(null) == null)
                    hook.SetValue(null, Array.CreateInstance(hook.FieldType.GetElementType(), 0));
            }
            GameMain.SceneMetrics = new SceneMetrics();
            GameMain.tileColor = Color.White; GameMain.wallLight[0] = true;
            TimeLogger.Initialize();
            Lighting.Mode = LightMode.Color;
            Lighting.Initialize(); Lighting.Clear();
            Rectangle area = new Rectangle(80, 165, 40, 40);
            GameMain.screenPosition = area.TopLeft() * 16;
            GameMain.screenLastPosition = GameMain.screenPosition;
            GameMain.renderCount = 99;
            Vector2 center = new Vector2(100 * 16, 185 * 16);
            var field = new WaterSummonField();
            var projectile = new Projectile { active = true, Center = center, scale = 304f / 28f };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(field, projectile);
            Type lights = typeof(WaterBall).Assembly.GetType("SariaMod.Items.Sapphire.WaterSummonFieldLights", true);
            Type accentType = lights.GetNestedType("Accent", All);
            object accent = Activator.CreateInstance(accentType, true);
            void Set(string name, object value) => accentType.GetField(name, All).SetValue(accent, value);
            Set("Persistent", true); Set("Calm", true); Set("Age", 150); Set("Period", 300f);
            var emit = lights.GetMethod("EmitNativeLight", All);
            Color Render(bool addPink, bool addBlue)
            {
                Lighting.Clear();
                for (int i = 0; i < 12; i++)
                {
                    if (addPink) emit.Invoke(null, new[] { field, accent });
                    if (addBlue) Lighting.AddLight(center, new Vector3(.13f, .72f, 1.635f));
                    Lighting.LightTiles(area.Left, area.Right, area.Top, area.Bottom);
                }
                return Lighting.GetColor(104, 185);
            }
            Color dark = Render(false, false);
            Color bright = Render(true, false);
            Set("Age", 300);
            Color dim = Render(true, false);
            Set("Age", 150);
            Color mixed = Render(true, true);
            Console.WriteLine($"Native center light 64px from core: dark={dark}, peak={bright}, trough={dim}, blueMix={mixed}");
            Check(dark.R == 0 && bright.R > 40 && bright.R - bright.G >= 50 && bright.B - bright.G >= 50,
                "real Terraria lightmap carries candle-pink illumination beyond the small core");
            Check(dim.R >= 218 && dim.B >= 218 && dim.R < bright.R && mixed.R > mixed.G,
                "native center minimum reaches the previous peak of 220 red/blue at 64px and still pulses brighter");
            Check(Render(false, false).R == 0, "native lighting clears after its source stops emitting");
        }
        finally
        {
            GameMain.tile = oldTiles; GameMain.maxTilesY = oldHeight;
            GameMain.dedServ = oldServer; GameMain.gameMenu = oldMenu; GameMain.mapEnabled = oldMap;
            GameMain.instance = oldMain; GameMain.GameViewMatrix = oldView; GameMain.SceneMetrics = oldMetrics;
            GameMain.worldSurface = oldSurface; GameMain.screenPosition = oldScreen;
            GameMain.screenWidth = oldWidth; GameMain.screenHeight = oldScreenHeight;
        }
    }
}
