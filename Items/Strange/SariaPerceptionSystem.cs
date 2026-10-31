using Microsoft.Xna.Framework;
using System;
using System.Collections;
using System.Reflection;
using MonoMod.RuntimeDetour.HookGen;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Diagnostics;

namespace SariaMod
{
    // Gameplay retains the real player's biome. Camera music and drawing borrow
    // a separately calculated biome only for the duration of their own calls.
    public class SariaPerceptionSystem : ModSystem
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static;
        private static readonly Func<object, object> ShallowClone = (Func<object, object>)
            typeof(object).GetMethod("MemberwiseClone", All).CreateDelegate(typeof(Func<object, object>));
        private static readonly FieldInfo ModBiomes = typeof(Player).GetField("modBiomeFlags", All);
        private static readonly FieldInfo TileCounts = typeof(SceneMetrics).GetField("_tileCounts", All);
        private static readonly FieldInfo BlizzardVolume = typeof(Player).GetField("_blizzardSoundVolume", All);
        private static readonly MethodInfo DrawMethod = typeof(Main).GetMethod("DoDraw", All);
        private static readonly MethodInfo BiomeMethod = typeof(BiomeLoader).GetMethod("UpdateBiomes", All);

        // Keep camera sound/shader transitions independent of the player's
        // environment when refreshing the shallow copy.
        private static readonly FieldInfo[] CameraTransitions = Array.ConvertAll(new[] {
            "_shaderObstructionInternalValue", "_stormShaderObstruction", "_deerclopsBlizzardSmoothedEffect",
            "graveImmediateTime"
        }, name => typeof(Player).GetField(name, All));
        private static SceneMetrics cameraMetrics;
        private static Projectile cameraSubject;
        private static Player cameraPlayer;
        private static float cameraGraveyardIntensity;
        private static CameraBiomeContext activeCameraContext;

        internal static bool BypassPerception;
        internal static bool InSariaContextScan;

        public override void Load()
        {
            On.Terraria.Player.UpdateBiomes += Hook_UpdateBiomes;
            On.Terraria.Main.UpdateAudio += Hook_UpdateAudio;
            On.Terraria.SceneMetrics.ScanAndExportToMain += Hook_ScanAndExportToMain;
            On.Terraria.Player.AddBuff += Hook_AddBuff;
            On.Terraria.GameContent.Achievements.AchievementsHelper.HandleSpecialEvent += Hook_Achievement;
            HookEndpointManager.Add(DrawMethod, (Action<Action<Main, GameTime>, Main, GameTime>)Hook_Draw);
            HookEndpointManager.Add(BiomeMethod, (Action<Action<BiomeLoader, Player>, BiomeLoader, Player>)Hook_ModBiomes);
        }

        public override void Unload()
        {
            On.Terraria.Player.UpdateBiomes -= Hook_UpdateBiomes;
            On.Terraria.Main.UpdateAudio -= Hook_UpdateAudio;
            On.Terraria.SceneMetrics.ScanAndExportToMain -= Hook_ScanAndExportToMain;
            On.Terraria.Player.AddBuff -= Hook_AddBuff;
            On.Terraria.GameContent.Achievements.AchievementsHelper.HandleSpecialEvent -= Hook_Achievement;
            HookEndpointManager.Remove(DrawMethod, (Action<Action<Main, GameTime>, Main, GameTime>)Hook_Draw);
            HookEndpointManager.Remove(BiomeMethod, (Action<Action<BiomeLoader, Player>, BiomeLoader, Player>)Hook_ModBiomes);
            ResetCameraBiome();
        }

        public override void OnWorldUnload() => ResetCameraBiome();

        private static void ResetCameraBiome()
        {
            cameraMetrics = null;
            cameraSubject = null;
            cameraPlayer = null;
            cameraGraveyardIntensity = 0f;
            activeCameraContext = null;
            InSariaContextScan = false;
            BypassPerception = false;
        }

        private static void Hook_AddBuff(On.Terraria.Player.orig_AddBuff orig, Player self,
            int type, int timeToAdd, bool quiet, bool foodHack)
        {
            if (self.whoAmI == Main.myPlayer && !Main.gameMenu
                && type != ModContent.BuffType<Buffs.StatLower>()
                && type != ModContent.BuffType<Buffs.StatRaise>()
                && (InSariaContextScan || SariaSpawnSystem.CurrentPass == SariaSpawnSystem.SpawnPass.Saria))
                return;
            orig(self, type, timeToAdd, quiet, foodHack);
        }

