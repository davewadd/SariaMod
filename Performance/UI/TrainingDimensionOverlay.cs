using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using SariaMod.Items.Bands;
using SariaMod.Items.Strange;
using SariaMod.Items.zTalking;
using SariaMod.SubWorlds;
using SariaMod.UI;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod.Performance
{
    public sealed partial class TrainingDimensionOverlay : ModSystem
    {
        internal const string LayerName = "SariaMod: Training menu";
        internal static readonly Rectangle PixelSource = new Rectangle(0, 0, 1, 1);
        private static readonly Color TextColor = new(239, 230, 216);
        private static readonly Color MutedColor = new(195, 178, 167);
        private static bool open = true, hidden, selectingSection, leftWasDown, pressLatched, capturedThisUpdate;
        private static int sectionPage, hoveredControl = -1;
        private static KeyboardState previousKeyboard;
        internal static ModKeybind ToggleMenu { get; private set; }
        private static bool IsVisible => !hidden && TrainingDimensionTravel.InTraining && !Main.gameMenu;
        internal static bool IsOpen => IsVisible && open;
        internal static bool BlocksKeyboard => IsVisible && Main.hasFocus && !Main.hideUI && selectingSection;
        internal static bool BlocksMouse => TrainingDimensionTravel.InTraining && !Main.gameMenu && Main.hasFocus && !Main.hideUI
            && (pressLatched || capturedThisUpdate || IsVisible && (position.Dragging || selectingSection || Panel.Contains(Mouse)));
        private static Point Mouse => new(PlayerInput.MouseX, PlayerInput.MouseY);
        private static Rectangle Header => new(Panel.X, Panel.Y, Panel.Width - 80, 36);
        private static Rectangle CollapseButton => new(Header.Right + 4, Header.Y, 36, 36);
        private static Rectangle CloseButton => new(CollapseButton.Right + 4, Header.Y, 36, 36);
        private static Rectangle Button(int index) => new(Panel.X + index % 3 * Panel.Width / 3,
            Header.Bottom + 4 + index / 3 * 40, Panel.Width / 3 - 4, 36);
        private static Rectangle ObjectivePanel => new(Panel.X, Header.Bottom + 124, Panel.Width, 120);
        private static Rectangle StatusPanel => new(Panel.X, ObjectivePanel.Bottom + 4, Panel.Width, 100);
        private static Rectangle SectionRow(int row) => new(Panel.X + 8, Header.Bottom + 4 + row * 44, Panel.Width - 16, 40);
        private static Rectangle SectionNavigation(int col) => new(Panel.X + col * Panel.Width / 3,
            Header.Bottom + 360, Panel.Width / 3 - 4, 36);

        internal static void Compact() { FinishDrag(); open = selectingSection = false; }
        internal static void Open()
        {
            FinishDrag(); hidden = false; open = true; selectingSection = false;
            leftWasDown = Main.mouseLeft; previousKeyboard = Main.keyState;
            CloseConflictingInterfaces(); MenuSound(1);
        }
        internal static void Close()
        {
            FinishDrag(); TrainingDimensionSession.End("menu-closed"); hidden = true; selectingSection = false;
            ConsumeClick(); hoveredControl = -1; MenuSound(2);
        }
        public override void Load()
        {
            if (!Main.dedServ) ToggleMenu = KeybindLoader.RegisterKeybind(Mod, "Toggle Saria Training Menu", Keys.None);
        }
        public override void Unload() => ToggleMenu = null;
        public override void OnWorldUnload()
        {
            FinishDrag(); layoutOwner = Guid.Empty; position.Reset(); hoveredControl = -1;
            hidden = selectingSection = pressLatched = capturedThisUpdate = leftWasDown = false; open = true;
        }
        public override void PostUpdateInput()
        {
            if (!TrainingDimensionTravel.InTraining || Main.gameMenu || !Main.hasFocus || Main.hideUI)
            {
                FinishDrag(); hoveredControl = -1; pressLatched = capturedThisUpdate = false;
                leftWasDown = Main.mouseLeft; previousKeyboard = Main.keyState; return;
            }
            capturedThisUpdate = pressLatched;
            if (!Main.mouseLeft && !Main.mouseRight && !Main.mouseMiddle) pressLatched = false;
            bool pressed = Main.mouseLeft && !leftWasDown; leftWasDown = Main.mouseLeft;
            KeyboardState keyboard = Main.keyState;
            if (!Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !Main.ingameOptionsWindow
                && !Main.inFancyUI && ToggleMenu?.JustPressed == true)
            {
                FinishDrag(); hidden = !hidden; selectingSection = false;
                if (!hidden) CloseConflictingInterfaces();
                ConsumeClick(); ConsumeInventoryTrigger(); MenuSound(hidden ? 2 : 1);
                previousKeyboard = keyboard; return;
            }
            if (!IsVisible) { previousKeyboard = keyboard; return; }
            if (keyboard.IsKeyDown(Keys.Escape) && previousKeyboard.IsKeyUp(Keys.Escape))
            {
                if (selectingSection) { selectingSection = false; MenuSound(2); }
                else Close();
                ConsumeInventoryTrigger(); previousKeyboard = keyboard; return;
            }
            previousKeyboard = keyboard;
            if (BlocksMouse || selectingSection) { CloseConflictingInterfaces(); ConsumeInventoryTrigger(); }
            if (position.Dragging)
            {
                if (Main.mouseLeft) position.Move(Mouse, ScreenSize, PanelSize); else FinishDrag();
                ConsumeClick(); return;
            }
            int control = HoveredControl(Mouse);
            if (control != hoveredControl && control >= 0 && !Main.mouseLeft) MenuSound(0);
            hoveredControl = control;
            if (pressed && Header.Contains(Mouse)) { position.BeginDrag(Mouse, Header.Location); ConsumeClick(); return; }
            if (pressed && CloseButton.Contains(Mouse)) { Close(); return; }
            if (pressed && CollapseButton.Contains(Mouse))
            { open = !open; selectingSection = false; ConsumeClick(); MenuSound(open ? 1 : 2); return; }
            if (!Panel.Contains(Mouse)) return;
            Main.LocalPlayer.mouseInterface = true;
            if (pressed && control >= 0) { Activate(control); MenuSound(1); }
            if (Main.mouseLeft || Main.mouseRight || Main.mouseMiddle) ConsumeClick();
        }

        private static bool Enabled(int id) => id switch
        {
            0 => !TrainingDimensionSession.Busy && TrainingDimensionSession.SectionIndex > 0,
            1 => !TrainingDimensionSession.Busy && TrainingDimensionSession.SectionIndex + 1 < TrainingDimensionSession.Sections.Length,
            2 => TrainingDimensionSession.Started && !TrainingDimensionSession.Busy && !TrainingDimensionSession.SectionComplete,
            3 or 4 or 7 => !TrainingDimensionSession.Busy,
            5 or 6 => true,
            8 => TrainingDimensionSession.CanFlagIssue,
            _ => !TrainingDimensionSession.Busy
        };
        private static string Label(int id) => id switch
        {
            0 => "Previous", 1 => "Next", 2 => TrainingDimensionSession.Paused ? "Resume" : "Pause",
            3 => TrainingDimensionSession.Started ? "Retry" : "Start", 4 => "Full run", 5 => "Stop", 6 => "Sections",
            7 => TrainingDimensionSession.FullRun ? "Full: on" : "Continue all", 8 => TrainingDimensionSession.IssueFlagLabel,
            _ => ""
        };
        private static int HoveredControl(Point point)
        {
            if (Header.Contains(point)) return 300;
            if (CollapseButton.Contains(point)) return 301;
            if (CloseButton.Contains(point)) return 302;
            if (selectingSection)
            {
                for (int i = 0; i < 8; i++)
                    if (sectionPage * 8 + i < TrainingDimensionSession.Sections.Length && SectionRow(i).Contains(point)) return 100 + i;
                for (int i = 0; i < 3; i++) if (SectionNavigation(i).Contains(point)) return 200 + i;
            }
            else for (int i = 0; i < 9; i++) if (Enabled(i) && Button(i).Contains(point)) return i;
            return -1;
        }
        private static void Activate(int id)
        {
            if (id >= 200)
            {
                if (id == 200) sectionPage = Math.Max(0, sectionPage - 1);
                else if (id == 201) selectingSection = false;
                else sectionPage = Math.Min((TrainingDimensionSession.Sections.Length - 1) / 8, sectionPage + 1);
                return;
            }
            if (id >= 100)
            { TrainingDimensionSession.SelectSection(sectionPage * 8 + id - 100); selectingSection = false; return; }
            switch (id)
            {
                case 0: TrainingDimensionSession.MoveExercise(-1); break;
                case 1: TrainingDimensionSession.MoveExercise(1); break;
                case 2: TrainingDimensionSession.TogglePause(); break;
                case 3: TrainingDimensionSession.RetrySection(); break;
                case 4: TrainingDimensionSession.ObserveFullRun(); break;
                case 5: TrainingDimensionSession.End("stopped"); break;
                case 6: selectingSection = open = true; sectionPage = TrainingDimensionSession.SectionIndex / 8; break;
                case 7: TrainingDimensionSession.ContinueFullRun(); break;
                case 8: TrainingDimensionSession.FlagIssue(); break;
            }
        }

        private static bool DrawPanel()
        {
            if (Main.hideUI || !IsVisible) return true;
            SariaPanelSkin.Draw(Main.spriteBatch, Header, position.Dragging ? Color.LightPink : Color.White);
            DrawSingleLineText($"Training {TrainingDimensionSession.SectionIndex + 1}/{TrainingDimensionSession.Sections.Length}   Part {TrainingDimensionSession.CheckpointNumber}/{TrainingDimensionSession.CheckpointCount}",
                SariaSentryTitleLayout.ContentBounds(Header), new Color(164, 20, 38), 0.95f);
            DrawButton(CollapseButton, open ? "-" : "+", true); DrawButton(CloseButton, "X", true);
            if (selectingSection)
            {
                for (int i = 0; i < 8; i++)
                {
                    int index = sectionPage * 8 + i;
                    if (index < TrainingDimensionSession.Sections.Length)
                        DrawButton(SectionRow(i), $"{index + 1}. {TrainingDimensionSession.Sections[index].Objective}", !TrainingDimensionSession.Busy);
                }
                DrawButton(SectionNavigation(0), "Prev page", sectionPage > 0);
                DrawButton(SectionNavigation(1), "Back", true);
                DrawButton(SectionNavigation(2), "Next page", (sectionPage + 1) * 8 < TrainingDimensionSession.Sections.Length);
                return true;
            }
            for (int i = 0; i < 9; i++) DrawButton(Button(i), Label(i), Enabled(i));
            SariaPanelSkin.Draw(Main.spriteBatch, ObjectivePanel, Color.White);
            DrawText(TrainingDimensionSession.Objective, Inner(ObjectivePanel), TextColor, 0.85f, true);
            if (open)
            {
                SariaPanelSkin.Draw(Main.spriteBatch, StatusPanel, Color.White);
                DrawText(TrainingDimensionRecorder.Error ?? TrainingDimensionSession.Status, Inner(StatusPanel), Color.LightCyan, 0.85f, true);
            }
            return true;
        }
        private static Rectangle Inner(Rectangle rectangle) => new(rectangle.X + 12, rectangle.Y + 10, rectangle.Width - 24, rectangle.Height - 20);
        private static void DrawButton(Rectangle bounds, string text, bool enabled)
        {
            bool hover = enabled && bounds.Contains(Mouse) && !position.Dragging;
            SariaPanelSkin.Draw(Main.spriteBatch, bounds, hover && Main.mouseLeft ? new Color(236, 193, 207)
                : hover ? new Color(255, 238, 208) : Color.White);
            DrawSingleLineText(text, SariaSentryTitleLayout.ContentBounds(bounds), enabled ? TextColor : MutedColor * 0.6f, 0.85f);
        }

        private static void CloseConflictingInterfaces()
        {
            Main.playerInventory = false;
            Main.mapFullscreen = false;
            if (Main.npcShop > 0 || Main.LocalPlayer.talkNPC >= 0 || Main.LocalPlayer.sign >= 0)
                Main.CloseNPCChatOrSign();
            Main.editSign = Main.editChest = Main.drawingPlayerChat = false;
            Main.LocalPlayer.chest = Main.LocalPlayer.sign = -1;
            Main.hairWindow = Main.clothesWindow = Main.InGuideCraftMenu = Main.InReforgeMenu = false;
            SariaUISystem.CloseDialogue();
            DialogueEditorUISystem.CloseEditor();
            DerpyRodUISystem.CloseUI();
            TestingStaffUISystem.CloseUI();
            FeelingRodUISystem.IsOpen = false;
            PotionAccessoryUISystem.CloseUI();
            UI.PerformanceProfilerUIPanel.SetPanelOpen(false);
            Main.LocalPlayer.Fairy().DebugPanelOpen = false;
            Main.LocalPlayer.Fairy().NetworkProfilerOpen = false;
        }

        private static void ConsumeInventoryTrigger()
        {
            PlayerInput.Triggers.Current.Inventory = false;
            PlayerInput.Triggers.JustPressed.Inventory = false;
            PlayerInput.Triggers.Current.MapFull = false;
            PlayerInput.Triggers.JustPressed.MapFull = false;
            Main.LocalPlayer.controlInv = false;
        }

        private static void ConsumeClick()
        {
            pressLatched = capturedThisUpdate = true;
            Main.LocalPlayer.mouseInterface = true;
            Main.LocalPlayer.controlUseItem = Main.LocalPlayer.controlUseTile = Main.LocalPlayer.channel = false;
            Main.mouseLeftRelease = false;
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (!TrainingDimensionTravel.InTraining) return;
            int index = layers.FindIndex(layer => layer.Name == "Vanilla: Mouse Text");
            if (index < 0) index = layers.Count;
            layers.Insert(index, new LegacyGameInterfaceLayer("SariaMod: Training course route", DrawRoute, InterfaceScaleType.Game));
            layers.Insert(index + 1, new LegacyGameInterfaceLayer(LayerName, DrawPanel, InterfaceScaleType.None));
            SariaSentryInputCapture.RegisterLayers(layers);
        }

        private static bool DrawRoute()
        {
            if (!TrainingDimensionSession.Started) return true;
            DrawLine(TrainingDimensionSession.DotRoute, Color.Gold * 0.45f, 2f);
            DrawLine(TrainingDimensionSession.FollowRoute, Color.Cyan * 0.6f, 2f);
            DrawLine(TrainingDimensionSession.Trail, Color.HotPink * 0.3f, 1f);
            Vector2 center = TrainingDimensionSession.Dot - Main.screenPosition;
            Main.spriteBatch.Draw(TextureAssets.MagicPixel.Value, center, PixelSource, Color.Gold,
                MathHelper.PiOver4, new Vector2(0.5f), new Vector2(9f), SpriteEffects.None, 0);
            string label = "Simulated player";
            Vector2 labelSize = FontAssets.MouseText.Value.MeasureString(label) * 0.65f;
            Rectangle? sariaBounds = null;
            Projectile saria = TrainingDimensionSession.Companion;
            if (saria?.active == true)
            {
                Rectangle bounds = saria.Hitbox;
                bounds.Offset(-(int)Main.screenPosition.X, -(int)Main.screenPosition.Y);
                bounds.Inflate(12, 12);
                sariaBounds = bounds;
            }
            Utils.DrawBorderString(Main.spriteBatch, label, PlaceDotLabel(center, labelSize, sariaBounds), Color.Gold, 0.65f);
            return true;
        }

        private static void DrawLine(IEnumerable<Vector2> points, Color color, float thickness)
        {
            Vector2? previous = null;
            foreach (Vector2 point in points)
            {
                if (previous.HasValue)
                {
                    Vector2 difference = point - previous.Value;
                    if (difference.LengthSquared() > 0.01f && difference.LengthSquared() < 640f * 640f)
                        Main.spriteBatch.Draw(TextureAssets.MagicPixel.Value, previous.Value - Main.screenPosition,
                            PixelSource, color, difference.ToRotation(), Vector2.Zero,
                            new Vector2(difference.Length(), thickness), SpriteEffects.None, 0);
                }
                previous = point;
            }
        }

        private static void DrawText(string text, Rectangle bounds, Color color, float scale, bool wrap = false)
        {
            if (wrap)
            {
                var lines = new System.Text.StringBuilder();
                foreach (string paragraph in (text ?? string.Empty).Split('\n'))
                {
                    if (lines.Length > 0) lines.Append('\n');
                    string line = string.Empty;
                    foreach (string word in paragraph.Split(' '))
                    {
                        string next = line.Length == 0 ? word : line + " " + word;
                        if (line.Length > 0 && FontAssets.MouseText.Value.MeasureString(next).X * scale > bounds.Width)
                        { lines.Append(line).Append('\n'); line = word; }
                        else line = next;
                    }
                    lines.Append(line);
                }
                text = lines.ToString();
            }
            Vector2 size = FontAssets.MouseText.Value.MeasureString(text ?? string.Empty);
            float fit = Math.Min(scale, Math.Min(bounds.Width / Math.Max(1f, size.X), bounds.Height / Math.Max(1f, size.Y)));
            Utils.DrawBorderString(Main.spriteBatch, text ?? string.Empty, bounds.Center.ToVector2(), color, fit, 0.5f, 0.5f);
        }
    }
}
