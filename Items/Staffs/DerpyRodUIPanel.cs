using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System;
using SariaMod.UI;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.UI;

namespace SariaMod.Items.Strange
{
    public class DerpyRodUIPanel : UIState
    {
        private enum VariantCategory
        {
            None,
            Slimes,
            Bosses,
            Worms,
            Zombies,
            Corruption,
            ManEaters,
            Ghosts,
        }

        private const int PanelWidth = 320;
        private const int PanelHeight = 344;
        private const int PanelGapFromPlayer = 42;
        private const int ScreenMargin = 8;
        private const int HeaderHeight = 26;
        private const int OptionSectionY = 30;
        private const int OptionSectionHeight = 40;
        private const int DurationSectionY = 76;
        private const int DurationSectionHeight = 40;
        private const int HealthSectionY = 122;
        private const int HealthSectionHeight = 40;
        private const int CountSectionY = 168;
        private const int CountSectionHeight = 40;
        private const int NPCHeadingY = 214;
        private const int NPCListY = 233;
        private const int NPCListHeight = 103;
        private const int NPCRowHeight = 25;
        private const int VariantPanelWidth = 210;
        private const int VariantPanelHeight = 162;
        private const int VariantPanelGap = 6;
        private const int VariantListY = 26;
        private const int VariantListHeight = VariantPanelHeight - VariantListY - 8;
        private const int ScrollBarWidth = 7;
        private const int ScrollBarPadding = 2;

        private static readonly Color PanelBackground = new Color(27, 29, 36, 232);
        private static readonly Color PanelBorder = new Color(83, 88, 105, 255);
        private static readonly Color SectionBackground = new Color(38, 41, 50, 235);
        private static readonly Color ButtonBackground = new Color(55, 59, 70, 240);
        private static readonly Color ButtonHover = new Color(78, 84, 101, 245);
        private static readonly Color SelectedBackground = new Color(90, 64, 31, 245);
        private static readonly Color SelectedBorder = new Color(255, 190, 72, 255);
        private static readonly Color TitleColor = new Color(255, 209, 116);
        private static readonly Color LabelColor = new Color(205, 210, 222);
        private static readonly Color MutedColor = new Color(139, 145, 160);
        private static readonly Color ValueColor = new Color(247, 247, 247);
        private static readonly Color ScrollTrackColor = new Color(20, 22, 28, 220);
        private static readonly Color ScrollThumbColor = new Color(105, 113, 135, 235);
        private static readonly Color ScrollThumbHover = new Color(151, 166, 204, 245);
        private static readonly RasterizerState ScissorRasterizerState = new RasterizerState
        {
            ScissorTestEnable = true,
        };

        private float scrollY;
        private SariaScrollMotion scrollMotion;
        private SariaScrollMotion variantScrollMotion;
        private bool scrollDragging;
        private float scrollDragStartY;
        private float scrollDragStartValue;
        private float slimeScrollY;
        private float bossScrollY;
        private float wormScrollY;
        private float zombieScrollY;
        private float corruptionScrollY;
        private float manEaterScrollY;
        private float ghostScrollY;
        private bool variantScrollDragging;
        private float variantScrollDragStartY;
        private float variantScrollDragStartValue;
        private VariantCategory variantCategory;
        private ulong lastScrollFrame = ulong.MaxValue;
        private Point anchoredPanelPosition;
        private bool hasAnchoredPanelPosition;
        private bool leftMouseWasDown;

        private float ContentHeight => DerpyRodUISystem.NPCMainOptionCount * NPCRowHeight;
        private float MaxScroll => Math.Max(0f, ContentHeight - NPCListHeight);
        private bool VariantsOpen => variantCategory != VariantCategory.None;
        private int VariantOptionCount => variantCategory switch
        {
            VariantCategory.Bosses => DerpyRodUISystem.BossOptionCount,
            VariantCategory.Worms => DerpyRodUISystem.WormOptionCount,
            VariantCategory.Zombies => DerpyRodUISystem.ZombieOptionCount,
            VariantCategory.Corruption => DerpyRodUISystem.CorruptionOptionCount,
            VariantCategory.ManEaters => DerpyRodUISystem.ManEaterOptionCount,
            VariantCategory.Ghosts => DerpyRodUISystem.GhostOptionCount,
            _ => DerpyRodUISystem.SlimeOptionCount,
        };
        private ref float variantScrollY
        {
            get
            {
                if (variantCategory == VariantCategory.Bosses)
                    return ref bossScrollY;
                if (variantCategory == VariantCategory.Worms)
                    return ref wormScrollY;
                if (variantCategory == VariantCategory.Zombies)
                    return ref zombieScrollY;
                if (variantCategory == VariantCategory.Corruption)
                    return ref corruptionScrollY;
                if (variantCategory == VariantCategory.ManEaters)
                    return ref manEaterScrollY;
                if (variantCategory == VariantCategory.Ghosts)
                    return ref ghostScrollY;
                return ref slimeScrollY;
            }
        }
        private float VariantContentHeight => VariantOptionCount * NPCRowHeight;
        private float VariantMaxScroll => Math.Max(0f, VariantContentHeight - VariantListHeight);

