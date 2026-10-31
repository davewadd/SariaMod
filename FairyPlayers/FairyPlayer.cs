using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SariaMod.Items.Emerald;
using Terraria.DataStructures;
using SariaMod.Items.Bands;
using SariaMod.Items.zPearls;
using Terraria.Audio;
using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Dusts;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Diagnostics;
using Terraria.GameContent.UI.Elements;
using ReLogic.Content;
using System;
using System.Reflection;
using SariaMod.Items.Ruby;
using System.Collections.Generic;
using SariaMod.Items.Amber;
using SariaMod.Items.Amethyst;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Topaz;
using SariaMod.Items.zTalking;
using Terraria.Localization;
using Terraria.Map;
using Terraria.GameContent;
using SariaMod.Items.Strange;
using SariaMod.Items.zDinner;
using SariaMod.Gores;
using SariaMod.Netcode;
namespace SariaMod
{
    public partial class FairyPlayer : ModPlayer
    {
        private static Dictionary<int, SariaLevelUpTier> levelUpTiers;
        public bool BloodmoonBuff;
        public bool ShowFogBreath;
        public bool LinkCable;
        public Vector2 LinkCableTarget = Vector2.Zero;
        public int FogBreathPacketCooldown;
        public bool SariaCurseD;
        public bool Statlowered;
        public bool Statrisen;
        public bool Sickness;
        public bool externalColdImmunity;
        public bool Burning2;
        public bool GhostBurning;
        public bool PassiveHealing;
        public bool Frostburn2;
        public bool Frostburn3;
        public bool EclipseBuff;
        public int Sarialevel;
        private const int SariaProgressionXpSyncInterval = 30;
        private bool _sariaProgressionSyncInitialized;
        private int _lastSentSariaLevel;
        private int _lastSentSariaXp;
        private int _lastSentTMPointsUsed;
        private int _lastSentStoredPower;
        private bool _lastSentSariaUpgrade4;
        private bool _lastSentSariaUpgrade7;
        private bool _lastSentSariaUpgrade9;
        private bool _lastSentSariaUpgrade5;
        private bool _lastSentSariaUpgrade6;
        private int _sariaProgressionXpSyncCooldown;
        public bool HasSariaProgressionSnapshot { get; private set; }
        public int StoredHealth;
        private int storedPower;
        public int StoredPower
        {
            get => storedPower;
            set => storedPower = Math.Max(0, value);
        }
        public int MaxStoredHealth => 250;
        public int Serving;
        public bool PlayerGreenGem;
        public bool PlayerPurpleGem;
        public bool PlayerSilverGem;
        public bool PlayerisPsychic;
        public bool PlayerisWater;
        public bool PlayerisFire;
        public bool PlayerisElectric;
        public bool PlayerisRock;
        public bool PlayerisBug;
        public bool PlayerisGhost;
        public bool PlayerisFairy;
        public bool PlayercanCharge;
        public bool holdingleft;
        public bool holdingright;
        public bool holdingdown;
        public bool SariaUnlockWater;
        public bool SariaUnlockFire;
        public bool SariaUnlockElectric;
        public bool SariaUnlockRock;
        public bool SariaUnlockBug;
        public bool SariaUnlockGhost;
        public bool SariaUnlockFairy;
        public bool SariaUnlockPsychic2;
        public bool SariaUnlockWater2;
        public bool SariaUnlockFire2;
        public bool SariaUnlockElectric2;
        public bool SariaUnlockRock2;
        public bool SariaUnlockBug2;
        public bool SariaUnlockGhost2;
        public bool SariaUnlockFairy2;
        // When an upgrade gains a gameplay function, also add its index to
        // SariaDebugUIPanel.ImplementedUpgradeIndices so its debug slot is enabled.
        public bool SariaUpgrade1;
        public bool SariaUpgrade2;
        public bool SariaUpgrade3;
        public bool SariaUpgrade4;
        public bool SariaUpgrade5;
        public bool SariaUpgrade6;
        public bool SariaUpgrade7;
        public bool SariaUpgrade8;
        public bool SariaUpgrade9;
        public bool SariaUpgrade10;
        public bool SariaUpgrade11;
        public bool SariaUpgrade12;
        public bool SariaUpgrade13;
        public bool SariaUpgrade14;
        public bool SariaUpgrade15;
        public bool SariaUpgrade16;
        public bool SariaUpgrade17;
        public bool SariaUpgrade18;
        public bool SariaUpgrade19;
        public bool SariaUpgrade20;
        public bool SariaUpgrade21;
        public bool SariaUpgrade22;
        public bool SariaUpgrade23;
        public bool SariaUpgrade24;
        public bool HasEruptionClusterUpgrade => SariaUpgrade10;
        public bool HasRovaSentryPersistenceUpgrade => SariaUpgrade11;
        public bool CalmMind;
        public bool CorruptMind;
        public bool SoftStepShimmerImmune;
        public int FreezingTemp;
        public int SariaXp;
        public int Timer;
        public int TMPoints;
        public int TMPointsUsed;
        public int EVs;
        public int EVsUsed;
        public int DinnerHoldTimer;
        public int lastHeldItemType;
        public int KingsDinnerCooldownTimer = 0;
        public const int KingsDinnerResetTime = 240;

        public bool HealBallRightHoldActive;
        public int HealBallRightHoldTimer;

        public bool HealBallRightClick;
        private bool healBallPrevRightDown;
        private bool linkCableMiddleMouseConsumed;
        private bool linkCableLeftControlDown;
        private bool linkCableRightControlDown;
        private bool linkCableLeftControlReservedByRova;
        private bool sariaDirectionSyncActive;
        private int lastSyncedSariaOwnerDirection = 1;

        public int totalTalkingTime;
        public int smallTalkingTime;
        private bool wasDialogueActive;
        private const int InteractiveCooldownMinimumWhileUnwell = 5 * 60 * 60;
        private bool wasInteractiveCooldownExtended;

        public bool DebugPanelOpen;
        public bool NetworkProfilerOpen;
        public int TestingStaffProjectileIndex;
        public int TestingStaffShootSpeed = 4;
        public int TestingStaffDamage = 80;
        public int TestingStaffSpawnCount = 1;

        // Meter bar screen-offset position (relative to screen centre). Per-player, persisted.
        public float MeterBarPosX = 0f;
        public float MeterBarPosY = 250f;

        // Dialogue panel screen-offset position (relative to screen centre). Per-player, persisted.
        public float DialoguePanelPosX = 0f;
        public float DialoguePanelPosY = 176f;

        public override void ResetEffects()
        {
            SariaCurseD = false;
            Statrisen = false;
            Statlowered = false;
            Sickness = false;
            CalmMind = false;
            CorruptMind = false;
            SoftStepShimmerImmune = false;
            externalColdImmunity = false;
            BloodmoonBuff = false;
            PassiveHealing = false;
            Burning2 = false;
            GhostBurning = false;
            Frostburn2 = false;
            Frostburn3 = false;
            EclipseBuff = false;
            PlayerisPsychic = false;
            PlayerisWater = false;
            PlayerisFire = false;
            PlayerisElectric = false;
            PlayerisRock = false;
            PlayerisBug = false;
            PlayerisGhost = false;
            PlayerisFairy = false;
        }

