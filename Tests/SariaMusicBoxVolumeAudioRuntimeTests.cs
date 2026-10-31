using System;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.Utils;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Items.Strange;
using SariaMod.MusicChanges;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static class SariaMusicBoxVolumeAudioRuntimeTests
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static int checks;
    private static object Audio(string method, params object[] args)
        => typeof(SariaMusicBoxVolumeSystem).GetMethod(method, All).Invoke(null, args);

    internal static void Run()
    {
        GameMain.gameMenu = false;
        GameMain.musicFade = new float[110];
        Audio("ResetMusicSources");
        Action<GameMain> select = BuildNativeSelection(false);
        Action<GameMain> oldSelection = BuildNativeSelection(true);
        var realScene = new SceneMetrics();
        GameMain.SceneMetrics = realScene;

        // Execute Terraria's actual box mapping and mute gates. The normal
        // biome/event selector's output is the input to this bounded method.
        foreach (int placed in new[] { -1, 0, 95 })
        foreach (int equipped in new[] { -1, 1, 96 })
        foreach (float music in new[] { 0f, 0.65f })
        foreach (float boxes in new[] { 0f, 0.4f, 1f })
        {
            Audio("ResetMusicSources");
            Scan(realScene, placed, visual: true);
            GameMain.musicBox2 = equipped;
            GameMain.musicVolume = music;
            SariaMusicBoxVolumeSystem.Volume = boxes;
            GameMain.newMusic = 17;
            select(null);
            int source = equipped >= 0 ? equipped : placed;
            int expected = boxes > 0f && source >= 0 ? Map(source) : music > 0f ? 17 : 0;
            Check(GameMain.curMusic == expected,
                $"native selection placed={placed}, equipped={equipped}, Music={music}, Boxes={boxes}: {expected}");
            if (expected > 0)
                Check((float)Audio("GetTrackVolume", music, expected) == (boxes > 0f && source >= 0 ? boxes : music),
                    "the selected track uses its source's independent volume");
            Check(GameMain.musicVolume == music, "audio selection never writes the Music slider");
        }

        Audio("ResetMusicSources");
        Scan(realScene, 0, visual: true);
        GameMain.musicBox2 = -1;
        GameMain.musicVolume = 0.8f;
        SariaMusicBoxVolumeSystem.Volume = 0f;
        GameMain.newMusic = 17;
        oldSelection(null);
        Check(GameMain.curMusic == 1 && (float)Audio("GetTrackVolume", 0.8f, 1) == 0f,
            "the former selection reproduces a muted box suppressing audible area music");
        GameMain.newMusic = 17;
        select(null);
        Check(GameMain.curMusic == 17 && (float)Audio("GetTrackVolume", 0.8f, 17) == 0.8f,
            "muting a placed box restores the native area track");
        GameMain.newMusic = 1;
        select(null);
        Check(GameMain.curMusic == 1 && (float)Audio("GetTrackVolume", 0.8f, 1) == 0.8f,
            "the same song switches back to Music volume when selected by the area");
        Console.WriteLine("PASS: native selector matrix and reproduction/correction of muted-box priority.");

        CheckCameraTransition(realScene, select, oldSelection);
        Console.WriteLine("PASS: old Link Cable cutout reproduced; 120 camera transitions retain independent box playback.");
        CheckNativeVisualScan(select);
        new SariaMusicBoxVolumeSystem().OnWorldUnload();
        GameMain.SceneMetrics = new SceneMetrics();
        GameMain.musicBox2 = -1;
        Check((int)Audio("SelectMusicBox") == -1, "world changes release the cached placed box");
        var loaded = new SariaMusicBoxVolumeSystem();
        loaded.Load();
        loaded.Unload();
        Console.WriteLine("PASS: production audio and scene-scan hooks register and unload against installed tModLoader.");
        Console.WriteLine($"PASS: {checks} native music selection, scan, mute and camera-transition checks.");
    }

    private static int Map(int box) => box == 0 ? 1 : box == 1 ? 2 : box;

    private static void Scan(SceneMetrics scene, int box, bool visual)
    {
        On.Terraria.SceneMetrics.orig_ScanAndExportToMain original = (metrics, settings) => metrics.ActiveMusicBox = box;
        var settings = new SceneMetricsScanSettings {
            BiomeScanCenterPositionInWorld = new Vector2(400, 400),
            VisualScanArea = visual ? new Rectangle(10, 10, 40, 40) : null
        };
        Audio("RememberVisibleMusicBox", original, scene, settings);
    }

    private static void CheckCameraTransition(SceneMetrics realScene, Action<GameMain> select, Action<GameMain> oldSelection)
    {
        var player = new Player { whoAmI = 0, active = true, position = new Vector2(400, 400) };
        var fairy = new FairyPlayer { LinkCable = true };
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(fairy, player);
        typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { fairy });
        Register(fairy);
        var heal = new HealBall();
        typeof(ModItem).GetProperty("Entity", All).SetValue(heal, new Item { type = ItemID.Wood });
        Register(heal);
        var blood = new BloodmoonBuff();
        typeof(ModBuff).GetProperty("Type", All).SetValue(blood, 301);
        Register(blood);
        var eclipse = new EclipseBuff();
        typeof(ModBuff).GetProperty("Type", All).SetValue(eclipse, 302);
        Register(eclipse);
        var saria = new Saria();
        var projectile = new Projectile { type = 100, owner = 0, active = true, width = 48, height = 78,
            position = new Vector2(420, 400) };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, saria);
        Register(saria);
        player.inventory[0].type = ItemID.Wood;
        player.ownedProjectileCounts[100] = 1;
        GameMain.player[0] = player;
        GameMain.myPlayer = 0;
        GameMain.netMode = NetmodeID.SinglePlayer;
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();
        GameMain.projectile[0] = projectile;

        Type perception = typeof(SariaPerceptionSystem);
        var cameraScene = new SceneMetrics();
        var cameraPlayer = new Player { position = projectile.Center - player.Size * 0.5f };
        perception.GetField("cameraSubject", All).SetValue(null, projectile);
        perception.GetField("cameraPlayer", All).SetValue(null, cameraPlayer);
        perception.GetField("cameraMetrics", All).SetValue(null, cameraScene);
        try
        {
            Audio("ResetMusicSources");
            GameMain.SceneMetrics = realScene;
            Scan(realScene, 95, visual: true);
            Scan(cameraScene, -1, visual: false);
            GameMain.musicBox2 = -1;
            GameMain.musicVolume = 0f;
            SariaMusicBoxVolumeSystem.Volume = 0.7f;
            Vector2 bodyPosition = player.position;
            On.Terraria.Main.orig_UpdateAudio before = main => {
                Check(ReferenceEquals(GameMain.SceneMetrics, cameraScene), "unchanged Link Cable supplies its camera scene during audio");
                GameMain.newMusic = 17;
                oldSelection(main);
            };
            perception.GetMethod("Hook_UpdateAudio", All).Invoke(null, new object[] { before, null });
            Check(GameMain.curMusic == 0, "the former source lookup reproduces the Link Cable music cutout");

            On.Terraria.Main.orig_UpdateAudio after = main => { GameMain.newMusic = 17; select(main); };
            for (int i = 0; i < 120; i++)
            {
                fairy.LinkCable = i % 2 == 0;
                perception.GetMethod("Hook_UpdateAudio", All).Invoke(null, new object[] { after, null });
                Check(GameMain.curMusic == 95 && (float)Audio("GetTrackVolume", 0f, 95) == 0.7f,
                    "entering and leaving Link Cable retains the box and its volume");
                Check(ReferenceEquals(GameMain.SceneMetrics, realScene) && player.position == bodyPosition,
                    "the original Link Cable context still restores scene and player state");
            }
            fairy.LinkCable = true;
            SariaMusicBoxVolumeSystem.Volume = 0f;
            GameMain.musicVolume = 0.8f;
            perception.GetMethod("Hook_UpdateAudio", All).Invoke(null, new object[] { after, null });
            Check(GameMain.curMusic == 17, "muted boxes preserve the camera area's normal selection too");
            SariaMusicBoxVolumeSystem.Volume = 0.7f;
            Scan(realScene, -1, visual: true);
            perception.GetMethod("Hook_UpdateAudio", All).Invoke(null, new object[] { after, null });
            Check(GameMain.curMusic == 17, "a later visual scan with no box releases playback instead of retaining stale music");
            Scan(realScene, 96, visual: true);
            perception.GetMethod("Hook_UpdateAudio", All).Invoke(null, new object[] { after, null });
            Check(GameMain.curMusic == 96, "a newly visible box replaces the previous one during Link Cable");
            Scan(realScene, 1000, visual: true);
            perception.GetMethod("Hook_UpdateAudio", All).Invoke(null, new object[] { after, null });
            Check(GameMain.curMusic == 17, "an unavailable mod music slot cannot reach native musicFade indexing");
        }
        finally { perception.GetMethod("ResetCameraBiome", All).Invoke(null, null); }
    }

    private static void CheckNativeVisualScan(Action<GameMain> select)
    {
        Audio("ResetMusicSources");
        GameMain.SceneMetrics = new SceneMetrics();
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)256, (ushort)256 }, null);
        var tile = GameMain.tile[20, 20];
        tile.HasTile = true;
        tile.TileType = TileID.MusicBoxes;
        tile.TileFrameX = 36;
        tile.TileFrameY = 0;
        // Standalone fixtures do not run the loader that initializes this empty hook array.
        typeof(TileLoader).GetField("HookNearbyEffects", All).SetValue(null, Array.Empty<Action<int, int, int, bool>>());
        On.Terraria.SceneMetrics.orig_ScanAndExportToMain native = (metrics, settings) => metrics.ScanAndExportToMain(settings);
        var scan = new SceneMetricsScanSettings { VisualScanArea = new Rectangle(19, 19, 3, 3) };
        Audio("RememberVisibleMusicBox", native, GameMain.SceneMetrics, scan);
        Check(GameMain.SceneMetrics.ActiveMusicBox == 0 && (int)Audio("SelectMusicBox") == 0,
            "the actual native visual tile scan supplies the playing box");
        Audio("RememberVisibleMusicBox", native, GameMain.SceneMetrics, new SceneMetricsScanSettings());
        Check(GameMain.SceneMetrics.ActiveMusicBox == -1 && (int)Audio("SelectMusicBox") == 0,
            "a native nonvisual scene reset does not erase the last visual box");
        GameMain.musicVolume = 0f;
        GameMain.newMusic = 17;
        select(null);
        Check(GameMain.curMusic == 1, "a box detected by native tiles remains independently audible after a scene reset");
        tile.TileFrameX = 0;
        Audio("RememberVisibleMusicBox", native, GameMain.SceneMetrics, scan);
        Check((int)Audio("SelectMusicBox") == -1, "switching the real tile off clears the visual box at the next scan");
    }

    private static void Register<T>(T value) => typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
        .MakeGenericType(typeof(T)).GetProperty("Instance", All).SetValue(null, value);

    private static int FormerSourceSelection()
        => GameMain.gameMenu ? -1 : GameMain.musicBox2 >= 0 ? GameMain.musicBox2 : GameMain.SceneMetrics.ActiveMusicBox;

    private static Action<GameMain> BuildNativeSelection(bool formerSource)
    {
        using var definition = new DynamicMethodDefinition(typeof(GameMain).GetMethod("UpdateAudio", All));
        using var context = new ILContext(definition.Definition);
        context.Invoke((ILContext.Manipulator)typeof(SariaMusicBoxVolumeSystem).GetMethod("SeparateMusicBoxVolume", All)
            .CreateDelegate(typeof(ILContext.Manipulator)));
        var body = definition.Definition.Body;
        var code = body.Instructions;
        Instruction selection = code.Single(i => i.Operand is MethodReference method && method.Name == "SelectMusicBox");
        if (formerSource) selection.Operand = definition.Definition.Module.ImportReference(
            typeof(SariaMusicBoxVolumeAudioRuntimeTests).GetMethod(nameof(FormerSourceSelection), All));
        while (code[0] != selection) code.RemoveAt(0);
        Instruction firstBox = code.First(i => i.MatchLdsfld<GameMain>("musicBox2"));
        int applicationStart = code.IndexOf(code.First(i => i.MatchLdsfld<GameMain>("dedServ")));
        for (int i = applicationStart; code[i] != firstBox; i++) { code[i].OpCode = OpCodes.Nop; code[i].Operand = null; }
        // The audio device is outside selection. Retain the actual curMusic
        // assignment and production source bookkeeping after those two calls.
        foreach (Instruction instruction in code.Where(i => i.Operand is MethodReference method
            && method.DeclaringType.FullName == "Terraria.Audio.IAudioSystem"
            && (method.Name == "Update" || method.Name == "UpdateMisc")).ToArray())
        {
            instruction.Previous.OpCode = OpCodes.Nop;
            instruction.Previous.Operand = null;
            instruction.OpCode = OpCodes.Nop;
            instruction.Operand = null;
        }
        Instruction end = code.First(i => i.Operand is MethodReference method && method.Name == "RememberSelectedTrack").Next;
        while (code.Last() != end) code.RemoveAt(code.Count - 1);
        end.OpCode = OpCodes.Ret;
        end.Operand = null;
        body.ExceptionHandlers.Clear();
        foreach (Instruction instruction in code)
            if (instruction.OpCode.OperandType == OperandType.ShortInlineBrTarget)
                instruction.OpCode = (OpCode)typeof(OpCodes).GetField(instruction.OpCode.Code.ToString()[..^2]).GetValue(null);
        return (Action<GameMain>)definition.Generate().CreateDelegate(typeof(Action<GameMain>));
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        checks++;
    }
}
