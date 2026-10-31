using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.Utils;
using SariaMod.Items.Bands;
using Terraria;
using GameMain = Terraria.Main;

internal static class PotionAccessoryTooltipRuntimeLoader
{
    public static int Main(string[] args)
    {
        bool verifyPackage = args.Length == 2 && args[0] == "--package";
        string install = verifyPackage ? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader"
            : args.FirstOrDefault() ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes") && !path.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string rootPath = Path.Combine(install, name.Name + ".dll");
            string path = File.Exists(rootPath) ? rootPath
                : libraries.FirstOrDefault(candidate => Path.GetFileNameWithoutExtension(candidate) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try
        {
            InitializePaths();
            if (verifyPackage) VerifyPackage(args[1]);
            else Run();
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run() => PotionAccessoryTooltipRuntimeTests.Run();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void VerifyPackage(string path) => PotionAccessoryTooltipRuntimeTests.VerifyPackage(path);
}

public sealed class TooltipArgumentFixture
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public int[] Read(object info, int rare, byte diff, int X, int Y) => new[] { rare, diff, X, Y };
}

internal static class PotionAccessoryTooltipRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static readonly Type SystemType = typeof(PotionAccessoryUISystem);
    private static int checks;

    public static void Run()
    {
        CheckExecutableArgumentBinding();
        CheckActualTooltipHook();
        CheckBindingValidation();
        CheckPlacement();
        CheckHoverDrawOrder();
        Console.WriteLine($"Passed {checks} potion tooltip argument, real-hook, geometry, tracking, and hover-order checks.");
    }

    public static void VerifyPackage(string path)
    {
        Type packageType = typeof(GameMain).Assembly.GetType("Terraria.ModLoader.Core.TmodFile", true);
        object package = Activator.CreateInstance(packageType, All, null, new object[] { path, null, null }, null);
        using var opened = (IDisposable)packageType.GetMethod("Open", All).Invoke(package, null);
        byte[] bytes = (byte[])packageType.GetMethod("GetBytes", All, null, new[] { typeof(string) }, null)
            .Invoke(package, new object[] { "SariaMod.dll" });
        Check(bytes != null, "installed package contains the mod assembly");
        using var module = ModuleDefinition.ReadModule(new MemoryStream(bytes));
        Guid expected = SystemType.Assembly.ManifestModule.ModuleVersionId;
        Check(module.Mvid == expected, "installed package contains the exact assembly tested by this harness");
        Console.WriteLine($"Installed package verified: {path}, assembly MVID={module.Mvid}");
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + description);
        checks++;
    }

    private static object Call(string method, params object[] args) => SystemType.GetMethod(method, All).Invoke(null, args);
    private static void Set(string name, object value) => SystemType.GetField(name, All).SetValue(null, value);
    private static T Get<T>(string name) => (T)SystemType.GetField(name, All).GetValue(null);
    private static ParameterDefinition Coordinate(ILContext context, string name)
        => (ParameterDefinition)Call("FindTooltipCoordinateParameter", context, name);

    private static int[] ExecuteFixture(bool oldIndices, bool writeX, bool writeY)
    {
        using var method = new DynamicMethodDefinition(typeof(TooltipArgumentFixture).GetMethod("Read"));
        Check(!method.Definition.HasThis && method.Definition.Parameters[3].Name == "diff"
            && method.Definition.Parameters[4].Name == "X" && method.Definition.Parameters[5].Name == "Y",
            "MonoMod's real clone adds the receiver and reproduces the shifted argument indices");
        using var context = new ILContext(method.Definition);
        context.Invoke(il =>
        {
            var cursor = new ILCursor(il);
            if (writeX)
            {
                cursor.Emit(OpCodes.Ldc_I4, oldIndices ? -12 : 1234);
                cursor.Emit(OpCodes.Starg, oldIndices ? il.Method.Parameters[3] : Coordinate(il, "X"));
            }
            if (writeY)
            {
                cursor.Emit(OpCodes.Ldc_I4, oldIndices ? 1198 : 567);
                cursor.Emit(OpCodes.Starg, oldIndices ? il.Method.Parameters[4] : Coordinate(il, "Y"));
            }
        });
        return (int[])method.Generate().Invoke(null,
            new object[] { new TooltipArgumentFixture(), null, 7, (byte)23, 1557, 834 });
    }