        public override void Update(GameTime gameTime)
        {
            base.Update(gameTime);

            if (!DerpyRodUISystem.IsOpen)
                return;

            if (scrollDragging || SariaSentryInputCapture.IsMaskingMouse)
                scrollMotion.Reset();
            if (variantScrollDragging || SariaSentryInputCapture.IsMaskingMouse)
                variantScrollMotion.Reset();
            scrollY = scrollMotion.Advance(scrollY, MaxScroll, gameTime);
            if (VariantsOpen)
                variantScrollY = variantScrollMotion.Advance(variantScrollY, VariantMaxScroll, gameTime);

            bool leftMousePressed = Main.mouseLeft && !leftMouseWasDown;
            leftMouseWasDown = Main.mouseLeft;

            Rectangle panelBounds = GetPanelBounds();
            Point mouse = GetMouseUiPosition().ToPoint();
            bool variantPanelHovered = VariantsOpen && GetVariantPanelBounds(panelBounds).Contains(mouse);
            if (!panelBounds.Contains(mouse) && !variantPanelHovered)
                return;

            Main.LocalPlayer.mouseInterface = true;
            if (!leftMousePressed)
                return;
            scrollMotion.Reset();
            variantScrollMotion.Reset();

            if (variantPanelHovered)
            {
                int variant = GetHoveredOption(GetVariantListViewport(GetVariantPanelBounds(panelBounds)), mouse, true);
                if (variant >= 0)
                    DerpyRodUISystem.SelectNPC(GetVariantNPCIndex(variant));
                Main.mouseLeftRelease = false;
                return;
            }

            Rectangle closeButton = GetCloseButton(panelBounds);
            if (closeButton.Contains(mouse))
            {
                DerpyRodUISystem.CloseUI();
                Main.mouseLeftRelease = false;
                return;
            }

            Rectangle aiSection = GetAISection(panelBounds);
            Rectangle conditionSection = GetConditionSection(panelBounds);
            Rectangle durationSection = GetDurationSection(panelBounds);
            Rectangle healthSection = GetHealthSection(panelBounds);

            if (GetMinusButton(aiSection).Contains(mouse))
            {
                DerpyRodUISystem.CycleAIMode(-1);
                Main.mouseLeftRelease = false;
                return;
            }

            if (GetPlusButton(aiSection).Contains(mouse))
            {
                DerpyRodUISystem.CycleAIMode(1);
                Main.mouseLeftRelease = false;
                return;
            }

            if (GetMinusButton(conditionSection).Contains(mouse))
            {
                DerpyRodUISystem.CycleCondition(-1);
                Main.mouseLeftRelease = false;
                return;
            }

            if (GetPlusButton(conditionSection).Contains(mouse))
            {
                DerpyRodUISystem.CycleCondition(1);
                Main.mouseLeftRelease = false;
                return;
            }

            bool shift = Main.keyState.IsKeyDown(Keys.LeftShift) || Main.keyState.IsKeyDown(Keys.RightShift);
            int durationStep = shift ? 5 : 1;
            if (GetMinusButton(durationSection).Contains(mouse))
            {
                DerpyRodUISystem.AdjustDuration(-durationStep);
                Main.mouseLeftRelease = false;
                return;
            }

            if (GetPlusButton(durationSection).Contains(mouse))
            {
                DerpyRodUISystem.AdjustDuration(durationStep);
                Main.mouseLeftRelease = false;
                return;
            }

            if (GetMinusButton(healthSection).Contains(mouse))
            {
                DerpyRodUISystem.AdjustHealthPercent(-1);
                Main.mouseLeftRelease = false;
                return;
            }

            if (GetPlusButton(healthSection).Contains(mouse))
            {
                DerpyRodUISystem.AdjustHealthPercent(1);
                Main.mouseLeftRelease = false;
                return;
            }

            Rectangle countSection = GetCountSection(panelBounds);
            if (GetLootButton(countSection).Contains(mouse))
            {
                DerpyRodUISystem.ToggleDropLoot();
                Main.mouseLeftRelease = false;
                return;
            }
            if (GetMinusButton(countSection).Contains(mouse) || GetPlusButton(countSection).Contains(mouse))
            {
                bool control = Main.keyState.IsKeyDown(Keys.LeftControl) || Main.keyState.IsKeyDown(Keys.RightControl);
                int countStep = control ? 100 : shift ? 10 : 1;
                DerpyRodUISystem.AdjustSpawnCount(GetMinusButton(countSection).Contains(mouse) ? -countStep : countStep);
                Main.mouseLeftRelease = false;
                return;
            }

            Rectangle listViewport = GetNPCListViewport(panelBounds);
            int hoveredOption = GetHoveredOption(listViewport, mouse);
            if (hoveredOption >= 0)
            {
                int npcIndex = DerpyRodUISystem.GetNPCMainOptionIndex(hoveredOption);
                variantCategory = GetVariantCategory(npcIndex);
                variantScrollDragging = false;
                if (VariantsOpen)
                {
                    if (!IsActiveVariantNPCIndex(DerpyRodUISystem.SelectedNPCIndex))
                        DerpyRodUISystem.SelectNPC(GetVariantNPCIndex(0));
                    EnsureSelectedVariantVisible();
                }
                else
                {
                    DerpyRodUISystem.SelectNPC(npcIndex);
                }
            }

            Main.mouseLeftRelease = false;
        }