        private static void Hook_ScanAndExportToMain(On.Terraria.SceneMetrics.orig_ScanAndExportToMain orig,
            SceneMetrics self, SceneMetricsScanSettings settings)
        {
            if (self == Main.SceneMetrics && settings.BiomeScanCenterPositionInWorld.HasValue
                && TryGetLocalCameraSaria(out Projectile saria))
            {
                bool previous = InSariaContextScan;
                InSariaContextScan = true;
                try
                {
                    PrepareCameraSubject(saria);
                    SceneMetricsScanSettings cameraSettings = settings;
                    cameraSettings.BiomeScanCenterPositionInWorld = saria.Center;
                    cameraSettings.ScanOreFinderData = false;
                    orig(cameraMetrics, cameraSettings);
                }
                finally
                {
                    InSariaContextScan = previous;
                    // Leave real-player counts and nearby effects active,
                    // including the tile-count callbacks used by modded biomes.
                    if (activeCameraContext != null)
                        activeCameraContext.ScanRealPlayer(orig, settings);
                    else
                        orig(self, settings);
                }
                return;
            }
            orig(self, settings);
        }

        private static void PrepareCameraSubject(Projectile saria)
        {
            if (ReferenceEquals(cameraSubject, saria) && cameraMetrics != null)
                return;
            cameraSubject = saria;
            cameraMetrics = new SceneMetrics();
            cameraPlayer = null;
            cameraGraveyardIntensity = 0f;
        }

        private static void Hook_UpdateBiomes(On.Terraria.Player.orig_UpdateBiomes orig, Player self)
        {
            float previousBlizzardVolume = (float)BlizzardVolume.GetValue(null);
            orig(self);
            if (self.whoAmI != Main.myPlayer || !TryGetLocalCameraSaria(out Projectile saria))
                return;

            bool needsScan = !ReferenceEquals(cameraSubject, saria) || cameraMetrics == null;
            PrepareCameraSubject(saria);
            Player previousCameraPlayer = cameraPlayer;
            cameraPlayer = (Player)ShallowClone(self);
            cameraPlayer.buffType = (int[])self.buffType.Clone();
            cameraPlayer.buffTime = (int[])self.buffTime.Clone();
            ModBiomes.SetValue(cameraPlayer, ((BitArray)ModBiomes.GetValue(self)).Clone());
            if (previousCameraPlayer != null)
                foreach (FieldInfo field in CameraTransitions)
                    field.SetValue(cameraPlayer, field.GetValue(previousCameraPlayer));
            cameraPlayer.position = saria.Center - cameraPlayer.Size * 0.5f;

            SceneMetrics realMetrics = Main.SceneMetrics;
            float realGraveyardIntensity = Main.GraveyardVisualIntensity;
            bool previous = InSariaContextScan;
            InSariaContextScan = true;
            try
            {
                // Reuse the camera scan at the native cadence after its first
                // query, without relocating the real player for gameplay.
                if (needsScan)
                    cameraMetrics.ScanAndExportToMain(new SceneMetricsScanSettings {
                        BiomeScanCenterPositionInWorld = saria.Center, ScanOreFinderData = false });
                Main.SceneMetrics = cameraMetrics;
                PublishCounts(cameraMetrics);
                Main.GraveyardVisualIntensity = cameraGraveyardIntensity;
                BlizzardVolume.SetValue(null, previousBlizzardVolume);
                orig(cameraPlayer);
                cameraGraveyardIntensity = Main.GraveyardVisualIntensity;
                SariaBiomeDiagnostics.Record(self, cameraPlayer);
            }
            finally
            {
                Main.SceneMetrics = realMetrics;
                Main.GraveyardVisualIntensity = realGraveyardIntensity;
                InSariaContextScan = previous;
                PublishCounts(realMetrics);
            }
        }

        private static void PublishCounts(SceneMetrics metrics)
        {
            if (metrics != null)
                SystemLoader.TileCountsAvailable((int[])TileCounts.GetValue(metrics));
        }

        private static void Hook_ModBiomes(Action<BiomeLoader, Player> orig, BiomeLoader loader, Player player)
        {
            if (!InSariaContextScan || !ReferenceEquals(player, cameraPlayer))
            {
                orig(loader, player);
                return;
            }
            // Camera queries must not run biome gameplay callbacks on the
            // real player's shared ModPlayer objects.
            var flags = (BitArray)ModBiomes.GetValue(player);
            for (int i = 0; i < flags.Length; i++)
                flags[i] = loader.Get(i).IsBiomeActive(player);
        }

