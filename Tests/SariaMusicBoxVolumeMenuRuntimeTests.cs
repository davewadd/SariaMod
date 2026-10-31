using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.Utils;
using ReLogic.Content;
using ReLogic.Graphics;
using SariaMod.UI;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.Localization;
using GameMain = Terraria.Main;

internal static class SariaMusicBoxVolumeMenuRuntimeTests
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static int cursorDraws;
    private static int lastScaleIndex;
    private static string lastStep;

    internal static void Run(ContentManager content, GraphicsDevice device, SpriteBatch batch, GraphicsDeviceManager graphics)
    {
        TextureAssets.InventoryBack13 = Asset(content.Load<Texture2D>("Images/Inventory_Back13"));
        FontAssets.ItemStack = Asset(content.Load<DynamicSpriteFont>("Fonts/Item_Stack"));
        for (int i = 0; i < TextureAssets.Cursors.Length; i++)
            TextureAssets.Cursors[i] = Asset(content.Load<Texture2D>("Images/UI/Cursor_" + i));
        Lang.InitializeLegacyLocalization();
        GameMain.player[0] = new Player();
        GameMain.myPlayer = 0;
        GameMain.instance = (GameMain)FormatterServices.GetUninitializedObject(typeof(GameMain));
        GameMain.graphics = graphics;
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(device);
        GameMain.screenWidth = 1100;
        GameMain.screenHeight = 800;
        GameMain.mouseX = 40;
        GameMain.mouseY = 40;
        GameMain.cursorColor = Color.White;
        GameMain.cursorScale = 1f;
        GameMain.mouseLeft = false;
        GameMain.gameMenu = false;
        GameMain.ingameOptionsWindow = true;
        PlayerInput.GamepadThumbstickLeft = Vector2.Zero;

        using var target = new RenderTarget2D(device, 1100, 800, false, SurfaceFormat.Color, DepthFormat.None);
        Action<GameMain, SpriteBatch> withoutCapacityFix = BuildSettingsDraw(includeCapacityFix: false);
        Action<GameMain, SpriteBatch> correctedDraw = BuildSettingsDraw(includeCapacityFix: true);

        ResetNativeArrays();
        device.SetRenderTarget(target);
        device.Clear(Color.Transparent);
        batch.Begin();
        bool reproduced = false;
        try { withoutCapacityFix(GameMain.instance, batch); }
        catch (IndexOutOfRangeException) { reproduced = true; }
        catch (Exception exception) { throw new InvalidOperationException("Complete settings fixture failed at " + lastStep + ", row=" + lastScaleIndex, exception); }
        finally { batch.End(); }
        Check(reproduced && lastScaleIndex == 16 && cursorDraws == 0,
            "the old complete General menu reproduces index 16 in a 16-entry array and skips its cursor");

        ResetNativeArrays();
        device.Clear(Color.Transparent);
        batch.Begin();
        correctedDraw(GameMain.instance, batch);
        batch.End();
        Check(IngameOptions.rightScale.Length == 17 && lastScaleIndex == 16 && cursorDraws == 1,
            "the corrected complete General menu starts with native arrays and reaches the cursor after every row");
        var pixels = new Color[1100 * 800];
        target.GetData(pixels);
        int cursorPixels = Enumerable.Range(40, 30).Sum(y => Enumerable.Range(40, 30).Count(x => pixels[y * 1100 + x].A > 0));
        Check(cursorPixels > 0, "the real Terraria cursor renders visible pixels after the complete settings menu");
        using (var output = File.Create("Performance/Temporary/Reports/SariaMusicBoxCompleteGeneralMenu.png"))
            target.SaveAsPng(output, 1100, 800);

        IngameOptions.rightScale = new float[8];
        IngameOptions.skipRightSlot = new bool[8];
        cursorDraws = 0;
        device.Clear(Color.Transparent);
        batch.Begin();
        correctedDraw(GameMain.instance, batch);
        batch.End();
        Check(IngameOptions.rightScale.Length == 17 && IngameOptions.skipRightSlot.Length == 17 && cursorDraws == 1,
            "the draw-entry guard also repairs undersized arrays before any native settings row uses them");

        var drawMenuSlider = (Action)typeof(SariaMusicBoxVolumeSettings).GetMethod("DrawMenuSlider", All).CreateDelegate(typeof(Action));
        foreach (int mode in new[] { 0, 1, 2, 11, 112, 1125, 888 })
        {
            GameMain.menuMode = mode;
            Vector2 position = IngameOptions.valuePosition;
            drawMenuSlider();
            Check(IngameOptions.valuePosition == position,
                "music box controls leave non-volume main menu " + mode + " untouched");
        }
    }

    private static void ResetNativeArrays()
    {
        IngameOptions.rightScale = Enumerable.Repeat(0.7f, 16).ToArray();
        IngameOptions.skipRightSlot = new bool[20];
        IngameOptions.category = 0;
        IngameOptions.oldLeftHover = IngameOptions.leftHover = -1;
        IngameOptions.oldRightHover = IngameOptions.rightHover = -1;
        IngameOptions.rightLock = -1;
        cursorDraws = 0;
        lastScaleIndex = -1;
    }

    private static Action<GameMain, SpriteBatch> BuildSettingsDraw(bool includeCapacityFix)
    {
        using var definition = new DynamicMethodDefinition(typeof(IngameOptions).GetMethod("Draw", All));
        using var context = new ILContext(definition.Definition);
        var patch = (ILContext.Manipulator)typeof(SariaMusicBoxVolumeSettings).GetMethod("AddIngameSlider", All)
            .CreateDelegate(typeof(ILContext.Manipulator));
        context.Invoke(il =>
        {
            patch(il);
            var cursor = new ILCursor(il);
            foreach (Instruction instruction in il.Body.Instructions.ToArray())
            {
                if (instruction.Operand is not MethodReference step
                    || instruction.OpCode != OpCodes.Call && instruction.OpCode != OpCodes.Callvirt
                    || instruction.Previous?.OpCode.OpCodeType == OpCodeType.Prefix) continue;
                cursor.Goto(instruction);
                cursor.Emit(OpCodes.Ldstr, step.FullName);
                cursor.EmitDelegate<Action<string>>(RecordStep);
            }
            foreach (Instruction instruction in il.Body.Instructions.ToArray())
            {
                if (instruction.Operand is not MethodReference method) continue;
                if (!includeCapacityFix && method.DeclaringType.FullName == typeof(SariaMusicBoxVolumeSettings).FullName
                    && method.Name == "EnsureSettingsCapacity")
                {
                    cursor.Goto(instruction);
                    cursor.Remove();
                }
                // Peripheral UI services need the game's full application shell. Keep the actual settings
                // control flow, row indexing, native drawing helpers, and real cursor drawing in this test.
                if (method.DeclaringType.FullName == typeof(GameMain).FullName
                    && method.Name is "DrawInterface_29_SettingsButton" or "DrawGamepadInstructions")
                {
                    cursor.Goto(instruction);
                    cursor.Remove();
                }
                if (method.DeclaringType.FullName == typeof(GameMain).FullName
                    && method.Name is "GUIBarsDraw" or "DrawMouseOver")
                {
                    cursor.Goto(instruction);
                    cursor.Remove();
                    cursor.Emit(OpCodes.Pop);
                }
                if (method.DeclaringType.FullName == "Terraria.UI.Gamepad.UILinkPointNavigator" && method.Name == "SetPosition")
                {
                    cursor.Goto(instruction);
                    cursor.Remove();
                    cursor.Emit(OpCodes.Pop);
                    cursor.Emit(OpCodes.Pop);
                }
                if (method.DeclaringType.FullName == typeof(GameMain).FullName && method.Name == "DrawCursor")
                {
                    cursor.Goto(instruction, MoveType.After);
                    cursor.EmitDelegate<Action>(RecordCursor);
                }
            }
            foreach (Instruction instruction in il.Body.Instructions.ToArray())
            {
                if (instruction.OpCode != OpCodes.Ldelem_R4 || instruction.Previous?.Previous == null
                    || !instruction.Previous.Previous.MatchLdsfld(typeof(IngameOptions), "rightScale")) continue;
                cursor.Goto(instruction);
                cursor.Emit(OpCodes.Dup);
                cursor.EmitDelegate<Action<int>>(RecordScaleIndex);
            }
        });
        foreach (Instruction instruction in definition.Definition.Body.Instructions)
        {
            if (instruction.OpCode.OperandType == OperandType.ShortInlineBrTarget)
            {
                string longName = instruction.OpCode.Code.ToString()[..^2];
                instruction.OpCode = (OpCode)typeof(OpCodes).GetField(longName).GetValue(null);
            }
        }
        return (Action<GameMain, SpriteBatch>)definition.Generate().CreateDelegate(typeof(Action<GameMain, SpriteBatch>));
    }

    private static Asset<T> Asset<T>(T value) where T : class
    {
        var asset = (Asset<T>)Activator.CreateInstance(typeof(Asset<T>), All, null, new object[] { "complete-music-box-menu-test" }, null);
        foreach (FieldInfo field in asset.GetType().GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(T)) field.SetValue(asset, value);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        return asset;
    }

    private static void RecordCursor() => cursorDraws++;
    private static void RecordScaleIndex(int index) => lastScaleIndex = index;
    private static void RecordStep(string step) => lastStep = step;

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + description + "; lastScaleIndex=" + lastScaleIndex + ", cursorDraws=" + cursorDraws);
        Console.WriteLine("PASS: " + description);
    }
}
