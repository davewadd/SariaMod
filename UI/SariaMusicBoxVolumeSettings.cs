using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using SariaMod.Diagnostics;
using SariaMod.MusicChanges;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.Initializers;
using Terraria.ModLoader;
using Terraria.UI.Gamepad;

namespace SariaMod.UI
{
    public sealed class SariaMusicBoxVolumeSettings : ModSystem
    {
        private const int MusicBoxSliderFeature = 100;
        private const int MinimumSettingsSlots = 17;

        public override void Load()
        {
            if (Main.dedServ)
                return;

            SariaMusicBoxVolumeDiagnostics.Reset();
            EnsureSettingsCapacity();
            IL.Terraria.IngameOptions.Draw += AddIngameSlider;
            IL.Terraria.Main.DrawMenu += AddMenuSlider;
            On.Terraria.Initializers.UILinksInitializer.HandleOptionsSpecials += HandleGamepadSlider;
        }

        public override void Unload()
        {
            if (Main.dedServ)
                return;

            IL.Terraria.IngameOptions.Draw -= AddIngameSlider;
            IL.Terraria.Main.DrawMenu -= AddMenuSlider;
            On.Terraria.Initializers.UILinksInitializer.HandleOptionsSpecials -= HandleGamepadSlider;
            SariaMusicBoxVolumeDiagnostics.Reset();
        }

        internal static void EnsureSettingsCapacity()
        {
            int scalesBefore = IngameOptions.rightScale.Length;
            int slotsBefore = IngameOptions.skipRightSlot.Length;
            if (scalesBefore < MinimumSettingsSlots)
                Array.Resize(ref IngameOptions.rightScale, MinimumSettingsSlots);
            if (slotsBefore < MinimumSettingsSlots)
                Array.Resize(ref IngameOptions.skipRightSlot, MinimumSettingsSlots);
            if (scalesBefore != IngameOptions.rightScale.Length || slotsBefore != IngameOptions.skipRightSlot.Length)
                SariaMusicBoxVolumeDiagnostics.RecordCapacityChange(scalesBefore, slotsBefore);
        }

        private static void HandleGamepadSlider(On.Terraria.Initializers.UILinksInitializer.orig_HandleOptionsSpecials orig)
        {
            if (UILinkPointNavigator.Shortcuts.OPTIONS_BUTTON_SPECIALFEATURE == MusicBoxSliderFeature)
                SariaMusicBoxVolumeSystem.Volume = UILinksInitializer.HandleSliderHorizontalInput(
                    SariaMusicBoxVolumeSystem.Volume, 0f, 1f, PlayerInput.CurrentProfile.InterfaceDeadzoneX, 0.35f);
            else
                orig();
        }

        private static int DrawIngameSlider(SpriteBatch spriteBatch, int row, Vector2 anchor,
            Vector2 offset, float scale, float minScale, float maxScale)
        {
            float barX = IngameOptions.valuePosition.X + (int)(TextureAssets.ColorBar.Value.Width * scale);
            float rowScale = IngameOptions.rightScale[row];
            if (IngameOptions.DrawRightSide(spriteBatch, $"Music Boxes {Math.Round(SariaMusicBoxVolumeSystem.Volume * 100f)}%",
                row, anchor, offset, rowScale, (rowScale - minScale) / (maxScale - minScale)))
            {
                if (IngameOptions.rightLock == -1)
                    IngameOptions.notBar = true;
                IngameOptions.rightHover = row;
            }

            IngameOptions.valuePosition.X = barX;
            IngameOptions.valuePosition.Y -= 3f;
            DrawSlider(spriteBatch, scale, row, respectLabelHover: true);
            return row + 1;
        }

        private static void DrawMenuSlider()
        {
            if (Main.menuMode != 26)
                return;

            const int row = 5;
            IngameOptions.valuePosition.X += TextureAssets.ColorBar.Value.Width;
            IngameOptions.valuePosition.Y += 30f;
            float labelX = Main.screenWidth / 2f + 7f;
            float labelY = IngameOptions.valuePosition.Y - 12f;
            float labelScale = Math.Min(0.5f, 80f / FontAssets.DeathText.Value.MeasureString("Music Boxes").X);
            Utils.DrawBorderStringFourWay(Main.spriteBatch, FontAssets.DeathText.Value,
                "Music Boxes", labelX, labelY,
                Color.White, Color.Black, Vector2.Zero, labelScale);
            Utils.DrawBorderStringFourWay(Main.spriteBatch, FontAssets.DeathText.Value,
                $"{Math.Round(SariaMusicBoxVolumeSystem.Volume * 100f)}%", labelX + 90f, labelY,
                Color.White, Color.Black, Vector2.Zero, 0.5f);
            GamepadMainMenuHandler.MenuItemPositions.Add(IngameOptions.valuePosition
                - TextureAssets.ColorBar.Value.Size() * new Vector2(0.5f, 0f));
            DrawSlider(Main.spriteBatch, 1f, row, respectLabelHover: false);
        }

