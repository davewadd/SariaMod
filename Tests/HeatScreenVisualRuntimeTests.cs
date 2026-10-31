using System;
using System.Collections.Generic;
using System.Reflection;
using SariaMod.TileGlow;
using Terraria;
using Terraria.UI;

internal static class HeatScreenVisualRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic;
    private static int checks;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: heat screen visuals: " + message);
        checks++;
    }

    public static void Run()
    {
        checks = 0;
        var mask = (Func<float, float, float>)typeof(HeatScreenVisuals)
            .GetMethod("EdgeOpacity", Hidden).CreateDelegate(typeof(Func<float, float, float>));
        FieldInfo intensity = typeof(TileHeatManager).GetField("localScreenHeatIntensity", Hidden);
        PropertyInfo alpha = typeof(TileHeatManager).GetProperty("ScreenHeatVignetteAlpha", Hidden);
        float savedIntensity = (float)intensity.GetValue(null);
        bool savedServer = Main.dedServ, savedMenu = Main.gameMenu, savedMap = Main.mapFullscreen;
        int savedPlayer = Main.myPlayer;
        Player[] savedPlayers = Main.player;
        var renderer = new HeatScreenVisuals();
        try
        {
            Check(mask(0f, 0f) == 0f && mask(0.3f, 0.2f) == 0f,
                "central play area stays clear");
            Check(mask(1f, 0f) == 1f && mask(0f, 1f) == 1f && mask(1f, 1f) == 1f,
                "side edges and corners reach the deep tint");
            bool bounded = true, symmetric = true, continuous = true;
            for (int y = 0; y <= 32; y++)
            for (int x = 0; x <= 32; x++)
            {
                float nx = x / 32f, ny = y / 32f;
                float value = mask(nx, ny);
                bounded &= float.IsFinite(value) && value >= 0f && value <= 1f;
                symmetric &= Math.Abs(value - mask(-nx, ny)) < 0.000001f
                    && Math.Abs(value - mask(nx, -ny)) < 0.000001f
                    && Math.Abs(value - mask(ny, nx)) < 0.000001f;
                continuous &= Math.Abs(value - mask(nx + 0.0001f, ny)) < 0.001f;
            }
            Check(bounded, "all screen samples stay within the opacity budget");
            Check(symmetric, "all edges share a symmetric rounded envelope");
            Check(continuous, "edge gradient has no sharp cutoff");
            Check(mask(0.65f, 0f) > 0.3f && mask(0.65f, 0f) < 0.5f,
                "wide gradient falls well below perimeter opacity");
            Check(mask(0.3801f, 0f) < 0.000001f && 1f - mask(0.9999f, 0f) < 0.000001f,
                "both gradient endpoints approach zero slope");

            intensity.SetValue(null, 1f);
            float maximum = (float)alpha.GetValue(null);
            Check(Math.Abs(maximum - 0.38f) < 0.000001f,
                "edge cap is deeper than the former 21 percent uniform tint");
            intensity.SetValue(null, 0.25f);
            Check(Math.Abs((float)alpha.GetValue(null) - maximum * 0.25f) < 0.000001f,
                "opacity follows the existing smoothed heat directly");
            intensity.SetValue(null, 2f);
            Check((float)alpha.GetValue(null) == maximum, "opacity cannot exceed its cap");
            intensity.SetValue(null, -1f);
            Check((float)alpha.GetValue(null) == 0f, "opacity cannot become negative");
            Check(Math.Abs((float)typeof(TileHeatManager)
                .GetField("MaximumHeatDistortionIntensity", Hidden).GetRawConstantValue() - 2.15f) < 0.000001f,
                "existing distortion gains a moderate multiplier increase");

            Main.player = new Player[Main.maxPlayers + 1];
            Main.player[0] = new Player { active = true };
            Main.myPlayer = 0;
            Main.dedServ = Main.gameMenu = Main.mapFullscreen = false;
            intensity.SetValue(null, 0.5f);
            var original = new LegacyGameInterfaceLayer("Test: Interface", () => true, InterfaceScaleType.UI);
            var layers = new List<GameInterfaceLayer> { original };
            renderer.ModifyInterfaceLayers(layers);
            Check(layers.Count == 2 && layers[0].Name == "SariaMod: Heat Vignette" && layers[1] == original,
                "vignette is inserted behind existing interface artwork");
            GameInterfaceLayer cached = layers[0];
            layers.Clear(); renderer.ModifyInterfaceLayers(layers);
            Check(layers.Count == 1 && ReferenceEquals(cached, layers[0]),
                "interface layer is cached between frames");
            Check(typeof(HeatScreenVisuals).GetField("vignetteTexture",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(renderer) == null,
                "interface setup does not create graphics resources");

            Main.mapFullscreen = true; layers.Clear(); renderer.ModifyInterfaceLayers(layers);
            Check(layers.Count == 0, "fullscreen map is not tinted");
            Main.mapFullscreen = false; Main.gameMenu = true; renderer.ModifyInterfaceLayers(layers);
            Check(layers.Count == 0, "game menu is not tinted");
            Main.gameMenu = false; Main.dedServ = true; renderer.ModifyInterfaceLayers(layers);
            Check(layers.Count == 0, "dedicated server has no screen layer");
            Main.dedServ = false; Main.player[0].active = false; renderer.ModifyInterfaceLayers(layers);
            Check(layers.Count == 0, "inactive player has no screen layer");
            Main.player[0].active = true; intensity.SetValue(null, 0f); renderer.ModifyInterfaceLayers(layers);
            Check(layers.Count == 0, "zero heat adds no layer");
            renderer.Unload();
            Check(typeof(HeatScreenVisuals).GetField("vignetteLayer",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(renderer) == null,
                "unload releases cached interface references without graphics initialization");
            Console.WriteLine($"Completed {checks} heat screen visual checks (headless mask, opacity, and interface lifecycle).");
        }
        finally
        {
            intensity.SetValue(null, savedIntensity);
            Main.player = savedPlayers; Main.myPlayer = savedPlayer;
            Main.dedServ = savedServer; Main.gameMenu = savedMenu; Main.mapFullscreen = savedMap;
        }
    }
}
