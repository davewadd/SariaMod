using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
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
    }

    public enum DerpyRodCondition : byte
    {
        None = 0,
        Chilled = 1,
        Burned = 2,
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
        };

        private const int HopliteNPCType = 481;
        private const int DefaultNPCIndex = 0;
        private const DerpyRodAIMode DefaultAIMode = DerpyRodAIMode.Stand;
        private const DerpyRodCondition DefaultCondition = DerpyRodCondition.Chilled;
        private const int DefaultDurationSeconds = 10;
        private const int DefaultHealthPercent = 100;
        private static readonly int[] HealthPercentOptions = { 100, 75, 50, 25, 10 };

        public const int MinimumDurationSeconds = 1;
        public const int MaximumDurationSeconds = 300;

        private static DerpyRodUIPanel panel;
        private UserInterface derpyRodInterface;

        public static bool IsOpen { get; private set; }
        public static int NPCOptionCount => NPCNames.Length;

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
            int next = ((int)previous + Math.Sign(direction) + 6) % 6;
            SelectedAIMode = (DerpyRodAIMode)next;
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
            int next = ((int)previous + Math.Sign(direction) + 3) % 3;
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

        public static int GetNPCIndex(string npcName)
        {
            int index = Array.IndexOf(NPCNames, npcName);
            return index >= 0 ? index : DefaultNPCIndex;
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
                _ => "Stand",
            };
        }

        public static string GetConditionName(DerpyRodCondition condition)
        {
            return condition switch
            {
                DerpyRodCondition.Chilled => "Chilled",
                DerpyRodCondition.Burned => "Burned",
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
