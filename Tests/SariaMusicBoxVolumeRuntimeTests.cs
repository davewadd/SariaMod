using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.Utils;
using SariaMod.MusicChanges;
using SariaMod.UI;
using Terraria;
using Terraria.IO;
using GameMain = Terraria.Main;

internal static class SariaMusicBoxVolumeRuntimeTests
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static int checks;

    public static int Main(string[] args)
    {
        string install = @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes") && !path.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string root = Path.Combine(install, name.Name + ".dll");
            string path = File.Exists(root) ? root : libraries.FirstOrDefault(candidate => Path.GetFileNameWithoutExtension(candidate) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try
        {
            Run(install);
            SariaMusicBoxVolumePlaybackRuntimeTests.Run(expectCorrection: !args.Contains("--reproduce-cutout"));
            int packageArgument = Array.IndexOf(args, "--package");
            if (packageArgument >= 0) CheckPackage(args[packageArgument + 1]);
            if (args.Contains("--render")) SariaMusicBoxVolumeSettingsGpuTests.Run(install);
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string install)
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        GameMain.SceneMetrics = new SceneMetrics();
        GameMain.SceneMetrics.ActiveMusicBox = -1;
        GameMain.musicBox2 = -1;
        GameMain.gameMenu = false;
        GameMain.musicFade = new float[100];
        Console.WriteLine("Checking independent volume selection and crossfades...");
        CheckVolumeRouting();
        SariaMusicBoxVolumeAudioRuntimeTests.Run();
        CheckSettingsCapacity();
        Console.WriteLine("Checking the hooks against installed tModLoader methods...");
        CheckHook(typeof(GameMain), "UpdateAudio", typeof(SariaMusicBoxVolumeSystem), "SeparateMusicBoxVolume", 7);
        CheckHook(typeof(IngameOptions), "Draw", typeof(SariaMusicBoxVolumeSettings), "AddIngameSlider", 2);
        CheckHook(typeof(GameMain), "DrawMenu", typeof(SariaMusicBoxVolumeSettings), "AddMenuSlider", 1);
        Console.WriteLine("Checking saved preference and all four free music-box recipes...");
        CheckPersistence();
        CheckRecipes();
        Console.WriteLine($"Passed {checks} music-box volume, mute, source, crossfade, settings-hook, persistence, and recipe checks.");
    }

    private static object Call(string method, params object[] args)
        => typeof(SariaMusicBoxVolumeSystem).GetMethod(method, All).Invoke(null, args);

    private static float Gate(float value) => (float)Call("KeepMusicBoxSelection", value, Call("SelectMusicBox"));
    private static float Track(float value, int track) => (float)Call("GetTrackVolume", value, track);
    private static void Remember() => Call("RememberSelectedTrack", Call("SelectMusicBox"));

    private static void CheckVolumeRouting()
    {
        SariaMusicBoxVolumeSystem.Volume = 0.7f;
        Check(Gate(0f) == 0f, "normal music stays muted without an active box");
        Check(Track(0.2f, 10) == 0.2f, "ordinary music keeps the original Music volume");
        GameMain.SceneMetrics.ActiveMusicBox = 0;
        GameMain.curMusic = 10;
        Remember();
        Check(Gate(0f) == 1f && Track(0f, 10) == 0.7f, "a placed vanilla box is audible with Music at zero");
        Check(Track(0.2f, 11) == 0.2f, "background music fading under a box retains its own volume");
        SariaMusicBoxVolumeSystem.Volume = 0f;
        Check(Gate(0f) == 0f && Track(1f, 10) == 0f, "a muted box cannot bypass Music mute and its outgoing track is silent");
        SariaMusicBoxVolumeSystem.Volume = 0.4f;
        GameMain.SceneMetrics.ActiveMusicBox = -1;
        GameMain.musicFade[10] = 0.5f;
        GameMain.curMusic = 11;
        Remember();
        Check(Track(0.8f, 10) == 0.4f && Track(0.8f, 11) == 0.8f, "outgoing box and incoming biome crossfade with separate volumes");
        GameMain.musicFade[10] = 0f;
        Check(Track(0.8f, 10) == 0.8f, "a finished box fade releases its track classification");
        GameMain.musicBox2 = 95;
        GameMain.curMusic = 95;
        Remember();
        Check(Track(0f, 95) == 0.4f, "equipped mod boxes also bypass a muted Music slider");
        GameMain.musicBox2 = -1;
        Remember();
        Check(Track(0.6f, 95) == 0.6f, "the same song as biome music immediately uses Music volume");
        GameMain.gameMenu = true;
        GameMain.SceneMetrics.ActiveMusicBox = 0;
        Check(Gate(0f) == 0f, "stale world box state cannot unmute menu music");
        SariaMusicBoxVolumeSystem.Volume = -1f;
        Check(SariaMusicBoxVolumeSystem.Volume == 0f, "negative saved volumes clamp to mute");
        SariaMusicBoxVolumeSystem.Volume = 2f;
        Check(SariaMusicBoxVolumeSystem.Volume == 1f, "oversized saved volumes clamp to full");
        SariaMusicBoxVolumeSystem.Volume = float.NaN;
        Check(SariaMusicBoxVolumeSystem.Volume == 1f, "invalid saved volumes are repaired");
    }

    private static void CheckHook(Type target, string methodName, Type owner, string manipulatorName, int delegates)
    {
        using var definition = new DynamicMethodDefinition(target.GetMethod(methodName, All));
        int count = definition.Definition.Body.Instructions.Count;
        using var context = new ILContext(definition.Definition);
        var manipulator = (ILContext.Manipulator)owner.GetMethod(manipulatorName, All).CreateDelegate(typeof(ILContext.Manipulator));
        context.Invoke(manipulator);
        int newCalls = definition.Definition.Body.Instructions.Count(instruction => instruction.OpCode == OpCodes.Call
            && instruction.Operand is MethodReference reference && reference.DeclaringType.FullName == owner.FullName);
        Check(newCalls == delegates, $"{target.Name}.{methodName} contains all {delegates} expected production delegates");
        Check(definition.Definition.Body.Instructions.Count > count, $"{methodName} was patched");
        Check(definition.Generate() != null, $"the real patched {methodName} generates executable code");
    }

    private static void CheckPersistence()
    {
        string path = Path.GetFullPath("Performance/Temporary/Logs/SariaMusicBoxVolumePreferencesTest.json");
        var preferences = new Preferences(path);
        preferences.Put("SariaMusicBoxVolume", 0.35f);
        float value = 1f;
        preferences.Get("SariaMusicBoxVolume", ref value);
        Check(value == 0.35f, "Terraria preferences round-trip the independent music-box volume");
        Check(preferences.Save(), "Terraria saves the independent music-box volume to disk");
        var reloaded = new Preferences(path);
        Check(reloaded.Load(), "Terraria loads the saved preference file");
        value = 1f;
        reloaded.Get("SariaMusicBoxVolume", ref value);
        Check(value == 0.35f, "Music Boxes volume survives a preferences reload");
        // Native Main.SaveSettings clears all preferences before Save raises OnSave.
        var handler = (Action<Preferences>)typeof(SariaMusicBoxVolumeSystem).GetMethod("SaveVolumeSetting", All)
            .CreateDelegate(typeof(Action<Preferences>));
        var settings = new Preferences(path);
        settings.OnSave += handler;
        SariaMusicBoxVolumeSystem.Volume = 0.6f;
        settings.Put("SariaMusicBoxVolume", 0.35f);
        settings.Clear();
        Check(settings.Save(), "Terraria saves settings with the production save event attached");
        settings.OnSave -= handler;
        reloaded = new Preferences(path);
        Check(reloaded.Load(), "Terraria loads the settings written after a native clear");
        value = 1f;
        reloaded.Get("SariaMusicBoxVolume", ref value);
        Check(value == 0.6f, "the production save event restores the slider value after the native settings clear");
    }

    private static void CheckSettingsCapacity()
    {
        float[] nativeScales = IngameOptions.rightScale.ToArray();
        bool[] nativeSlots = IngameOptions.skipRightSlot.ToArray();
        Check(nativeScales.Length == 16 && nativeSlots.Length == 20,
            "the fixture starts with the installed game's real 16-scale and 20-slot arrays");
        typeof(SariaMusicBoxVolumeSettings).GetMethod("EnsureSettingsCapacity", All).Invoke(null, null);
        Check(IngameOptions.rightScale.Length >= 17 && IngameOptions.skipRightSlot.Length >= 17,
            "the additional row has valid storage through its last row, index 16");
        Check(IngameOptions.rightScale.Take(nativeScales.Length).SequenceEqual(nativeScales)
            && IngameOptions.skipRightSlot.Take(nativeSlots.Length).SequenceEqual(nativeSlots),
            "capacity growth preserves all existing settings state");
        var grown = IngameOptions.rightScale;
        typeof(SariaMusicBoxVolumeSettings).GetMethod("EnsureSettingsCapacity", All).Invoke(null, null);
        Check(ReferenceEquals(grown, IngameOptions.rightScale), "the draw guard does not allocate again at sufficient capacity");
    }

    private static void CheckRecipes()
    {
        using var module = ModuleDefinition.ReadModule(typeof(SariaMusicBoxVolumeSystem).Assembly.Location);
        var recipeMethod = module.Types.Single(type => type.FullName == "SariaMod.TestItemRecipes").Methods.Single(method => method.Name == "AddRecipes");
        string[] boxes = { "ForestMusicBox", "OtherworldSpacMusicBox", "ShipwreckMusicBox", "WorldMapMusicBox" };
        foreach (string box in boxes)
        {
            var itemType = recipeMethod.Body.Instructions.Single(instruction => instruction.Operand is GenericInstanceMethod method
                && method.Name == "ItemType" && method.GenericArguments.Single().FullName == "SariaMod.Items." + box);
            Check(itemType.Next.MatchLdcI4(1)
                && itemType.Next.Next.Operand is MethodReference create && create.Name == "Create"
                && itemType.Next.Next.Next.Operand is MethodReference register && register.Name == "Register",
                box + " has a free recipe with no ingredients or crafting station");
        }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + description);
        checks++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckPackage(string path)
    {
        Type packageType = typeof(GameMain).Assembly.GetType("Terraria.ModLoader.Core.TmodFile", true);
        object package = Activator.CreateInstance(packageType, All, null, new object[] { path, null, null }, null);
        using var opened = (IDisposable)packageType.GetMethod("Open", All).Invoke(package, null);
        byte[] bytes = (byte[])packageType.GetMethod("GetBytes", All, null, new[] { typeof(string) }, null)
            .Invoke(package, new object[] { "SariaMod.dll" });
        using var module = ModuleDefinition.ReadModule(new MemoryStream(bytes));
        Console.WriteLine("Package MVID=" + module.Mvid + ", tested MVID=" + typeof(SariaMusicBoxVolumeSystem).Assembly.ManifestModule.ModuleVersionId);
        using var testedModule = ModuleDefinition.ReadModule(typeof(SariaMusicBoxVolumeSystem).Assembly.Location);
        foreach (string typeName in new[] { typeof(SariaMusicBoxVolumeSystem).FullName, typeof(SariaMusicBoxVolumeSettings).FullName })
        {
            var installedType = module.Types.Single(type => type.FullName == typeName);
            var testedType = testedModule.Types.Single(type => type.FullName == typeName);
            if (TypeImplementation(installedType) != TypeImplementation(testedType))
            {
                File.WriteAllText("Performance/Temporary/Reports/SariaMusicBoxInstalledImplementation.txt", TypeImplementation(installedType));
                File.WriteAllText("Performance/Temporary/Reports/SariaMusicBoxTestedImplementation.txt", TypeImplementation(testedType));
            }
            Check(TypeImplementation(installedType) == TypeImplementation(testedType),
                "the installed " + typeName + " exactly matches the tested feature implementation");
        }
        var installedRecipes = module.Types.Single(type => type.FullName == "SariaMod.TestItemRecipes").Methods.Single(method => method.Name == "AddRecipes");
        var testedRecipes = testedModule.Types.Single(type => type.FullName == "SariaMod.TestItemRecipes").Methods.Single(method => method.Name == "AddRecipes");
        Check(MethodImplementation(installedRecipes) == MethodImplementation(testedRecipes),
            "the installed testing recipes exactly match the checked recipes");
        Console.WriteLine("Installed package verified: " + path + ", assembly MVID=" + module.Mvid);
    }

    private static string TypeImplementation(TypeDefinition type)
        => string.Join("\n", type.Fields.Select(field => field.FullName + ":" + field.Attributes))
            + string.Join("\n", type.Methods.Select(MethodImplementation))
            + string.Join("\n", type.NestedTypes.Select(TypeImplementation));

    private static string MethodImplementation(MethodDefinition method)
        => method.FullName + ":" + method.Attributes + (method.HasBody
            ? string.Join("\n", method.Body.Instructions.Select(instruction => instruction.ToString())) : "");
}