        public override void UpdateDead()
        {
            Statrisen = false;
            Statlowered = false;
            SariaCurseD = false;
            Sickness = false;
            Burning2 = false;
            GhostBurning = false;
            CalmMind = false;
            CorruptMind = false;
            SoftStepShimmerImmune = false;
            PassiveHealing = false;
            externalColdImmunity = false;
            BloodmoonBuff = false;
            Frostburn2 = false;
            Frostburn3 = false;
            EclipseBuff = false;
            PlayerisPsychic = false;
            PlayerisWater = false;
            PlayerisFire = false;
            PlayerisElectric = false;
            PlayerisRock = false;
            PlayerisBug = false;
            PlayerisGhost = false;
            PlayerisFairy = false;
            HealBallRightHoldActive = false;
            HealBallRightHoldTimer = 0;
            HealBallRightClick = false;
            healBallPrevRightDown = false;
            linkCableMiddleMouseConsumed = false;
            healBallUiPressConsumed = false;
            healBallUiBlockedThisUpdate = false;
            linkCableLeftControlDown = false;
            linkCableRightControlDown = false;
            linkCableLeftControlReservedByRova = false;
            sariaDirectionSyncActive = false;
            lastSyncedSariaOwnerDirection = 1;
        }
        public override void UpdateBadLifeRegen()
        {
            if (Timer < 40)
            {
                Timer++;
            }
            if (Frostburn3)
            {
                if (Player.lifeRegen > 0)
                {
                    Player.lifeRegen = 0;
                }
                Player.lifeRegenTime = 0;
                Player.lifeRegen -= 30;
            }
            if (Frostburn2)
            {
                if (Player.lifeRegen > 0)
                {
                    Player.lifeRegen = 0;
                }
                Player.lifeRegenTime = 0;
                Player.lifeRegen -= 30;
            }
            if (Sickness)
            {
                {
                    Player.statDefense = 1;
                    if (Player.statLife > ((Player.statLifeMax2) / 3))
                    {
                        if (Player.lifeRegen > 0)
                        {
                            Player.lifeRegen = 0;
                        }
                        Player.lifeRegenTime = 0;
                        Player.lifeRegen -= 32;
                    }
                }
            }
            if (PassiveHealing)
            {
                if (Timer >= 40 && (Player.statLife < Player.statLifeMax2))
                {
                    Player.Heal((3));
                    Timer = 0;
                }
            }
            if (Burning2)
            {
                if (Player.lifeRegen > 0)
                {
                    Player.lifeRegen = 0;
                }
                Player.lifeRegenTime = 0;
                Player.lifeRegen -= 32;
            }
            if (GhostBurning)
            {
                if (Player.lifeRegen > 0)
                {
                    Player.lifeRegen = 0;
                }
                Player.lifeRegenTime = 0;
                Player.lifeRegen -= 32;
            }
            if (SariaCurseD)
            {
                if (Player.lifeRegen > 0)
                {
                    Player.lifeRegen = 0;
                }
                Player.lifeRegenTime = 0;
                Player.lifeRegen -= 16;
            }
            if (Player.HasBuff(ModContent.BuffType<TriforceofCourage>()))
            {
                Player.statDefense += (Player.statDefense / 4);
            }
            if (Player.HasBuff(ModContent.BuffType<TriforceofPower>()))
            {
                Player.statDefense -= (Player.statDefense / 4);
            }
            if (Statlowered)
            {
                Player.statDefense -= (Player.statDefense / 4) * 3;
                Player.statLifeMax2 -= 50;
            }
            if (Statrisen)
            {
                Player.statDefense += Player.statDefense / 4;
            }
            if (BloodmoonBuff)
            {
                if (Player.statLife > ((Player.statLifeMax2) / 3))
                {
                    if (Player.lifeRegen > 0)
                    {
                        Player.lifeRegen = 0;
                    }
                    Player.lifeRegenTime = 0;
                    Player.lifeRegen -= 16;
                }
            }
            if (EclipseBuff)
            {
                if (Player.statLife > ((Player.statLifeMax2) / 3))
                {
                    if (Player.lifeRegen > 0)
                    {
                        Player.lifeRegen = 0;
                    }
                    Player.lifeRegenTime = 0;
                    Player.lifeRegen -= 16;
                }
            }
        }
        public override void Kill(double damage, int hitDirection, bool pvp, Terraria.DataStructures.PlayerDeathReason damageSource)
        {
            IceGoreTrace.RecordPlayerDeath(Player);
            
            // Check if the player is holding the KingsDinner item when they die.
            // Player.HeldItem is the item in the currently selected hotbar slot.
            if (Player.HeldItem.type == ModContent.ItemType<Items.zDinner.KingsDinner>())
            {
                Projectile.NewProjectile(Player.GetSource_Death(), Player.Center, Vector2.Zero, ModContent.ProjectileType<Dinner>(), 0, 0, Player.whoAmI);
                // Ensure the projectile spawning only happens on the server (or owning client) in multiplayer.
                // This prevents duplicate projectiles from being spawned.
                {
                    // Roll a random number to select one of the two projectiles.
                    int rand = Main.rand.Next(2); // 0 or 1
                    int projectileType;
                    if (rand == 0)
                    {
                        // Spawn the first projectile type
                        projectileType = ModContent.ProjectileType<DinnerDeathSound1>();
                    }
                    else
                    {
                        // Spawn the second projectile type
                        projectileType = ModContent.ProjectileType<DinnerDeathSound2>();
                    }
                    // Spawn the projectile at the player's last position.
                    if (Main.myPlayer == Player.whoAmI) Projectile.NewProjectile(Player.GetSource_Death(), Player.Center, Vector2.Zero, projectileType, 0, 0, Player.whoAmI);
                  
                }
            }
            // Silly Stick (Items/Staffs/SillyStick.cs): the same two death lines as the
            // King's Dinner, without the dinner mess. Kill runs on every client when a
            // player dies, so everyone nearby hears it.
            if (Player.HeldItem.type == ModContent.ItemType<SillyStick>())
                SoundEngine.PlaySound(new SoundStyle(Main.rand.NextBool()
                    ? "SariaMod/Sounds/ThisIsAwful" : "SariaMod/Sounds/LetsGetOutOfHere"), Player.Center);
        }
        public override void SaveData(TagCompound tag)
        {
            tag["Sarialevel"] = Sarialevel;
            tag["Serving"] = Serving;
            tag["StoredHealth"] = StoredHealth;
            tag["StoredPower"] = StoredPower;
            tag["SariaXp"] = SariaXp;
            tag["FreezingTemp"] = FreezingTemp;
            tag["TMPoints"] = TMPoints;
            tag["TMPointsUsed"] = TMPointsUsed;
            tag["totalTalkingTime"] = totalTalkingTime;
            tag["SariaUnlockWater"] = SariaUnlockWater;
            tag["SariaUnlockFire"] = SariaUnlockFire;
            tag["SariaUnlockElectric"] = SariaUnlockElectric;
            tag["SariaUnlockRock"] = SariaUnlockRock;
            tag["SariaUnlockBug"] = SariaUnlockBug;
            tag["SariaUnlockGhost"] = SariaUnlockGhost;
            tag["SariaUnlockFairy"] = SariaUnlockFairy;
            tag["SariaUnlockPsychic2"] = SariaUnlockPsychic2;
            tag["SariaUnlockWater2"] = SariaUnlockWater2;
            tag["SariaUnlockFire2"] = SariaUnlockFire2;
            tag["SariaUnlockElectric2"] = SariaUnlockElectric2;
            tag["SariaUnlockRock2"] = SariaUnlockRock2;
            tag["SariaUnlockBug2"] = SariaUnlockBug2;
            tag["SariaUnlockGhost2"] = SariaUnlockGhost2;
            tag["SariaUnlockFairy2"] = SariaUnlockFairy2;
            tag["SariaUpgrade1"] = SariaUpgrade1;
            tag["SariaUpgrade2"] = SariaUpgrade2;
            tag["SariaUpgrade3"] = SariaUpgrade3;
            tag["SariaUpgrade4"] = SariaUpgrade4;
            tag["SariaUpgrade5"] = SariaUpgrade5;
            tag["SariaUpgrade6"] = SariaUpgrade6;
            tag["SariaUpgrade7"] = SariaUpgrade7;
            tag["SariaUpgrade8"] = SariaUpgrade8;
            tag["SariaUpgrade9"] = SariaUpgrade9;
            tag["SariaUpgrade10"] = SariaUpgrade10;
            tag["SariaUpgrade11"] = SariaUpgrade11;
            tag["SariaUpgrade12"] = SariaUpgrade12;
            tag["SariaUpgrade13"] = SariaUpgrade13;
            tag["SariaUpgrade14"] = SariaUpgrade14;
            tag["SariaUpgrade15"] = SariaUpgrade15;
            tag["SariaUpgrade16"] = SariaUpgrade16;
            tag["SariaUpgrade17"] = SariaUpgrade17;
            tag["SariaUpgrade18"] = SariaUpgrade18;
            tag["SariaUpgrade19"] = SariaUpgrade19;
            tag["SariaUpgrade20"] = SariaUpgrade20;
            tag["SariaUpgrade21"] = SariaUpgrade21;
            tag["SariaUpgrade22"] = SariaUpgrade22;
            tag["SariaUpgrade23"] = SariaUpgrade23;
            tag["SariaUpgrade24"] = SariaUpgrade24;
            tag["DebugPanelOpen"] = DebugPanelOpen;
            tag["NetworkProfilerOpen"] = NetworkProfilerOpen;
            tag["MeterBarPosX"] = MeterBarPosX;
            tag["MeterBarPosY"] = MeterBarPosY;
            tag["DialoguePanelPosX"] = DialoguePanelPosX;
            tag["DialoguePanelPosY"] = DialoguePanelPosY;
            tag["FeelingRodMood"]     = (int)FeelingRodUISystem.SelectedMood;
            tag["FeelingRodTimer"]    = FeelingRodUISystem.SelectedTimer;
            tag["FeelingRodPriority"] = FeelingRodUISystem.SelectedPriority;
            tag["TestingStaffProjectile"] = TestingStaffUISystem.GetProjectileName(TestingStaffProjectileIndex);
            tag["TestingStaffShootSpeed"] = TestingStaffShootSpeed;
            tag["TestingStaffDamage"] = TestingStaffDamage;
            tag["TestingStaffSpawnCount"] = TestingStaffUISystem.GetSpawnCount(this);
        }
        public override void LoadData(TagCompound tag)
        {
            Sarialevel = tag.GetInt("Sarialevel");
            Serving = tag.GetInt("Serving");
            StoredHealth = tag.GetInt("StoredHealth");
            StoredPower = tag.GetInt("StoredPower");
            SariaXp = tag.GetInt("SariaXp");
            FreezingTemp = tag.GetInt("FreezingTemp");
            TMPoints = tag.GetInt("TMPoints");
            TMPointsUsed = tag.GetInt("TMPointsUsed");
            totalTalkingTime = tag.GetInt("totalTalkingTime");
            SariaUnlockWater = tag.GetBool("SariaUnlockWater");
            SariaUnlockFire = tag.GetBool("SariaUnlockFire");
            SariaUnlockElectric = tag.GetBool("SariaUnlockElectric");
            SariaUnlockRock = tag.GetBool("SariaUnlockRock");
            SariaUnlockBug = tag.GetBool("SariaUnlockBug");
            SariaUnlockGhost = tag.GetBool("SariaUnlockGhost");
            SariaUnlockFairy = tag.GetBool("SariaUnlockFairy");
            SariaUnlockPsychic2 = tag.GetBool("SariaUnlockPsychic2");
            SariaUnlockWater2 = tag.GetBool("SariaUnlockWater2");
            SariaUnlockFire2 = tag.GetBool("SariaUnlockFire2");
            SariaUnlockElectric2 = tag.GetBool("SariaUnlockElectric2");
            SariaUnlockRock2 = tag.GetBool("SariaUnlockRock2");
            SariaUnlockBug2 = tag.GetBool("SariaUnlockBug2");
            SariaUnlockGhost2 = tag.GetBool("SariaUnlockGhost2");
            SariaUnlockFairy2 = tag.GetBool("SariaUnlockFairy2");
            SariaUpgrade1 = tag.GetBool("SariaUpgrade1");
            SariaUpgrade2 = tag.GetBool("SariaUpgrade2");
            SariaUpgrade3 = tag.GetBool("SariaUpgrade3");
            SariaUpgrade4 = tag.GetBool("SariaUpgrade4");
            SariaUpgrade5 = tag.GetBool("SariaUpgrade5");
            SariaUpgrade6 = tag.GetBool("SariaUpgrade6");
            SariaUpgrade7 = tag.GetBool("SariaUpgrade7");
            SariaUpgrade8 = tag.GetBool("SariaUpgrade8");
            SariaUpgrade9 = tag.GetBool("SariaUpgrade9");
            SariaUpgrade10 = tag.GetBool("SariaUpgrade10");
            SariaUpgrade11 = tag.GetBool("SariaUpgrade11");
            SariaUpgrade12 = tag.GetBool("SariaUpgrade12");
            SariaUpgrade13 = tag.GetBool("SariaUpgrade13");
            SariaUpgrade14 = tag.GetBool("SariaUpgrade14");
            SariaUpgrade15 = tag.GetBool("SariaUpgrade15");
            SariaUpgrade16 = tag.GetBool("SariaUpgrade16");
            SariaUpgrade17 = tag.GetBool("SariaUpgrade17");
            SariaUpgrade18 = tag.GetBool("SariaUpgrade18");
            SariaUpgrade19 = tag.GetBool("SariaUpgrade19");
            SariaUpgrade20 = tag.GetBool("SariaUpgrade20");
            SariaUpgrade21 = tag.GetBool("SariaUpgrade21");
            SariaUpgrade22 = tag.GetBool("SariaUpgrade22");
            SariaUpgrade23 = tag.GetBool("SariaUpgrade23");
            SariaUpgrade24 = tag.GetBool("SariaUpgrade24");
            DebugPanelOpen = tag.GetBool("DebugPanelOpen");
            NetworkProfilerOpen = tag.GetBool("NetworkProfilerOpen");
            MeterBarPosX = tag.ContainsKey("MeterBarPosX") ? tag.GetFloat("MeterBarPosX") : 0f;
            MeterBarPosY = tag.ContainsKey("MeterBarPosY") ? tag.GetFloat("MeterBarPosY") : 250f;
            DialoguePanelPosX = tag.ContainsKey("DialoguePanelPosX") ? tag.GetFloat("DialoguePanelPosX") : 0f;
            DialoguePanelPosY = tag.ContainsKey("DialoguePanelPosY") ? tag.GetFloat("DialoguePanelPosY") : 176f;
            if (tag.ContainsKey("FeelingRodMood"))
                FeelingRodUISystem.SelectedMood = (MoodState)tag.GetInt("FeelingRodMood");
            if (tag.ContainsKey("FeelingRodTimer"))
                FeelingRodUISystem.SelectedTimer = tag.GetInt("FeelingRodTimer");
            if (tag.ContainsKey("FeelingRodPriority"))
                FeelingRodUISystem.SelectedPriority = tag.GetInt("FeelingRodPriority");
            string testingStaffProjectile = tag.ContainsKey("TestingStaffProjectile")
                ? tag.GetString("TestingStaffProjectile")
                : null;
            int testingStaffShootSpeed = tag.ContainsKey("TestingStaffShootSpeed")
                ? tag.GetInt("TestingStaffShootSpeed")
                : 4;
            int testingStaffDamage = tag.ContainsKey("TestingStaffDamage")
                ? tag.GetInt("TestingStaffDamage")
                : 80;
            int testingStaffSpawnCount = tag.ContainsKey("TestingStaffSpawnCount")
                ? tag.GetInt("TestingStaffSpawnCount")
                : 1;
            TestingStaffUISystem.RestoreSavedSettings(
                this,
                testingStaffProjectile,
                testingStaffShootSpeed,
                testingStaffDamage,
                testingStaffSpawnCount);

        }
        public override void Load()
        {
            levelUpTiers = new Dictionary<int, SariaLevelUpTier>
            {
                { 1, new SariaLevelUpTier { RequiredXP = 3000, Condition = () => NPC.downedSlimeKing } },
                { 2, new SariaLevelUpTier { RequiredXP = 9000, Condition = () => NPC.downedQueenBee } },
                { 3, new SariaLevelUpTier { RequiredXP = 20000, Condition = () => Main.hardMode && NPC.downedMechBossAny } },
                { 4, new SariaLevelUpTier { RequiredXP = 40000, Condition = () => NPC.downedMechBossAny } },
                { 5, new SariaLevelUpTier { RequiredXP = 80000, Condition = () => NPC.downedPlantBoss } },
                { 6, new SariaLevelUpTier { RequiredXP = 240000, Condition = () => NPC.downedFishron } }
            };
        }