    private static void CheckExecutableArgumentBinding()
    {
        int[] old = ExecuteFixture(true, true, true);
        Check(old.SequenceEqual(new[] { 7, 244, 1198, 834 }),
            "old code reproduces the runtime failure: opacity wraps to 244 and real Y stays unchanged");
        Check(ExecuteFixture(false, true, true).SequenceEqual(new[] { 7, 23, 1234, 567 }),
            "named binding changes both coordinates and preserves opacity and rarity");
        Check(ExecuteFixture(false, true, false).SequenceEqual(new[] { 7, 23, 1234, 834 }),
            "X can change independently without touching Y or opacity");
        Check(ExecuteFixture(false, false, true).SequenceEqual(new[] { 7, 23, 1557, 567 }),
            "Y can change independently without touching X or opacity");
    }

    private static void ApplyAndCheckHook(MethodDefinition method)
    {
        var original = new HashSet<Instruction>(method.Body.Instructions);
        using var context = new ILContext(method);
        var manipulator = (ILContext.Manipulator)SystemType.GetMethod("IL_MouseText_DrawItemTooltip", All)
            .CreateDelegate(typeof(ILContext.Manipulator), new PotionAccessoryUISystem());
        context.Invoke(manipulator);
        Instruction[] added = method.Body.Instructions.Where(instruction => !original.Contains(instruction)).ToArray();
        var writes = added.Where(instruction => instruction.OpCode == OpCodes.Starg_S || instruction.OpCode == OpCodes.Starg)
            .Select(instruction => (ParameterDefinition)instruction.Operand).ToArray();
        Check(writes.Length == 2 && writes.All(parameter => parameter.ParameterType.MetadataType == MetadataType.Int32)
            && writes.Select(parameter => parameter.Name).OrderBy(name => name).SequenceEqual(new[] { "X", "Y" }),
            "the production manipulator writes exactly the real Int32 X and Y on the installed tooltip method");
        var reads = added.Where(instruction => instruction.OpCode == OpCodes.Ldarg_S || instruction.OpCode == OpCodes.Ldarg)
            .Select(instruction => (ParameterDefinition)instruction.Operand).ToArray();
        Check(reads.Length == 4 && reads.Count(parameter => parameter.Name == "X") == 2
            && reads.Count(parameter => parameter.Name == "Y") == 2,
            "placement and the final background probe both read the actual X/Y arguments");
        Console.WriteLine($"Production hook: hasThis={method.HasThis}, X index={Coordinate(context, "X").Index}, Y index={Coordinate(context, "Y").Index}");
    }

    private static void CheckActualTooltipHook()
    {
        MethodInfo target = typeof(GameMain).GetMethod("MouseText_DrawItemTooltip", All);
        Check(!target.IsStatic, "the installed vanilla tooltip method is an instance method");
        using (var cloned = new DynamicMethodDefinition(target))
            ApplyAndCheckHook(cloned.Definition);
        using var module = ModuleDefinition.ReadModule(typeof(GameMain).Assembly.Location);
        ApplyAndCheckHook(module.GetType("Terraria.Main").Methods.Single(method => method.Name == target.Name));
    }

    private static void CheckBindingValidation()
    {
        using var method = new DynamicMethodDefinition(typeof(TooltipArgumentFixture).GetMethod("Read"));
        using var context = new ILContext(method.Definition);
        ParameterDefinition x = Coordinate(context, "X");
        x.ParameterType = method.Definition.Module.TypeSystem.Byte;
        Check(Coordinate(context, "X") == null, "wrong coordinate argument types fail closed");
        x.ParameterType = method.Definition.Module.TypeSystem.Int32;
        x.Name = "unknown";
        Check(Coordinate(context, "X") == null, "missing coordinate names fail closed");
        x.Name = "X";
        ParameterDefinition y = Coordinate(context, "Y");
        y.Name = "X";
        Check(Coordinate(context, "X") == null, "duplicate coordinate names fail closed");
    }

    private static Rectangle Position(Vector2 mouse, Vector2 textSize, Point screen, Rectangle slot, out string placement)
    {
        object[] args = { mouse, textSize, screen, slot, null };
        Vector2 origin = (Vector2)Call("CalculateTooltipTextPosition", args);
        placement = (string)args[4];
        return new Rectangle((int)origin.X - 14, (int)origin.Y - 9, (int)textSize.X + 28, (int)textSize.Y + 13);
    }