        public override void Draw(SpriteBatch spriteBatch)
        {
            if (!DerpyRodUISystem.IsOpen)
                return;

            Rectangle panelBounds = GetPanelBounds();
            Rectangle listViewport = GetNPCListViewport(panelBounds);
            Point mouse = GetMouseUiPosition().ToPoint();
            bool panelHovered = panelBounds.Contains(mouse);
            HandleScrollbarDrag(listViewport, mouse);
            Rectangle variantPanelBounds = GetVariantPanelBounds(panelBounds);
            Rectangle variantViewport = GetVariantListViewport(variantPanelBounds);
            if (VariantsOpen)
            {
                HandleScrollbarDrag(variantViewport, mouse, true);
                panelHovered |= variantPanelBounds.Contains(mouse);
            }

            if (panelHovered || scrollDragging || variantScrollDragging)
            {
                PlayerInput.LockVanillaMouseScroll("SariaMod/DerpyRodNPCList");
                Main.LocalPlayer.mouseInterface = true;
            }

            DrawRectangle(spriteBatch, panelBounds, PanelBackground, PanelBorder);
            DrawCenteredText(
                spriteBatch,
                "Derpy Rod",
                new Rectangle(panelBounds.X + 6, panelBounds.Y + 3, panelBounds.Width - 36, HeaderHeight - 4),
                TitleColor,
                0.76f);

            Rectangle closeButton = GetCloseButton(panelBounds);
            bool closeHovered = closeButton.Contains(mouse);
            DrawRectangle(
                spriteBatch,
                closeButton,
                closeHovered ? new Color(155, 59, 59, 245) : ButtonBackground,
                PanelBorder);
            DrawCenteredText(
                spriteBatch,
                "x",
                closeButton,
                closeHovered ? Color.White : new Color(225, 165, 165),
                0.78f);

            DrawOptionSection(
                spriteBatch,
                GetAISection(panelBounds),
                "AI",
                DerpyRodUISystem.GetAIModeName(DerpyRodUISystem.SelectedAIMode),
                mouse);
            DrawOptionSection(
                spriteBatch,
                GetConditionSection(panelBounds),
                "Condition",
                DerpyRodUISystem.GetConditionName(DerpyRodUISystem.SelectedCondition),
                mouse);
            DrawDurationSection(spriteBatch, GetDurationSection(panelBounds), mouse);
            DrawOptionSection(
                spriteBatch,
                GetHealthSection(panelBounds),
                "Health",
                $"{DerpyRodUISystem.SelectedHealthPercent}%",
                mouse);
            DrawCountSection(spriteBatch, GetCountSection(panelBounds), mouse);

            Utils.DrawBorderString(
                spriteBatch,
                "NPC",
                new Vector2(panelBounds.X + 8, panelBounds.Y + NPCHeadingY),
                LabelColor,
                0.68f);
            Utils.DrawBorderString(
                spriteBatch,
                "scroll",
                new Vector2(panelBounds.Right - 49, panelBounds.Y + NPCHeadingY + 1),
                MutedColor,
                0.52f);

            DrawRectangle(spriteBatch, listViewport, SectionBackground, PanelBorder);
            DrawNPCList(spriteBatch, listViewport, mouse);
            DrawScrollbar(spriteBatch, listViewport, mouse);

            if (VariantsOpen)
            {
                DrawRectangle(spriteBatch, variantPanelBounds, PanelBackground, PanelBorder);
                Utils.DrawBorderString(
                    spriteBatch,
                    variantCategory switch
                    {
                        VariantCategory.Bosses => "Bosses",
                        VariantCategory.Worms => "Worms",
                        VariantCategory.Zombies => "Zombies",
                        VariantCategory.Corruption => "Corruption",
                        VariantCategory.ManEaters => "Man Eaters",
                        VariantCategory.Ghosts => "Ghosts",
                        _ => "Slime variants",
                    },
                    new Vector2(variantPanelBounds.X + 8, variantPanelBounds.Y + 5),
                    TitleColor,
                    0.68f);
                DrawRectangle(spriteBatch, variantViewport, SectionBackground, PanelBorder);
                DrawNPCList(spriteBatch, variantViewport, mouse, true);
                DrawScrollbar(spriteBatch, variantViewport, mouse, true);
            }

            base.Draw(spriteBatch);
            if (GetAISection(panelBounds).Contains(mouse))
                Main.hoverItemName = DerpyRodUISystem.GetAIModeDescription(DerpyRodUISystem.SelectedAIMode);
        }

        public void CaptureScrollInput()
        {
            if (!DerpyRodUISystem.IsOpen || Main.gameMenu)
                return;

            Rectangle panelBounds = GetPanelBounds();
            Point mouse = GetMouseUiPosition().ToPoint();
            bool overVariants = VariantsOpen && GetVariantPanelBounds(panelBounds).Contains(mouse);
            if (!panelBounds.Contains(mouse) && !overVariants)
                return;

            PlayerInput.LockVanillaMouseScroll("SariaMod/DerpyRodNPCList");
            Main.LocalPlayer.mouseInterface = true;
            ApplyScrollWheel(PlayerInput.ScrollWheelDelta, overVariants);
        }