        private static void DrawSlider(SpriteBatch spriteBatch, float scale, int row, bool respectLabelHover)
        {
            float value = IngameOptions.DrawValueBar(spriteBatch, scale, SariaMusicBoxVolumeSystem.Volume);
            if ((IngameOptions.inBar || IngameOptions.rightLock == row)
                && (!respectLabelHover || !IngameOptions.notBar))
            {
                IngameOptions.rightHover = row;
                if (Main.mouseLeft && IngameOptions.rightLock == row)
                {
                    SariaMusicBoxVolumeSystem.Volume = value;
                    IngameOptions.noSound = true;
                }
            }

            if (IngameOptions.rightHover == row)
                UILinkPointNavigator.Shortcuts.OPTIONS_BUTTON_SPECIALFEATURE = MusicBoxSliderFeature;
        }

        private static void AddIngameSlider(ILContext il)
        {
            var cursor = new ILCursor(il);
            if (!cursor.TryGotoNext(instruction => instruction.OpCode == OpCodes.Switch))
                throw new InvalidOperationException("Music box settings could not locate the settings categories.");
            Instruction generalCount = ((ILLabel[])cursor.Next.Operand)[0].Target;
            if (!generalCount.MatchLdcI4(15))
                throw new InvalidOperationException("Music box settings found an unsupported General settings layout.");

            cursor.Index = 0;
            cursor.GotoNext(instruction => instruction.MatchLdsfld<Main>("musicVolume"));
            cursor.GotoNext(MoveType.After, instruction => instruction.MatchCall(typeof(string), "Concat"));
            int row = ReadLocal(cursor.Next);
            int anchor = ReadLocal(cursor.Next.Next);
            int offset = ReadLocal(cursor.Next.Next.Next);
            cursor.GotoNext(MoveType.After, instruction => instruction.MatchLdsfld<Main>("musicVolume"));
            int scale = ReadLocal(cursor.Prev.Previous);
            cursor.Index = 0;
            cursor.GotoNext(instruction => instruction.MatchLdcR4(1.001f));
            int maxScale = ReadStoredLocal(cursor.Next.Next);
            int minScale = ReadStoredLocal(cursor.Next.Previous);

            cursor.GotoNext(MoveType.After, instruction => instruction.MatchStsfld<Main>("ambientVolume"));
            cursor.GotoNext(MoveType.After, instruction => instruction.MatchStloc(row));
            cursor.MoveAfterLabels();
            cursor.Emit(OpCodes.Ldarg_1);
            cursor.Emit(OpCodes.Ldloc, il.Body.Variables[row]);
            cursor.Emit(OpCodes.Ldloc, il.Body.Variables[anchor]);
            cursor.Emit(OpCodes.Ldloc, il.Body.Variables[offset]);
            cursor.Emit(OpCodes.Ldloc, il.Body.Variables[scale]);
            cursor.Emit(OpCodes.Ldloc, il.Body.Variables[minScale]);
            cursor.Emit(OpCodes.Ldloc, il.Body.Variables[maxScale]);
            cursor.EmitDelegate<Func<SpriteBatch, int, Vector2, Vector2, float, float, float, int>>(DrawIngameSlider);
            cursor.Emit(OpCodes.Stloc, il.Body.Variables[row]);
            generalCount.OpCode = OpCodes.Ldc_I4;
            generalCount.Operand = 16;

            cursor.Index = 0;
            cursor.EmitDelegate<Action>(EnsureSettingsCapacity);
            cursor.GotoNext(MoveType.After, instruction => instruction.MatchCall<Main>("DrawCursor"));
            cursor.EmitDelegate<Action>(SariaMusicBoxVolumeDiagnostics.RecordIngameDrawCompleted);
        }

        private static void AddMenuSlider(ILContext il)
        {
            var cursor = new ILCursor(il);
            cursor.GotoNext(MoveType.After, instruction => instruction.MatchStsfld<Main>("ambientVolume"));
            cursor.GotoNext(instruction => instruction.MatchLdsfld(typeof(IngameOptions), "rightHover"));
            cursor.MoveAfterLabels();
            cursor.EmitDelegate<Action>(DrawMenuSlider);
            cursor.GotoNext(MoveType.After, instruction => instruction.MatchCall<Main>("DrawCursor"));
            cursor.EmitDelegate<Action>(SariaMusicBoxVolumeDiagnostics.RecordMainMenuDrawCompleted);
        }

        private static int ReadLocal(Instruction instruction)
        {
            if (!instruction.MatchLdloc(out int index))
                throw new InvalidOperationException("Music box settings could not locate a slider layout value.");
            return index;
        }

        private static int ReadStoredLocal(Instruction instruction)
        {
            if (!instruction.MatchStloc(out int index))
                throw new InvalidOperationException("Music box settings could not locate a slider scale value.");
            return index;
        }
    }
}