        internal bool HasLocalSariaProgressionAuthority =>
            Main.netMode == NetmodeID.SinglePlayer
            || (Main.netMode == NetmodeID.MultiplayerClient
                && Player.whoAmI == Main.myPlayer);

        internal static int CalculateAvailableTMPoints(int level, int pointsUsed)
        {
            int total = level switch
            {
                0 => 0,
                1 => 1,
                2 => 3,
                3 => 6,
                4 => 9,
                5 => 10,
                6 => 13,
                _ => 0,
            };
            return total - pointsUsed;
        }

        internal void ApplySariaProgressionSnapshot(
            int level,
            int xp,
            int tmPointsUsed,
            bool upgrade4, bool upgrade7 = false, bool upgrade9 = false, bool upgrade5 = false, bool upgrade6 = false,
            int? storedPower = null)
        {
            Sarialevel = Math.Clamp(level, 0, 6);
            SariaXp = Math.Max(0, xp);
            TMPointsUsed = Math.Clamp(tmPointsUsed, 0, 13);
            SariaUpgrade4 = upgrade4;
            SariaUpgrade7 = upgrade7;
            SariaUpgrade9 = upgrade9;
            SariaUpgrade5 = upgrade5;
            SariaUpgrade6 = upgrade6;
            if (storedPower.HasValue) StoredPower = storedPower.Value;
            TMPoints = CalculateAvailableTMPoints(Sarialevel, TMPointsUsed);
            HasSariaProgressionSnapshot = true;
        }