        private bool ApplyScrollWheel(int wheel, bool variants = false)
        {
            if (wheel == 0 || scrollDragging || variantScrollDragging || lastScrollFrame == Main.GameUpdateCount)
                return false;

            lastScrollFrame = Main.GameUpdateCount;
            ref SariaScrollMotion motion = ref (variants ? ref variantScrollMotion : ref scrollMotion);
            if (!motion.ApplyWheel(variants ? variantScrollY : scrollY, wheel, NPCRowHeight,
                variants ? VariantMaxScroll : MaxScroll))
                return false;

            SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        private void HandleScrollbarDrag(Rectangle listViewport, Point mouse, bool variants = false)
        {
            ref bool dragging = ref (variants ? ref variantScrollDragging : ref scrollDragging);
            ref float dragStartY = ref (variants ? ref variantScrollDragStartY : ref scrollDragStartY);
            ref float dragStartValue = ref (variants ? ref variantScrollDragStartValue : ref scrollDragStartValue);
            ref float listScroll = ref (variants ? ref variantScrollY : ref scrollY);
            float maximumScroll = variants ? VariantMaxScroll : MaxScroll;
            Rectangle thumb = GetScrollThumb(listViewport, variants);
            if (thumb.Contains(mouse) && Main.mouseLeft && !scrollDragging && !variantScrollDragging)
            {
                dragging = true;
                if (variants) variantScrollMotion.Reset(); else scrollMotion.Reset();
                dragStartY = mouse.Y;
                dragStartValue = listScroll;
            }

            if (!dragging)
                return;

            if (!Main.mouseLeft)
            {
                dragging = false;
                return;
            }
            if (SariaSentryInputCapture.IsMaskingMouse)
                return;

            Rectangle track = GetScrollTrack(listViewport);
            float scrollPerPixel = maximumScroll / Math.Max(1f, track.Height - thumb.Height);
            listScroll = Math.Clamp(
                dragStartValue + (mouse.Y - dragStartY) * scrollPerPixel,
                0f,
                maximumScroll);
            if (variants) variantScrollMotion.Reset(); else scrollMotion.Reset();
            Main.LocalPlayer.mouseInterface = true;
        }

        private void DrawNPCList(SpriteBatch spriteBatch, Rectangle listViewport, Point mouse, bool variants = false)
        {
            Vector2 topLeft = Vector2.Transform(listViewport.TopLeft(), Main.UIScaleMatrix);
            Vector2 bottomRight = Vector2.Transform(listViewport.BottomRight(), Main.UIScaleMatrix);
            Rectangle deviceClip = new Rectangle(
                (int)Math.Floor(topLeft.X),
                (int)Math.Floor(topLeft.Y),
                Math.Max(1, (int)Math.Ceiling(bottomRight.X) - (int)Math.Floor(topLeft.X)),
                Math.Max(1, (int)Math.Ceiling(bottomRight.Y) - (int)Math.Floor(topLeft.Y)));

            Rectangle previousScissor = spriteBatch.GraphicsDevice.ScissorRectangle;
            Rectangle graphicsBounds = new Rectangle(
                0,
                0,
                spriteBatch.GraphicsDevice.Viewport.Width,
                spriteBatch.GraphicsDevice.Viewport.Height);
            deviceClip = Rectangle.Intersect(deviceClip, graphicsBounds);
            if (previousScissor.Width > 0 && previousScissor.Height > 0)
                deviceClip = Rectangle.Intersect(deviceClip, previousScissor);
            if (deviceClip.Width <= 0 || deviceClip.Height <= 0)
                return;

            spriteBatch.End();
            spriteBatch.GraphicsDevice.ScissorRectangle = deviceClip;
            spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                SamplerState.LinearClamp,
                null,
                ScissorRasterizerState,
                null,
                Main.UIScaleMatrix);

            float listScroll = variants ? variantScrollY : scrollY;
            int optionCount = variants ? VariantOptionCount : DerpyRodUISystem.NPCMainOptionCount;
            int firstVisibleOption = Math.Max(0, (int)Math.Floor(listScroll / NPCRowHeight));
            int lastVisibleOption = Math.Min(
                optionCount - 1,
                (int)Math.Ceiling((listScroll + listViewport.Height) / NPCRowHeight));
            for (int optionIndex = firstVisibleOption; optionIndex <= lastVisibleOption; optionIndex++)
            {
                Rectangle rowBounds = GetOptionRowBounds(listViewport, optionIndex, variants);
                if (rowBounds.Bottom <= listViewport.Top || rowBounds.Top >= listViewport.Bottom)
                    continue;

                int npcIndex = variants
                    ? GetVariantNPCIndex(optionIndex)
                    : DerpyRodUISystem.GetNPCMainOptionIndex(optionIndex);
                bool selected = npcIndex < 0
                    ? GetVariantCategory(npcIndex) == variantCategory && IsActiveVariantNPCIndex(DerpyRodUISystem.SelectedNPCIndex)
                    : (variants || !VariantsOpen) && npcIndex == DerpyRodUISystem.SelectedNPCIndex;
                bool hovered = listViewport.Contains(mouse) && rowBounds.Contains(mouse);
                DrawRectangle(
                    spriteBatch,
                    rowBounds,
                    selected ? SelectedBackground : hovered ? ButtonHover : ButtonBackground,
                    selected ? SelectedBorder : PanelBorder);
                if (selected)
                {
                    Utils.DrawBorderString(
                        spriteBatch,
                        ">",
                        new Vector2(rowBounds.X + 5, rowBounds.Y + 3),
                        SelectedBorder,
                        0.62f);
                }

                DrawCenteredText(
                    spriteBatch,
                    variants ? DerpyRodUISystem.GetNPCName(npcIndex) : DerpyRodUISystem.GetNPCMainOptionName(optionIndex),
                    new Rectangle(rowBounds.X + 15, rowBounds.Y, rowBounds.Width - 24, rowBounds.Height),
                    selected ? TitleColor : LabelColor,
                    selected ? 0.71f : 0.66f);
                if (npcIndex < 0)
                {
                    Utils.DrawBorderString(spriteBatch, ">", new Vector2(rowBounds.Right - 15, rowBounds.Y + 3),
                        selected ? SelectedBorder : LabelColor, 0.62f);
                }
            }

            spriteBatch.End();
            spriteBatch.GraphicsDevice.ScissorRectangle = previousScissor;
            spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                SamplerState.LinearClamp,
                null,
                null,
                null,
                Main.UIScaleMatrix);
        }

