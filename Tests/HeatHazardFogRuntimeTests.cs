using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.UI;

internal static class HeatHazardFogRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static int checks;
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: connected heat band: " + message);
        checks++;
    }
    public static void Run()
    {
        checks = 0;
        var falloff = typeof(TileHeatManager).GetMethod("HeatBandFalloff", All).CreateDelegate<Func<float, float, float>>();
        var tint = typeof(HeatHazardFogRenderer).GetMethod("BandTint", All).CreateDelegate<Func<float, uint, Color>>();
        Check(falloff(0f, 0f) == 1f && falloff(16f, 16f) == 0f, "outer band reaches zero without a minimum brightness floor");
        Check(falloff(8f, -8f) == 0f && falloff(4f, -4f) == 0.5f, "inner side feathers into the restored terrain body");
        Check(falloff(8f, 8f) == 0.5f, "outward fade uses a smooth shared profile");
        Check(falloff(float.NaN, 0f) == 0f && falloff(0f, float.NaN) == 0f, "nonfinite geometry is transparent");
        bool bounded = true, smooth = true, monotone = true; float last = 1f;
        for (int i = 0; i <= 1600; i++)
        {
            float value = falloff(i / 100f, i / 100f);
            bounded &= value >= 0f && value <= 1f;
            monotone &= value <= last;
            smooth &= Math.Abs(value - last) < 0.001f;
            last = value;
        }
        Check(bounded && monotone, "band has no radial center lobes or bright secondary rings");
        Check(smooth && falloff(15.99f, 15.99f) < 0.00001f, "feather ends continuously without the original contour cutoff");
        Color red = tint(1f, 0u);
        Check(red.R > 90 && red.R < 120 && red.G > red.B * 4 && red.R > red.G * 5 && red.A == 0,
            "continuous band restores restrained emissive lava red rather than orange cloud cores");
        Check(tint(float.NaN, 0u) == Color.Transparent && tint(-1f, 0u) == Color.Transparent,
            "invalid and empty vertices submit no light");
        Check(tint(1f, 0u) == tint(2f, 0u) && tint(1f, 0u) == tint(1f, 3600u), "strength is bounded and shared pulse loops");
        Check(typeof(HeatHazardFogRenderer).GetField("kernelTexture", All) == null
            && typeof(HeatHazardFogRenderer).GetMethod("BodyTint", All) == null, "radial texture and additive cloud core are retired");
        bool server = Main.dedServ, menu = Main.gameMenu, map = Main.mapFullscreen;
        var renderer = new HeatHazardFogRenderer();
        var layers = new List<GameInterfaceLayer>();
        var draw = (Func<bool>)typeof(HeatHazardFogRenderer).GetMethod("DrawHaze", All).CreateDelegate(typeof(Func<bool>), renderer);
        try
        {
            Main.dedServ = true; renderer.ModifyInterfaceLayers(layers);
            Check(layers.Count == 0 && draw(), "dedicated server never starts a graphics batch");
            Main.dedServ = false; Main.gameMenu = true; renderer.ModifyInterfaceLayers(layers);
            Check(layers.Count == 0 && draw(), "menu stays free of terrain band draws");
            Main.gameMenu = false; Main.mapFullscreen = true; renderer.ModifyInterfaceLayers(layers);
            Check(layers.Count == 0 && draw(), "fullscreen map is not overlaid");
            FieldInfo layer = typeof(HeatHazardFogRenderer).GetField("hazeLayer", All);
            layer.SetValue(renderer, new LegacyGameInterfaceLayer("test", () => true, InterfaceScaleType.Game));
            renderer.OnWorldUnload(); renderer.Unload();
            Check(layer.GetValue(renderer) == null, "unload owns no texture or deferred graphics cleanup");
        }
        finally { Main.dedServ = server; Main.gameMenu = menu; Main.mapFullscreen = map; }
        Console.WriteLine($"Completed {checks} connected heat-band profile and lifecycle checks (no GPU).");
    }
}