        internal void SendSariaProgression(int toWho, int fromWho)
        {
            if (Main.netMode == NetmodeID.SinglePlayer)
                return;

            ModPacket progression = Mod.GetPacket();
            progression.Write((byte)SariaMod.SoundMessageType.SyncSariaProgression);
            SariaProgressionSnapshot snapshot =
                SariaProgressionProtocol.Sanitize(
                    Player.whoAmI,
                    Sarialevel,
                    SariaXp,
                    TMPointsUsed,
                    SariaUpgrade4, SariaUpgrade7, SariaUpgrade9, SariaUpgrade5, SariaUpgrade6, StoredPower);
            SariaProgressionProtocol.WritePayload(progression, in snapshot);
            NetworkProfiler.RecordSend(
                (byte)SariaMod.SoundMessageType.SyncSariaProgression,
                progression);
            progression.Send(toWho, fromWho);

            if (Main.netMode == NetmodeID.MultiplayerClient
                && Player.whoAmI == Main.myPlayer)
            {
                ApplySariaProgressionSnapshot(
                    snapshot.Level,
                    snapshot.Xp,
                    snapshot.TMPointsUsed,
                    snapshot.Upgrade4, snapshot.Upgrade7, snapshot.Upgrade9, snapshot.Upgrade5, snapshot.Upgrade6,
                    snapshot.StoredPower);
                RecordSariaProgressionAsSent(in snapshot);
            }
        }

        private void RecordSariaProgressionAsSent(
            in SariaProgressionSnapshot snapshot)
        {
            _lastSentSariaLevel = snapshot.Level;
            _lastSentSariaXp = snapshot.Xp;
            _lastSentTMPointsUsed = snapshot.TMPointsUsed;
            _lastSentSariaUpgrade4 = snapshot.Upgrade4;
            _lastSentSariaUpgrade7 = snapshot.Upgrade7;
            _lastSentSariaUpgrade9 = snapshot.Upgrade9;
            _lastSentSariaUpgrade5 = snapshot.Upgrade5;
            _lastSentSariaUpgrade6 = snapshot.Upgrade6;
            _lastSentStoredPower = snapshot.StoredPower;
            _sariaProgressionXpSyncCooldown = SariaProgressionXpSyncInterval;
            _sariaProgressionSyncInitialized = true;
        }

