using System;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Diagnostics;
using SariaMod.Netcode;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items
{
    public sealed class SariaCloudSystem : ModSystem
    {
        private const int VanillaRareCloudCount = CloudID.Count - CloudID.Rare_Bird;
        private const int RateControllerIntervalTicks = 60 * 30;
        private const int RareCloudRateRampThresholdPercent = 8;
        private const int RareCloudRateIncrementPercent = 1;
        private const int MaximumRareCloudRatePercent = 100;
        private const int MorshuCloudWeight = 2;
        private const int SariaCloudWeight = 3;
        private const int MorshuCloudType = CloudID.Count;
        private const int SariaCloudType = CloudID.Count + 1;

        private static Asset<Texture2D>[] originalCloudAssets;
        private static bool customCloudAssetsInstalled;
        private static bool customCloudAssetsFailureLogged;
        private static On.Terraria.Cloud.orig_RollRareCloud vanillaRollRareCloud;
        private static int rareCloudRatePercent;
        private static ulong lastRateControllerTick;
        private static bool rateControllerInitialized;
        private static Cloud cloudBeingAdded;

        public static int CurrentRareCloudRatePercent => rareCloudRatePercent;

        public override void Load()
        {
            On.Terraria.Cloud.RollRareCloud += RollRareCloud;
            On.Terraria.Cloud.addCloud += AddCloud;
            On.Terraria.Cloud.resetClouds += ResetClouds;
            SariaRareCloudNetworking.Reset();
            ResetRateController();
        }

        public override void Unload()
        {
            On.Terraria.Cloud.RollRareCloud -= RollRareCloud;
            On.Terraria.Cloud.addCloud -= AddCloud;
            On.Terraria.Cloud.resetClouds -= ResetClouds;

            Asset<Texture2D>[] original = originalCloudAssets;
            if (original != null) Main.QueueMainThreadAction(() => RestoreClouds(original));

            originalCloudAssets = null;
            customCloudAssetsInstalled = false;
            customCloudAssetsFailureLogged = false;
            vanillaRollRareCloud = null;
            cloudBeingAdded = null;
            SariaRareCloudNetworking.Reset();
            ResetRateController();
        }

        // The menu keeps drawing its clouds while mods unload, so this runs on the game's
        // own thread. A Morshu or Saria cloud still in the sky becomes an ordinary one:
        // its type is past the end of Terraria's own images.
        private static void RestoreClouds(Asset<Texture2D>[] original)
        {
            foreach (Cloud cloud in Main.cloud)
            {
                if (cloud != null && cloud.type >= CloudID.Count)
                    cloud.type = 0;
            }

            TextureAssets.Cloud = original;
        }

        public override void OnWorldLoad()
        {
            SariaRareCloudNetworking.Reset();
            ResetRateController();
        }

        public override void OnWorldUnload()
        {
            SariaRareCloudNetworking.Reset();
            ResetRateController();
        }

        public override void PostUpdateEverything()
        {
            SariaRareCloudNetworking.Update();
            if (Main.dedServ || Main.gameMenu || Main.numClouds <= 0)
            {
                ResetRateController();
                return;
            }

            if (SariaRareCloudNetworking.CanCreateRareClouds)
                UpdateRateController();
        }

        private static int RollRareCloud(On.Terraria.Cloud.orig_RollRareCloud orig)
        {
            vanillaRollRareCloud = orig;
            if (!Main.gameMenu && !SariaRareCloudNetworking.CanCreateRareClouds)
            {
                // addCloud already selected an ordinary type before rolling a
                // rare one. Its return value must remain a valid texture index.
                return cloudBeingAdded != null && cloudBeingAdded.type >= 0
                    && cloudBeingAdded.type < CloudID.Rare_Bird ? cloudBeingAdded.type : 0;
            }
            int vanillaCloudType = orig();

            if (vanillaCloudType < 0 || Main.dedServ || !TryInstallCustomCloudAssets())
                return vanillaCloudType;

            return SelectRareCloudType(vanillaCloudType);
        }

        private static void AddCloud(On.Terraria.Cloud.orig_addCloud orig)
        {
            if (Main.dedServ)
            {
                orig();
                return;
            }

            if (Main.gameMenu)
            {
                ResetRateController();
                orig();
                return;
            }

            int newCloudIndex = FindFirstInactiveCloudIndex();
            Cloud previousCloud = cloudBeingAdded;
            cloudBeingAdded = newCloudIndex >= 0 ? Main.cloud[newCloudIndex] : null;
            try { orig(); }
            finally { cloudBeingAdded = previousCloud; }

            if (newCloudIndex < 0 || newCloudIndex >= Main.cloud.Length)
                return;

            Cloud newCloud = Main.cloud[newCloudIndex];
            if (newCloud == null || !newCloud.active || !SariaRareCloudNetworking.CanCreateRareClouds)
                return;

            if (IsRareCloudType(newCloud.type))
            {
                SariaRareCloudNetworking.MarkSpawned(newCloud);
                return;
            }

            if (rareCloudRatePercent <= 0 || Main.rand.Next(100) >= rareCloudRatePercent)
                return;

            int rareCloudType = RollAdditionalRareCloudType();
            if (rareCloudType < CloudID.Rare_Bird)
                return;

            newCloud.type = rareCloudType;
            newCloud.width = (int)(TextureAssets.Cloud[rareCloudType].Width() * newCloud.scale);
            newCloud.height = (int)(TextureAssets.Cloud[rareCloudType].Height() * newCloud.scale);

            if (newCloud.scale > 1.2f)
                newCloud.position.Y += 100f;
            SariaRareCloudNetworking.MarkSpawned(newCloud);
        }

        private static void ResetClouds(On.Terraria.Cloud.orig_resetClouds orig)
        {
            orig();
            SariaRareCloudNetworking.OnCloudsReset();
        }

        private static int SelectRareCloudType(int vanillaCloudType)
        {
            int totalWeight = VanillaRareCloudCount + MorshuCloudWeight + SariaCloudWeight;
            int roll = Main.rand.Next(totalWeight);

            if (roll < MorshuCloudWeight)
                return MorshuCloudType;

            if (roll < MorshuCloudWeight + SariaCloudWeight)
                return SariaCloudType;

            return vanillaCloudType;
        }

        private static int RollAdditionalRareCloudType()
        {
            int vanillaCloudType = vanillaRollRareCloud != null
                ? vanillaRollRareCloud()
                : CloudID.Rare_Bird;

            if (vanillaCloudType < CloudID.Rare_Bird)
                vanillaCloudType = CloudID.Rare_Bird;

            if (Main.dedServ || !TryInstallCustomCloudAssets())
                return vanillaCloudType;

            return SelectRareCloudType(vanillaCloudType);
        }

        private static void UpdateRateController()
        {
            ulong currentTick = Main.GameUpdateCount;
            if (!rateControllerInitialized)
            {
                rateControllerInitialized = true;
                lastRateControllerTick = currentTick;
                return;
            }

            if (currentTick - lastRateControllerTick < RateControllerIntervalTicks)
                return;

            lastRateControllerTick = currentTick;
            int activeRareCloudCount = CountActiveRareClouds();

            if (activeRareCloudCount >= 2)
            {
                rareCloudRatePercent /= 2;
                return;
            }

            if (rareCloudRatePercent < RareCloudRateRampThresholdPercent)
            {
                rareCloudRatePercent = rareCloudRatePercent == 0
                    ? RareCloudRateIncrementPercent
                    : Math.Min(rareCloudRatePercent * 2, RareCloudRateRampThresholdPercent);
                return;
            }

            rareCloudRatePercent = Math.Min(
                rareCloudRatePercent + RareCloudRateIncrementPercent,
                MaximumRareCloudRatePercent);
        }

        private static int CountActiveRareClouds()
        {
            int activeRareCloudCount = 0;
            for (int i = 0; i < Main.cloud.Length; i++)
            {
                Cloud cloud = Main.cloud[i];
                if (cloud != null && cloud.active && IsRareCloudType(cloud.type))
                    activeRareCloudCount++;
            }

            return activeRareCloudCount;
        }

        private static int FindFirstInactiveCloudIndex()
        {
            for (int i = 0; i < Main.cloud.Length; i++)
            {
                if (Main.cloud[i] != null && !Main.cloud[i].active)
                    return i;
            }

            return -1;
        }

        internal static bool IsRareCloudType(int cloudType)
        {
            return (cloudType >= CloudID.Rare_Bird && cloudType < CloudID.Count)
                || cloudType == MorshuCloudType
                || cloudType == SariaCloudType;
        }

        private static void ResetRateController()
        {
            rareCloudRatePercent = RareCloudRateIncrementPercent;
            lastRateControllerTick = 0;
            rateControllerInitialized = false;
        }

        internal static bool TryInstallCustomCloudAssets()
        {
            if (customCloudAssetsInstalled)
                return true;

            Asset<Texture2D>[] vanillaCloudAssets = TextureAssets.Cloud;
            if (vanillaCloudAssets == null || vanillaCloudAssets.Length < CloudID.Count)
            {
                if (!customCloudAssetsFailureLogged)
                {
                    SariaDebug.LogSilent(
                        "Clouds",
                        "Could not install custom cloud textures because the vanilla cloud asset array is not ready.");
                    customCloudAssetsFailureLogged = true;
                }

                return false;
            }

            originalCloudAssets = vanillaCloudAssets;
            int expandedCloudAssetCount = Math.Max(vanillaCloudAssets.Length, SariaCloudType + 1);
            Asset<Texture2D>[] expandedCloudAssets = new Asset<Texture2D>[expandedCloudAssetCount];
            Array.Copy(vanillaCloudAssets, expandedCloudAssets, vanillaCloudAssets.Length);
            expandedCloudAssets[MorshuCloudType] = ModContent.Request<Texture2D>("SariaMod/Items/MorshuCloud");
            expandedCloudAssets[SariaCloudType] = ModContent.Request<Texture2D>("SariaMod/Items/SariaCloud");
            TextureAssets.Cloud = expandedCloudAssets;
            customCloudAssetsInstalled = true;
            SariaDebug.LogSilent("Clouds", "Installed MorshuCloud and SariaCloud into the vanilla rare-cloud asset pool.");
            return true;
        }
    }
}