        private void DrawScrollbar(SpriteBatch spriteBatch, Rectangle listViewport, Point mouse, bool variants = false)
        {
            Rectangle track = GetScrollTrack(listViewport);
            Rectangle thumb = GetScrollThumb(listViewport, variants);
            bool thumbHovered = thumb.Contains(mouse) || (variants ? variantScrollDragging : scrollDragging);
            DrawRectangle(spriteBatch, track, ScrollTrackColor, Color.Transparent);
            DrawRectangle(
                spriteBatch,
                thumb,
                thumbHovered ? ScrollThumbHover : ScrollThumbColor,
                Color.Transparent);
        }

        private int GetHoveredOption(Rectangle listViewport, Point mouse, bool variants = false)
        {
            if (!listViewport.Contains(mouse))
                return -1;

            int optionCount = variants ? VariantOptionCount : DerpyRodUISystem.NPCMainOptionCount;
            for (int optionIndex = 0; optionIndex < optionCount; optionIndex++)
            {
                if (GetOptionRowBounds(listViewport, optionIndex, variants).Contains(mouse))
                    return optionIndex;
            }

            return -1;
        }

        private Rectangle GetOptionRowBounds(Rectangle listViewport, int optionIndex, bool variants = false)
        {
            return new Rectangle(
                listViewport.X + 2,
                listViewport.Y + (int)(optionIndex * NPCRowHeight - (variants ? variantScrollY : scrollY)) + 1,
                listViewport.Width - ScrollBarWidth - ScrollBarPadding * 3,
                NPCRowHeight - 2);
        }

        private static Rectangle GetScrollTrack(Rectangle listViewport)
        {
            return new Rectangle(
                listViewport.Right - ScrollBarWidth - ScrollBarPadding,
                listViewport.Y + ScrollBarPadding,
                ScrollBarWidth,
                listViewport.Height - ScrollBarPadding * 2);
        }

        private Rectangle GetScrollThumb(Rectangle listViewport, bool variants = false)
        {
            Rectangle track = GetScrollTrack(listViewport);
            float maximumScroll = variants ? VariantMaxScroll : MaxScroll;
            if (maximumScroll <= 0f)
                return track;

            int thumbHeight = Math.Max(
                14,
                (int)(listViewport.Height / (variants ? VariantContentHeight : ContentHeight) * track.Height));
            float scrollFraction = (variants ? variantScrollY : scrollY) / maximumScroll;
            int thumbY = track.Y + (int)(scrollFraction * (track.Height - thumbHeight));
            return new Rectangle(track.X, thumbY, track.Width, thumbHeight);
        }

        public void ResetInteractionState()
        {
            scrollMotion.Reset();
            variantScrollMotion.Reset();
            scrollDragging = false;
            variantScrollDragging = false;
            if (!IsActiveVariantNPCIndex(DerpyRodUISystem.SelectedNPCIndex))
            {
                variantCategory = GetDefaultVariantCategory(DerpyRodUISystem.SelectedNPCIndex);
            }
            EnsureSelectedMainOptionVisible();
            if (VariantsOpen)
                EnsureSelectedVariantVisible();
            lastScrollFrame = ulong.MaxValue;
            leftMouseWasDown = Main.mouseLeft;
            anchoredPanelPosition = CalculateInitialPanelPosition();
            hasAnchoredPanelPosition = true;
        }

        public bool ContainsMouse()
        {
            if (!DerpyRodUISystem.IsOpen || Main.gameMenu)
                return false;

            Rectangle panelBounds = GetPanelBounds();
            Point mouse = GetMouseUiPosition().ToPoint();
            return panelBounds.Contains(mouse) ||
                (VariantsOpen && GetVariantPanelBounds(panelBounds).Contains(mouse)) ||
                scrollDragging || variantScrollDragging;
        }

        public Rectangle GetPanelBounds()
        {
            if (!hasAnchoredPanelPosition)
            {
                anchoredPanelPosition = CalculateInitialPanelPosition();
                hasAnchoredPanelPosition = true;
            }

            GetUiScreenLimits(out int minX, out int minY, out int maxX, out int maxY);
            if (VariantsOpen)
                maxX -= VariantPanelGap + VariantPanelWidth;
            int panelX = Math.Clamp(anchoredPanelPosition.X, minX, Math.Max(minX, maxX));
            int panelY = Math.Clamp(anchoredPanelPosition.Y, minY, Math.Max(minY, maxY));
            anchoredPanelPosition = new Point(panelX, panelY);
            return new Rectangle(panelX, panelY, PanelWidth, PanelHeight);
        }

