using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.UI;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod.Items.Strange
{
    public enum DerpyRodAIMode : byte
    {
        Stand = 0,
        Patrol = 1,
        AttackAndDefend = 2,
        Follow = 3,
        Aggressive = 4,
        Ignore = 5,
        Feral = 6,
        Sentry = 7,
    }

    public enum DerpyRodCondition : byte
    {
        None = 0,
        Chilled = 1,
        Burned = 2,
        Frozen = 3,
    }

    public class DerpyRodUISystem : ModSystem
    {
        private static readonly string[] NPCNames =
        {
            "Derpling",
            "Hoplite",
            "Ghost",
            "Skeleton Archer",
            "Skeleton Sniper",
            "Demon Eye",
            "Eater of Souls",
            "King Slime",
            "Wyvern",
            "Green Slime",
            "Blue Slime",
            "Red Slime",
            "Purple Slime",
            "Yellow Slime",
            "Black Slime",
            "Pinky",
            "Baby Slime",
            "Mother Slime",
            "Jungle Slime",
            "Spiked Jungle Slime",
            "Ice Slime",
            "Spiked Ice Slime",
            "Sand Slime",
            "Lava Slime",
            "Dungeon Slime",
            "Umbrella Slime",
            "Corrupt Slime",
            "Slimeling",
            "Slimer",
            "Slimer (Grounded)",
            "Crimslime",
            "Small Crimslime",
            "Big Crimslime",
            "Illuminant Slime",
            "Rainbow Slime",
            "Golden Slime",
            "Spiked Slime",
            "Masked Slime",
            "Hoppin' Jack",
            "White Ribbon Slime",
            "Yellow Ribbon Slime",
            "Green Ribbon Slime",
            "Red Ribbon Slime",
            "Crystal Slime",
            "Bouncy Slime",
            "Heavenly Slime",
            "Queen Slime",
            "Queen Bee",
            "Duke Fishron",
            "Destroyer",
            "Eater of Worlds",
            "Eye of Cthulhu",
            "Skeletron",
            "Skeletron Prime",
            "Plantera",
            "Giant Worm",
            "Devourer",
            "Bone Serpent",
            "Digger",
            "World Feeder",
            "Leech",
            "Tomb Crawler",
            "Dune Splicer",
            "Crawltipede",
            "Milkyway Weaver",
            "Phantasm Dragon",
            "Blood Eel",
            "Zombie",
            "Small Zombie",
            "Big Zombie",
            "Bald Zombie",
            "Small Bald Zombie",
            "Big Bald Zombie",
            "Pincushion Zombie",
            "Small Pincushion Zombie",
            "Big Pincushion Zombie",
            "Slimed Zombie",
            "Small Slimed Zombie",
            "Big Slimed Zombie",
            "Swamp Zombie",
            "Small Swamp Zombie",
            "Big Swamp Zombie",
            "Twiggy Zombie",
            "Small Twiggy Zombie",
            "Big Twiggy Zombie",
            "Female Zombie",
            "Small Female Zombie",
            "Big Female Zombie",
            "Raincoat Zombie",
            "Small Raincoat Zombie",
            "Big Raincoat Zombie",
            "Frozen Zombie",
            "Spore Zombie",
            "Spore Zombie (Hat)",
            "Doctor Zombie",
            "Superman Zombie",
            "Pixie Zombie",
            "Christmas Zombie",
            "Sweater Zombie",
            "Zombie Elf",
            "Zombie Elf (Beard)",
            "Zombie Elf (Girl)",
            "Armed Zombie",
            "Armed Frozen Zombie",
            "Armed Pincushion Zombie",
            "Armed Slimed Zombie",
            "Armed Swamp Zombie",
            "Armed Twiggy Zombie",
            "Armed Female Zombie",
            "Blood Zombie",
            "Zombie Merman",
            "Torch Zombie",
            "Armed Torch Zombie",
            "Maggot Zombie",
            "Doctor Bones",
            "The Groom",
            "The Bride",
            "Small Eater of Souls",
            "Big Eater of Souls",
            "Corrupt Bunny",
            "Corrupt Goldfish",
            "Corrupt Penguin",
            "Corruptor",
            "Cursed Hammer",
            "Dark Mummy",
            "Corrupt Pigron",
            "Corrupt Mimic",
            "Vile Ghoul",
            "Corrupt Sandshark",
            "Clinger",
            "Man Eater",
            "Snatcher",
            "Angry Trapper",
            "Wraith",
            "Reaper",
            "Dungeon Spirit",
            "Poltergeist",
            "Pirate's Curse",
            "Desert Spirit",
            "Harpy",
        };

        private const int HopliteNPCType = 481;
        // Keep spawn indices stable for existing selections and network packets.
        // Category rows reuse these indices, including bosses in their creature groups.
        private static readonly int[] NPCMainIndices = { 0, 1, -7, 3, 4, 5, 139, -5, 8, -1, -4, -2, -3, -6 };
        private static readonly int[] SlimeNPCIndices =
        {
            10, 9, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25,
            26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42,
            43, 44, 45, 7, 46,
        };
        private static readonly int[] BossNPCIndices = { 47, 48, 49, 50, 51, 7, 46, 52, 53, 54 };
        // Enemy heads only. Segmented enemies create their own body and tail NPCs.
        private static readonly int[] WormNPCIndices =
        {
            55, 56, 57, 58, 59, 60, 61, 62, 8, 63, 64, 65, 66, 50, 49,
        };
        private static readonly int[] ZombieNPCIndices =
        {
            67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82,
            83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 95, 96, 97, 98,
            99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111,
            112, 113, 114, 115, 116,
        };
        private static readonly int[] CorruptionNPCIndices =
        {
            6, 117, 118, 56, 50, 119, 120, 121, 26, 27, 28, 29, 122, 59,
            129, 123, 124, 125, 126, 127, 128,
        };
        private static readonly int[] ManEaterNPCIndices = { 130, 131, 132, 129 };
        private static readonly int[] GhostNPCIndices = { 2, 133, 134, 135, 136, 137, 138 };
        private static readonly DerpyRodAIMode[] AIModeOptions = Enum.GetValues<DerpyRodAIMode>();
        private const int DefaultNPCIndex = 0;
        private const DerpyRodAIMode DefaultAIMode = DerpyRodAIMode.Stand;
        private const DerpyRodCondition DefaultCondition = DerpyRodCondition.Chilled;
        private const int DefaultDurationSeconds = 10;
        private const int DefaultHealthPercent = 100;
        private static readonly int[] HealthPercentOptions = { 100, 75, 50, 25, 10 };

        public const int MinimumDurationSeconds = 1;
        public const int MaximumDurationSeconds = 300;
        public const int MaximumSpawnCount = Main.maxNPCs;

        private static DerpyRodUIPanel panel;
        private UserInterface derpyRodInterface;

        public static bool IsOpen { get; private set; }
        public static int NPCOptionCount => NPCNames.Length;
        public static int NPCMainOptionCount => NPCMainIndices.Length;
        public static int SlimeOptionCount => SlimeNPCIndices.Length;
        public static int BossOptionCount => BossNPCIndices.Length;
        public static int WormOptionCount => WormNPCIndices.Length;
        public static int ZombieOptionCount => ZombieNPCIndices.Length;
        public static int CorruptionOptionCount => CorruptionNPCIndices.Length;
        public static int ManEaterOptionCount => ManEaterNPCIndices.Length;
        public static int GhostOptionCount => GhostNPCIndices.Length;
        public static int AIModeOptionCount => AIModeOptions.Length;

        public static int SelectedNPCIndex
        {
            get
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                return WrapNPCIndex(derpyRod?.SelectedNPCIndex ?? DefaultNPCIndex);
            }
            set
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                if (derpyRod != null)
                    derpyRod.SelectedNPCIndex = WrapNPCIndex(value);
            }
        }

        public static DerpyRodAIMode SelectedAIMode
        {
            get
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                return ClampAIMode(derpyRod?.SelectedAIMode ?? DefaultAIMode);
            }
            set
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                if (derpyRod != null)
                    derpyRod.SelectedAIMode = ClampAIMode(value);
            }
        }

        public static DerpyRodCondition SelectedCondition
        {
            get
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                return ClampCondition(derpyRod?.SelectedCondition ?? DefaultCondition);
            }
            set
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                if (derpyRod != null)
                    derpyRod.SelectedCondition = ClampCondition(value);
            }
        }

        public static int SelectedDurationSeconds
        {
            get
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                int duration = derpyRod?.SelectedDurationSeconds ?? DefaultDurationSeconds;
                return Math.Clamp(duration, MinimumDurationSeconds, MaximumDurationSeconds);
            }
            set
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                if (derpyRod != null)
                {
                    derpyRod.SelectedDurationSeconds = Math.Clamp(
                        value,
                        MinimumDurationSeconds,
                        MaximumDurationSeconds);
                }
            }
        }

        public static int SelectedHealthPercent
        {
            get
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                return NormalizeHealthPercent(derpyRod?.SelectedHealthPercent ?? DefaultHealthPercent);
            }
            set
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                if (derpyRod != null)
                    derpyRod.SelectedHealthPercent = NormalizeHealthPercent(value);
            }
        }

        public static int SelectedSpawnCount
        {
            get
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                return Math.Clamp(derpyRod?.SelectedSpawnCount ?? 1, 1, MaximumSpawnCount);
            }
            set
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                if (derpyRod != null)
                    derpyRod.SelectedSpawnCount = Math.Clamp(value, 1, MaximumSpawnCount);
            }
        }

        public static bool SelectedDropLoot
        {
            get => GetLocalDerpyRod()?.SelectedDropLoot ?? true;
            set
            {
                DerpyRod derpyRod = GetLocalDerpyRod();
                if (derpyRod != null)
                    derpyRod.SelectedDropLoot = value;
            }
        }

        public static void ToggleDropLoot()
        {
            SelectedDropLoot = !SelectedDropLoot;
            SoundEngine.PlaySound(SoundID.MenuTick);
        }

        public static int SelectedNPCType => GetNPCType(SelectedNPCIndex);
        public static string SelectedNPCName => GetNPCName(SelectedNPCIndex);

        public override void Load()
        {
            if (Main.dedServ)
                return;

            panel = new DerpyRodUIPanel();
            panel.Activate();
            derpyRodInterface = new UserInterface();
            derpyRodInterface.SetState(panel);
        }

        public override void Unload()
        {
            panel = null;
            derpyRodInterface = null;
            IsOpen = false;
        }

        public override void UpdateUI(GameTime gameTime)
        {
            if (Main.dedServ || derpyRodInterface == null)
                return;

            if (Main.gameMenu || !Main.LocalPlayer.active)
            {
                IsOpen = false;
                return;
            }

            if (IsOpen)
                derpyRodInterface.Update(gameTime);
        }

        public override void PostUpdateInput()
        {
            if (Main.dedServ || !IsOpen || panel == null)
                return;
            if (SariaSentryInputCapture.BlocksLayerInput("SariaMod: Derpy Rod UI"))
                return;

            panel.CaptureScrollInput();
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Main.dedServ)
                return;

            int mouseTextIndex = layers.FindIndex(layer => layer.Name.Equals("Vanilla: Mouse Text"));
            if (mouseTextIndex < 0)
                return;

            layers.Insert(mouseTextIndex, new LegacyGameInterfaceLayer(
                "SariaMod: Derpy Rod UI",
                delegate
                {
                    if (IsOpen && derpyRodInterface != null)
                        derpyRodInterface.Draw(Main.spriteBatch, new GameTime());
                    return true;
                },
                InterfaceScaleType.UI));
        }

        public static void ToggleUI()
        {
            IsOpen = !IsOpen;
            if (IsOpen)
                panel?.ResetInteractionState();
            SoundEngine.PlaySound(IsOpen ? SoundID.MenuOpen : SoundID.MenuClose);
        }

        public static void CloseUI()
        {
            if (IsOpen)
                SoundEngine.PlaySound(SoundID.MenuClose);
            IsOpen = false;
        }

        public static bool IsMouseOverPanel()
        {
            return IsOpen && panel != null && panel.ContainsMouse();
        }

        public static bool SelectNPC(int index, bool playSound = true)
        {
            int wrappedIndex = WrapNPCIndex(index);
            if (wrappedIndex == SelectedNPCIndex)
                return false;

            SelectedNPCIndex = wrappedIndex;
            if (playSound)
                SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        public static bool CycleAIMode(int direction)
        {
            if (direction == 0)
                return false;

            DerpyRodAIMode previous = SelectedAIMode;
            int optionIndex = Array.IndexOf(AIModeOptions, previous);
            int next = (optionIndex + Math.Sign(direction) + AIModeOptions.Length) % AIModeOptions.Length;
            SelectedAIMode = AIModeOptions[next];
            if (previous == SelectedAIMode)
                return false;

            SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        public static bool CycleCondition(int direction)
        {
            if (direction == 0)
                return false;

            DerpyRodCondition previous = SelectedCondition;
            int count = Enum.GetValues<DerpyRodCondition>().Length;
            int next = ((int)previous + Math.Sign(direction) + count) % count;
            SelectedCondition = (DerpyRodCondition)next;
            if (previous == SelectedCondition)
                return false;

            SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        public static bool AdjustDuration(int amount)
        {
            int previous = SelectedDurationSeconds;
            SelectedDurationSeconds += amount;
            if (previous == SelectedDurationSeconds)
                return false;

            SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        public static bool AdjustSpawnCount(int amount)
        {
            int previous = SelectedSpawnCount;
            SelectedSpawnCount = (int)Math.Clamp((long)previous + amount, 1, MaximumSpawnCount);
            if (previous == SelectedSpawnCount)
                return false;

            SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        public static bool AdjustHealthPercent(int direction)
        {
            if (direction == 0)
                return false;

            int previous = SelectedHealthPercent;
            int optionIndex = Array.IndexOf(HealthPercentOptions, previous);
            if (optionIndex < 0)
                optionIndex = 0;

            optionIndex = (optionIndex + Math.Sign(direction) + HealthPercentOptions.Length)
                % HealthPercentOptions.Length;
            SelectedHealthPercent = HealthPercentOptions[optionIndex];
            if (previous == SelectedHealthPercent)
                return false;

            SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        public static string GetNPCName(int index)
        {
            return NPCNames[WrapNPCIndex(index)];
        }

        public static int GetNPCMainOptionIndex(int row)
        {
            return NPCMainIndices[Math.Clamp(row, 0, NPCMainIndices.Length - 1)];
        }

        public static string GetNPCMainOptionName(int row)
        {
            int index = GetNPCMainOptionIndex(row);
            return index switch
            {
                -1 => "Slimes",
                -2 => "Bosses",
                -3 => "Worms",
                -4 => "Zombies",
                -5 => "Corruption",
                -6 => "Man Eaters",
                -7 => "Ghosts",
                _ => GetNPCName(index),
            };
        }

        public static int GetSlimeNPCIndex(int row)
        {
            return SlimeNPCIndices[Math.Clamp(row, 0, SlimeNPCIndices.Length - 1)];
        }

        public static bool IsSlimeNPCIndex(int index)
        {
            return index == 7 || index >= 9 && index <= 46;
        }

        public static int GetBossNPCIndex(int row)
        {
            return BossNPCIndices[Math.Clamp(row, 0, BossNPCIndices.Length - 1)];
        }

        public static bool IsBossNPCIndex(int index)
        {
            return Array.IndexOf(BossNPCIndices, index) >= 0;
        }

        public static int GetWormNPCIndex(int row)
        {
            return WormNPCIndices[Math.Clamp(row, 0, WormNPCIndices.Length - 1)];
        }

        public static bool IsWormNPCIndex(int index)
        {
            return Array.IndexOf(WormNPCIndices, index) >= 0;
        }

        public static int GetNPCIndex(string npcName)
        {
            int index = Array.IndexOf(NPCNames, npcName);
            return index >= 0 ? index : DefaultNPCIndex;
        }

        public static int GetZombieNPCIndex(int row) => ZombieNPCIndices[Math.Clamp(row, 0, ZombieNPCIndices.Length - 1)];
        public static bool IsZombieNPCIndex(int index) => Array.IndexOf(ZombieNPCIndices, index) >= 0;
        public static int GetCorruptionNPCIndex(int row) => CorruptionNPCIndices[Math.Clamp(row, 0, CorruptionNPCIndices.Length - 1)];
        public static bool IsCorruptionNPCIndex(int index) => Array.IndexOf(CorruptionNPCIndices, index) >= 0;
        public static int GetManEaterNPCIndex(int row) => ManEaterNPCIndices[Math.Clamp(row, 0, ManEaterNPCIndices.Length - 1)];
        public static bool IsManEaterNPCIndex(int index) => Array.IndexOf(ManEaterNPCIndices, index) >= 0;
        public static int GetGhostNPCIndex(int row) => GhostNPCIndices[Math.Clamp(row, 0, GhostNPCIndices.Length - 1)];
        public static bool IsGhostNPCIndex(int index) => Array.IndexOf(GhostNPCIndices, index) >= 0;

        public static string GetAIModeDescription(DerpyRodAIMode mode)
        {
            return mode switch
            {
                DerpyRodAIMode.Patrol => "Patrols around its spawn position.",
                DerpyRodAIMode.AttackAndDefend => "Attacks hostile NPCs and training dummies near its spawn position; ignores players.",
                DerpyRodAIMode.Follow => "Follows its owner and attacks hostile NPCs; ignores players.",
                DerpyRodAIMode.Aggressive => "Uses its normal behavior to attack players.",
                DerpyRodAIMode.Ignore => "Attacks friendly NPCs, including town NPCs and followers; ignores players.",
                DerpyRodAIMode.Feral => "Attacks other NPCs, including feral NPCs; ignores players.",
                DerpyRodAIMode.Sentry => "Stays in place while aiming and using its normal attacks against players. Contact still hurts.",
                _ => "Stays at its spawn position.",
            };
        }

        public static int GetNPCType(int index)
        {
            return WrapNPCIndex(index) switch
            {
                0 => NPCID.Derpling,
                1 => HopliteNPCType,
                2 => NPCID.Ghost,
                3 => NPCID.SkeletonArcher,
                4 => NPCID.SkeletonSniper,
                5 => NPCID.DemonEye,
                6 => NPCID.EaterofSouls,
                7 => NPCID.KingSlime,
                8 => NPCID.WyvernHead,
                9 => NPCID.GreenSlime,
                10 => NPCID.BlueSlime,
                11 => NPCID.RedSlime,
                12 => NPCID.PurpleSlime,
                13 => NPCID.YellowSlime,
                14 => NPCID.BlackSlime,
                15 => NPCID.Pinky,
                16 => NPCID.BabySlime,
                17 => NPCID.MotherSlime,
                18 => NPCID.JungleSlime,
                19 => NPCID.SpikedJungleSlime,
                20 => NPCID.IceSlime,
                21 => NPCID.SpikedIceSlime,
                22 => NPCID.SandSlime,
                23 => NPCID.LavaSlime,
                24 => NPCID.DungeonSlime,
                25 => NPCID.UmbrellaSlime,
                26 => NPCID.CorruptSlime,
                27 => NPCID.Slimeling,
                28 => NPCID.Slimer,
                29 => NPCID.Slimer2,
                30 => NPCID.Crimslime,
                31 => NPCID.LittleCrimslime,
                32 => NPCID.BigCrimslime,
                33 => NPCID.IlluminantSlime,
                34 => NPCID.RainbowSlime,
                35 => NPCID.GoldenSlime,
                36 => NPCID.SlimeSpiked,
                37 => NPCID.SlimeMasked,
                38 => NPCID.HoppinJack,
                39 => NPCID.SlimeRibbonWhite,
                40 => NPCID.SlimeRibbonYellow,
                41 => NPCID.SlimeRibbonGreen,
                42 => NPCID.SlimeRibbonRed,
                43 => NPCID.QueenSlimeMinionBlue,
                44 => NPCID.QueenSlimeMinionPink,
                45 => NPCID.QueenSlimeMinionPurple,
                46 => NPCID.QueenSlimeBoss,
                47 => NPCID.QueenBee,
                48 => NPCID.DukeFishron,
                49 => NPCID.TheDestroyer,
                50 => NPCID.EaterofWorldsHead,
                51 => NPCID.EyeofCthulhu,
                52 => NPCID.SkeletronHead,
                53 => NPCID.SkeletronPrime,
                54 => NPCID.Plantera,
                55 => NPCID.GiantWormHead,
                56 => NPCID.DevourerHead,
                57 => NPCID.BoneSerpentHead,
                58 => NPCID.DiggerHead,
                59 => NPCID.SeekerHead,
                60 => NPCID.LeechHead,
                61 => NPCID.TombCrawlerHead,
                62 => NPCID.DuneSplicerHead,
                63 => NPCID.SolarCrawltipedeHead,
                64 => NPCID.StardustWormHead,
                65 => NPCID.CultistDragonHead,
                66 => NPCID.BloodEelHead,
                67 => NPCID.Zombie,
                68 => NPCID.SmallZombie,
                69 => NPCID.BigZombie,
                70 => NPCID.BaldZombie,
                71 => NPCID.SmallBaldZombie,
                72 => NPCID.BigBaldZombie,
                73 => NPCID.PincushionZombie,
                74 => NPCID.SmallPincushionZombie,
                75 => NPCID.BigPincushionZombie,
                76 => NPCID.SlimedZombie,
                77 => NPCID.SmallSlimedZombie,
                78 => NPCID.BigSlimedZombie,
                79 => NPCID.SwampZombie,
                80 => NPCID.SmallSwampZombie,
                81 => NPCID.BigSwampZombie,
                82 => NPCID.TwiggyZombie,
                83 => NPCID.SmallTwiggyZombie,
                84 => NPCID.BigTwiggyZombie,
                85 => NPCID.FemaleZombie,
                86 => NPCID.SmallFemaleZombie,
                87 => NPCID.BigFemaleZombie,
                88 => NPCID.ZombieRaincoat,
                89 => NPCID.SmallRainZombie,
                90 => NPCID.BigRainZombie,
                91 => NPCID.ZombieEskimo,
                92 => NPCID.ZombieMushroom,
                93 => NPCID.ZombieMushroomHat,
                94 => NPCID.ZombieDoctor,
                95 => NPCID.ZombieSuperman,
                96 => NPCID.ZombiePixie,
                97 => NPCID.ZombieXmas,
                98 => NPCID.ZombieSweater,
                99 => NPCID.ZombieElf,
                100 => NPCID.ZombieElfBeard,
                101 => NPCID.ZombieElfGirl,
                102 => NPCID.ArmedZombie,
                103 => NPCID.ArmedZombieEskimo,
                104 => NPCID.ArmedZombiePincussion,
                105 => NPCID.ArmedZombieSlimed,
                106 => NPCID.ArmedZombieSwamp,
                107 => NPCID.ArmedZombieTwiggy,
                108 => NPCID.ArmedZombieCenx,
                109 => NPCID.BloodZombie,
                110 => NPCID.ZombieMerman,
                111 => NPCID.TorchZombie,
                112 => NPCID.ArmedTorchZombie,
                113 => NPCID.MaggotZombie,
                114 => NPCID.DoctorBones,
                115 => NPCID.TheGroom,
                116 => NPCID.TheBride,
                117 => NPCID.LittleEater,
                118 => NPCID.BigEater,
                119 => NPCID.CorruptBunny,
                120 => NPCID.CorruptGoldfish,
                121 => NPCID.CorruptPenguin,
                122 => NPCID.Corruptor,
                123 => NPCID.CursedHammer,
                124 => NPCID.DarkMummy,
                125 => NPCID.PigronCorruption,
                126 => NPCID.BigMimicCorruption,
                127 => NPCID.DesertGhoulCorruption,
                128 => NPCID.SandsharkCorrupt,
                129 => NPCID.Clinger,
                130 => NPCID.ManEater,
                131 => NPCID.Snatcher,
                132 => NPCID.AngryTrapper,
                133 => NPCID.Wraith,
                134 => NPCID.Reaper,
                135 => NPCID.DungeonSpirit,
                136 => NPCID.Poltergeist,
                137 => NPCID.PirateGhost,
                138 => NPCID.DesertDjinn,
                139 => NPCID.Harpy,
                _ => NPCID.Derpling,
            };
        }

        public static bool IsValidHealthPercent(int value)
        {
            return Array.IndexOf(HealthPercentOptions, value) >= 0;
        }

        public static string GetAIModeName(DerpyRodAIMode mode)
        {
            return mode switch
            {
                DerpyRodAIMode.Patrol => "Patrol",
                DerpyRodAIMode.AttackAndDefend => "Attack + Defend",
                DerpyRodAIMode.Follow => "Follow",
                DerpyRodAIMode.Aggressive => "Aggressive",
                DerpyRodAIMode.Ignore => "Ignore",
                DerpyRodAIMode.Feral => "Feral",
                DerpyRodAIMode.Sentry => "Sentry",
                _ => "Stand",
            };
        }

        public static string GetConditionName(DerpyRodCondition condition)
        {
            return condition switch
            {
                DerpyRodCondition.Chilled => "Chilled",
                DerpyRodCondition.Burned => "Burned",
                DerpyRodCondition.Frozen => "Frozen",
                _ => "No Buff",
            };
        }

        public static bool IsValidNPCIndex(int index)
        {
            return index >= 0 && index < NPCNames.Length;
        }

        private static int WrapNPCIndex(int index)
        {
            int wrapped = index % NPCNames.Length;
            if (wrapped < 0)
                wrapped += NPCNames.Length;
            return wrapped;
        }

        private static DerpyRodAIMode ClampAIMode(DerpyRodAIMode mode)
        {
            return Enum.IsDefined(typeof(DerpyRodAIMode), mode)
                ? mode
                : DefaultAIMode;
        }

        private static DerpyRodCondition ClampCondition(DerpyRodCondition condition)
        {
            return Enum.IsDefined(typeof(DerpyRodCondition), condition)
                ? condition
                : DefaultCondition;
        }

        private static int NormalizeHealthPercent(int value)
        {
            return IsValidHealthPercent(value) ? value : DefaultHealthPercent;
        }

        private static DerpyRod GetLocalDerpyRod()
        {
            if (Main.dedServ || Main.myPlayer < 0 || Main.myPlayer >= Main.maxPlayers)
                return null;

            Player player = Main.player[Main.myPlayer];
            if (player == null || !player.active)
                return null;

            return player.HeldItem?.ModItem as DerpyRod;
        }
    }
}