    private static void CheckPlacement()
    {
        Point screen = new Point(1613, 907);
        Rectangle slot = new Rectangle(1545, 735, 52, 52);
        Rectangle recorded = Position(new Vector2(1545.38f, 747.9f), new Vector2(172, 145), screen, slot, out string side);
        Check(recorded == new Rectangle(1285, 581, 200, 158) && side == "above-left",
            "the recorded runtime case now has the whole card above-left with measured full-slot clearance");
        Check(!recorded.Intersects(slot), "the previously overlapping potion tooltip now clears its slot");
        Rectangle first = Position(new Vector2(1565, 755), new Vector2(172, 145), screen, slot, out _);
        Rectangle moved = Position(new Vector2(1568, 760), new Vector2(172, 145), screen, slot, out _);
        Check(moved.Location == first.Location + new Point(3, 5), "tooltip follows both mouse axes 1:1 within its slot");

        foreach (Rectangle testSlot in new[]
        {
            new Rectangle(1514, 730, 44, 44), new Rectangle(1545, 735, 52, 52),
            new Rectangle(8, 8, 52, 52), new Rectangle(1553, 8, 52, 52),
            new Rectangle(8, 847, 52, 52), new Rectangle(1553, 847, 52, 52),
            new Rectangle(780, 600, 52, 52),
        })
        foreach (Vector2 textSize in new[] { new Vector2(172, 145), new Vector2(575, 319), new Vector2(950, 260) })
        foreach (Point point in new[]
        {
            testSlot.Location, new Point(testSlot.Right - 1, testSlot.Top),
            new Point(testSlot.Left, testSlot.Bottom - 1), new Point(testSlot.Right - 1, testSlot.Bottom - 1),
            testSlot.Center,
        })
        {
            Rectangle card = Position(point.ToVector2(), textSize, screen, testSlot, out string placement);
            Check(card.Left >= 4 && card.Top >= 4 && card.Right <= screen.X - 4 && card.Bottom <= screen.Y - 4,
                $"full background stays on-screen at {point}, slot {testSlot}, placement {placement}");
            Check(!card.Intersects(testSlot), $"full slot remains visible at {point}, placement {placement}");
        }

        Set("specialTooltipAnchorUpdate", ulong.MaxValue);
        Check((Vector2)Call("CalculateSpecialTooltipPosition", 400, 500, new Vector2(200, 100)) == new Vector2(400, 500),
            "ordinary inventory tooltip coordinates remain unchanged");
    }

    private static void SetDrawnSlot(Item item, Rectangle bounds)
    {
        Set("lastDrawnSpecialTooltipSlotItem", item);
        Set("lastDrawnSpecialTooltipSlotBounds", bounds);
        Set("lastDrawnSpecialTooltipSlotKind", "equipped-accessory");
        Set("lastDrawnSpecialTooltipSlotContext", 10);
        Set("lastDrawnSpecialTooltipSlotIndex", 5);
        Set("lastDrawnSpecialTooltipSlotUpdate", GameMain.GameUpdateCount);
    }

    private static void CheckHoverDrawOrder()
    {
        var item = new Item { type = 292, stack = 1 };
        Rectangle bounds = new Rectangle(1514, 730, 44, 44);
        Set("lastDrawnSpecialTooltipSlotUpdate", ulong.MaxValue);
        Set("lastHoveredSpecialTooltipSlotUpdate", ulong.MaxValue);
        Call("RecordHoveredSpecialTooltipSlot", item, 10, 5);
        SetDrawnSlot(item, bounds);
        Call("TryRecordHoveredSpecialTooltipSlot");
        Check(Get<Rectangle>("lastHoveredSpecialTooltipSlotBounds") == bounds
            && Get<ulong>("lastHoveredSpecialTooltipSlotUpdate") == GameMain.GameUpdateCount,
            "equipped slots capture geometry when hover precedes draw");
        Set("pendingHoveredSpecialTooltipUpdate", ulong.MaxValue);
        Set("lastHoveredSpecialTooltipSlotUpdate", ulong.MaxValue);
        SetDrawnSlot(item, bounds);
        Call("RecordHoveredSpecialTooltipSlot", item, 10, 5);
        Check(Get<ulong>("lastHoveredSpecialTooltipSlotUpdate") == GameMain.GameUpdateCount,
            "storage slots capture geometry when draw precedes hover");
    }
}