        private void EnsureSelectedMainOptionVisible()
        {
            for (int row = 0; row < DerpyRodUISystem.NPCMainOptionCount; row++)
            {
                int npcIndex = DerpyRodUISystem.GetNPCMainOptionIndex(row);
                bool selected = npcIndex < 0
                    ? GetVariantCategory(npcIndex) == variantCategory && IsActiveVariantNPCIndex(DerpyRodUISystem.SelectedNPCIndex)
                    : !VariantsOpen && npcIndex == DerpyRodUISystem.SelectedNPCIndex;
                if (!selected)
                    continue;
                scrollY = KeepRowVisible(scrollY, row, NPCListHeight, MaxScroll);
                scrollMotion.Reset();
                return;
            }
        }

        private void EnsureSelectedVariantVisible()
        {
            for (int row = 0; row < VariantOptionCount; row++)
            {
                if (GetVariantNPCIndex(row) != DerpyRodUISystem.SelectedNPCIndex)
                    continue;
                variantScrollY = KeepRowVisible(variantScrollY, row, VariantListHeight, VariantMaxScroll);
                variantScrollMotion.Reset();
                return;
            }
        }

        private static VariantCategory GetVariantCategory(int mainIndex)
        {
            return mainIndex switch
            {
                -1 => VariantCategory.Slimes,
                -2 => VariantCategory.Bosses,
                -3 => VariantCategory.Worms,
                -4 => VariantCategory.Zombies,
                -5 => VariantCategory.Corruption,
                -6 => VariantCategory.ManEaters,
                -7 => VariantCategory.Ghosts,
                _ => VariantCategory.None,
            };
        }

        private int GetVariantNPCIndex(int row)
        {
            return variantCategory switch
            {
                VariantCategory.Bosses => DerpyRodUISystem.GetBossNPCIndex(row),
                VariantCategory.Worms => DerpyRodUISystem.GetWormNPCIndex(row),
                VariantCategory.Zombies => DerpyRodUISystem.GetZombieNPCIndex(row),
                VariantCategory.Corruption => DerpyRodUISystem.GetCorruptionNPCIndex(row),
                VariantCategory.ManEaters => DerpyRodUISystem.GetManEaterNPCIndex(row),
                VariantCategory.Ghosts => DerpyRodUISystem.GetGhostNPCIndex(row),
                _ => DerpyRodUISystem.GetSlimeNPCIndex(row),
            };
        }

        private bool IsActiveVariantNPCIndex(int index)
        {
            return variantCategory switch
            {
                VariantCategory.Slimes => DerpyRodUISystem.IsSlimeNPCIndex(index),
                VariantCategory.Bosses => DerpyRodUISystem.IsBossNPCIndex(index),
                VariantCategory.Worms => DerpyRodUISystem.IsWormNPCIndex(index),
                VariantCategory.Zombies => DerpyRodUISystem.IsZombieNPCIndex(index),
                VariantCategory.Corruption => DerpyRodUISystem.IsCorruptionNPCIndex(index),
                VariantCategory.ManEaters => DerpyRodUISystem.IsManEaterNPCIndex(index),
                VariantCategory.Ghosts => DerpyRodUISystem.IsGhostNPCIndex(index),
                _ => false,
            };
        }

        private static float KeepRowVisible(float scroll, int row, int viewportHeight, float maximumScroll)
        {
            float rowTop = row * NPCRowHeight;
            if (rowTop < scroll)
                scroll = rowTop;
            else if (rowTop + NPCRowHeight > scroll + viewportHeight)
                scroll = rowTop + NPCRowHeight - viewportHeight;
            return Math.Clamp(scroll, 0f, maximumScroll);
        }

        private static VariantCategory GetDefaultVariantCategory(int index)
        {
            if (DerpyRodUISystem.IsSlimeNPCIndex(index)) return VariantCategory.Slimes;
            if (DerpyRodUISystem.IsBossNPCIndex(index)) return VariantCategory.Bosses;
            if (DerpyRodUISystem.IsWormNPCIndex(index)) return VariantCategory.Worms;
            if (DerpyRodUISystem.IsZombieNPCIndex(index)) return VariantCategory.Zombies;
            if (DerpyRodUISystem.IsCorruptionNPCIndex(index)) return VariantCategory.Corruption;
            if (DerpyRodUISystem.IsManEaterNPCIndex(index)) return VariantCategory.ManEaters;
            if (DerpyRodUISystem.IsGhostNPCIndex(index)) return VariantCategory.Ghosts;
            return VariantCategory.None;
        }

        private static Rectangle GetVariantPanelBounds(Rectangle panelBounds)
        {
            GetUiScreenLimits(out int minX, out int minY, out int maxX, out int maxY);
            int rightEdge = maxX + PanelWidth;
            int availableWidth = rightEdge - minX - PanelWidth - VariantPanelGap;
            int panelWidth = Math.Clamp(availableWidth, 128, VariantPanelWidth);
            int panelX = Math.Clamp(panelBounds.Right + VariantPanelGap, minX, Math.Max(minX, rightEdge - panelWidth));
            int maximumTop = maxY + PanelHeight - VariantPanelHeight;
            int panelY = Math.Clamp(panelBounds.Y + NPCHeadingY, minY, Math.Max(minY, maximumTop));
            return new Rectangle(panelX, panelY, panelWidth, VariantPanelHeight);
        }