        private void MarkSariaProgressionChanged()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient
                && Player.whoAmI == Main.myPlayer)
            {
                _sariaProgressionSyncInitialized = false;
                _sariaProgressionXpSyncCooldown = 0;
            }
        }

        private void SyncLocalSariaProgressionIfChanged()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient
                || Player.whoAmI != Main.myPlayer)
                return;

            if (!_sariaProgressionSyncInitialized)
            {
                SendSariaProgression(-1, Player.whoAmI);
                return;
            }

            if (_sariaProgressionXpSyncCooldown > 0)
                _sariaProgressionXpSyncCooldown--;

            if (SariaProgressionProtocol.ShouldSendChange(
                _sariaProgressionSyncInitialized,
                Sarialevel,
                SariaXp,
                TMPointsUsed,
                SariaUpgrade4,
                _lastSentSariaLevel,
                _lastSentSariaXp,
                _lastSentTMPointsUsed,
                _lastSentSariaUpgrade4,
                _sariaProgressionXpSyncCooldown, SariaUpgrade7, SariaUpgrade9,
                _lastSentSariaUpgrade7, _lastSentSariaUpgrade9,
                SariaUpgrade5, SariaUpgrade6, _lastSentSariaUpgrade5, _lastSentSariaUpgrade6,
                StoredPower, _lastSentStoredPower))
            {
                SendSariaProgression(-1, Player.whoAmI);
            }
        }

        private void SyncOwnedSariaDirectionIfChanged()
        {
            bool canPublishDirection = Main.netMode == NetmodeID.MultiplayerClient
                && Player.whoAmI == Main.myPlayer
                && !Player.dead
                && Player.ownedProjectileCounts[ModContent.ProjectileType<Saria>()] > 0;
            if (!canPublishDirection)
            {
                sariaDirectionSyncActive = false;
                lastSyncedSariaOwnerDirection = 1;
                return;
            }

            int currentDirection = Player.direction < 0 ? -1 : 1;
            if (!sariaDirectionSyncActive
                || lastSyncedSariaOwnerDirection != currentDirection)
            {
                // Publish the direction Terraria has already chosen. This does
                // not read the mouse or force the player's facing direction.
                NetMessage.SendData(
                    MessageID.PlayerControls,
                    -1,
                    -1,
                    null,
                    Player.whoAmI);
            }

            lastSyncedSariaOwnerDirection = currentDirection;
            sariaDirectionSyncActive = true;
        }

        private void SyncMinionAttackTargetIfChanged(int previousTarget)
        {
            if (previousTarget == Player.MinionAttackTargetNPC
                || Main.netMode == NetmodeID.SinglePlayer)
            {
                return;
            }

            // MinionAttackTargetUpdate is Terraria's existing authoritative route:
            // an owning client sends the target to the server, and the server relays
            // it to the other clients. The server can also publish a correction when
            // it clears a replicated target. Do not let an observer client claim the
            // target slot for another player.
            bool canPublish = Main.netMode == NetmodeID.Server
                || (Main.netMode == NetmodeID.MultiplayerClient
                    && Player.whoAmI == Main.myPlayer);
            if (!canPublish)
                return;

            NetMessage.SendData(
                MessageID.MinionAttackTargetUpdate,
                -1,
                -1,
                null,
                Player.whoAmI);

            // This target change happens during entity updates, after vanilla's
            // TrySyncingMyPlayer snapshot. Keep that snapshot aligned so vanilla
            // does not send a second copy on the next frame.
            if (Main.netMode == NetmodeID.MultiplayerClient
                && Main.clientPlayer != null)
            {
                Main.clientPlayer.MinionAttackTargetNPC = Player.MinionAttackTargetNPC;
            }
        }

        internal void ClearMinionAttackTargetAndSync()
        {
            int previousTarget = Player.MinionAttackTargetNPC;
            if (previousTarget == -1)
                return;

            Player.MinionAttackTargetNPC = -1;
            SyncMinionAttackTargetIfChanged(previousTarget);
        }

        public override void SyncPlayer(int toWho, int fromWho, bool newPlayer)
        {
            // Push this player's LinkCable state through the standard tML sync path.
            // tML invokes this in TWO directions:
            //   * on a CLIENT when it joins (fromWho == us, toWho == -1): announce our
            //     own state to the server/everyone;
            //   * on the SERVER when introducing an EXISTING player (fromWho) to a
            //     late joiner (toWho): forward the state the server already holds.
            // The old client-only guard skipped the second direction entirely, so a
            // client that joined AFTER someone toggled LinkCable never learned about
            // it — their copy of the owner's flag stayed false and every
            // LinkCable-conditional guard (e.g. Ztarget's silence-in-guide-mode check)
            // misfired on that client (the "targeting sound on other clients" report).
            // The server runs NPC.SpawnNPC too, so it MUST know who has LinkCable
            // engaged or split spawning never activates there. Mid-session toggles are
            // covered by the SyncLinkCable packet from HealBall.
            if (Main.netMode == NetmodeID.SinglePlayer)
                return;

            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SariaMod.SoundMessageType.SyncLinkCable);
            packet.Write(Player.whoAmI);
            packet.Write(LinkCable);
            packet.Send(toWho, fromWho);

            SendSariaProgression(toWho, fromWho);

            // OnEnterWorld is client-only. The server reaches this hook while
            // introducing each active player to a late joiner, so replay that
            // player's exact Saria -> center -> beam graph here.
            if (Main.netMode == NetmodeID.Server
                && toWho >= 0
                && toWho < Main.maxPlayers
                && Player.active)
            {
                // Replay the server's current target to a late joiner. This is the
                // same vanilla packet used for live target transitions, so the new
                // client can render the owner's Ztarget immediately.
                NetMessage.SendData(
                    MessageID.MinionAttackTargetUpdate,
                    toWho,
                    -1,
                    null,
                    Player.whoAmI);

                RovaLifecycleNetworking.SendOwnerManifestToClient(
                    Player.whoAmI,
                    toWho,
                    includeSnapshots: true);
            }
        }

        // Method to add SariaXp and check for level ups
        internal void AwardSariaXp(int amount)
        {
            if (HasLocalSariaProgressionAuthority)
            {
                long updatedXp = (long)SariaXp + amount;
                SariaXp = (int)Math.Clamp(updatedXp, 0L, int.MaxValue);
            }
        }

        public void AddSariaXp(int amount)
        {
            if (!HasLocalSariaProgressionAuthority)
                return;

            // Only add XP if the player is not at max level
            if (Sarialevel >= 6) // Assumes 6 is the max level
            {
                return;
            }
            // Accumulate XP locally
            SariaXp += amount;
            bool leveledUp = false;
            int previousSariaLevel = Sarialevel;
            // Check for level ups and process them
            while (levelUpTiers.TryGetValue(Sarialevel + 1, out SariaLevelUpTier nextTier) && SariaXp >= nextTier.RequiredXP && nextTier.Condition())
            {
                leveledUp = true;
                Sarialevel++;
                // Check if the new XP should be reset (all except final level)
                if (Sarialevel < 6)
                {
                    SariaXp = 0;
                }
            }
            if (Sarialevel != previousSariaLevel)
            {
                MarkSariaProgressionChanged();
            }
            // Only play effects if a level up occurred.
            if (leveledUp)
            {
                PlayLevelUpEffects();
            }
        }
        // Separate method for the reusable level-up effects
        private void PlayLevelUpEffects()
        {
            for (int j = 0; j < 72; j++)
            {
                Dust dust = Dust.NewDustPerfect(Player.Center, 113);
                dust.velocity = ((float)Math.PI * 2f * Vector2.Dot(((float)j / 72f * ((float)Math.PI * 2f)).ToRotationVector2(), Player.velocity.SafeNormalize(Vector2.UnitY).RotatedBy((float)j / 72f * ((float)Math.PI * -2f)))).ToRotationVector2();
                dust.velocity = dust.velocity.RotatedBy((float)j / 36f * ((float)Math.PI * 2f)) * 8f;
                dust.noGravity = true;
                dust.scale = 1.9f;
            }
            SoundEngine.PlaySound(SoundID.Item110, Player.Center);
            SoundEngine.PlaySound(SoundID.Item14, Player.Center);
        }
        public void SetSariaLevel(int newLevel)
        {
            if (HasLocalSariaProgressionAuthority
                && Sarialevel != newLevel)
            {
                Sarialevel = newLevel;
                MarkSariaProgressionChanged();
            }
        }
        public override void OnEnterWorld(Player player)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient
                && player.whoAmI == Main.myPlayer)
            {
                _sariaProgressionSyncInitialized = false;
                _sariaProgressionXpSyncCooldown = 0;
            }

            if (Main.netMode == NetmodeID.Server)
            {
                for (int i = 0; i < Main.npc.Length; i++)
                {
                    NPC npc = Main.npc[i];
                    // Check if the NPC is active and has your specific buff.
                    if (npc.active && npc.HasBuff(ModContent.BuffType<EnemyFrozen>()))
                    {
                        // Send a sync packet for this specific NPC to the newly joined player.
                        NetMessage.SendData(MessageID.SyncNPC, player.whoAmI, -1, null, i);
                    }
                }
                for (int i = 0; i < Main.maxPlayers; i++)
                {
                    Player otherPlayer = Main.player[i];
                    // Check if the other player is active and has the buff
                    if (otherPlayer.active && otherPlayer.HasBuff<SariaBuff>()) // Replace 'YourSummonBuff' with your actual summon buff class
                    {
                        // Create and send a buff sync packet to the joining player
                        ModPacket packet = Mod.GetPacket();
                        packet.Write((byte)SariaMod.SoundMessageType.SyncBuff);
                        packet.Write(otherPlayer.whoAmI); // The player who has the buff
                        packet.Write(ModContent.BuffType<SariaBuff>()); // The buff type
                        packet.Write(otherPlayer.buffTime[otherPlayer.FindBuffIndex(ModContent.BuffType<SariaBuff>())]); // The remaining buff time
                        packet.Send(player.whoAmI); // Send the packet to the newly joined player
                    }
                }
                for (int i = 0; i < Main.maxPlayers; i++)
                {
                    Player otherPlayer = Main.player[i];
                    if (otherPlayer.active && otherPlayer.whoAmI != player.whoAmI)
                    {
                        otherPlayer.Fairy().SendSariaProgression(
                            player.whoAmI,
                            -1);
                    }
                }
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile projectile = Main.projectile[i];
                    // Check if the projectile is an active Saria summon.
                    if (projectile.active && projectile.type == ModContent.ProjectileType<Saria>())
                    {
                        NetMessage.SendData(
                            MessageID.SyncProjectile,
                            player.whoAmI,
                            -1,
                            null,
                            projectile.whoAmI);
                        // Send the current frame and direction to the joining player.
                        // The `whoAmI` property of the joining `player` is used as the target client.
                        // The -1 for `ignoreClient` means no one is ignored.
                        SyncSariaProjectile(projectile, toClient: player.whoAmI, ignoreClient: -1);
                    }
                }

            }
        }
        public void ResetKingsDinnerTimer()
        {
            KingsDinnerCooldownTimer = 0;
        }

        private bool HasCursedSariaOrSickness()
        {
            if (Player.HasBuff(ModContent.BuffType<Sickness>()))
                return true;

            int sariaType = ModContent.ProjectileType<Saria>();
            if (Player.ownedProjectileCounts[sariaType] <= 0)
                return false;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == Player.whoAmI
                    && projectile.type == sariaType
                    && projectile.ModProjectile is Saria saria
                    && saria.CursedValue)
                {
                    return true;
                }
            }

            return false;
        }

        public override void PostUpdate()
        {
            UpdateLinkCableChestFeedback();
            SyncLocalSariaProgressionIfChanged();

            // Check if the player is holding the KingsDinner item
            FairyPlayer modPlayer = Player.Fairy();
            if (KingsDinnerCooldownTimer < KingsDinnerResetTime)
            {
                KingsDinnerCooldownTimer++;
            }
            
            // Timer Logic
            bool isDialogueActive = SariaUISystem.IsDialogueActive;
            bool extendInteractiveCooldown = HasCursedSariaOrSickness();
            if (!isDialogueActive)
            {
                if (totalTalkingTime > 0) totalTalkingTime--;
                if (smallTalkingTime > 0) smallTalkingTime--;
            }

            // Apply the five-minute floor once when Saria becomes cursed or the
            // player first receives Sickness. Let the timer count down normally
            // afterward instead of refreshing it every frame.
            if (extendInteractiveCooldown && !wasInteractiveCooldownExtended)
                totalTalkingTime = Math.Max(totalTalkingTime, InteractiveCooldownMinimumWhileUnwell);
            wasInteractiveCooldownExtended = extendInteractiveCooldown;

            // Detect UI Close
            if (wasDialogueActive && !isDialogueActive)
            {
                if (InteractionManager.IsInteractiveSession)
                {
                    // Interactive session ended
                    totalTalkingTime = Math.Max(
                        Main.rand.Next(8 * 3600, 24 * 3600 + 1),
                        extendInteractiveCooldown ? InteractiveCooldownMinimumWhileUnwell : 0);
                    InteractionManager.IsInteractiveSession = false;
                }
                else
                {
                    // General dialogue ended
                    if (smallTalkingTime < 60 * 60) // < 60s
                    {
                        smallTalkingTime += Main.rand.Next(30 * 60, 40 * 60 + 1); // 30-40 sec
                    }
                }
            }
            wasDialogueActive = isDialogueActive;

            if (modPlayer.Serving >= 101)
            {
                modPlayer.Serving = 100;
            }
            if (Player.HeldItem.type == ModContent.ItemType<Items.zDinner.KingsDinner>())
            {
                DinnerHoldTimer++; // Increment the timer each frame
            }
            else
            {
                DinnerHoldTimer = 0; // Reset the timer if the player is not holding the item
            }
            // Check if the timer has exceeded a certain amount of time (e.g., 180 ticks = 3 seconds)
            if (DinnerHoldTimer >= 18000)
            {
                // Ensure the projectile spawning happens on the server (or owning client) in multiplayer.
                if (Main.netMode != NetmodeID.MultiplayerClient)
                {
                    // Roll a random number to select one of the two projectiles.
                    int randProjectile = Main.rand.Next(2); // 0 or 1
                    int projectileType;
                    if (randProjectile == 0)
                    {
                        projectileType = ModContent.ProjectileType<DinnerSoundHit1>();
                    }
                    else
                    {
                        projectileType = ModContent.ProjectileType<DinnerSoundHit2>();
                    }
                    // Spawn the projectile from the player's position
                    // You may want to spawn it towards the mouse or other location
                    Vector2 mousePosition = Main.MouseWorld;
                    Vector2 direction = mousePosition - Player.Center;
                    direction.Normalize();
                    direction *= 10f; // Set the projectile speed
                    Projectile.NewProjectile(Player.GetSource_ItemUse(Player.HeldItem), Player.Center, direction, projectileType, Player.HeldItem.damage, Player.HeldItem.knockBack, Player.whoAmI);
                }
                DinnerHoldTimer = 0; // Reset the timer after spawning the projectile
            }
            if (lastHeldItemType != Player.HeldItem.type && Player.HeldItem.type == ModContent.ItemType<Items.zDinner.KingsDinner>())
            {
                // Play the sound effect.
                // Replace "SariaMod/Sounds/ItemSelect" with the path to your sound file.
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/CoolHuh"), Player.Center);
            }
            // Update the last held item type for the next frame's check
            lastHeldItemType = Player.HeldItem.type;

            // HealBall right mouse uses the item's shared click/hold window.
            // The click action is applied exactly once on the release edge below.
            HealBallRightClick = false;
            if (LinkCable)
                ClearMinionAttackTargetAndSync();

            if (Main.myPlayer == Player.whoAmI)
            {
                bool holdingHealBall = Player.HeldItem.type == ModContent.ItemType<HealBall>();
                bool rightDown = Main.mouseRight && !SariaUISystem.IsDialogueActive && !LinkCableInteractionPressConsumed
                    && !HealBallMouseInputBlocked;

                bool sariaWeakened = TryGetOwnedSaria(out Items.Strange.Saria controlledSaria, out _) && controlledSaria.IsSummonWeakened;
                if (!holdingHealBall || sariaWeakened || HealBallMouseInputBlocked)
                {
                    HealBallRightHoldTimer = 0;
                    HealBallRightHoldActive = false;
                    healBallPrevRightDown = false;
                }
                else
                {
                    if (rightDown)
                    {
                        HealBallRightHoldTimer++;
                        HealBallRightHoldActive =
                            HealBallRightHoldTimer > HealBall.RightHoldThresholdTicks;
                    }
                    else
                    {
                        if (healBallPrevRightDown)
                        {
                            if (HealBallRightHoldTimer > 0
                                && HealBallRightHoldTimer <= HealBall.RightHoldThresholdTicks)
                            {
                                HealBallRightClick = true;
                            }
                        }

                        HealBallRightHoldTimer = 0;
                        HealBallRightHoldActive = false;
                    }

                    healBallPrevRightDown = rightDown;
                }

                if (HealBallRightClick)
                {
                    if (LinkCableControlActive)
                        TryPlaceLinkCableTarget();
                    else
                    {
                        int previousTarget = Player.MinionAttackTargetNPC;
                        Player.MinionNPCTargetAim(false);
                        SyncMinionAttackTargetIfChanged(previousTarget);
                    }
                }

                // Spawn/cleanup ZtargetReal based on HealBallRightHoldActive (hold only)
                int ztargetRealType = ModContent.ProjectileType<ZtargetReal>();
                if (HealBallRightHoldActive)
                {
                    if (Player.ownedProjectileCounts[ztargetRealType] <= 0f)
                    {
                        // When LinkCable is on the camera is on Saria, so spawn the reticle
                        // at her position so it reaches the cursor immediately instead of
                        // travelling all the way from the player first.
                        Vector2 spawnPos = Player.Center;
                        if (LinkCable)
                        {
                            int sariaType = ModContent.ProjectileType<Items.Strange.Saria>();
                            for (int i = 0; i < Main.maxProjectiles; i++)
                            {
                                Projectile p = Main.projectile[i];
                                if (p.active && p.owner == Player.whoAmI && p.type == sariaType)
                                {
                                    spawnPos = p.Center;
                                    break;
                                }
                            }
                        }

                        Projectile.NewProjectile(
                            Player.GetSource_FromThis(),
                            spawnPos,
                            Vector2.Zero,
                            ztargetRealType,
                            0,
                            0f,
                            Player.whoAmI,
                            0f,
                            0f);
                    }
                }
                else
                {
                    if (Player.ownedProjectileCounts[ztargetRealType] > 0f)
                    {
                        for (int i = 0; i < Main.maxProjectiles; i++)
                        {
                            Projectile p = Main.projectile[i];
                            if (p.active && p.owner == Player.whoAmI && p.type == ztargetRealType)
                                p.Kill();
                        }
                    }
                }
            }
            else
            {
                HealBallRightHoldTimer = 0;
                HealBallRightHoldActive = false;
                HealBallRightClick = false;
                healBallPrevRightDown = false;
            }

            // Biome/music perception follow: handled by SariaPerceptionSystem, which hooks
            // Player.UpdateBiomes, Main.UpdateAudio and the global SceneMetrics scan so the
            // game natively recomputes biome state at Saria's position (exclusive semantics —
            // the player's real surroundings contribute nothing). The old approach of
            // mirroring Saria's cached snapshot here was structurally too late: vanilla's
            // audio decision runs at the START of the frame and reads real position.Y for
            // depth-gated tracks, so PostUpdate flag writes could never affect music, and
            // they stomped the live flags with a stale movement-gated snapshot.
            SyncOwnedSariaDirectionIfChanged();
        }
        public static void SyncSariaProjectile(Projectile projectile, int toClient = -1, int ignoreClient = -1)
        {
            if (Main.netMode == NetmodeID.Server && projectile.active && projectile.type == ModContent.ProjectileType<Saria>())
            {
                ModPacket packet = ModContent.GetInstance<SariaMod>().GetPacket();
                packet.Write((byte)SariaMod.SoundMessageType.SyncProjectileState);
                packet.Write(projectile.whoAmI);
                packet.Write(projectile.frame);
                packet.Write(projectile.spriteDirection);
                packet.Write(projectile.frameCounter);
                packet.Send(toClient, ignoreClient);
            }
        }

        internal bool LinkCableControlActive =>
            LinkCable
            && Player.HeldItem.type == ModContent.ItemType<HealBall>()
            && Player.ownedProjectileCounts[
                ModContent.ProjectileType<Items.Strange.Saria>()] > 0f
            && !Player.HasBuff(ModContent.BuffType<BloodmoonBuff>())
            && !Player.HasBuff(ModContent.BuffType<EclipseBuff>())
            && (!TryGetOwnedSaria(out Items.Strange.Saria saria, out _)
                || (!saria.CursedValue && saria.Mood != (int)MoodState.Cursed));

        internal bool SariaLeftControlDown
        {
            get
            {
                if (HealBallMouseInputBlocked)
                    return false;
                if (Main.myPlayer == Player.whoAmI && LinkCableControlActive)
                    return linkCableLeftControlDown;

                return Player.channel;
            }
        }

        internal bool SariaRightControlDown =>
            !HealBallMouseInputBlocked && (Main.myPlayer == Player.whoAmI && LinkCableControlActive
                ? linkCableRightControlDown && !LinkCableInteractionPressConsumed
                : Main.myPlayer == Player.whoAmI && Main.mouseRight);

        private bool IsMouseOverOwnedRovaCenter()
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == Player.whoAmI
                    && projectile.ModProjectile is RovaCenter && projectile.ModProjectile is not TestingStaffRovaCenter
                    && projectile.Hitbox.Contains(Main.MouseWorld.ToPoint()))
                {
                    return true;
                }
            }

            return false;
        }

        private void CaptureLinkCableControls()
        {
            if (!Main.mouseRight || !LinkCableControlActive)
                LinkCableInteractionPressConsumed = false;
            if (Main.myPlayer != Player.whoAmI)
            {
                linkCableLeftControlDown = false;
                linkCableRightControlDown = false;
                linkCableLeftControlReservedByRova = false;
                return;
            }

            bool holdingHealBall =
                Player.HeldItem.type == ModContent.ItemType<HealBall>();
            if (!holdingHealBall || HealBallMouseInputBlocked)
            {
                linkCableMiddleMouseConsumed = false;
                linkCableLeftControlDown = false;
                linkCableRightControlDown = false;
                linkCableLeftControlReservedByRova = false;
                return;
            }

            if (Main.mouseMiddle)
            {
                if (!linkCableMiddleMouseConsumed)
                {
                    LinkCable = !LinkCable;
                    if (!LinkCable)
                        LinkCableTarget = Vector2.Zero;

                    linkCableMiddleMouseConsumed = true;
                    if (Main.netMode == NetmodeID.MultiplayerClient)
                    {
                        ModPacket packet = Mod.GetPacket();
                        packet.Write((byte)SariaMod.SoundMessageType.SyncLinkCable);
                        packet.Write(Player.whoAmI);
                        packet.Write(LinkCable);
                        packet.Send();
                    }
                }
            }
            else
            {
                linkCableMiddleMouseConsumed = false;
            }

            if (LinkCable && Player.HeldItem.ModItem is HealBall heldHealBall)
                heldHealBall.ResetRightClickState();

            bool controlsActive = LinkCableControlActive;
            bool dialogueActive = SariaUISystem.IsDialogueActive;
            if (!controlsActive || !Main.mouseLeft)
            {
                linkCableLeftControlReservedByRova = false;
            }
            else if (!linkCableLeftControlReservedByRova
                && Main.mouseLeftRelease
                && IsMouseOverOwnedRovaCenter())
            {
                // Clicking Rova's center is its own HealBall action. Reserve
                // the entire press so Saria does not begin charging before the
                // center's projectile AI handles the click.
                linkCableLeftControlReservedByRova = true;
            }

            linkCableLeftControlDown =
                controlsActive
                && Main.mouseLeft
                && !dialogueActive
                && !linkCableLeftControlReservedByRova;
            linkCableRightControlDown =
                controlsActive && Main.mouseRight && !dialogueActive && !LinkCableInteractionPressConsumed;
        }

        public override void SetControls()
        {
            CaptureMeterBarUiInput();
            // Capture raw mouse input here because SetControls still runs while
            // vanilla crowd control skips ItemCheck and HoldItem.
            CaptureHealBallUiInput();
            CaptureLinkCableControls();
            CaptureLinkCableMovementControls();
            if (LinkCable)
                ClearMinionAttackTargetAndSync();

            // Clear only after the input has crossed the hold threshold, and do it
            // before ItemCheck runs. The undecided click window must preserve an
            // existing target so a second click can toggle that same enemy off.
            if (Main.myPlayer == Player.whoAmI
                && Player.HeldItem.type == ModContent.ItemType<HealBall>()
                && !HealBallMouseInputBlocked
                && Main.mouseRight
                && HealBallRightHoldTimer >= HealBall.RightHoldThresholdTicks)
            {
                ClearMinionAttackTargetAndSync();
            }

            int owner = Player.whoAmI;
            if ((Player.ownedProjectileCounts[ModContent.ProjectileType<Emeraldspike>()] <= 0f) && (Player.ownedProjectileCounts[ModContent.ProjectileType<Emeraldspike2>()] <= 0f) && (Player.ownedProjectileCounts[ModContent.ProjectileType<Emeraldspike3>()] <= 0f))
            {
                holdingleft = false;
                holdingright = false;
                holdingdown = false;
            }
            if ((Player.ownedProjectileCounts[ModContent.ProjectileType<Emeraldspike>()] > 0f))
            {
                for (int U = 0; U < 1000; U++)
                {
                    if (Main.projectile[U].active && Main.projectile[U].ModProjectile is Emeraldspike modRupee && ((Main.projectile[U].owner == owner)))
                    {
                        if (Main.projectile[U].frame == 0)
                        {
                            if (Player.controlLeft)
                            {
                                holdingleft = false;
                            }
                            if (Player.controlRight)
                            {
                                holdingright = false;
                            }
                            if (Player.controlDown)
                            {
                                holdingdown = false;
                            }
                        }
                        if (Main.projectile[U].frame >= 1)
                        {
                            if (!Player.controlLeft)
                            {
                                holdingleft = true;
                            }
                            if (!Player.controlRight)
                            {
                                holdingright = true;
                            }
                            if (!Player.controlDown)
                            {
                                holdingdown = true;
                            }
                        }
                    }
                }
            }
            if ((Player.ownedProjectileCounts[ModContent.ProjectileType<Emeraldspike2>()] > 0f))
            {
                for (int U = 0; U < 1000; U++)
                {
                    if (Main.projectile[U].active && Main.projectile[U].ModProjectile is Emeraldspike2 modRupee && ((Main.projectile[U].owner == owner)))
                    {
                        if (Main.projectile[U].frame == 0)
                        {
                            if (Player.controlLeft)
                            {
                                holdingleft = false;
                            }
                            if (Player.controlRight)
                            {
                                holdingright = false;
                            }
                            if (Player.controlDown)
                            {
                                holdingdown = false;
                            }
                        }
                        if (Main.projectile[U].frame >= 1)
                        {
                            if (!Player.controlLeft)
                            {
                                holdingleft = true;
                            }
                            if (!Player.controlRight)
                            {
                                holdingright = true;
                            }
                            if (!Player.controlDown)
                            {
                                holdingdown = true;
                            }
                        }
                    }
                }
            }
            if ((Player.ownedProjectileCounts[ModContent.ProjectileType<Emeraldspike3>()] > 0f))
            {
                for (int U = 0; U < 1000; U++)
                {
                    if (Main.projectile[U].active && Main.projectile[U].ModProjectile is Emeraldspike3 modRupee && ((Main.projectile[U].owner == owner)))
                    {
                        if (Main.projectile[U].frame == 0)
                        {
                            if (Player.controlLeft)
                            {
                                holdingleft = false;
                            }
                            if (Player.controlRight)
                            {
                                holdingright = false;
                            }
                            if (Player.controlDown)
                            {
                                holdingdown = false;
                            }
                        }
                        if (Main.projectile[U].frame >= 1)
                        {
                            if (!Player.controlLeft)
                            {
                                holdingleft = true;
                            }
                            if (!Player.controlRight)
                            {
                                holdingright = true;
                            }
                            if (!Player.controlDown)
                            {
                                holdingdown = true;
                            }
                        }
                    }
                }
            }
        }

        public override void PostUpdateMiscEffects()
        {
            FairyPlayerMiscEffects.FairyPostUpdateMiscEffects(Player, Mod);
        }

        public override void ModifyScreenPosition()
        {
            if (!TryGetCameraSaria(out _, out Projectile saria)) return;
            Main.screenPosition = SariaLinkCableCameraSystem.PositionOnSaria(Main.screenPosition,
                Player, saria.Center);
        }

        /// <summary>
        /// Resolves the local player's owned Saria projectile when camera-on-Saria mode is
        /// active (holding Heal Ball with Link Cable engaged). Shared by ModifyScreenPosition
        /// (camera shift) and PostUpdate (biome/music perception override) so both hooks agree
        /// on the exact same activation condition and projectile lookup.
        /// </summary>
        internal bool TryGetCameraSaria(out Items.Strange.Saria sariaMP, out Projectile sariaProj)
        {
            sariaMP = null;
            sariaProj = null;

            if (Main.myPlayer != Player.whoAmI || !Player.active || Player.dead) return false;
            if (!LinkCableControlActive && !(SubWorlds.TrainingDimensionTravel.InTraining
                && SubWorlds.TrainingDimensionSession.Observing)) return false;

            return TryGetOwnedSaria(out sariaMP, out sariaProj);
        }

        internal bool TryGetOwnedSaria(
            out Items.Strange.Saria sariaMP,
            out Projectile sariaProj)
        {
            sariaMP = null;
            sariaProj = null;

            int sariaType = ModContent.ProjectileType<Items.Strange.Saria>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile p = Main.projectile[i];
                // Testing Staff test Sarias are not the player's own Saria.
                if (p.active && p.owner == Player.whoAmI && p.type == sariaType
                    && !Items.Strange.Saria.IsTest(p))
                {
                    sariaProj = p;
                    sariaMP = p.ModProjectile as Items.Strange.Saria;
                    return sariaMP != null;
                }
            }
            return false;
        }

        private void TryPlaceLinkCableTarget()
        {
            // Movement wins if a marker click is released during manual input.
            if (LinkCableMovementInputActive)
                return;

            if (!TryGetOwnedSaria(out Items.Strange.Saria saria, out _)
                || saria.CursedValue)
            {
                return;
            }

            // Use the same 2x3 tile footprint as Saria's Link Cable pathfinder.
            const int footprintWidth = 2;
            const int footprintHeight = 3;
            Vector2 cursor = Main.MouseWorld;
            Point tileOrigin = new Point(
                (int)Math.Round(cursor.X / 16f - footprintWidth * 0.5f),
                (int)Math.Round(cursor.Y / 16f - footprintHeight * 0.5f));

            Point validTile = SariaPathfinder.FootprintFits(
                tileOrigin.X,
                tileOrigin.Y,
                footprintWidth,
                footprintHeight)
                    ? tileOrigin
                    : SariaPathfinder.NudgeToOpen(
                        tileOrigin,
                        footprintWidth,
                        footprintHeight);

            if (validTile.X == int.MinValue)
                return;

            LinkCableTarget = new Vector2(
                (validTile.X + footprintWidth * 0.5f) * 16f,
                (validTile.Y + footprintHeight * 0.5f) * 16f);
            saria.ShowLinkCableDestinationMarker(LinkCableTarget);
        }

            }
        }
