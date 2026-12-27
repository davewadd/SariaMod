using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using ReLogic.Graphics;
using SariaMod;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.UI.Elements;
using Terraria.GameContent.UI.States;
using Terraria.GameInput;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.UI;
using Terraria.UI.Gamepad;
using GameMain = Terraria.Main;

internal static class SariaElectricDashControlsRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.Length > 0 ? args[0] : @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(install); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string install) => SariaElectricDashControlsRuntimeTests.Run(install);
}

// The game's own controls rows, with its fonts and panels. Only the row of the electric dash may be different.
internal static class SariaElectricDashControlsRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    // As wide as a row is inside the menu.
    private const int RowWidth = 527, RowHeight = 30, Gap = 5, Margin = 12;
    private const string DashRow = "SariaMod: Saria Electric Dash", OtherRow = "SariaMod: Toggle Saria Sentries";
    private static readonly Type Keybind = typeof(SariaElectricDashKeybind);
    private static int checks;

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + message);
        checks++;
    }

    private static Asset<T> Loaded<T>(T value) where T : class
    {
        var asset = (Asset<T>)Activator.CreateInstance(typeof(Asset<T>), All, null, new object[] { "electric-dash-controls-test" }, null);
        foreach (FieldInfo field in asset.GetType().GetFields(All).Where(field => !field.IsStatic))
        {
            if (field.FieldType == typeof(T)) field.SetValue(asset, value);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded")) field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        return asset;
    }

    private static ModKeybind Register(string row, string key)
    {
        var bind = (ModKeybind)FormatterServices.GetUninitializedObject(typeof(ModKeybind));
        typeof(ModKeybind).GetField("uniqueName", All).SetValue(bind, row);
        typeof(ModKeybind).GetField("defaultBinding", All).SetValue(bind, key);
        ((IDictionary)typeof(KeybindLoader).GetField("modKeybinds", All).GetValue(null))[row] = bind;
        return bind;
    }

    private static List<string> Keys(InputMode mode = InputMode.Keyboard, string row = DashRow) => PlayerInput.CurrentProfile.InputModes[mode].KeyStatus[row];
    private static string Shown => string.Join("/", Keys());
    private static bool UsesDoubleTap => (bool)Keybind.GetProperty("UsesDoubleTap", All).GetValue(null);

    // What the game does with the next button after a click on the name.
    private static void PressForRow(string key)
    {
        PlayerInput.ListenFor(DashRow, InputMode.Keyboard);
        typeof(PlayerInput).GetMethod("CheckRebindingProcessKeyboard", All).Invoke(null, new object[] { key });
    }

    private static void ClickAt(UIElement row, float part)
    {
        CalculatedStyle area = row.GetDimensions();
        var spot = new Vector2(area.X + area.Width * part, area.Y + area.Height / 2f);
        UIElement hit = row.GetElementAt(spot);
        hit.Click(new UIMouseEvent(hit, spot));
    }

    internal static void Run(string install)
    {
        string native = Path.Combine(install, "Libraries", "Native", "Windows");
        Environment.SetEnvironmentVariable("PATH", native + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
        Environment.SetEnvironmentVariable("FNA3D_FORCE_DRIVER", "D3D11");
        Environment.SetEnvironmentVariable("SDL_AUDIODRIVER", "dummy");
        NativeLibrary.SetDllImportResolver(typeof(Game).Assembly, (name, _, _) =>
        {
            string path = Path.Combine(native, Path.GetFileNameWithoutExtension(name) + ".dll");
            return File.Exists(path) ? NativeLibrary.Load(path) : IntPtr.Zero;
        });
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());

        // Creating the device leaves this test window hidden.
        using var game = new Game();
        using var manager = new GraphicsDeviceManager(game);
        ((IGraphicsDeviceManager)manager).CreateDevice();
        GraphicsDevice device = manager.GraphicsDevice;
        using var batch = new SpriteBatch(device);
        using var content = new ContentManager(game.Services, @"C:\Program Files (x86)\Steam\steamapps\common\Terraria\Content");
        TextureAssets.SettingsPanel = Loaded(content.Load<Texture2D>("Images/UI/Settings_Panel"));
        TextureAssets.SettingsPanel2 = Loaded(content.Load<Texture2D>("Images/UI/Settings_Panel_2"));
        FontAssets.ItemStack = Loaded(content.Load<DynamicSpriteFont>("Fonts/Item_Stack"));
        // The two texts of these rows, as in the English game.
        foreach ((int index, string text) in new[] { (86, "Reset to Default"), (195, "<unbound>") })
            Lang.menu[index] = (LocalizedText)Activator.CreateInstance(typeof(LocalizedText), All, null, new object[] { "LegacyMenu." + index, text }, null);
        GameMain.spriteBatch = batch;
        // The menu clamps its rows to the screen.
        GameMain.screenWidth = 1280;
        GameMain.screenHeight = 720;
        PlayerInput.CacheOriginalScreenDimensions();
        UILinkPointNavigator.Pages[UILinkPointNavigator.CurrentPage] = new UILinkPage();
        GameMain.Chroma = new ReLogic.Peripherals.RGB.ChromaEngine();
        GameMain.ChromaPainter = new ChromaHotkeyPainter();
        // No sounds.
        GameMain.dedServ = true;

        Keybind.GetProperty("Dash", All).SetValue(null, Register(DashRow, "F"));
        Register(OtherRow, "None");
        var profile = new PlayerInputProfile("electric-dash-controls-test");
        profile.Initialize(PresetProfiles.Redigit);
        typeof(PlayerInput).GetField("_currentProfile", All).SetValue(null, profile);
        foreach (string original in new[] { "Redigit's Pick" })
            PlayerInput.OriginalProfiles[original] = profile;

        var createRow = (On.Terraria.GameContent.UI.States.UIManageControls.hook_CreatePanel)Keybind.GetMethod("CreateRow", All)
            .CreateDelegate(typeof(On.Terraria.GameContent.UI.States.UIManageControls.hook_CreatePanel));
        On.Terraria.GameContent.UI.States.UIManageControls.CreatePanel += createRow;
        var menu = (UIManageControls)FormatterServices.GetUninitializedObject(typeof(UIManageControls));
        ((List<string>)typeof(UIManageControls).GetField("_ModBindings", All).GetValue(null)).AddRange(new[] { DashRow, OtherRow });
        UIElement Row(string bind, InputMode mode, int line)
        {
            UIElement row = menu.CreatePanel(bind, mode, new Color(66, 72, 68));
            row.Left.Set(Margin, 0f); row.Top.Set(Margin + line * (RowHeight + Gap), 0f);
            row.Width.Set(RowWidth, 0f); row.Height.Set(RowHeight, 0f);
            row.Recalculate();
            return row;
        }

        UIElement dash = Row(DashRow, InputMode.Keyboard, 0), other = Row(OtherRow, InputMode.Keyboard, 1);
        CheckChoices(dash);
        CheckOtherRows(other, Row);
        CheckLayout(dash, other);
        Draw(device, batch, Row);

        On.Terraria.GameContent.UI.States.UIManageControls.CreatePanel -= createRow;
        GameMain.dedServ = false;
        Keybind.GetMethod("Unload", All).Invoke(FormatterServices.GetUninitializedObject(Keybind), null);
        Check(((IDictionary)Keybind.GetField("rows", All).GetValue(null)).Count == 0 && !UsesDoubleTap, "unloading the mod lets go of the menu");
        Console.WriteLine($"PASS: {checks} electric dash controls checks.");
    }

    private static void CheckChoices(UIElement dash)
    {
        const float DoubleTapButton = 0.61f, ResetButton = 0.85f;
        Check(Shown == "" && !UsesDoubleTap, "nothing is chosen at first");
        PressForRow("Space");
        Check(Shown == "Space" && !UsesDoubleTap, "a button");
        ClickAt(dash, DoubleTapButton);
        Check(Shown == "Double Tap" && UsesDoubleTap, $"double tap replaces the button: {Shown}");
        var pressed = new TriggersSet();
        pressed.SetupKeys();
        profileKeys.Processkey(pressed, "Space", InputMode.Keyboard);
        Check(!pressed.KeyStatus[DashRow], "which does nothing any more");
        PressForRow("LeftControl");
        Check(Shown == "LeftControl" && !UsesDoubleTap, "a button replaces double tap");
        PressForRow("LeftControl");
        Check(Shown == "" && !UsesDoubleTap, "the same button again unbinds it");
        ClickAt(dash, DoubleTapButton); ClickAt(dash, DoubleTapButton);
        Check(Shown == "" && !UsesDoubleTap, "and so does double tap");
        ClickAt(dash, DoubleTapButton); ClickAt(dash, ResetButton);
        Check(Shown == "F" && !UsesDoubleTap, "the reset still works");

        // The file the game writes, and back.
        foreach (string choice in new[] { "Double Tap", "Space", "" })
        {
            Keys().Clear();
            if (choice != "") Keys().Add(choice);
            var again = new KeyConfiguration();
            again.SetupKeys();
            again.ReadPreferences(profileKeys.WritePreferences());
            Check(string.Join("/", again.KeyStatus[DashRow]) == choice, $"it is still chosen after a restart: '{choice}'");
        }

        PlayerInput.CurrentProfile.AllowEditting = false;
        ClickAt(dash, DoubleTapButton);
        Check(Shown == "", "a profile that cannot be edited stays as it is");
        PlayerInput.CurrentProfile.AllowEditting = true;
    }

    private static KeyConfiguration profileKeys => PlayerInput.CurrentProfile.InputModes[InputMode.Keyboard];

    private static void CheckOtherRows(UIElement other, Func<string, InputMode, int, UIElement> row)
    {
        Check(other.Children.Count() == 2, "the other rows are as before");
        Check(row(DashRow, InputMode.KeyboardUI, 0).Children.Count() == 2 && row(DashRow, InputMode.XBoxGamepadUI, 0).Children.Count() == 2, "and so are those for menus, where nobody dashes");
        UIElement gamepad = row(DashRow, InputMode.XBoxGamepad, 0);
        Keys().Clear();
        ClickAt(gamepad, 0.61f);
        Check(Keys(InputMode.XBoxGamepad).Single() == "Double Tap" && Shown == "", "a gamepad has its own choice");
        Keys(InputMode.XBoxGamepad).Clear();
    }

    private static void CheckLayout(UIElement dash, UIElement other)
    {
        UIElement[] parts = dash.Children.OrderBy(part => part.GetDimensions().X).ToArray();
        for (int i = 1; i < parts.Length; i++)
            Check(parts[i].GetDimensions().X > parts[i - 1].GetDimensions().X + parts[i - 1].GetDimensions().Width, "nothing in the row overlaps");
        Check(parts.Length == 3 && parts[2].GetDimensions().X == other.Children.Last().GetDimensions().X, "the reset is in line with the others");
        float Wide(string text) => FontAssets.ItemStack.Value.MeasureString(text).X * 0.8f;
        foreach (string choice in new[] { "Double Tap", "<unbound>", "LeftControl" })
            Check(8f + Wide(DashRow) + 10f + Wide(choice) + 10f < parts[0].GetDimensions().Width, $"the name and the choice fit: {choice}");
        Check(Wide("Double Tap") + 6f < parts[1].GetDimensions().Width, "and the button's text does too");
    }

    private static void Draw(GraphicsDevice device, SpriteBatch batch, Func<string, InputMode, int, UIElement> row)
    {
        const int Scale = 2;
        string[] choices = { "Space", "Double Tap", "" };
        int width = RowWidth + Margin * 2, height = Margin * 2 + (choices.Length + 1) * (RowHeight + Gap);
        using var target = new RenderTarget2D(device, width * Scale, height * Scale, false, SurfaceFormat.Color, DepthFormat.None);
        device.SetRenderTarget(target);
        device.Clear(new Color(38, 44, 52));
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, null, Matrix.CreateScale(Scale));
        row(OtherRow, InputMode.Keyboard, 0).Draw(batch);
        for (int i = 0; i < choices.Length; i++)
        {
            Keys().Clear();
            if (choices[i] != "") Keys().Add(choices[i]);
            row(DashRow, InputMode.Keyboard, i + 1).Draw(batch);
        }
        batch.End();
        device.SetRenderTarget(null);
        const string Output = "Performance/Temporary/Reports/SariaElectricDashControls.png";
        Directory.CreateDirectory(Path.GetDirectoryName(Output));
        using (FileStream file = File.Create(Output)) target.SaveAsPng(file, target.Width, target.Height);
        Console.WriteLine("Capture: " + Output);
    }
}
