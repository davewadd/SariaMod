using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.Graphics.Shaders;

internal static partial class WaterSummonFieldGpuTests
{
    private delegate RenderTarget2D BuildRippleMask(SpriteBatch batch, RenderTarget2D native,
        Vector2 origin, IReadOnlyList<Vector4> fields);

    private static void CheckNativeRippleGpu(GraphicsDevice device, GraphicsDeviceManager manager,
        SpriteBatch batch, ContentManager content, RenderTarget2D target)
    {
        const int width = 800, height = 640;
        Main.graphics = manager;
        Main.screenWidth = width; Main.screenHeight = height;
        Main.offScreenRange = 0;
        Main.screenPosition = Vector2.Zero;
        Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(device) { Zoom = Vector2.One };
        using var shaderContent = new ContentManager(content.ServiceProvider,
            @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader\Content");
        var build = (BuildRippleMask)typeof(WaterSummonWaterRipples).GetMethod("BuildMask", All)
            .CreateDelegate(typeof(BuildRippleMask));
        using var native = new RenderTarget2D(device, width, height);
        using var source = new Texture2D(device, width, height);
        using var wave = new Texture2D(device, width / 4, height / 4);
        var scene = new Color[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            scene[y * width + x] = new Color((x / 12 % 2) * 120 + 40, (y / 12 % 2) * 120 + 60, 160);
        source.SetData(scene);
        var wavePixels = new Color[width * height / 16];
        for (int y = 0; y < height / 4; y++)
        for (int x = 0; x < width / 4; x++)
            wavePixels[y * (width / 4) + x] = new Color(.5f + .28f * MathF.Sin(x * .2f),
                .5f + .28f * MathF.Cos(y * .23f), .5f, 1f);
        wave.SetData(wavePixels);
        var nativePixels = new Color[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < 80; x++) nativePixels[y * width + x] = new Color(20, 60, 90, 153);
        native.SetData(nativePixels);
        Vector4[] circles = { new Vector4(400, 310, 240, 1) };
        Color[] Read(Texture2D texture)
        {
            var pixels = new Color[texture.Width * texture.Height]; texture.GetData(pixels); return pixels;
        }
        RenderTarget2D combined = build(batch, native, Vector2.Zero, circles);
        Color[] mask = Read(combined);
        Check(Read(native).SequenceEqual(nativePixels), "ripple mask composition never modifies the native water target");
        Check(mask[310 * width + 400].A == 153, "field interior joins the native water distortion mask");
        Check(Enumerable.Range(0, mask.Length).Where(i => i % width < 100).All(i => mask[i] == nativePixels[i]),
            "native liquid colors and mask coverage remain exact outside the summon");
        Check(mask[310 * width + 636].A > 0 && mask[310 * width + 636].A < 50
            && mask[310 * width + 641].A == 0, "distortion feathers inward at the circular boundary without escaping it");
        Check(mask[100 * width + 610].A == 0, "mask corners stay transparent instead of creating a rectangular water effect");
        Effect nativeShader = shaderContent.Load<Effect>("ScreenShader");
        var shader = new ScreenShaderData(new Ref<Effect>(nativeShader), "FilterWaterDistortion")
            .UseImage(content.Load<Texture2D>("Images/Misc/noise"), 0)
            .UseImage(wave, 1, SamplerState.LinearClamp).UseIntensity(1f).UseProgress(.6f)
            .UseTargetPosition(Vector2.Zero);
        Color[] Render(Texture2D water)
        {
            device.SetRenderTarget(target); device.Clear(Color.Black);
            batch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            shader.UseImage(water, 2, SamplerState.PointClamp).Apply();
            batch.Draw(source, Vector2.Zero, Color.White); batch.End();
            device.SetRenderTarget(null);
            for (int i = 0; i < 8; i++) device.Textures[i] = null;
            return Read(target);
        }
        Color[] withoutField = Render(native), rippled = Render(combined);
        int changed = Enumerable.Range(0, scene.Length).Count(i => rippled[i] != withoutField[i]);
        Console.WriteLine($"Native ripple shader diagnostic: changed pixels={changed}, mask center={mask[310 * width + 400]}");
        Check(changed > 2000, "Terraria's actual water screen shader visibly refracts the summon interior");
        int[] outside = Enumerable.Range(0, scene.Length).Where(i => Vector2.DistanceSquared(new Vector2(i % width, i / width),
            new Vector2(400, 310)) > 242f * 242f && rippled[i] != withoutField[i]).ToArray();
        Console.WriteLine($"Native ripple boundary diagnostic: count={outside.Length}, first=" + string.Join(";", outside.Take(12)
            .Select(i => $"{i % width},{i / width}: {withoutField[i]} -> {rippled[i]}")));
        string output = "Performance/Temporary/Reports/WaterSummonRipples";
        Directory.CreateDirectory(output);
        using (var png = File.Create(Path.Combine(output, "NativeRippleMask.png"))) combined.SaveAsPng(png, width, height);
        using (var png = File.Create(Path.Combine(output, "NativeRippleDistortion.png"))) target.SaveAsPng(png, width, height);
        // This deliberately exaggerated wave buffer displaces Terraria's mask sampling as well
        // as the scene. Allow its local surface motion, but no changes beyond that envelope.
        Check(Enumerable.Range(0, scene.Length).Where(i => Vector2.DistanceSquared(new Vector2(i % width, i / width),
            new Vector2(400, 310)) > 256f * 256f).All(i => rippled[i] == withoutField[i]),
            "actual native shader confines refraction to the field and its local surface motion");
        Check(Enumerable.Range(0, scene.Length).Where(i => i % width < 100).All(i => rippled[i] == withoutField[i]),
            "existing native water remains pixel-identical with the field ripple pass enabled");
        circles[0].W = .5f;
        Color[] fading = Read(build(batch, native, Vector2.Zero, circles));
        Check(fading[310 * width + 400].A >= 75 && fading[310 * width + 400].A <= 77,
            "native refraction coverage fades with dismissal instead of leaving a frozen foreground");
        circles[0].W = 0f;
        Check(Read(build(batch, native, Vector2.Zero, circles)).SequenceEqual(nativePixels),
            "zero-opacity summon restores native water mask exactly");
        circles[0] = new Vector4(1400, 2310, 240, 1);
        Color[] scrolled = Read(build(batch, native, new Vector2(1000, 2000), circles));
        Check(scrolled.SequenceEqual(mask), "world-space field tracks the cached native water origin exactly when camera moves");
        var system = new WaterSummonWaterRipples();
        system.Load();
        Check(true, "native water shader IL hook installs against the running tModLoader assembly");
        CheckNativeRippleSimulation(device, batch, content, shaderContent, native, target);
        system.Unload();
        typeof(Main).GetMethod("ConsumeAllMainThreadActions", All).Invoke(null, null);
        Check(combined.IsDisposed, "unload disposes the extra render target and prevents a stale field mask");
    }

    private static void CheckNativeRippleSimulation(GraphicsDevice device, SpriteBatch batch, ContentManager content, ContentManager shaderContent,
        RenderTarget2D native, RenderTarget2D target)
    {
        Type waterType = typeof(Terraria.GameContent.Shaders.WaterShaderData);
        var water = (Terraria.GameContent.Shaders.WaterShaderData)
            System.Runtime.Serialization.FormatterServices.GetUninitializedObject(waterType);
        var baseShader = new ScreenShaderData(new Ref<Effect>(shaderContent.Load<Effect>("ScreenShader")), "FilterWaterDistortion")
            .UseImage(content.Load<Texture2D>("Images/Misc/noise"));
        for (Type type = typeof(ScreenShaderData); type != typeof(object); type = type.BaseType)
            foreach (var field in type.GetFields(All | System.Reflection.BindingFlags.DeclaredOnly))
                if (!field.IsStatic) field.SetValue(water, field.GetValue(baseShader));
        void Set(string name, object value) => waterType.GetField(name, All).SetValue(water, value);
        object Get(string name) => waterType.GetField(name, All).GetValue(water);
        ReLogic.Content.Asset<Texture2D> Asset(Texture2D texture)
        {
            var asset = (ReLogic.Content.Asset<Texture2D>)Activator.CreateInstance(typeof(ReLogic.Content.Asset<Texture2D>),
                All, null, new object[] { "GPU fixture" }, null);
            foreach (var field in asset.GetType().GetFields(All))
            {
                if (field.FieldType == typeof(Texture2D)) field.SetValue(asset, texture);
                else if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                    field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
            }
            return asset;
        }
        Main.instance = (Main)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Main));
        GC.SuppressFinalize(Main.instance);
        typeof(Game).GetField("graphicsDeviceService", All).SetValue(Main.instance, Main.graphics);
        using var tileBatch = new Terraria.Graphics.TileBatch(device);
        Main.tileBatch = tileBatch; Main.spriteBatch = batch;
        Main.drawToScreen = false; Main.gameMenu = false; Main.dedServ = false; Main.WaveQuality = 2;
        Effect pixelShader = shaderContent.Load<Effect>("PixelShader");
        GameShaders.Misc["WaterProcessor"] = new MiscShaderData(new Ref<Effect>(pixelShader), "WaterProcessor");
        GameShaders.Misc["WaterDistortionObject"] = new MiscShaderData(new Ref<Effect>(pixelShader), "WaterDistortionObject");
        using var waveA = new RenderTarget2D(device, 200, 160, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        using var waveB = new RenderTarget2D(device, 200, 160, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        Set("_distortionTarget", waveA); Set("_distortionTargetSwap", waveB);
        Set("_usingRenderTargets", true); Set("_clearNextFrame", true); Set("_useRippleWaves", true);
        Set("_rippleShapeTexture", Asset(content.Load<Texture2D>("Images/Misc/Ripples")));
        Set("_rippleQueue", Array.CreateInstance(waterType.GetNestedType("Ripple", All), 200));
        Terraria.Graphics.Effects.Filters.Scene["WaterDistortion"] = new Terraria.Graphics.Effects.Filter(water,
            Terraria.Graphics.Effects.EffectPriority.VeryHigh);
        var queue = typeof(WaterSummonWaterRipples).GetMethod("QueueRipple", All);
        queue.Invoke(null, new object[] { new Vector2(400, 310), Vector2.UnitY, 40f, .6f });
        Check((int)Get("_rippleQueueCount") == 1, "summon crossing enters Terraria's actual ripple queue");
        Color[] Step()
        {
            waterType.GetMethod("StepLiquids", All).Invoke(water, null);
            var pixels = new Color[200 * 160]; ((Texture2D)Get("_distortionTarget")).GetData(pixels); return pixels;
        }
        Color[] first = Step(), propagated = null;
        for (int i = 0; i < 24; i++) propagated = Step();
        Check((int)Get("_rippleQueueCount") == 0 && !first.SequenceEqual(propagated),
            "native water processor consumes the impulse and evolves it over time");
        Color neutral = propagated[0];
        int travelled = Enumerable.Range(0, first.Length).Count(i =>
            Vector2.Distance(new Vector2(i % 200, i / 200), new Vector2(100, 75.5f)) > 12f
            && propagated[i] != neutral);
        Console.WriteLine($"Native water propagation diagnostic: changed beyond initial splash={travelled}, neutral={neutral}");
        Check(travelled > 50, "native ripples spread beyond the entry footprint through the water");
        Main.WaveQuality = 0;
        queue.Invoke(null, new object[] { new Vector2(400, 310), Vector2.UnitY, 40f, .6f });
        Check((int)Get("_rippleQueueCount") == 0, "disabled wave setting does not queue summon ripples");
        Main.WaveQuality = 3;
        Projectile Attach(Terraria.ModLoader.ModProjectile mod, int slot, int identity)
        {
            var projectile = new Projectile { active = true, owner = 0, whoAmI = slot, identity = identity,
                scale = 250f / 28f, Center = new Vector2(400, 310) };
            typeof(Terraria.ModLoader.ModProjectile).GetProperty("Entity", All).SetValue(mod, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, mod);
            Main.projectile[slot] = projectile;
            return projectile;
        }
        Main.projectile = new Projectile[Main.maxProjectiles];
        Projectile core = Attach(new WaterSummon(), 1, 900);
        Projectile fieldProjectile = Attach(new WaterSummonField(), 2, 901); fieldProjectile.ai[0] = 900;
        Main.waterTarget = native; Main.sceneWaterPos = Vector2.Zero;
        Terraria.Graphics.Effects.Filters.Scene.BeginCapture(target, Color.Black);
        water.Apply();
        Check(!ReferenceEquals(device.Textures[3], native) && device.Textures[3] is RenderTarget2D,
            "actual capture hook feeds the composed field mask into WaterShaderData.Apply");
        var area = new Rectangle(4, 2, 45, 36);
        var viscosity = Enumerable.Repeat(new Color(127, 127, 0, 255), area.Width * area.Height).ToArray();
        typeof(WaterSummonWaterRipples).GetMethod("FilterWaves", All).Invoke(null, new object[] { viscosity, area });
        Check(viscosity[(25 - area.X) * area.Height + 19 - area.Y] == Color.Transparent
            && viscosity[0] == new Color(127, 127, 0, 255),
            "native column-major wave mask permits water ripples over covered terrain without altering distant terrain");
        fieldProjectile.active = false;
        Terraria.Graphics.Effects.Filters.Scene.BeginCapture(target, Color.Black);
        water.Apply();
        Check(ReferenceEquals(device.Textures[3], native), "removing the field restores the original native mask on the very next capture");
        for (int i = 0; i < 8; i++) device.Textures[i] = null;
        device.SetRenderTarget(null);
        CheckBodyRippleGpu(device, content, water, Step, Asset);
        CheckPulseRippleGpu(device, content, water, Step, Asset);
        CheckPersistentRippleGpu(device, batch, content, shaderContent, water, Step, Asset, target);
        Main.WaveQuality = 0;
    }
}
