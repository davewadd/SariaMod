using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using ReLogic.Graphics;
using ReLogic.Utilities;
using SariaMod;
using SariaMod.Items.Strange;
using SariaMod.Items.zTalking;
using SariaMod.UI;
using Terraria;
using Terraria.Audio;
using Terraria.GameInput;
using Terraria.GameContent;
using Terraria.Graphics.Capture;
using Terraria.ID;
using Terraria.Map;
using Terraria.ModLoader;
using Terraria.UI;
using GameMain = Terraria.Main;

internal static class SariaSentryUiRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault() ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes") && !path.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(file => Path.GetFileNameWithoutExtension(file) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(args.Contains("--sentries-only")); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(bool sentriesOnly)
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        SariaSentryUiRuntimeTests.Run(sentriesOnly);
    }
}

internal static class SariaSentryUiRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type CaptureType = typeof(SariaSentryInputCapture);
    private static readonly GameTime Tick = new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    private static int checks;
    private static readonly List<SoundStyle> sounds = new();
    private delegate SlotId SoundCall(in SoundStyle style, Vector2? position);
    private delegate void BeginCall(SpriteBatch batch, SpriteSortMode mode, BlendState blend, SamplerState sampler,
        DepthStencilState depth, RasterizerState rasterizer, Effect effect, Matrix transform);

    private sealed class ProbeState : UIState
    {
        internal int RawPresses, RawHoverFrames, RawWheel, DrawMainX, DrawRawX, DrawWheel;
        internal bool ThrowOnUpdate;
        private bool leftWasDown;
        internal ProbeState()
        {
            Width.Set(1200, 0);
            Height.Set(800, 0);
        }
        public override void Update(GameTime time)
        {
            if (ThrowOnUpdate) throw new InvalidOperationException("fixture update exception");
            bool inside = PlayerInput.MouseX >= 0 && PlayerInput.MouseX < 1200
                && PlayerInput.MouseY >= 0 && PlayerInput.MouseY < 800;
            if (inside)
            {
                RawHoverFrames++;
                RawWheel += PlayerInput.ScrollWheelDelta;
                if (GameMain.mouseLeft && !leftWasDown) RawPresses++;
            }
            leftWasDown = GameMain.mouseLeft;
        }
        public override void Draw(SpriteBatch batch)
        {
            DrawMainX = GameMain.mouseX;
            DrawRawX = PlayerInput.MouseX;
            DrawWheel = PlayerInput.ScrollWheelDelta;
        }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: Saria Sentries UI: " + description);
        checks++;
        Console.WriteLine("PASS: " + description);
    }

    private static object Call(Type type, string method, params object[] values) => type.GetMethod(method, All).Invoke(null, values);
    private static T Field<T>(object instance, string name) => (T)instance.GetType().GetField(name, All).GetValue(instance);
    private static void Set(Type type, object instance, string name, object value)
    {
        FieldInfo field = type.GetField(name, All);
        if (field == null) throw new MissingFieldException(type.FullName, name + "; available scale fields: "
            + string.Join(",", type.GetFields(All).Where(f => f.Name.Contains("scale", StringComparison.OrdinalIgnoreCase)).Select(f => f.Name)));
        field.SetValue(instance, value);
    }
    private static bool Captures() => (bool)typeof(SariaSentryUISystem).GetProperty("CapturesPointer", All).GetValue(null);
    private static IDisposable Mask() => (IDisposable)Call(CaptureType, "MaskMouse");

    private static void Mouse(Point logical)
    {
        Vector2 raw = Vector2.Transform(logical.ToVector2(), GameMain.UIScaleMatrix);
        PlayerInput.MouseX = (int)raw.X;
        PlayerInput.MouseY = (int)raw.Y;
        GameMain.mouseX = logical.X;
        GameMain.mouseY = logical.Y;
        Set(typeof(PlayerInput), null, "_originalMouseX", (int)raw.X);
        Set(typeof(PlayerInput), null, "_originalMouseY", (int)raw.Y);
    }

    public static void Run(bool sentriesOnly = false)
    {
        GameMain.dedServ = false;
        GameMain.gameMenu = GameMain.hideUI = GameMain.gamePaused = false;
        GameMain.hasFocus = true;
        GameMain.myPlayer = 0;
        GameMain.screenWidth = 1920;
        GameMain.screenHeight = 1080;
        Set(typeof(GameMain), null, "_uiScaleUsed", 1f);
        Set(typeof(GameMain), null, "_uiScaleMatrix", Matrix.Identity);
        Set(typeof(PlayerInput), null, "_originalScreenWidth", 1920);
        Set(typeof(PlayerInput), null, "_originalScreenHeight", 1080);
        Set(typeof(PlayerInput), null, "MouseInModdedUI", new List<string>());
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        GameMain.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 1920, 1080));
        Player player = new Player { active = true, whoAmI = 0 };
        var settings = new SariaSentryPlayer();
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(settings, player);
        Set(typeof(Player), player, "modPlayers", new ModPlayer[] { settings });
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(SariaSentryPlayer)).GetProperty("Instance", All).SetValue(null, settings);
        var fairy = new FairyPlayer();
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(fairy, player);
        typeof(ModPlayer).GetProperty("Index", All).SetValue(fairy, (ushort)1);
        Set(typeof(Player), player, "modPlayers", new ModPlayer[] { settings, fairy });
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(FairyPlayer)).GetProperty("Instance", All).SetValue(null, fairy);
        GameMain.player[0] = player;
        GameMain.spriteBatch = (SpriteBatch)FormatterServices.GetUninitializedObject(typeof(SpriteBatch));
        GC.SuppressFinalize(GameMain.spriteBatch);

        MethodInfo soundMethod = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        SoundCall sound = (in SoundStyle style, Vector2? position) => { sounds.Add(style); return default; };
        MethodInfo beginMethod = typeof(SpriteBatch).GetMethod("Begin", new[] { typeof(SpriteSortMode), typeof(BlendState),
            typeof(SamplerState), typeof(DepthStencilState), typeof(RasterizerState), typeof(Effect), typeof(Matrix) });
        if (beginMethod == null) throw new MissingMethodException("SpriteBatch.Begin fixture signature; actual: "
            + string.Join("; ", typeof(SpriteBatch).GetMethods().Where(m => m.Name == "Begin").Select(m => m.ToString())));
        BeginCall begin = (_, _, _, _, _, _, _, _) => { };
        Action<SpriteBatch> end = _ => { };
        CaptureManager.Instance = (CaptureManager)FormatterServices.GetUninitializedObject(typeof(CaptureManager));
        var captureActive = typeof(CaptureManager).GetProperty("Active").GetMethod;
        Func<CaptureManager, bool> inactiveCapture = _ => false;
        HookEndpointManager.Add(captureActive, inactiveCapture);
        HookEndpointManager.Add(soundMethod, sound);
        HookEndpointManager.Add(beginMethod, begin);
        HookEndpointManager.Add(typeof(SpriteBatch).GetMethod("End"), end);
        MethodInfo logMethod = typeof(SariaMod.Diagnostics.SariaDebug).GetMethod("LogSilent", All);
        Action<string, string> log = (tag, message) => Console.WriteLine($"DIAGNOSTIC: {tag}: {message}");
        HookEndpointManager.Add(logMethod, log);
        var system = new SariaSentryUISystem();
        var capture = new SariaSentryInputCapture();
        system.Load();
        capture.Load();
        var panel = (SariaSentryUIPanel)typeof(SariaSentryUISystem).GetField("panel", All).GetValue(null);
        Set(typeof(SariaSentryUISystem), null, "<Visible>k__BackingField", true);
        panel.PrepareLayout();
        Console.WriteLine("Fixture executes compiled panel input, native interface/layer hooks and native zoom. Audio playback and GPU batch submission are isolated; screenshot capture is inactive.");
        Console.WriteLine("SariaMod module: " + typeof(SariaSentryUIPanel).Assembly.ManifestModule.ModuleVersionId);
        try
        {
            CheckCaptureGeometry(panel, settings);
            CheckScreenEdgePlacement(panel, settings);
            CheckMeterBarItemCapture(fairy);
            CheckMaskRestoration();
            CheckNativeInputRouting(panel);
            CheckPanelSounds(panel, settings);
            CheckTitle(panel);
            CheckSentryScrollEdges(panel, settings);
            CheckSmoothMenuScrolling();
            CheckSentryMapNumbers(panel, settings);
            CheckExistingScrollbarDrag();
            if (!sentriesOnly)
            {
                CheckTrainingButtonReadability();
                CheckTestingStaffCountControls();
                CheckTrainingCursorAndFeedback();
            }
            Console.WriteLine($"Passed {checks} Saria Sentries UI checks.");
        }
        finally
        {
            capture.Unload();
            system.Unload();
            HookEndpointManager.Remove(soundMethod, sound);
            HookEndpointManager.Remove(beginMethod, begin);
            HookEndpointManager.Remove(typeof(SpriteBatch).GetMethod("End"), end);
            HookEndpointManager.Remove(captureActive, inactiveCapture);
            HookEndpointManager.Remove(logMethod, log);
        }
    }

    private static void CheckTrainingCursorAndFeedback()
    {
        var assembly = typeof(SariaSentryUIPanel).Assembly;
        Type travel = assembly.GetType("SariaMod.SubWorlds.TrainingDimensionTravel", true);
        Type world = assembly.GetType("SariaMod.SubWorlds.TrainingDimensionWorld", true);
        Type storage = assembly.GetType("SariaMod.SubWorlds.TrainingDimensionStorage", true);
        Type overlay = assembly.GetType("SariaMod.Performance.TrainingDimensionOverlay", true);
        Type visitType = travel.GetNestedType("Visit", All);
        object priorVisit = travel.GetField("visit", All).GetValue(null);
        object priorOwner = world.GetProperty("Owner", All).GetValue(null);
        var priorWorld = GameMain.ActiveWorldFileData;
        try
        {
            Guid owner = Guid.NewGuid();
            object visit = Activator.CreateInstance(visitType, true);
            visitType.GetField("Owner", All).SetValue(visit, owner);
            Set(travel, null, "visit", visit);
            world.GetProperty("Owner", All).SetValue(null, owner);
            new Terraria.IO.WorldFileData((string)Call(storage, "WorldPath", owner), false).SetAsActive();
            Set(overlay, null, "open", false);
            Set(overlay, null, "pressLatched", true);
            Set(typeof(SariaSentryUISystem), null, "<Visible>k__BackingField", false);
            int lower = 0, own = 0, cursor = 0;
            var layers = new List<GameInterfaceLayer>
            {
                new LegacyGameInterfaceLayer("Fixture: training underneath", () => { lower = GameMain.mouseX; return true; }, InterfaceScaleType.UI),
                new LegacyGameInterfaceLayer("SariaMod: Training menu", () => { own = GameMain.mouseX; return true; }, InterfaceScaleType.None),
                new LegacyGameInterfaceLayer("Vanilla: Mouse Text", () => { cursor = GameMain.mouseX; return true; }, InterfaceScaleType.None)
            };
            Call(CaptureType, "RegisterLayers", layers);
            Mouse(new Point(100, 200));
            foreach (GameInterfaceLayer layer in layers) layer.Draw();
            Check(lower < 0 && own == 100 && cursor == 100 && PlayerInput.MouseX == 100,
                "training capture preserves the real cursor after native per-layer zoom while masking covered controls");
            Set(overlay, null, "pressLatched", false);
            Rectangle header = (Rectangle)overlay.GetProperty("Header", All).GetValue(null);
            Mouse(header.Center);
            GameMain.mouseLeft = false;
            Set(overlay, null, "hoveredControl", -1);
            var controller = (ModSystem)Activator.CreateInstance(overlay);
            sounds.Clear();
            controller.PostUpdateInput();
            controller.PostUpdateInput();
            Check(sounds.Count == 1 && sounds[0].SoundPath == SoundID.MenuTick.SoundPath,
                "training header hover ticks once on entry, without repeating while stationary");
            Call(overlay, "MenuSound", 1);
            Call(overlay, "MenuSound", 2);
            Check(sounds.Count == 3 && sounds[1].SoundPath == SoundID.MenuOpen.SoundPath
                && sounds[2].SoundPath == SoundID.MenuClose.SoundPath,
                "training actions reuse the normal menu confirm and close sounds");
            GameMain.mouseLeft = true;
            controller.PostUpdateInput();
            object panelPosition = overlay.GetField("position", All).GetValue(null);
            Check((bool)panelPosition.GetType().GetProperty("Dragging", All).GetValue(panelPosition)
                && !(bool)overlay.GetField("open", All).GetValue(null),
                "pressing the training title starts dragging without toggling collapse");
            GameMain.hasFocus = false;
            controller.PostUpdateInput();
            Check(!(bool)panelPosition.GetType().GetProperty("Dragging", All).GetValue(panelPosition),
                "losing focus cancels training title dragging");
            GameMain.hasFocus = true;
            GameMain.mouseLeft = false;
            Type session = assembly.GetType("SariaMod.SubWorlds.TrainingDimensionSession", true);
            CheckTrainingShortcut(overlay, controller);
        }
        finally
        {
            GameMain.hasFocus = true;
            GameMain.mouseLeft = false;
            ((ModSystem)Activator.CreateInstance(overlay)).OnWorldUnload();
            Set(travel, null, "visit", priorVisit);
            world.GetProperty("Owner", All).SetValue(null, priorOwner);
            priorWorld?.SetAsActive();
        }
    }

    private static void CheckTrainingShortcut(Type overlay, ModSystem controller)
    {
        Type session = overlay.Assembly.GetType("SariaMod.SubWorlds.TrainingDimensionSession", true);
        var binding = (ModKeybind)FormatterServices.GetUninitializedObject(typeof(ModKeybind));
        const string triggerName = "Fixture/TrainingMenu";
        var bindingNames = typeof(ModKeybind).GetFields(All).Where(field => !field.IsStatic && field.FieldType == typeof(string)).ToArray();
        Console.WriteLine("Native shortcut fixture binding fields: " + string.Join(", ", bindingNames.Select(field => field.Name)));
        foreach (var field in bindingNames) field.SetValue(binding, triggerName);
        void Press(bool value) => PlayerInput.Triggers.JustPressed.KeyStatus[triggerName] = value;
        MethodInfo register = typeof(KeybindLoader).GetMethod("RegisterKeybind", new[] { typeof(Mod), typeof(string), typeof(Keys) });
        string label = null;
        Keys defaultKey = Keys.A;
        Func<Mod, string, Keys, ModKeybind> registerCall = (_, name, key) => { label = name; defaultKey = key; return binding; };
        object oldStarted = session.GetProperty("Started", All).GetValue(null);
        HookEndpointManager.Add(register, registerCall);
        try
        {
            controller.Load();
            Check(label == "Toggle Saria Training Menu" && defaultKey == Keys.None,
                "training menu registers its own rebindable Controls entry without taking an existing key");
            session.GetProperty("Started", All).SetValue(null, true);
            GameMain.keyState = new KeyboardState();
            Set(overlay, null, "previousKeyboard", new KeyboardState());
            Rectangle header = (Rectangle)overlay.GetProperty("Header", All).GetValue(null);
            Mouse(header.Center);
            Press(true);
            controller.PostUpdateInput();
            Check((bool)overlay.GetField("hidden", All).GetValue(null)
                && (bool)session.GetProperty("Started", All).GetValue(null),
                "the registered shortcut hides the compact menu without stopping its run");
            Press(false);
            controller.PostUpdateInput();
            controller.PostUpdateInput();
            Check(!(bool)overlay.GetProperty("BlocksMouse", All).GetValue(null)
                && !(bool)overlay.GetProperty("BlocksKeyboard", All).GetValue(null),
                "a hidden training menu releases mouse and keyboard capture after the toggle");
            Press(true);
            GameMain.hasFocus = false;
            controller.PostUpdateInput();
            Check((bool)overlay.GetField("hidden", All).GetValue(null), "the shortcut ignores input while the game is unfocused");
            GameMain.hasFocus = true;
            controller.PostUpdateInput();
            Check(!(bool)overlay.GetField("hidden", All).GetValue(null)
                && !(bool)overlay.GetField("open", All).GetValue(null)
                && (bool)session.GetProperty("Started", All).GetValue(null),
                "the shortcut restores the previous compact state while preserving the active run");
        }
        finally
        {
            controller.Unload();
            HookEndpointManager.Remove(register, registerCall);
            PlayerInput.Triggers.JustPressed.KeyStatus.Remove(triggerName);
            session.GetProperty("Started", All).SetValue(null, oldStarted);
            GameMain.hasFocus = true;
        }
    }

    private static void CheckCaptureGeometry(SariaSentryUIPanel panel, SariaSentryPlayer settings)
    {
        Rectangle title = Field<Rectangle>(panel, "titleBounds");
        Check(title.Width == 196 && title.Height == 36, "title box stays compact at 196 by 36");
        Mouse(title.Center);
        Check(Captures(), "visible header captures the pointer");
        GameMain.gamePaused = true;
        Check(Captures(), "inventory autopause still captures underlying UI input");
        GameMain.gamePaused = false;
        GameMain.hideUI = true;
        Check(!Captures(), "hidden UI releases the pointer");
        GameMain.hideUI = false;
        GameMain.hasFocus = false;
        Check(!Captures(), "unfocused game releases the pointer");
        GameMain.hasFocus = true;
        GameMain.gameMenu = true;
        Check(!Captures(), "main menu releases the pointer");
        GameMain.gameMenu = false;
        Set(typeof(SariaSentryUISystem), null, "<Visible>k__BackingField", false);
        Check(!Captures(), "absent sentry panel releases the pointer");
        Set(typeof(SariaSentryUISystem), null, "<Visible>k__BackingField", true);
        settings.PanelX += 200;
        Mouse(new Point((int)settings.PanelX + 30, (int)settings.PanelY + 18));
        Check(Captures() && Field<Rectangle>(panel, "titleBounds").X == (int)settings.PanelX,
            "capture refreshes layout before the sentry system's input update");
        Set(typeof(GameMain), null, "_uiScaleUsed", 1.5f);
        Set(typeof(GameMain), null, "_uiScaleMatrix", Matrix.CreateScale(1.5f));
        panel.PrepareLayout();
        Mouse(Field<Rectangle>(panel, "titleBounds").Center);
        Check(Captures(), "scaled header hitbox uses raw screen pointer transformed to UI coordinates");
        Mouse(new Point(1000, 100));
        Check(!Captures(), "pointer outside the scaled panel remains available");
        Set(typeof(GameMain), null, "_uiScaleUsed", 1f);
        Set(typeof(GameMain), null, "_uiScaleMatrix", Matrix.Identity);
        panel.PrepareLayout();
    }

    private static void CheckScreenEdgePlacement(SariaSentryUIPanel panel, SariaSentryPlayer settings)
    {
        Vector2 savedPosition = new(settings.PanelX, settings.PanelY);
        Vector2 savedSize = new(settings.PanelWidth, settings.PanelHeight);
        try
        {
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                Set(typeof(GameMain), null, "_uiScaleUsed", scale);
                Set(typeof(GameMain), null, "_uiScaleMatrix", Matrix.CreateScale(scale));
                var screen = new Rectangle(0, 0, (int)(1920 / scale), (int)(1080 / scale));
                settings.PanelWidth = 500;
                settings.PanelHeight = 280;
                settings.Collapsed = true;
                Set(typeof(SariaSentryUIPanel), panel, "openAmount", 0f);
                foreach (Point corner in new[] { screen.Location, new Point(screen.Right, 0),
                    new Point(0, screen.Bottom), new Point(screen.Right, screen.Bottom) })
                {
                    settings.PanelX = corner.X;
                    settings.PanelY = corner.Y;
                    panel.PrepareLayout();
                    Rectangle title = Field<Rectangle>(panel, "titleBounds");
                    Rectangle header = Rectangle.Union(title, Field<Rectangle>(panel, "collapseBounds"));
                    Check(screen.Contains(header) && (corner.X == 0 ? header.Left == 0 : header.Right == screen.Right)
                        && (corner.Y == 0 ? header.Top == 0 : header.Bottom == screen.Bottom)
                        && Field<Rectangle>(panel, "bodyClip").Height == 0,
                        $"collapsed header reaches corner {corner} without reserving list space at scale {scale}");
                }

                // Exercise the actual drag path, then expand at its new location.
                settings.PanelX = 20; settings.PanelY = 20;
                panel.PrepareLayout();
                GameMain.mouseLeft = false; panel.CancelInteractions();
                Point start = Field<Rectangle>(panel, "titleBounds").Center;
                Mouse(start); GameMain.mouseLeft = true; panel.ProcessMouseInput();
                Mouse(new Point(screen.Right - 236 + start.X - 20, screen.Bottom - 36 + start.Y - 20));
                panel.ProcessMouseInput();
                GameMain.mouseLeft = false; panel.ProcessMouseInput();
                Rectangle anchoredTitle = Field<Rectangle>(panel, "titleBounds");
                Check(anchoredTitle.Bottom == screen.Bottom && Field<Rectangle>(panel, "collapseBounds").Right == screen.Right,
                    "dragging the collapsed header reaches the bottom right screen edge at scale " + scale);
                panel.ToggleCollapsed();
                for (int tick = 0; tick < 4; tick++) panel.Update(Tick);
                Rectangle body = Field<Rectangle>(panel, "bodyBounds");
                Check(Field<bool>(panel, "opensUpward") && screen.Contains(body) && body.Bottom == anchoredTitle.Top - 4
                    && Field<Rectangle>(panel, "titleBounds") == anchoredTitle && settings.PanelHeight == 280,
                    "bottom expansion opens upward, fits the list and preserves the header and saved size at scale " + scale);
                Mouse(body.Center);
                Check(Captures(), "upward list captures its visible controls at scale " + scale);
                Mouse(Field<Rectangle>(panel, "resizeGrip").Center);
                GameMain.mouseLeft = false; panel.ProcessMouseInput();
                GameMain.mouseLeft = true; panel.ProcessMouseInput();
                Point grip = Field<Rectangle>(panel, "resizeGrip").Center;
                Mouse(new Point(grip.X, grip.Y - 40)); panel.ProcessMouseInput();
                Check(settings.PanelHeight == 320 && Field<Rectangle>(panel, "bodyBounds").Bottom == anchoredTitle.Top - 4,
                    "dragging the upward resize grip outward grows the list while its header stays anchored at scale " + scale);
                GameMain.mouseLeft = false; panel.ProcessMouseInput();
                panel.ToggleCollapsed(); panel.Update(Tick);
                Rectangle clip = Field<Rectangle>(panel, "bodyClip");
                Check(clip.Height > 0 && clip.Bottom <= anchoredTitle.Top + SariaPanelSkin.Border,
                    "upward collapse retracts toward the header at scale " + scale);

                settings.PanelHeight = 280;
                settings.PanelY = screen.Bottom - 36 - 280 - 4;
                panel.PrepareLayout();
                Check(!Field<bool>(panel, "opensUpward"), "list opens downward when its full height fits exactly at scale " + scale);
                settings.PanelY++;
                panel.PrepareLayout();
                Check(Field<bool>(panel, "opensUpward"), "list switches upward as soon as its full height cannot fit below at scale " + scale);
                settings.PanelHeight = screen.Height;
                settings.PanelY = screen.Height / 2 - 30;
                panel.PrepareLayout();
                Check(Field<bool>(panel, "opensUpward"), "insufficient downward room opens upward even when the upper side has less space at scale " + scale);
            }
            settings.Collapsed = false;
            settings.PanelX = settings.PanelY = 0;
            settings.PanelHeight = 2000;
            Set(typeof(SariaSentryUIPanel), panel, "openAmount", 1f);
            panel.PrepareLayout();
            Check(!Field<bool>(panel, "opensUpward") && Field<Rectangle>(panel, "screenBounds").Contains(Field<Rectangle>(panel, "bodyBounds"))
                && settings.PanelHeight == 2000, "top expansion opens downward and fits oversized lists without changing the saved height");
        }
        finally
        {
            GameMain.mouseLeft = false;
            Set(typeof(GameMain), null, "_uiScaleUsed", 1f);
            Set(typeof(GameMain), null, "_uiScaleMatrix", Matrix.Identity);
            settings.PanelX = savedPosition.X; settings.PanelY = savedPosition.Y;
            settings.PanelWidth = savedSize.X; settings.PanelHeight = savedSize.Y;
            settings.Collapsed = false;
            Set(typeof(SariaSentryUIPanel), panel, "openAmount", 1f);
            panel.CancelInteractions(); panel.PrepareLayout();
        }
    }

    private static void CheckMeterBarItemCapture(FairyPlayer fairy)
    {
        var meter = new MeterBarUIState();
        var texture = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
        GC.SuppressFinalize(texture);
        Set(typeof(Texture2D), texture, "<Width>k__BackingField", 228);
        Set(typeof(Texture2D), texture, "<Height>k__BackingField", 120);
        MethodInfo textureMethod = typeof(MeterBarUIState).GetMethod("GetTex", All);
        Func<Texture2D> getTexture = () => texture;
        MethodInfo activeMethod = typeof(SariaUISystem).GetMethod("IsSariaActiveForLocalPlayer", All);
        Func<bool> sariaActive = () => true;
        MethodInfo capture = typeof(FairyPlayer).GetMethod("CaptureMeterBarUiInput", All);
        PropertyInfo blocksMouse = typeof(SariaUISystem).GetProperty("BlocksMeterBarMouse", All);
        Set(typeof(SariaUISystem), null, "MeterBarUI", meter);
        bool sentriesVisible = (bool)typeof(SariaSentryUISystem).GetProperty("Visible", All).GetValue(null);
        Set(typeof(SariaSentryUISystem), null, "<Visible>k__BackingField", false);
        HookEndpointManager.Add(textureMethod, getTexture);
        HookEndpointManager.Add(activeMethod, sariaActive);
        void Controls()
        {
            fairy.Player.mouseInterface = false;
            fairy.Player.controlUseItem = fairy.Player.controlUseTile = fairy.Player.channel = true;
            capture.Invoke(fairy, null);
        }
        bool Blocked() => !fairy.Player.controlUseItem && !fairy.Player.controlUseTile && !fairy.Player.channel;
        try
        {
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                Set(typeof(GameMain), null, "_uiScaleUsed", scale);
                Set(typeof(GameMain), null, "_uiScaleMatrix", Matrix.CreateScale(scale));
                fairy.MeterBarPosX = fairy.MeterBarPosY = 0;
                fairy.Player.HeldItem.type = ItemID.Wood;
                GameMain.mouseLeft = false; meter.Activate();
                var center = new Point((int)(960 / scale), (int)(540 / scale));
                Mouse(center); GameMain.mouseLeft = true; Controls();
                Check(Blocked() && fairy.Player.mouseInterface,
                    "sickness bar captures an ordinary held item's initial press before its UI update at scale " + scale);
                meter.Update(Tick);
                Mouse(new Point(center.X + 160, center.Y - 60)); Controls(); meter.Update(Tick);
                Check(Blocked() && Field<bool>(meter, "_isDragging"), "sickness bar keeps item use blocked during a scaled drag at scale " + scale);
                GameMain.mouseLeft = false; Controls(); meter.Update(Tick);
                Check(Blocked() && !Field<bool>(meter, "_isDragging")
                    && Math.Abs(fairy.MeterBarPosX - 160) < 1 && Math.Abs(fairy.MeterBarPosY + 60) < 1,
                    "sickness bar consumes release and saves the dragged UI position at scale " + scale);
                Mouse(new Point(10, 10)); GameMain.mouseLeft = true; Controls();
                Check(!Blocked(), "the next fresh click outside the sickness bar can use an item at scale " + scale);
                GameMain.mouseLeft = false; meter.Update(Tick); Controls();
                fairy.MeterBarPosX = fairy.MeterBarPosY = 0;
                Mouse(center); GameMain.mouseRight = true; Controls();
                GameMain.hideUI = true; Mouse(new Point(10, 10)); Controls();
                Check(Blocked(), "a sickness bar press stays captured when the UI disappears while held at scale " + scale);
                GameMain.mouseRight = false; Controls(); GameMain.hideUI = false;
                foreach (string field in new[] { "hideUI", "playerInventory", "mapFullscreen", "gameMenu" })
                {
                    Mouse(center); Set(typeof(GameMain), null, field, true);
                    Check(!(bool)blocksMouse.GetValue(null), "hidden sickness bar releases hover capture for " + field + " at scale " + scale);
                    Set(typeof(GameMain), null, field, false);
                }
            }
            Set(typeof(SariaSentryUISystem), null, "<Visible>k__BackingField", true);
            CheckMeterBarHeaderCollision(meter, fairy);
        }
        finally
        {
            HookEndpointManager.Remove(textureMethod, getTexture);
            HookEndpointManager.Remove(activeMethod, sariaActive);
            Set(typeof(SariaUISystem), null, "MeterBarUI", null);
            Set(typeof(GameMain), null, "_uiScaleUsed", 1f);
            Set(typeof(GameMain), null, "_uiScaleMatrix", Matrix.Identity);
            GameMain.mouseLeft = GameMain.mouseRight = GameMain.blockMouse = false;
            fairy.Player.mouseInterface = false;
            Set(typeof(SariaSentryUISystem), null, "<Visible>k__BackingField", sentriesVisible);
        }
    }

    private static void CheckMeterBarHeaderCollision(MeterBarUIState meter, FairyPlayer fairy)
    {
        var panel = (SariaSentryUIPanel)typeof(SariaSentryUISystem).GetField("panel", All).GetValue(null);
        var settings = GameMain.LocalPlayer.GetModPlayer<SariaSentryPlayer>();
        Vector2 savedPosition = new(settings.PanelX, settings.PanelY);
        bool savedCollapsed = settings.Collapsed;
        var meterInterface = new UserInterface();
        meterInterface.SetState(meter);
        Rectangle MeterBounds() => (Rectangle)typeof(MeterBarUIState).GetMethod("GetBounds", All).Invoke(meter, null);
        Rectangle Header() => Rectangle.Union(Field<Rectangle>(panel, "titleBounds"), Field<Rectangle>(panel, "collapseBounds"));
        void Release()
        {
            GameMain.mouseLeft = false;
            meterInterface.Update(Tick);
            panel.ProcessMouseInput();
        }
        try
        {
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                Set(typeof(GameMain), null, "_uiScaleUsed", scale);
                Set(typeof(GameMain), null, "_uiScaleMatrix", Matrix.CreateScale(scale));
                var screen = new Rectangle(0, 0, (int)(1920 / scale), (int)(1080 / scale));
                settings.Collapsed = true;
                Set(typeof(SariaSentryUIPanel), panel, "openAmount", 0f);
                settings.PanelX = screen.Width / 2 - 118;
                settings.PanelY = screen.Height / 2 - 18;
                panel.PrepareLayout();
                Rectangle header = Header();
                void PlaceMeter(Point center)
                {
                    Release();
                    fairy.MeterBarPosX = center.X - screen.Width / 2f;
                    fairy.MeterBarPosY = center.Y - screen.Height / 2f;
                    Mouse(new Point(10, 10));
                    meterInterface.Update(Tick);
                }
                PlaceMeter(header.Center);
                Rectangle recovered = MeterBounds();
                Check(!recovered.Intersects(header) && screen.Contains(recovered),
                    $"a saved sickness bar inside the sentry header is recovered on screen at scale {scale}: bar={recovered}, header={header}");
                Check(Math.Abs(fairy.MeterBarPosY - (recovered.Center.Y - screen.Height / 2f)) < 1
                    && Math.Abs(fairy.MeterBarPosX - (recovered.Center.X - screen.Width / 2f)) < 1,
                    "recovered sickness bar position is saved instead of returning inside the header at scale " + scale);

                foreach (Point start in new[] { new Point(header.Center.X, header.Top - 60),
                    new Point(header.Center.X, header.Bottom + 60), new Point(header.Left - 140, header.Center.Y),
                    new Point(header.Right + 140, header.Center.Y) })
                {
                    PlaceMeter(start);
                    Rectangle before = MeterBounds();
                    Mouse(before.Center); GameMain.mouseLeft = true; meterInterface.Update(Tick);
                    Check(Field<bool>(meter, "_isDragging"), "sickness bar can start a native UI drag beside the header at scale " + scale);
                    Mouse(header.Center);
                    meterInterface.Update(Tick);
                    Rectangle blocked = MeterBounds();
                    Check(!blocked.Intersects(header) && screen.Contains(blocked)
                        && Field<bool>(meter, "_isDragging") && PlayerInput.MouseX >= 0,
                        $"native sickness drag stops at the header from {start} and keeps real pointer coordinates at scale {scale}: bar={blocked}");
                    Point beyond = new(header.Center.X + (header.Center.X - start.X) * 2,
                        header.Center.Y + (header.Center.Y - start.Y) * 2);
                    Mouse(beyond); meterInterface.Update(Tick);
                    Check(MeterBounds() == blocked, "a fast held drag cannot pass through the header at scale " + scale);
                    Mouse(header.Center); Release();
                    Check(!Field<bool>(meter, "_isDragging") && MeterBounds() == blocked,
                        "releasing over the header leaves the sickness bar visible at the collision edge at scale " + scale);
                }

                PlaceMeter(new Point(screen.Width / 2, screen.Height / 2 + 90));
                Rectangle stationaryMeter = MeterBounds();
                settings.PanelY = stationaryMeter.Top - 100;
                panel.PrepareLayout();
                Mouse(Header().Center); panel.CancelInteractions();
                GameMain.mouseLeft = true; panel.ProcessMouseInput();
                Mouse(stationaryMeter.Center); panel.ProcessMouseInput();
                Rectangle stoppedHeader = Header();
                Check(!stoppedHeader.Intersects(stationaryMeter) && stoppedHeader.Bottom <= stationaryMeter.Top - 4
                    && MeterBounds() == stationaryMeter,
                    "dragging the header into the sickness bar stops the header without pushing or hiding the bar at scale " + scale);
                GameMain.mouseLeft = false; panel.ProcessMouseInput();
                Mouse(stationaryMeter.Center); meterInterface.Update(Tick);
                GameMain.mouseLeft = true; meterInterface.Update(Tick);
                Check(Field<bool>(meter, "_isDragging"), "the sickness bar remains independently draggable after a header collision at scale " + scale);
                Release();

                foreach (Point corner in new[] { Point.Zero, new Point(screen.Right - 236, screen.Bottom - 36) })
                {
                    settings.PanelX = corner.X; settings.PanelY = corner.Y; panel.PrepareLayout();
                    PlaceMeter(Header().Center);
                    Check(screen.Contains(MeterBounds()) && !MeterBounds().Intersects(Header()),
                        "overlap recovery beside a screen-edge header keeps the sickness bar on screen at scale " + scale);
                }
            }
        }
        finally
        {
            Release();
            settings.PanelX = savedPosition.X; settings.PanelY = savedPosition.Y;
            settings.Collapsed = savedCollapsed;
            Set(typeof(SariaSentryUIPanel), panel, "openAmount", savedCollapsed ? 0f : 1f);
            panel.PrepareLayout();
        }
    }

    private static void CheckMaskRestoration()
    {
        Mouse(new Point(317, 281));
        GameMain.lastMouseX = 311;
        GameMain.lastMouseY = 278;
        PlayerInput.ScrollWheelDelta = 120;
        PlayerInput.ScrollWheelDeltaForUI = -120;
        GameMain.mouseLeft = GameMain.mouseRight = true;
        try
        {
            using (Mask())
            {
                Check(GameMain.mouseX < 0 && PlayerInput.MouseX < 0 && PlayerInput.ScrollWheelDelta == 0
                    && PlayerInput.ScrollWheelDeltaForUI == 0, "mask hides both coordinate sources and both wheel deltas");
                Check(GameMain.mouseLeft && GameMain.mouseRight, "mask preserves real button-down states");
                using (Mask()) PlayerInput.SetZoom_UI();
                Check(GameMain.mouseX < 0 && PlayerInput.MouseX < 0, "nested scope and native UI zoom retain the outer mask");
                PlayerInput.SetZoom_Unscaled();
                Check(GameMain.mouseX < 0, "native unscaled zoom cannot restore a captured pointer");
                PlayerInput.SetZoom_World();
                Check(GameMain.mouseX < 0, "native world zoom cannot restore a captured pointer");
                PlayerInput.SetZoom_MouseInWorld();
                Check(GameMain.mouseX < 0, "direct native world-mouse zoom retains the mask");
                throw new InvalidOperationException("fixture scoped exception");
            }
        }
        catch (InvalidOperationException exception) when (exception.Message == "fixture scoped exception") { }
        Check(GameMain.mouseX == 317 && GameMain.mouseY == 281 && GameMain.lastMouseX == 311
            && GameMain.lastMouseY == 278 && PlayerInput.MouseX == 317 && PlayerInput.MouseY == 281
            && PlayerInput.ScrollWheelDelta == 120 && PlayerInput.ScrollWheelDeltaForUI == -120,
            "exception restores current, previous, raw pointer coordinates and wheel values exactly");
        PlayerInput.SetZoom_UI();
        Check(GameMain.mouseX == 317, "native zoom works normally after the capture scope exits");
        GameMain.mouseLeft = GameMain.mouseRight = false;
        PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = 0;
    }

    private static void CheckNativeInputRouting(SariaSentryUIPanel panel)
    {
        var lower = new ProbeState();
        var lowerInterface = new UserInterface();
        lowerInterface.SetState(lower);
        var upper = new ProbeState();
        var upperInterface = new UserInterface();
        upperInterface.SetState(upper);
        int nativeOvers = 0, nativeDowns = 0, nativeClicks = 0, nativeWheels = 0;
        lower.OnMouseOver += (_, _) => nativeOvers++;
        lower.OnMouseDown += (_, _) => nativeDowns++;
        lower.OnClick += (_, _) => nativeClicks++;
        lower.OnScrollWheel += (_, _) => nativeWheels++;
        int ownX = 0, cursorX = 0;
        var layers = new List<GameInterfaceLayer>
        {
            new LegacyGameInterfaceLayer("Fixture: Lower", () => { lowerInterface.Draw(GameMain.spriteBatch, Tick); return true; }, InterfaceScaleType.UI),
            new LegacyGameInterfaceLayer("SariaMod: Saria Sentries", () => { ownX = PlayerInput.MouseX; return true; }, InterfaceScaleType.UI),
            new LegacyGameInterfaceLayer("Fixture: Upper", () => { upperInterface.Draw(GameMain.spriteBatch, Tick); return true; }, InterfaceScaleType.UI),
            new LegacyGameInterfaceLayer("Vanilla: Mouse Text", () => { cursorX = PlayerInput.MouseX; return true; }, InterfaceScaleType.UI)
        };
        Call(CaptureType, "RegisterLayers", layers);
        Point header = Field<Rectangle>(panel, "titleBounds").Center;
        Mouse(header);
        PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = 120;
        foreach (GameInterfaceLayer layer in layers) layer.Draw();
        Check(lower.DrawMainX < 0 && lower.DrawRawX < 0 && lower.DrawWheel == 0,
            "native layer drawing hides lower manual hover, click and scroll coordinates after zoom");
        Check(upper.DrawMainX == header.X && upper.DrawRawX == header.X && upper.DrawWheel == 120
            && ownX == header.X && cursorX == header.X, "sentries, above layers and mouse text retain actual input");
        lowerInterface.Update(Tick);
        upperInterface.Update(Tick);
        GameMain.mouseLeft = true;
        lowerInterface.Update(Tick);
        upperInterface.Update(Tick);
        Check(lower.RawPresses == 0 && lower.RawHoverFrames == 0 && lower.RawWheel == 0
            && nativeOvers == 0 && nativeDowns == 0 && nativeWheels == 0,
            "lower native events and raw-input panel updates receive no covered hover, press or wheel");
        Check(upper.RawPresses == 1 && upper.RawHoverFrames == 2 && upper.RawWheel == 240,
            "known above-layer UserInterface updates retain actual pointer input");
        Mouse(new Point(1000, 100));
        lowerInterface.Update(Tick);
        Check(lower.RawPresses == 0 && nativeDowns == 0, "leaving the panel with the button held does not synthesize another press");
        GameMain.mouseLeft = false;
        lowerInterface.Update(Tick);
        Check(nativeClicks == 0, "releasing a covered press outside cannot click the lower interface");
        GameMain.mouseLeft = true;
        lowerInterface.Update(Tick);
        GameMain.mouseLeft = false;
        lowerInterface.Update(Tick);
        Check(lower.RawPresses == 1 && nativeDowns == 1 && nativeClicks == 1,
            "fresh presses outside the sentry panel still reach lower UI normally");
        Mouse(header);
        lower.ThrowOnUpdate = true;
        try { lowerInterface.Update(Tick); }
        catch (InvalidOperationException exception) when (exception.Message == "fixture update exception") { }
        Check(GameMain.mouseX == header.X && PlayerInput.MouseX == header.X && PlayerInput.ScrollWheelDelta == 120,
            "a lower interface exception restores the visible pointer and wheel");
        lower.ThrowOnUpdate = false;
        Check((bool)Call(CaptureType, "BlocksLayerInput", "Fixture: Lower")
            && !(bool)Call(CaptureType, "BlocksLayerInput", "Fixture: Upper"),
            "direct wheel guards obey actual lower versus upper layer order");
        PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = 0;
    }

    private static void Click(SariaSentryUIPanel panel, Point point)
    {
        Mouse(point);
        GameMain.mouseLeft = false;
        panel.ProcessMouseInput();
        sounds.Clear();
        GameMain.mouseLeft = true;
        panel.ProcessMouseInput();
        GameMain.mouseLeft = false;
        panel.ProcessMouseInput();
    }

    private static void CheckExistingScrollbarDrag()
    {
        foreach (UIState panel in new UIState[] { new TestingStaffUIPanel(), new DerpyRodUIPanel() })
        {
            Type type = panel.GetType();
            Set(type, panel, "scrollDragging", true);
            Set(type, panel, "scrollY", 23f);
            Set(type, panel, "scrollDragStartValue", 23f);
            Set(type, panel, "scrollDragStartY", 300f);
            MethodInfo drag = type.GetMethod("HandleScrollbarDrag", All);
            GameMain.mouseLeft = true;
            using (Mask())
            {
                object[] args = type == typeof(DerpyRodUIPanel)
                    ? new object[] { new Rectangle(100, 100, 200, 100), new Point(PlayerInput.MouseX, PlayerInput.MouseY), false }
                    : new object[] { new Rectangle(100, 100, 200, 100), new Point(PlayerInput.MouseX, PlayerInput.MouseY) };
                drag.Invoke(panel, args);
                Check(Field<float>(panel, "scrollY") == 23f, type.Name + " freezes an existing scrollbar drag while its pointer is covered");
                GameMain.mouseLeft = false;
                drag.Invoke(panel, args);
                Check(!Field<bool>(panel, "scrollDragging"), type.Name + " still ends the covered scrollbar drag when the button is released");
            }
        }
    }

    private static void CheckTestingStaffCountControls()
    {
        var panel = new TestingStaffUIPanel();
        var oldKeys = GameMain.keyState;
        Matrix oldScale = GameMain.UIScaleMatrix;
        object oldUsedScale = typeof(GameMain).GetField("_uiScaleUsed", All).GetValue(null);
        bool oldOpen = TestingStaffUISystem.IsOpen;
        int oldCount = TestingStaffUISystem.SelectedSpawnCount;
        Set(typeof(TestingStaffUISystem), null, "<IsOpen>k__BackingField", true);
        try
        {
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                Set(typeof(GameMain), null, "_uiScaleUsed", scale);
                Set(typeof(GameMain), null, "_uiScaleMatrix", Matrix.CreateScale(scale));
                Set(typeof(TestingStaffUIPanel), panel, "anchoredPanelPosition", new Point(100, 100));
                Set(typeof(TestingStaffUIPanel), panel, "hasAnchoredPanelPosition", true);
                Rectangle bounds = panel.GetPanelBounds();
                Rectangle section = (Rectangle)Call(typeof(TestingStaffUIPanel), "GetCountSection", bounds);
                Rectangle list = (Rectangle)Call(typeof(TestingStaffUIPanel), "GetListViewport", bounds);
                Rectangle minus = (Rectangle)Call(typeof(TestingStaffUIPanel), "GetMinusButton", section);
                Rectangle plus = (Rectangle)Call(typeof(TestingStaffUIPanel), "GetPlusButton", section);
                Check(bounds.Contains(section) && !section.Intersects(list) && section.Contains(minus) && section.Contains(plus),
                    "staff count row fits inside its expanded panel without covering the projectile list at UI scale " + scale);
                void Press(Rectangle button, params Keys[] keys)
                {
                    GameMain.keyState = new KeyboardState(keys); Mouse(button.Center);
                    GameMain.mouseLeft = false; panel.Update(new GameTime());
                    GameMain.mouseLeft = true; panel.Update(new GameTime());
                    int once = TestingStaffUISystem.SelectedSpawnCount;
                    panel.Update(new GameTime());
                    Check(TestingStaffUISystem.SelectedSpawnCount == once && GameMain.LocalPlayer.mouseInterface,
                        "count button consumes the click and changes once per press");
                    GameMain.mouseLeft = false; panel.Update(new GameTime());
                }
                TestingStaffUISystem.SelectedSpawnCount = 1;
                Press(plus); Check(TestingStaffUISystem.SelectedSpawnCount == 2, "normal count click adds one");
                Press(plus, Keys.LeftShift); Check(TestingStaffUISystem.SelectedSpawnCount == 12, "Shift count click adds ten");
                Press(plus, Keys.LeftControl); Check(TestingStaffUISystem.SelectedSpawnCount == 112, "Ctrl count click adds one hundred");
                TestingStaffUISystem.SelectedSpawnCount = 942;
                Press(plus, Keys.RightControl); Check(TestingStaffUISystem.SelectedSpawnCount == 950, "count stops at 950");
                Press(minus, Keys.RightShift); Check(TestingStaffUISystem.SelectedSpawnCount == 940, "Shift minus removes ten");
                TestingStaffUISystem.SelectedSpawnCount = 1;
                Press(minus); Check(TestingStaffUISystem.SelectedSpawnCount == 1, "count never falls below one");
            }
        }
        finally
        {
            Set(typeof(TestingStaffUISystem), null, "<IsOpen>k__BackingField", oldOpen);
            TestingStaffUISystem.SelectedSpawnCount = oldCount;
            Set(typeof(GameMain), null, "_uiScaleUsed", oldUsedScale);
            Set(typeof(GameMain), null, "_uiScaleMatrix", oldScale);
            GameMain.keyState = oldKeys; GameMain.mouseLeft = false;
        }
    }

    private static void CheckPanelSounds(SariaSentryUIPanel panel, SariaSentryPlayer settings)
    {
        Mouse(Field<Rectangle>(panel, "collapseBounds").Center);
        panel.CancelInteractions();
        sounds.Clear();
        panel.ProcessMouseInput();
        panel.ProcessMouseInput();
        Check(sounds.Count == 1 && sounds[0].SoundPath == SoundID.MenuTick.SoundPath,
            "entering a UI option plays one hover tick without repeating while stationary");
        Click(panel, Field<Rectangle>(panel, "collapseBounds").Center);
        Check(settings.Collapsed && sounds.Count == 1 && sounds[0].SoundPath == SoundID.MenuClose.SoundPath,
            "collapse action plays the close sound once");
        Click(panel, Field<Rectangle>(panel, "collapseBounds").Center);
        Check(!settings.Collapsed && sounds.Count == 1 && sounds[0].SoundPath == SoundID.MenuOpen.SoundPath,
            "expand action plays the open sound once");
        Click(panel, Field<Rectangle>(panel, "titleBounds").Center);
        Check(sounds.Count == 1 && sounds[0].SoundPath == SoundID.MenuTick.SoundPath,
            "starting a panel move plays an option tick once");
        Set(typeof(SariaSentryUIPanel), panel, "bindingId", "Fixture/Sentry");
        panel.ProcessBindingInput(new KeyboardState(Keys.K), new KeyboardState());
        Check(settings.GetBinding("Fixture/Sentry") == Keys.K && sounds.Last().SoundPath == SoundID.MenuTick.SoundPath,
            "assigning a shortcut stores the key and plays its confirmation tick");
        Set(typeof(SariaSentryUIPanel), panel, "bindingId", "Fixture/Sentry");
        panel.ProcessBindingInput(new KeyboardState(Keys.Escape), new KeyboardState());
        Check(!panel.IsBindingKey && sounds.Last().SoundPath == SoundID.MenuClose.SoundPath,
            "canceling key assignment plays a close sound");
        Set(typeof(SariaSentryUIPanel), panel, "bindingId", "Fixture/Sentry");
        panel.ProcessBindingInput(new KeyboardState(Keys.Delete), new KeyboardState());
        Check(settings.GetBinding("Fixture/Sentry") == Keys.None && sounds.Last().SoundPath == SoundID.MenuTick.SoundPath,
            "clearing a shortcut plays its confirmation tick");
    }

    private static void CheckTrainingButtonReadability()
    {
        Type overlay = typeof(SariaMod.Performance.TrainingDimensionOverlay);
        var font = (DynamicSpriteFont)Activator.CreateInstance(typeof(DynamicSpriteFont), All, null,
            new object[] { 0f, 40, '?' }, null);
        var characters = (System.Collections.IDictionary)typeof(DynamicSpriteFont).GetField("_spriteCharacters", All).GetValue(font);
        Type glyphType = typeof(DynamicSpriteFont).GetNestedType("SpriteCharacterData", All);
        for (char value = ' '; value <= '~'; value++)
        {
            object glyph = Activator.CreateInstance(glyphType, true);
            glyphType.GetField("Glyph", All).SetValue(glyph, new Rectangle(0, 0, 12, 20));
            glyphType.GetField("Padding", All).SetValue(glyph, new Rectangle(0, 7, 0, 0));
            glyphType.GetField("Kerning", All).SetValue(glyph, new Vector3(0, 12, 0));
            characters[value] = glyph;
        }
        typeof(DynamicSpriteFont).GetField("_defaultCharacterData", All).SetValue(font, characters['?']);
        var asset = (Asset<DynamicSpriteFont>)Activator.CreateInstance(typeof(Asset<DynamicSpriteFont>), All, null,
            new object[] { "training-label-font-fixture" }, null);
        foreach (FieldInfo field in asset.GetType().GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(DynamicSpriteFont)) field.SetValue(asset, font);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        var previous = FontAssets.MouseText;
        FontAssets.MouseText = asset;
        string rendered = null;
        float renderedScale = 0;
        Vector2 renderedPosition = default;
        Func<SpriteBatch, string, Vector2, Color, float, float, float, int, Vector2> draw =
            (_, text, point, _, scale, _, _, _) => { rendered = text; renderedScale = scale; renderedPosition = point; return Vector2.Zero; };
        Action<SpriteBatch, Rectangle, Color> skin = (_, _, _) => { };
        MethodInfo drawMethod = typeof(Utils).GetMethod("DrawBorderString", All);
        MethodInfo skinMethod = typeof(SariaPanelSkin).GetMethod("Draw", All);
        HookEndpointManager.Add(drawMethod, draw);
        HookEndpointManager.Add(skinMethod, skin);
        try
        {
            Rectangle button = new(100, 100, 224, 40);
            foreach (string label in new[] { "Previous", "Next", "Resume", "Start", "Retry", "Full run", "Stop", "Sections", "Continue all", "Flag issue" })
            {
                Call(overlay, "DrawButton", button, label, true);
                Console.WriteLine($"Training label: {label}; scale={renderedScale}; text={rendered}");
                Check(rendered == label && Math.Abs(renderedScale - 0.85f) < 0.0001f,
                    "every observation label renders fully at the same readable scale despite generous font line spacing");
                Rectangle interior = (Rectangle)Call(typeof(SariaPanelSkin).Assembly.GetType("SariaMod.UI.SariaSentryTitleLayout"), "ContentBounds", button);
                Vector2 inkCenter = renderedPosition + new Vector2(label.Length * 6f, 17f) * renderedScale;
                Check(Vector2.Distance(inkCenter, interior.Center.ToVector2()) < 0.01f,
                    "button lettering centers the visible glyphs rather than shrinking for blank font padding");
            }
            string longName = new string('W', 70);
            Call(overlay, "DrawButton", button, longName, true);
            Check(rendered.EndsWith("...") && rendered.Length < longName.Length && renderedScale == 0.85f,
                "long section names use an ellipsis without reducing their font size");
        }
        finally
        {
            HookEndpointManager.Remove(drawMethod, draw);
            HookEndpointManager.Remove(skinMethod, skin);
            FontAssets.MouseText = previous;
        }
    }

    private static void CheckSentryScrollEdges(SariaSentryUIPanel panel, SariaSentryPlayer settings)
    {
        var entries = (System.Collections.IList)typeof(SariaSentryUISystem).GetField("Entries", All).GetValue(null);
        Matrix previousScale = GameMain.UIScaleMatrix;
        object previousUsedScale = typeof(GameMain).GetField("_uiScaleUsed", All).GetValue(null);
        try
        {
            for (int i = 0; i < 20; i++) entries.Add(null);
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            foreach (bool upward in new[] { false, true })
            {
                Set(typeof(GameMain), null, "_uiScaleUsed", scale);
                Set(typeof(GameMain), null, "_uiScaleMatrix", Matrix.CreateScale(scale));
                settings.PanelWidth = 260; settings.PanelHeight = 180;
                settings.PanelX = 100; settings.PanelY = upward ? 1080 / scale - 36 : 100;
                settings.Collapsed = false;
                panel.CancelInteractions();
                panel.PrepareLayout();
                Set(typeof(SariaSentryUIPanel), panel, "openAmount", 1f);
                panel.PrepareLayout();
                Set(typeof(SariaSentryUIPanel), panel, "scrollY", 0f);
                Rectangle viewport = Field<Rectangle>(panel, "viewport");
                Rectangle top = Field<Rectangle>(panel, "topScrollEdge"), bottom = Field<Rectangle>(panel, "bottomScrollEdge");
                Rectangle content = SariaPanelSkin.ContentBounds(Field<Rectangle>(panel, "bodyBounds"));
                Check(content.Contains(top) && content.Contains(bottom) && top.Bottom == viewport.Top
                    && bottom.Top == viewport.Bottom && !viewport.Intersects(top) && !viewport.Intersects(bottom),
                    $"scroll indicators bound the clipped rows without covering their controls, scale={scale}, upward={upward}");
                Mouse(viewport.Center);
                GameMain.mouseLeft = false;
                PlayerInput.ScrollWheelDelta = -120;
                panel.ProcessMouseInput();
                Check(Field<float>(panel, "scrollY") == 0f, "wheel input sets a destination without jumping the visible sentry rows");
                GameTime frame = new(TimeSpan.Zero, TimeSpan.FromSeconds(1d / 60));
                panel.Update(frame);
                Check(Field<float>(panel, "scrollY") > 0f && Field<float>(panel, "scrollY") < 44f,
                    "sentry scrolling begins with a partial movement toward the next row");
                for (int i = 0; i < 30; i++) panel.Update(frame);
                Check(Field<float>(panel, "scrollY") == 44f, "one sentry wheel notch settles at exactly one row");
                float max = (float)typeof(SariaSentryUIPanel).GetProperty("MaxScroll", All).GetValue(panel);
                Set(typeof(SariaSentryUIPanel), panel, "scrollY", max);
                panel.ProcessMouseInput();
                Rectangle lastRow = (Rectangle)typeof(SariaSentryUIPanel).GetMethod("GetRow", All).Invoke(panel, new object[] { 19 });
                Check(Field<float>(panel, "scrollY") == max && lastRow.Bottom == viewport.Bottom,
                    "the final sentry reaches the bottom boundary without overscrolling");
                PlayerInput.ScrollWheelDelta = 120;
                panel.CancelInteractions();
                Set(typeof(SariaSentryUIPanel), panel, "scrollY", 23f);
                panel.ProcessMouseInput();
                for (int i = 0; i < 30; i++) panel.Update(frame);
                Rectangle firstRow = (Rectangle)typeof(SariaSentryUIPanel).GetMethod("GetRow", All).Invoke(panel, new object[] { 0 });
                Check(Field<float>(panel, "scrollY") == 0f && firstRow.Top == viewport.Top
                    && Field<Rectangle>(panel, "topScrollEdge") == top && Field<Rectangle>(panel, "bottomScrollEdge") == bottom,
                    "scrolling back to the first sentry preserves both visible cutoff boundaries");
            }
        }
        finally
        {
            entries.Clear();
            PlayerInput.ScrollWheelDelta = 0;
            Set(typeof(GameMain), null, "_uiScaleUsed", previousUsedScale);
            Set(typeof(GameMain), null, "_uiScaleMatrix", previousScale);
            settings.PanelX = settings.PanelY = 100;
            panel.PrepareLayout();
        }
    }

    private static void CheckSmoothMenuScrolling()
    {
        GameTime frame = new(TimeSpan.Zero, TimeSpan.FromSeconds(1d / 60));
        bool staffWasOpen = TestingStaffUISystem.IsOpen, rodWasOpen = DerpyRodUISystem.IsOpen;
        Set(typeof(TestingStaffUISystem), null, "<IsOpen>k__BackingField", true);
        Set(typeof(DerpyRodUISystem), null, "<IsOpen>k__BackingField", true);
        try
        {
            foreach (UIState panel in new UIState[] { new TestingStaffUIPanel(), new DerpyRodUIPanel() })
            {
                Type type = panel.GetType();
                int rowHeight = panel is TestingStaffUIPanel ? 26 : 25;
                Set(type, panel, "anchoredPanelPosition", new Point(100, 100));
                Set(type, panel, "hasAnchoredPanelPosition", true);
                Mouse(new Point(1800, 900)); GameMain.mouseLeft = false;
                float Position() => Field<float>(panel, "scrollY");
                void Wheel(int delta, bool variants = false)
                {
                    FieldInfo ticks = typeof(GameMain).GetField("_gameUpdateCount", All);
                    ticks.SetValue(null, (uint)ticks.GetValue(null) + 1);
                    object[] args = panel is DerpyRodUIPanel ? new object[] { delta, variants } : new object[] { delta };
                    type.GetMethod("ApplyScrollWheel", All).Invoke(panel, args);
                }
                void Settle() { for (int i = 0; i < 30; i++) panel.Update(frame); }
                void Reset(float value)
                {
                    Set(type, panel, "scrollY", value);
                    Set(type, panel, "scrollMotion", Activator.CreateInstance(type.GetField("scrollMotion", All).FieldType));
                }
                Wheel(-120);
                Check(Position() == 0f, type.Name + " wheel input does not jump the list");
                panel.Update(frame);
                Check(Position() > 0f && Position() < rowHeight, type.Name + " eases through intermediate positions even after the pointer leaves");
                Settle();
                Check(Position() == rowHeight, type.Name + " settles at one row per normal wheel notch");
                Wheel(-360); Settle();
                Check(Position() == rowHeight * 4f, type.Name + " preserves multiple wheel notches received in one input frame");
                Wheel(-120); panel.Update(frame);
                float beforeReverse = Position();
                Wheel(120); panel.Update(frame);
                Check(Position() < beforeReverse, type.Name + " reverses immediately without finishing the old scroll first");
                Settle();
                Reset(0); Wheel(-30); Settle();
                Check(Position() == rowHeight * 0.25f, type.Name + " respects small high-resolution wheel movements");
                Reset(0); Wheel(-120);
                for (int i = 0; i < 6; i++) panel.Update(frame);
                float at60 = Position();
                Reset(0); Wheel(-120);
                for (int i = 0; i < 3; i++) panel.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(1d / 30)));
                Check(Math.Abs(Position() - at60) < 0.01f, type.Name + " maintains the same easing speed at 30 and 60 updates per second");
                float max = (float)type.GetProperty("MaxScroll", All).GetValue(panel);
                Reset(max - 1f); Wheel(-120); Settle();
                Check(Position() == max, type.Name + " settles at the bottom without overshoot");
                Wheel(120); panel.Update(frame);
                Set(type, panel, "scrollDragging", true);
                Set(type, panel, "scrollDragStartValue", Position());
                Set(type, panel, "scrollDragStartY", 300f);
                GameMain.mouseLeft = true;
                object[] dragArgs = panel is DerpyRodUIPanel
                    ? new object[] { new Rectangle(100, 100, 200, 100), new Point(120, 280), false }
                    : new object[] { new Rectangle(100, 100, 200, 100), new Point(120, 280) };
                type.GetMethod("HandleScrollbarDrag", All).Invoke(panel, dragArgs);
                float dragged = Position();
                GameMain.mouseLeft = false;
                type.GetMethod("HandleScrollbarDrag", All).Invoke(panel, dragArgs);
                Settle();
                Check(Position() == dragged, type.Name + " thumb dragging cancels easing and remains at the dragged position");
                Reset(0); Wheel(-120);
                type.GetMethod("ResetInteractionState", All).Invoke(panel, null);
                float reopened = Position(); Settle();
                Check(Position() == reopened, type.Name + " reopening does not resume an unfinished wheel movement");
                if (panel is not DerpyRodUIPanel) continue;
                FieldInfo category = type.GetField("variantCategory", All);
                foreach (object value in Enum.GetValues(category.FieldType))
                {
                    if (value.ToString() == "None") continue;
                    category.SetValue(panel, value);
                    string offset = value.ToString() switch
                    {
                        "Bosses" => "bossScrollY", "Worms" => "wormScrollY", "Zombies" => "zombieScrollY",
                        "Corruption" => "corruptionScrollY", "ManEaters" => "manEaterScrollY", "Ghosts" => "ghostScrollY",
                        _ => "slimeScrollY",
                    };
                    Set(type, panel, offset, 0f);
                    Set(type, panel, "variantScrollMotion", Activator.CreateInstance(type.GetField("variantScrollMotion", All).FieldType));
                    float main = Position(); Wheel(-120, true);
                    Check(Field<float>(panel, offset) == 0f, "Derpy Rod " + value + " variant wheel input does not jump");
                    Settle();
                    float variantMax = (float)type.GetProperty("VariantMaxScroll", All).GetValue(panel);
                    Check(Field<float>(panel, offset) == Math.Min(rowHeight, variantMax) && Position() == main,
                        "Derpy Rod " + value + " variants ease independently within their own boundaries");
                }
            }
        }
        finally
        {
            GameMain.mouseLeft = false;
            Set(typeof(TestingStaffUISystem), null, "<IsOpen>k__BackingField", staffWasOpen);
            Set(typeof(DerpyRodUISystem), null, "<IsOpen>k__BackingField", rodWasOpen);
        }
    }

    private static void CheckSentryMapNumbers(SariaSentryUIPanel panel, SariaSentryPlayer settings)
    {
        Type ui = typeof(SariaSentryUISystem);
        var entries = (System.Collections.IList)ui.GetField("Entries", All).GetValue(null);
        Type entryType = ui.GetNestedType("Entry", All);
        var mod = new global::SariaMod.SariaMod();
        PropertyInfo file = typeof(Mod).GetProperty("File", All);
        file.SetValue(mod, Activator.CreateInstance(file.PropertyType, All, null,
            new object[] { "SariaMod.tmod", "SariaMod", new Version(1, 0) }, null));
        var template = new SariaSentryGlobalProjectile();
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(SariaSentryGlobalProjectile)).GetProperty("Instance", All).SetValue(null, template);
        for (int i = 0; i < 3; i++)
        {
            var projectile = new Projectile { active = true, identity = 100 + i, owner = 0, Center = new Vector2(1600 + i * 320, 1600) };
            var sentry = new PsychicFieldProjectile();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(sentry, projectile);
            typeof(ModType).GetProperty("Mod", All).SetValue(sentry, mod);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, sentry);
            var state = new SariaSentryGlobalProjectile();
            FieldInfo globals = typeof(Projectile).GetField("globalProjectiles", All);
            Type globalEntry = globals.FieldType.GetElementType();
            Array instances = Array.CreateInstance(globalEntry, 1);
            instances.SetValue(Activator.CreateInstance(globalEntry, All, null, new object[] { (ushort)0, state }, null), 0);
            globals.SetValue(projectile, instances);
            state.OnSpawn(projectile, null);
            object entry = Activator.CreateInstance(entryType, true);
            Set(entryType, entry, "Projectile", projectile);
            Set(entryType, entry, "Identity", projectile.identity);
            Set(entryType, entry, "BindingId", sentry.FullName);
            Set(entryType, entry, "SpawnOrder", typeof(SariaSentryGlobalProjectile).GetProperty("SpawnOrder", All).GetValue(state));
            entries.Add(entry);
        }
        var draws = new List<(string Number, Vector2 Position, float Scale)>();
        MethodInfo drawMethod = typeof(Utils).GetMethod("DrawBorderString", All);
        Func<SpriteBatch, string, Vector2, Color, float, float, float, int, Vector2> draw =
            (_, number, point, _, scale, _, _, _) => { draws.Add((number, point, scale)); return Vector2.Zero; };
        HookEndpointManager.Add(drawMethod, draw);
        // The draw hook isolates font rendering while preserving a real line measurement.
        var font = (DynamicSpriteFont)Activator.CreateInstance(typeof(DynamicSpriteFont), All, null, new object[] { 0f, 24, '?' }, null);
        var characters = (System.Collections.IDictionary)typeof(DynamicSpriteFont).GetField("_spriteCharacters", All).GetValue(font);
        Type glyphType = typeof(DynamicSpriteFont).GetNestedType("SpriteCharacterData", All);
        for (char value = '0'; value <= '9'; value++)
        {
            object glyph = Activator.CreateInstance(glyphType, true);
            glyphType.GetField("Glyph", All).SetValue(glyph, new Rectangle(0, 0, 12, 20));
            glyphType.GetField("Padding", All).SetValue(glyph, new Rectangle(0, 0, 0, 0));
            glyphType.GetField("Kerning", All).SetValue(glyph, new Vector3(0, 12, 0));
            characters[value] = glyph;
        }
        var fontAsset = (Asset<DynamicSpriteFont>)Activator.CreateInstance(typeof(Asset<DynamicSpriteFont>), All, null, new object[] { "sentry-map-number-font" }, null);
        foreach (FieldInfo field in fontAsset.GetType().GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(DynamicSpriteFont)) field.SetValue(fontAsset, font);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded")) field.SetValue(fontAsset, Enum.Parse(field.FieldType, "Loaded"));
        }
        var previousFont = FontAssets.MouseText;
        FontAssets.MouseText = fontAsset;
        void Draw(MapOverlayDrawContext context)
        {
            draws.Clear();
            Call(typeof(SariaSentryMapLayer), "DrawNumbers", context, 32);
        }
        try
        {
            Console.WriteLine("Map number compatibility: " + typeof(MapOverlayDrawContext).Assembly.GetName().Version
                + "; transform fields=" + string.Join(",", typeof(MapOverlayDrawContext).GetFields(All).Select(field => field.Name)));
            GameMain.mapFullscreen = true;
            panel.SetMapOpen(true);
            Set(ui, null, "<Visible>k__BackingField", true);
            Mouse(Field<Rectangle>(panel, "titleBounds").Center);
            var context = new MapOverlayDrawContext(new Vector2(10, 20), new Vector2(300, 200), null, 2f, 1.5f);
            Draw(context);
            Check(draws.Select(value => value.Number).SequenceEqual(new[] { "1", "2", "3" })
                && Vector2.Distance(draws[0].Position, new Vector2(480, 337.5f)) < 0.01f
                && Math.Abs(draws[0].Scale - 1.2f) < 0.001f,
                "menu hover draws matching sentry numbers above markers using the installed map pan, zoom and icon scale");
            GameMain.mapFullscreen = false;
            panel.SetMapOpen(false);
            Mouse(Field<Rectangle>(panel, "titleBounds").Center);
            using (Mask())
            {
                Draw(context);
                Check(draws.Count == 3 && PlayerInput.MouseX < 0,
                    "minimap labels retain menu hover while lower map controls receive masked input");
                using (Mask())
                {
                    Draw(context);
                    Check(draws.Count == 3, "nested input masking retains the original sentry hover");
                }
            }
            Mouse(new Point(1800, 900));
            using (Mask())
            {
                Draw(context);
                Check(draws.Count == 0, "masking away from the menu does not fabricate sentry hover");
            }
            GameMain.mapFullscreen = true;
            panel.SetMapOpen(true);
            Mouse(Field<Rectangle>(panel, "titleBounds").Center);
            entries.RemoveAt(0);
            Draw(context);
            Check(draws.Select(value => value.Number).SequenceEqual(new[] { "1", "2" }) && draws[0].Position.X == 520f,
                "numbers follow the current menu order after a sentry disappears");
            var stale = Field<Projectile>(entries[0], "Projectile"); stale.identity++;
            Draw(context);
            Check(draws.Count == 1 && draws[0].Number == "2", "reused projectile slots do not receive a stale sentry number");
            stale.identity--;
            Draw(new MapOverlayDrawContext(Vector2.Zero, Vector2.Zero, new Rectangle(0, 0, 10, 10), 1f, 1f));
            Check(draws.Count == 0, "off-map markers and labels remain clipped on the minimap");
            Mouse(new Point(1800, 900));
            Draw(context);
            Check(draws.Count == 0, "map numbers disappear when the pointer leaves the sentry menu");
            Mouse(Field<Rectangle>(panel, "titleBounds").Center);
            panel.ToggleCollapsed();
            Draw(context);
            Check(draws.Count == 0, "collapsed sentry menus do not expose map numbers");
            panel.ToggleCollapsed();
            GameMain.hideUI = true;
            Draw(context);
            Check(draws.Count == 0, "hidden UI does not expose sentry numbers");
        }
        finally
        {
            HookEndpointManager.Remove(drawMethod, draw);
            FontAssets.MouseText = previousFont;
            entries.Clear(); GameMain.hideUI = GameMain.mapFullscreen = false;
            panel.SetMapOpen(false); settings.Collapsed = false; panel.PrepareLayout();
        }
    }

    private static void CheckTitle(SariaSentryUIPanel panel)
    {
        Rectangle title = Field<Rectangle>(panel, "titleBounds");
        Rectangle lettering = new Rectangle(2, 3, 140, 18);
        Rectangle interior = new Rectangle(title.X + 8, title.Y + 7, title.Width - 18, title.Height - 15);
        float scale = (float)Call(typeof(SariaSentryUIPanel), "GetTitleScale", lettering.Size(), title);
        Check(scale > 1.1f, "cropped title lettering retains its requested large scale when it fits");
        Check(lettering.Width * scale <= interior.Width && lettering.Height * scale <= interior.Height,
            "visible title lettering fits inside the brown interior");
        Check((float)Call(typeof(SariaSentryUIPanel), "GetTitleScale", new Vector2(500, 18), title) <= interior.Width / 500f,
            "title sizing remains bounded for unusually wide measured lettering");

        var font = (DynamicSpriteFont)FormatterServices.GetUninitializedObject(typeof(DynamicSpriteFont));
        var asset = (Asset<DynamicSpriteFont>)Activator.CreateInstance(typeof(Asset<DynamicSpriteFont>), All, null,
            new object[] { "sentry-title-font-fixture" }, null);
        foreach (FieldInfo field in asset.GetType().GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(DynamicSpriteFont)) field.SetValue(asset, font);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        Asset<DynamicSpriteFont> previousFont = FontAssets.MouseText;
        FontAssets.MouseText = asset;
        MethodInfo measureMethod = typeof(SariaSentryUIPanel).Assembly.GetType("SariaMod.UI.SariaSentryTitleLayout")
            .GetMethod("MeasureVisibleBounds", All);
        Func<DynamicSpriteFont, string, Rectangle> measure = (_, _) => lettering;
        MethodInfo drawMethod = typeof(DynamicSpriteFontExtensionMethods).GetMethod("DrawString", new[] { typeof(SpriteBatch),
            typeof(DynamicSpriteFont), typeof(string), typeof(Vector2), typeof(Color), typeof(float), typeof(Vector2),
            typeof(float), typeof(SpriteEffects), typeof(float) });
        string drawnText = null;
        float drawnScale = 0;
        Color drawnColor = default;
        Vector2 drawnPosition = default;
        Vector2 drawnOrigin = default;
        Action<SpriteBatch, DynamicSpriteFont, string, Vector2, Color, float, Vector2, float, SpriteEffects, float> draw =
            (batch, drawFont, text, position, color, rotation, origin, factor, effects, depth) =>
            { drawnText = text; drawnScale = factor; drawnColor = color; drawnPosition = position; drawnOrigin = origin; };
        MethodInfo logMethod = typeof(SariaSentryUIPanel).Assembly.GetType("SariaMod.Diagnostics.SariaSentryUiDiagnostics")
            .GetMethod("RecordTitle", All);
        Action<Rectangle, Rectangle, Rectangle, float, Vector2, Color> log = (_, _, _, _, _, _) => { };
        HookEndpointManager.Add(measureMethod, measure);
        HookEndpointManager.Add(drawMethod, draw);
        HookEndpointManager.Add(logMethod, log);
        try
        {
            typeof(SariaSentryUIPanel).GetMethod("DrawTitle", All).Invoke(panel, new object[] { GameMain.spriteBatch });
            Vector2 renderedCenter = drawnPosition + (new Vector2(lettering.X + lettering.Width * 0.5f,
                lettering.Y + lettering.Height * 0.5f) - drawnOrigin) * drawnScale;
            Vector2 interiorCenter = new Vector2(interior.X + interior.Width * 0.5f, interior.Y + interior.Height * 0.5f);
            Check(drawnText == "Saria Sentries" && Math.Abs(drawnScale - scale) < 0.0001f
                && Vector2.Distance(renderedCenter, interiorCenter) < 0.001f && drawnColor == new Color(164, 20, 38),
                "title draw centers visible letters with nonzero glyph bearings and uses the brighter red without a black outline");
        }
        finally
        {
            HookEndpointManager.Remove(measureMethod, measure);
            HookEndpointManager.Remove(drawMethod, draw);
            HookEndpointManager.Remove(logMethod, log);
            FontAssets.MouseText = previousFont;
        }
    }
}
