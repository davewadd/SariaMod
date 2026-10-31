using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using ReLogic.Graphics;
using SariaMod.MusicChanges;
using SariaMod.UI;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.UI.Gamepad;
using GameMain = Terraria.Main;

internal static class SariaMusicBoxVolumeSettingsGpuTests
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static void Run(string install)
    {
        string native = Path.Combine(install, "Libraries", "Native", "Windows");
        Environment.SetEnvironmentVariable("PATH", native + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
        Environment.SetEnvironmentVariable("FNA3D_FORCE_DRIVER", "D3D11");
        Environment.SetEnvironmentVariable("SDL_AUDIODRIVER", "dummy");
        NativeLibrary.SetDllImportResolver(typeof(Game).Assembly, (name, assembly, search) =>
        {
            string path = Path.Combine(native, Path.GetFileNameWithoutExtension(name) + ".dll");
            return File.Exists(path) ? NativeLibrary.Load(path) : IntPtr.Zero;
        });

        // Creating the device leaves this test window hidden.
        using var game = new Game();
        using var manager = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = 900, PreferredBackBufferHeight = 430 };
        ((IGraphicsDeviceManager)manager).CreateDevice();
        GraphicsDevice device = manager.GraphicsDevice;
        using var batch = new SpriteBatch(device);
        using var content = new ContentManager(game.Services, @"C:\Program Files (x86)\Steam\steamapps\common\Terraria\Content");
        TextureAssets.ColorBar = Asset(content.Load<Texture2D>("Images/ColorBar"));
        TextureAssets.ColorBlip = Asset(content.Load<Texture2D>("Images/ColorBlip"));
        TextureAssets.ColorSlider = Asset(content.Load<Texture2D>("Images/ColorSlider"));
        using var highlight = new Texture2D(device, 1, 1);
        highlight.SetData(new[] { Color.White });
        TextureAssets.ColorHighlight = Asset(highlight);
        FontAssets.MouseText = Asset(content.Load<DynamicSpriteFont>("Fonts/Mouse_Text"));
        FontAssets.DeathText = Asset(content.Load<DynamicSpriteFont>("Fonts/Death_Text"));
        GameMain.spriteBatch = batch;
        GameMain.screenWidth = 900;
        GameMain.screenHeight = 430;
        GameMain.mouseLeft = false;
        GameMain.mouseX = -100;
        GameMain.mouseY = -100;
        Array.Fill(IngameOptions.rightScale, 1f);
        IngameOptions.rightLock = -1;
        IngameOptions.notBar = false;
        typeof(IngameOptions).GetField("_canConsumeHover", All).SetValue(null, true);

        using var target = new RenderTarget2D(device, 900, 430, false, SurfaceFormat.Color, DepthFormat.None);
        device.SetRenderTarget(target);
        device.Clear(new Color(28, 36, 62));
        batch.Begin();
        Vector2 anchor = new Vector2(550, 25);
        Vector2 offset = new Vector2(0, 35);
        IngameOptions.DrawRightSide(batch, "Ambient 100%", 3, anchor, offset, 1f, 1f);
        IngameOptions.valuePosition.X = 850;
        IngameOptions.valuePosition.Y -= 3f;
        IngameOptions.DrawValueBar(batch, 1f, 1f);
        float ambientLeft = IngameOptions.valuePosition.X;
        SariaMusicBoxVolumeSystem.Volume = 0.6f;
        var draw = (Func<SpriteBatch, int, Vector2, Vector2, float, float, float, int>)typeof(SariaMusicBoxVolumeSettings)
            .GetMethod("DrawIngameSlider", All).CreateDelegate(typeof(Func<SpriteBatch, int, Vector2, Vector2, float, float, float, int>));
        int nextRow = draw(batch, 4, anchor, offset, 1f, 1f, 1.001f);
        Check(nextRow == 5 && IngameOptions.valuePosition.X == ambientLeft,
            "new in-game slider occupies one row and aligns with the native Ambient bar");
        float boxY = IngameOptions.valuePosition.Y;
        float menuBarLeft = GameMain.screenWidth / 2f - 3f - TextureAssets.ColorBar.Value.Width;
        IngameOptions.valuePosition = new Vector2(menuBarLeft, 262);
        GameMain.menuMode = 26;
        typeof(SariaMusicBoxVolumeSettings).GetMethod("DrawMenuSlider", All).Invoke(null, null);
        Check(IngameOptions.valuePosition.X == menuBarLeft && IngameOptions.valuePosition.Y == 292,
            "main-menu slider aligns with the native audio bars and uses the next row");
        batch.End();
        string output = "Performance/Temporary/Reports/SariaMusicBoxVolumeSettings.png";
        using (var file = File.Create(output)) target.SaveAsPng(file, 900, 430);

        // Exercise real native bar hit-testing while the production slider is locked for dragging.
        GameMain.mouseLeft = true;
        IngameOptions.rightLock = 4;
        IngameOptions.notBar = false;
        GameMain.mouseX = (int)ambientLeft + 5;
        GameMain.mouseY = (int)boxY;
        IngameOptions.valuePosition.X = ambientLeft;
        batch.Begin();
        draw(batch, 4, anchor, offset, 1f, 1f, 1.001f);
        batch.End();
        Check(SariaMusicBoxVolumeSystem.Volume == 0f, "dragging the Music Boxes bar to its left endpoint mutes boxes");

        PlayerInput.GamepadThumbstickLeft = new Vector2(1f, 0f);
        typeof(PlayerInput).GetField("_currentProfile", All).SetValue(null, new PlayerInputProfile("music-box-settings-test"));
        UILinkPointNavigator.Shortcuts.OPTIONS_BUTTON_SPECIALFEATURE = 100;
        float music = GameMain.musicVolume;
        typeof(SariaMusicBoxVolumeSettings).GetMethod("HandleGamepadSlider", All).Invoke(null, new object[] { null });
        Check(SariaMusicBoxVolumeSystem.Volume > 0f && GameMain.musicVolume == music,
            "gamepad adjustment changes only Music Boxes volume");
        Console.WriteLine("Passed 4 native settings rendering, alignment, mouse mute, and gamepad checks. Capture: " + output);
        SariaMusicBoxVolumeMenuRuntimeTests.Run(content, device, batch, manager);
    }

    private static Asset<T> Asset<T>(T value) where T : class
    {
        var asset = (Asset<T>)Activator.CreateInstance(typeof(Asset<T>), All, null, new object[] { "music-box-settings-test" }, null);
        foreach (FieldInfo field in asset.GetType().GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(T)) field.SetValue(asset, value);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        return asset;
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + description);
        Console.WriteLine("PASS: " + description);
    }
}