        private static Rectangle GetVariantListViewport(Rectangle variantPanelBounds)
        {
            return new Rectangle(variantPanelBounds.X + 7, variantPanelBounds.Y + VariantListY,
                variantPanelBounds.Width - 14, VariantListHeight);
        }

        private static Rectangle GetCloseButton(Rectangle panelBounds)
        {
            return new Rectangle(panelBounds.Right - 25, panelBounds.Y + 4, 20, 19);
        }

        private static Rectangle GetAISection(Rectangle panelBounds)
        {
            int sectionWidth = (panelBounds.Width - 18) / 2;
            return new Rectangle(panelBounds.X + 6, panelBounds.Y + OptionSectionY, sectionWidth, OptionSectionHeight);
        }

        private static Rectangle GetConditionSection(Rectangle panelBounds)
        {
            Rectangle aiSection = GetAISection(panelBounds);
            return new Rectangle(aiSection.Right + 6, aiSection.Y, aiSection.Width, aiSection.Height);
        }

        private static Rectangle GetDurationSection(Rectangle panelBounds)
        {
            return new Rectangle(
                panelBounds.X + 6,
                panelBounds.Y + DurationSectionY,
                panelBounds.Width - 12,
                DurationSectionHeight);
        }

        private static Rectangle GetHealthSection(Rectangle panelBounds)
        {
            return new Rectangle(
                panelBounds.X + 6,
                panelBounds.Y + HealthSectionY,
                panelBounds.Width - 12,
                HealthSectionHeight);
        }

        private static Rectangle GetCountSection(Rectangle panelBounds)
        {
            return new Rectangle(
                panelBounds.X + 6,
                panelBounds.Y + CountSectionY,
                panelBounds.Width - 12,
                CountSectionHeight);
        }

        private static Rectangle GetNPCListViewport(Rectangle panelBounds)
        {
            return new Rectangle(panelBounds.X + 7, panelBounds.Y + NPCListY, panelBounds.Width - 14, NPCListHeight);
        }

        private static Rectangle GetMinusButton(Rectangle sectionBounds)
        {
            int controlsWidth = 116;
            int controlsX = sectionBounds.X + (sectionBounds.Width - controlsWidth) / 2;
            return new Rectangle(controlsX, sectionBounds.Y + 19, 24, 17);
        }

        private static Rectangle GetValueBox(Rectangle sectionBounds)
        {
            Rectangle minus = GetMinusButton(sectionBounds);
            return new Rectangle(minus.Right + 3, minus.Y, sectionBounds.Width > 200 ? 52 : 58, minus.Height);
        }

        private static Rectangle GetPlusButton(Rectangle sectionBounds)
        {
            Rectangle value = GetValueBox(sectionBounds);
            return new Rectangle(value.Right + 3, value.Y, 24, value.Height);
        }

        private static void DrawOptionSection(SpriteBatch spriteBatch, Rectangle section, string title, string value, Point mouse)
        {
            DrawRectangle(spriteBatch, section, SectionBackground, PanelBorder);
            Utils.DrawBorderString(spriteBatch, title, new Vector2(section.X + 7, section.Y + 5), LabelColor, 0.68f);
            DrawButton(spriteBatch, GetMinusButton(section), "-", GetMinusButton(section).Contains(mouse));
            DrawRectangle(spriteBatch, GetValueBox(section), new Color(22, 24, 30, 240), PanelBorder);
            DrawCenteredText(spriteBatch, value, GetValueBox(section), ValueColor, value.Length > 10 ? 0.52f : 0.62f);
            DrawButton(spriteBatch, GetPlusButton(section), "+", GetPlusButton(section).Contains(mouse));
        }

        private static void DrawDurationSection(SpriteBatch spriteBatch, Rectangle section, Point mouse)
        {
            DrawRectangle(spriteBatch, section, SectionBackground, PanelBorder);
            Utils.DrawBorderString(spriteBatch, "Duration", new Vector2(section.X + 7, section.Y + 5), LabelColor, 0.68f);
            DrawButton(spriteBatch, GetMinusButton(section), "-", GetMinusButton(section).Contains(mouse));
            DrawRectangle(spriteBatch, GetValueBox(section), new Color(22, 24, 30, 240), PanelBorder);
            DrawCenteredText(
                spriteBatch,
                $"{DerpyRodUISystem.SelectedDurationSeconds}s",
                GetValueBox(section),
                ValueColor,
                0.66f);
            DrawButton(spriteBatch, GetPlusButton(section), "+", GetPlusButton(section).Contains(mouse));
            Utils.DrawBorderString(
                spriteBatch,
                "Shift: +5",
                new Vector2(section.Right - 52, section.Y + 6),
                MutedColor,
                0.50f);
        }

