using System;
using System.Collections;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Buffs;
using Terraria;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckPlayerBiomeIsolation(Player owner, Projectile saria, FieldInfo context)
    {
        Type system = typeof(SariaPerceptionSystem);
        MethodInfo biomes = system.GetMethod("Hook_UpdateBiomes", All);
        MethodInfo scans = system.GetMethod("Hook_ScanAndExportToMain", All);
        FieldInfo modBiomes = typeof(Player).GetField("modBiomeFlags", All);
        SceneMetrics savedMetrics = GameMain.SceneMetrics;
        SceneMetrics realMetrics = new SceneMetrics();
        GameMain.SceneMetrics = realMetrics;
        Vector2 position = owner.position;
        var realFlags = new BitArray(new[] { false, true });
        object savedFlags = modBiomes.GetValue(owner);
        FieldInfo blizzardVolume = typeof(Player).GetField("_blizzardSoundVolume", All);
        object savedBlizzardVolume = blizzardVolume.GetValue(null);
        modBiomes.SetValue(owner, realFlags);
        try
        {
            system.GetMethod("PrepareCameraSubject", All).Invoke(null, new object[] { saria });
            foreach (bool outer in new[] { false, true })
            foreach (bool throws in new[] { false, true })
            foreach (bool realSnow in new[] { false, true })
            {
                context.SetValue(null, outer);
                var realEffect = new SceneEffectLoader.SceneEffectInstance();
                owner.CurrentSceneEffect = realEffect;
                blizzardVolume.SetValue(null, 0.5f);
                On.Terraria.Player.orig_UpdateBiomes update = player =>
                {
                    bool camera = !ReferenceEquals(player, owner);
                    Check(player.position == (camera ? saria.Center - player.Size * 0.5f : position),
                        "native biome computation uses the correct body's position");
                    Check((bool)context.GetValue(null) == (camera || outer), "only camera calculation adds scan isolation");
                    player.ZoneSnow = camera ? !realSnow : realSnow;
                    player.ZoneSkyHeight = false;
                    player.behindBackWall = camera;
                    if (camera)
                    {
                        Near((float)blizzardVolume.GetValue(null), 0.5f, "camera blizzard transition starts from its prior volume");
                        player.HasGardenGnomeNearby = true;
                        ((BitArray)modBiomes.GetValue(player))[0] = true;
                        player.CurrentSceneEffect = new SceneEffectLoader.SceneEffectInstance();
                        player.buffType[21] = 99;
                        Check(owner.position == position && owner.ZoneSnow == realSnow,
                            "camera query cannot change the actual player's position or biome while running");
                        if (throws) throw new InvalidOperationException("fixture biome failure");
                    }
                    else blizzardVolume.SetValue(null, 0.25f);
                };
                try { biomes.Invoke(null, new object[] { update, owner }); }
                catch (TargetInvocationException e) when (throws && e.InnerException.Message == "fixture biome failure") { }
                Check(owner.position == position && owner.ZoneSnow == realSnow && !owner.behindBackWall,
                    "camera snow and shelter never replace the player's gameplay biome");
                Check(ReferenceEquals(modBiomes.GetValue(owner), realFlags) && !realFlags[0] && realFlags[1],
                    "camera mod biome flags have independent storage");
                Check(ReferenceEquals(owner.CurrentSceneEffect, realEffect) && !owner.HasGardenGnomeNearby
                    && owner.buffType[21] != 99, "camera scene effects, luck and buff arrays cannot alter gameplay");
                Check((bool)context.GetValue(null) == outer && ReferenceEquals(GameMain.SceneMetrics, realMetrics),
                    "biome callback restores the context and metrics even after failure");

                int realScans = 0, cameraScans = 0;
                On.Terraria.SceneMetrics.orig_ScanAndExportToMain scan = (metrics, settings) =>
                {
                    bool camera = !ReferenceEquals(metrics, realMetrics);
                    Check(settings.BiomeScanCenterPositionInWorld == (camera ? saria.Center : owner.Center),
                        "each scene metric scan keeps its own center");
                    Check((bool)context.GetValue(null) == (camera || outer), "nearby tile callbacks use the right scan context");
                    if (camera) cameraScans++; else realScans++;
                    if (throws && camera) throw new InvalidOperationException("fixture scan failure");
                };
                var settings = new SceneMetricsScanSettings { BiomeScanCenterPositionInWorld = owner.Center };
                try { scans.Invoke(null, new object[] { scan, realMetrics, settings }); }
                catch (TargetInvocationException e) when (throws && e.InnerException.Message == "fixture scan failure") { }
                Check(realScans == 1 && cameraScans == 1 && (bool)context.GetValue(null) == outer,
                    "camera scans finish with exactly one real-player export, including after failure");
                if (!throws) CheckCameraBiomeScopes(owner, saria, realSnow, outer, scan);
            }
            context.SetValue(null, false);
            CheckVeilPhysicalBiome(owner, saria, biomes);
            CheckCameraBiomeCallbacks(owner);
            // Register the real detours too, so signature errors are caught before packaging.
            var loaded = new SariaPerceptionSystem();
            loaded.Load();
            loaded.Unload();
        }
        finally
        {
            GameMain.SceneMetrics = savedMetrics;
            modBiomes.SetValue(owner, savedFlags);
            blizzardVolume.SetValue(null, savedBlizzardVolume);
            context.SetValue(null, false);
            system.GetMethod("ResetCameraBiome", All).Invoke(null, null);
        }
        Console.WriteLine("PASS: separate player/camera biomes, mod flags, shelter, luck, buffs, draw/audio restoration and native hook registration.");
    }

    private sealed class CountingCameraBiome : ModBiome
    {
        internal int Queries, Entered, Inside, Left;
        public override bool IsBiomeActive(Player player) { Queries++; return player.ZoneSnow; }
        public override void OnEnter(Player player) { Entered++; }
        public override void OnInBiome(Player player) { Inside++; }
        public override void OnLeave(Player player) { Left++; }
    }

    private static void CheckCameraBiomeCallbacks(Player owner)
    {
        Type system = typeof(SariaPerceptionSystem);
        Player camera = (Player)system.GetField("cameraPlayer", All).GetValue(null);
        FieldInfo flags = typeof(Player).GetField("modBiomeFlags", All);
        object oldCameraFlags = flags.GetValue(camera);
        var loader = new BiomeLoader();
        var biome = new CountingCameraBiome();
        var list = (System.Collections.Generic.List<ModBiome>)typeof(Loader<ModBiome>).GetField("list", All).GetValue(loader);
        list.Add(biome);
        typeof(Loader).GetProperty("TotalCount", All).SetValue(loader, 1);
        flags.SetValue(camera, new BitArray(1));
        bool previous = (bool)system.GetField("InSariaContextScan", All).GetValue(null);
        system.GetField("InSariaContextScan", All).SetValue(null, true);
        try
        {
            Action<BiomeLoader, Player> original = (l, p) => l.UpdateBiomes(p);
            foreach (bool cold in new[] { true, true, false })
            {
                camera.ZoneSnow = cold;
                system.GetMethod("Hook_ModBiomes", All).Invoke(null, new object[] { original, loader, camera });
                Check(((BitArray)flags.GetValue(camera))[0] == cold, "camera evaluates the installed mod biome predicate");
            }
            Check(biome.Queries == 3 && biome.Entered == 0 && biome.Inside == 0 && biome.Left == 0,
                "camera queries cannot trigger modded biome gameplay entry, ticking or leave callbacks");
            int actualCalls = 0;
            Action<BiomeLoader, Player> actual = (l, p) => { actualCalls++; Check(ReferenceEquals(p, owner), "real player callback retains identity"); };
            system.GetMethod("Hook_ModBiomes", All).Invoke(null, new object[] { actual, loader, owner });
            Check(actualCalls == 1, "real player biome callbacks still run");
        }
        finally
        {
            flags.SetValue(camera, oldCameraFlags);
            system.GetField("InSariaContextScan", All).SetValue(null, previous);
        }
    }

    private static void CheckCameraBiomeScopes(Player owner, Projectile saria, bool realSnow, bool outer,
        On.Terraria.SceneMetrics.orig_ScanAndExportToMain scan)
    {
        Type system = typeof(SariaPerceptionSystem);
        Vector2 position = owner.position;
        SceneMetrics metrics = GameMain.SceneMetrics;
        foreach (bool fail in new[] { false, true })
        {
            On.Terraria.Main.orig_UpdateAudio audio = main =>
            {
                Check(owner.Center == saria.Center && owner.ZoneSnow != realSnow,
                    "audio sees Saria's position and biome only within its scope");
                if (fail) throw new InvalidOperationException("fixture audio failure");
            };
            try { system.GetMethod("Hook_UpdateAudio", All).Invoke(null, new object[] { audio, null }); }
            catch (TargetInvocationException e) when (fail && e.InnerException.Message == "fixture audio failure") { }
            Check(owner.position == position && owner.ZoneSnow == realSnow && ReferenceEquals(GameMain.SceneMetrics, metrics),
                "audio always restores physical player state");
            Action<GameMain, GameTime> draw = (main, time) =>
            {
                Check(owner.position == position && owner.ZoneSnow != realSnow,
                    "drawing gets the camera biome without relocating the player's body");
                system.GetMethod("Hook_ScanAndExportToMain", All).Invoke(null, new object[] {
                    scan, GameMain.SceneMetrics, new SceneMetricsScanSettings { BiomeScanCenterPositionInWorld = owner.Center } });
                Check(owner.ZoneSnow != realSnow && owner.position == position,
                    "a lighting scan inside drawing restores the active camera view");
                if (fail) throw new InvalidOperationException("fixture draw failure");
            };
            try { system.GetMethod("Hook_Draw", All).Invoke(null, new object[] { draw, null, new GameTime() }); }
            catch (TargetInvocationException e) when (fail && e.InnerException.Message == "fixture draw failure") { }
            Check(owner.position == position && owner.ZoneSnow == realSnow && ReferenceEquals(GameMain.SceneMetrics, metrics),
                "drawing always restores physical player state, including nested lighting scans");
            Check((bool)system.GetField("InSariaContextScan", All).GetValue(null) == outer, "view scopes retain an outer context");
        }
    }

    private static void CheckVeilPhysicalBiome(Player owner, Projectile saria, MethodInfo biomes)
    {
        var veil = new VeilPlayer();
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(veil, owner);
        Register(veil);
        FieldInfo players = typeof(Player).GetField("modPlayers", All);
        var original = (ModPlayer[])players.GetValue(owner);
        typeof(ModPlayer).GetProperty("Index", All).SetValue(veil, (ushort)original.Length);
        var expanded = new ModPlayer[original.Length + 1];
        Array.Copy(original, expanded, original.Length);
        expanded[^1] = veil;
        players.SetValue(owner, expanded);
        int index = 0;
        var buff = new Veil();
        try
        {
            foreach (bool playerCold in new[] { false, true })
            foreach (bool cameraCold in new[] { false, true })
            {
                owner.buffType = new int[22]; owner.buffTime = new int[22];
                owner.buffTime[0] = 600;
                owner.ZoneUnderworldHeight = false;
                owner.arcticDivingGear = false;
                owner.lavaWet = false;
                owner.behindBackWall = false;
                owner.frozen = false;
                veil.veilFreezeState = playerCold ? 1 : 0; // Avoid graphics-only sound on entry.
                On.Terraria.Player.orig_UpdateBiomes update = p => {
                    p.ZoneSnow = ReferenceEquals(p, owner) ? playerCold : cameraCold;
                    p.ZoneSkyHeight = false;
                };
                biomes.Invoke(null, new object[] { update, owner });
                buff.Update(owner, ref index);
                Check(owner.frozen == playerCold && veil.veilFreezeState == (playerCold ? 1 : 0),
                    $"actual Veil uses the player's biome: playerCold={playerCold}, cameraCold={cameraCold}");
            }
        }
        finally { players.SetValue(owner, original); }
        Console.WriteLine("PASS: unchanged Veil.Update freezes only the cold physical player across all four player/camera biome combinations.");
    }
}
