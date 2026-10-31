using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.GameContent.Shaders;
using Terraria.GameContent.Liquid;
using Terraria.Graphics.Shaders;

internal static partial class WaterSummonFieldGpuTests
{
    private static void CheckPersistentRippleGpu(GraphicsDevice device, SpriteBatch batch, ContentManager content,
        ContentManager shaders, WaterShaderData water, Func<Color[]> step, Func<Texture2D, Asset<Texture2D>> asset,
        RenderTarget2D target)
    {
        string output = "Performance/Temporary/Reports/WaterSummonPersistentRings";
        Directory.CreateDirectory(output);
        Type type = typeof(WaterShaderData);
        void Set(string name, object value) => type.GetField(name, All).SetValue(water, value);
        Texture2D Waves() => (Texture2D)type.GetField("_distortionTarget", All).GetValue(water);
        void Save(Texture2D texture, string name)
        { using var file = File.Create(Path.Combine(output, name + ".png")); texture.SaveAsPng(file, texture.Width, texture.Height); }
        var pulse = new WaterSummonPulseRipples(); pulse.Load();
        typeof(WaterSummonPulseRipples).GetMethod("PrepareGraphics", All).Invoke(null, null);
        var start = typeof(WaterSummonPulseRipples).GetMethod("Start", All);
        using var source = new Texture2D(device, 800, 640);
        var scene = new Color[800 * 640];
        for (int y = 0; y < 640; y++)
        for (int x = 0; x < 800; x++)
        {
            int cellX = x % 100 - 50, cellY = y % 100 - 50;
            scene[y * 800 + x] = cellX * cellX + cellY * cellY < 24 * 24
                ? new Color(100, 240, 255) : new Color(10, 35, 50);
        }
        source.SetData(scene); Save(source, "Unrefracted");
        using var mask = new Texture2D(device, 800, 640);
        mask.SetData(Enumerable.Repeat(Color.White * .6f, scene.Length).ToArray());
        var screen = new ScreenShaderData(new Ref<Effect>(shaders.Load<Effect>("ScreenShader")), "FilterWaterDistortion")
            .UseImage(content.Load<Texture2D>("Images/Misc/noise"), 0)
            .UseImage(mask, 2, SamplerState.PointClamp).UseIntensity(1).UseTargetPosition(Vector2.Zero);
        void Render(string name, float time)
        {
            device.SetRenderTarget(target); device.Clear(Color.Black);
            batch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend);
            screen.UseImage(Waves(), 1).UseProgress(time).Apply();
            batch.Draw(source, Vector2.Zero, Color.White); batch.End(); device.SetRenderTarget(null);
            for (int i = 0; i < 8; i++) device.Textures[i] = null;
            Save(target, name);
        }
        LiquidRenderer originalRenderer = LiquidRenderer.Instance;
        var renderer = (LiquidRenderer)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(LiquidRenderer));
        typeof(LiquidRenderer).GetField("_drawArea", All).SetValue(renderer, new Rectangle(0, 0, 50, 40));
        typeof(LiquidRenderer).GetField("_waveMask", All).SetValue(renderer, new Color[50 * 40]);
        var viscosityMasks = new Texture2D[3];
        Set("_viscosityMaskChain", viscosityMasks); Set("_activeViscosityMask", 0);
        try
        {
            LiquidRenderer.Instance = renderer;
            Main.screenPosition = Vector2.Zero; Main.offScreenRange = 0; Main.WaveQuality = 3;
            Set("_clearNextFrame", true); Set("_rippleQueueCount", 0); Set("_lastDistortionDrawOffset", Vector2.Zero);
            Set("_usePlayerWaves", false); Set("_useNPCWaves", false); Set("_useProjectileWaves", false);
            Set("_useViscosityFilter", true); Set("_useCustomWaves", true); Set("_useRippleWaves", true);
            step(); Render("Neutral", 0);
            for (int tick = 1; tick <= 1800; tick++)
            {
                if (tick <= 900 && tick % 150 == 1)
                    start.Invoke(null, new object[] { new Projectile { Center = new Vector2(400, 310), active = true } });
                pulse.PostUpdateEverything();
                Color[] pixels = step();
                if (new[] { 1, 75, 149, 900, 1080, 1800 }.Contains(tick))
                {
                    long energy = pixels.Sum(p => (long)Math.Abs(p.R - 128) + Math.Abs(p.G - 128));
                    int redPeak = pixels.Max(p => Math.Abs(p.R - 128));
                    Console.WriteLine($"Continuous ripple diagnostic: tick={tick}, energy={energy}, heightPeak={redPeak}, peak={pixels.Max(p => Math.Max(Math.Abs(p.R - 128), Math.Abs(p.G - 128)))}");
                    Save(Waves(), "Wave" + tick); Render("Scene" + tick, tick / 60f);
                    if (tick == 75) Check(redPeak > 10, "continuous front still produces a travelling native wave after the source finishes");
                    if (tick == 1800) Check(redPeak <= 4, "long-running pulse simulation settles to native quantization noise without strong stationary waves");
                }
            }
        }
        finally
        {
            pulse.Unload(); LiquidRenderer.Instance = originalRenderer;
            foreach (Texture2D texture in viscosityMasks) texture?.Dispose();
            Set("_useViscosityFilter", false);
        }
    }
}