        private static void Hook_Achievement(On.Terraria.GameContent.Achievements.AchievementsHelper.orig_HandleSpecialEvent orig,
            Player player, int eventId)
        {
            if (!ReferenceEquals(player, cameraPlayer))
                orig(player, eventId);
        }

        private static void Hook_UpdateAudio(On.Terraria.Main.orig_UpdateAudio orig, Main self)
        {
            using var context = new CameraBiomeContext(relocate: true);
            orig(self);
        }

        private static void Hook_Draw(Action<Main, GameTime> orig, Main self, GameTime time)
        {
            // Keep the real body and camera calculation at their real positions.
            using var context = new CameraBiomeContext(relocate: false);
            orig(self, time);
        }

        private sealed class CameraBiomeContext : IDisposable
        {
            private readonly Player player;
            private readonly Vector2 position;
            private readonly BitsByte zone1, zone2, zone3, zone4;
            private readonly bool behindWall, previousContext;
            private readonly BitArray modBiomes;
            private readonly SceneMetrics metrics;
            private readonly SceneEffectLoader.SceneEffectInstance sceneEffect;
            private readonly float graveyardIntensity;
            private readonly bool relocate;
            private readonly CameraBiomeContext previousCameraContext;

            internal CameraBiomeContext(bool relocate)
            {
                if (Main.gameMenu || cameraPlayer == null
                    || !TryGetLocalCameraSaria(out Projectile subject) || !ReferenceEquals(subject, cameraSubject))
                    return;
                player = Main.player[Main.myPlayer];
                position = player.position;
                zone1 = player.zone1; zone2 = player.zone2; zone3 = player.zone3; zone4 = player.zone4;
                behindWall = player.behindBackWall;
                modBiomes = (BitArray)ModBiomes.GetValue(player);
                metrics = Main.SceneMetrics;
                sceneEffect = player.CurrentSceneEffect;
                graveyardIntensity = Main.GraveyardVisualIntensity;
                previousContext = InSariaContextScan;
                this.relocate = relocate;
                previousCameraContext = activeCameraContext;
                activeCameraContext = this;
                try { ApplyCameraState(); }
                catch { Dispose(); throw; }
            }

            private void ApplyCameraState()
            {
                InSariaContextScan = true;
                player.zone1 = cameraPlayer.zone1; player.zone2 = cameraPlayer.zone2;
                player.zone3 = cameraPlayer.zone3; player.zone4 = cameraPlayer.zone4;
                player.behindBackWall = cameraPlayer.behindBackWall;
                ModBiomes.SetValue(player, ModBiomes.GetValue(cameraPlayer));
                player.CurrentSceneEffect = cameraPlayer.CurrentSceneEffect;
                Main.SceneMetrics = cameraMetrics;
                Main.GraveyardVisualIntensity = cameraGraveyardIntensity;
                player.position = relocate ? cameraPlayer.position : position;
                PublishCounts(cameraMetrics);
            }

            private void RestoreState()
            {
                player.position = position;
                player.zone1 = zone1; player.zone2 = zone2; player.zone3 = zone3; player.zone4 = zone4;
                player.behindBackWall = behindWall;
                ModBiomes.SetValue(player, modBiomes);
                player.CurrentSceneEffect = sceneEffect;
                Main.SceneMetrics = metrics;
                Main.GraveyardVisualIntensity = graveyardIntensity;
                InSariaContextScan = previousContext;
            }

            internal void ScanRealPlayer(On.Terraria.SceneMetrics.orig_ScanAndExportToMain orig,
                SceneMetricsScanSettings settings)
            {
                CameraBiomeContext root = this;
                while (root.previousCameraContext != null) root = root.previousCameraContext;
                root.RestoreState();
                settings.BiomeScanCenterPositionInWorld = root.player.Center;
                try { orig(root.metrics, settings); }
                finally { ApplyCameraState(); }
            }

            public void Dispose()
            {
                if (player == null) return;
                RestoreState();
                activeCameraContext = previousCameraContext;
                PublishCounts(metrics);
            }
        }

        internal static bool TryGetLocalCameraSaria(out Projectile sariaProj)
        {
            sariaProj = null;
            if (BypassPerception || Main.netMode == NetmodeID.Server)
                return false;
            Player player = Main.player[Main.myPlayer];
            if (player == null || !player.active || player.dead || !player.TryGetModPlayer(out FairyPlayer fp))
                return false;
            return fp.TryGetCameraSaria(out _, out sariaProj);
        }
    }
}