        private static void DrawCountSection(SpriteBatch spriteBatch, Rectangle section, Point mouse)
        {
            DrawOptionSection(spriteBatch, section, "Number of enemies", DerpyRodUISystem.SelectedSpawnCount.ToString(), mouse);
            Utils.DrawBorderString(spriteBatch, "Shift: 10  Ctrl: 100",
                new Vector2(section.Right - 113, section.Y + 6), MutedColor, 0.50f);
            Rectangle plus = GetPlusButton(section);
            Utils.DrawBorderString(spriteBatch, $"1 to {DerpyRodUISystem.MaximumSpawnCount}",
                new Vector2(plus.Right + 8, plus.Y + 2), MutedColor, 0.50f);
            // Loot toggle: OFF spawns enemies that drop no items, coins or hearts.
            Rectangle loot = GetLootButton(section);
            bool dropLoot = DerpyRodUISystem.SelectedDropLoot;
            bool lootHovered = loot.Contains(mouse);
            DrawRectangle(spriteBatch, loot, !dropLoot ? SelectedBackground : lootHovered ? ButtonHover : ButtonBackground,
                !dropLoot ? SelectedBorder : PanelBorder);
            DrawCenteredText(spriteBatch, dropLoot ? "Loot: ON" : "Loot: OFF", loot, LabelColor, 0.55f);
            if (lootHovered)
                Main.hoverItemName = "Loot from newly spawned enemies: " + (dropLoot ? "ON" : "OFF")
                    + "\nOFF: they drop no items, coins or hearts when killed. Kills still count.";
        }

        private static Rectangle GetLootButton(Rectangle sectionBounds)
        {
            Rectangle minus = GetMinusButton(sectionBounds);
            int left = sectionBounds.X + 6;
            // One pixel lower than the -/+ row, clear of the section title.
            return new Rectangle(left, minus.Y + 1, Math.Max(40, minus.X - left - 8), minus.Height - 1);
        }

        private static void DrawButton(SpriteBatch spriteBatch, Rectangle bounds, string text, bool hovered)
        {
            DrawRectangle(spriteBatch, bounds, hovered ? ButtonHover : ButtonBackground, PanelBorder);
            DrawCenteredText(spriteBatch, text, bounds, LabelColor, 0.72f);
        }

        private static void DrawCenteredText(SpriteBatch spriteBatch, string text, Rectangle bounds, Color color, float scale)
        {
            Vector2 measuredText = FontAssets.MouseText.Value.MeasureString(text);
            if (measuredText.X > 0f)
                scale = Math.Min(scale, Math.Max(1, bounds.Width - 4) / measuredText.X);
            Vector2 textSize = measuredText * scale;
            Vector2 textPosition = new Vector2(
                bounds.X + (bounds.Width - textSize.X) * 0.5f,
                bounds.Y + (bounds.Height - textSize.Y) * 0.5f);
            Utils.DrawBorderString(spriteBatch, text, textPosition, color, scale);
        }

        private static void DrawRectangle(SpriteBatch spriteBatch, Rectangle bounds, Color fill, Color border)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            spriteBatch.Draw(pixel, bounds, fill);
            if (border == Color.Transparent)
                return;

            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, bounds.Width, 1), border);
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Bottom - 1, bounds.Width, 1), border);
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, 1, bounds.Height), border);
            spriteBatch.Draw(pixel, new Rectangle(bounds.Right - 1, bounds.Y, 1, bounds.Height), border);
        }

        private static Point CalculateInitialPanelPosition()
        {
            Player player = Main.LocalPlayer;
            Matrix inverseUi = Matrix.Invert(Main.UIScaleMatrix);
            Vector2 playerScreen = player.Center - Main.screenPosition;
            playerScreen = Vector2.Transform(playerScreen, Main.GameViewMatrix.ZoomMatrix);
            Vector2 playerUi = Vector2.Transform(playerScreen, inverseUi);

            GetUiScreenLimits(out int minX, out int minY, out int maxX, out int maxY);
            int panelX = (int)playerUi.X + PanelGapFromPlayer;
            if (panelX > maxX)
                panelX = (int)playerUi.X - PanelWidth - PanelGapFromPlayer;

            int panelY = (int)playerUi.Y - PanelHeight / 2;
            panelX = Math.Clamp(panelX, minX, Math.Max(minX, maxX));
            panelY = Math.Clamp(panelY, minY, Math.Max(minY, maxY));
            return new Point(panelX, panelY);
        }

        private static void GetUiScreenLimits(out int minX, out int minY, out int maxX, out int maxY)
        {
            Matrix inverseUi = Matrix.Invert(Main.UIScaleMatrix);
            Vector2 originalScreenSize = new Vector2(PlayerInput.OriginalScreenSize.X, PlayerInput.OriginalScreenSize.Y);
            Vector2 uiTopLeft = Vector2.Transform(Vector2.Zero, inverseUi);
            Vector2 uiBottomRight = Vector2.Transform(originalScreenSize, inverseUi);
            minX = (int)uiTopLeft.X + ScreenMargin;
            minY = (int)uiTopLeft.Y + ScreenMargin;
            maxX = (int)uiBottomRight.X - PanelWidth - ScreenMargin;
            maxY = (int)uiBottomRight.Y - PanelHeight - ScreenMargin;
        }

        private static Vector2 GetMouseUiPosition()
        {
            Matrix inverseUi = Matrix.Invert(Main.UIScaleMatrix);
            return Vector2.Transform(new Vector2(PlayerInput.MouseX, PlayerInput.MouseY), inverseUi);
        }
    }
}
