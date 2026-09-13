using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System;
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
        private const int PanelWidth = 320;
        private const int PanelHeight = 298;
        private const int PanelGapFromPlayer = 42;
        private const int ScreenMargin = 8;
        private const int HeaderHeight = 26;
        private const int OptionSectionY = 30;
        private const int OptionSectionHeight = 40;
        private const int DurationSectionY = 76;
        private const int DurationSectionHeight = 40;
        private const int HealthSectionY = 122;
        private const int HealthSectionHeight = 40;
        private const int NPCHeadingY = 168;
        private const int NPCListY = 187;
        private const int NPCListHeight = 103;
        private const int NPCRowHeight = 25;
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
        private bool scrollDragging;
        private float scrollDragStartY;
        private float scrollDragStartValue;
        private ulong lastScrollFrame = ulong.MaxValue;
        private Point anchoredPanelPosition;
        private bool hasAnchoredPanelPosition;
        private bool leftMouseWasDown;

        private float ContentHeight => DerpyRodUISystem.NPCOptionCount * NPCRowHeight;
        private float MaxScroll => Math.Max(0f, ContentHeight - NPCListHeight);

        public override void Update(GameTime gameTime)
        {
            base.Update(gameTime);

            if (!DerpyRodUISystem.IsOpen)
                return;

            bool leftMousePressed = Main.mouseLeft && !leftMouseWasDown;
            leftMouseWasDown = Main.mouseLeft;

            Rectangle panelBounds = GetPanelBounds();
            Point mouse = GetMouseUiPosition().ToPoint();
            if (!panelBounds.Contains(mouse))
                return;

            Main.LocalPlayer.mouseInterface = true;
            if (!leftMousePressed)
                return;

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

            Rectangle listViewport = GetNPCListViewport(panelBounds);
            int hoveredOption = GetHoveredOption(listViewport, mouse);
            if (hoveredOption >= 0)
                DerpyRodUISystem.SelectNPC(hoveredOption);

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

            if (panelHovered || scrollDragging)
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

            base.Draw(spriteBatch);
        }

        public void CaptureScrollInput()
        {
            if (!DerpyRodUISystem.IsOpen || Main.gameMenu)
                return;

            Rectangle panelBounds = GetPanelBounds();
            Point mouse = GetMouseUiPosition().ToPoint();
            if (!panelBounds.Contains(mouse))
                return;

            PlayerInput.LockVanillaMouseScroll("SariaMod/DerpyRodNPCList");
            Main.LocalPlayer.mouseInterface = true;
            ApplyScrollWheel(PlayerInput.ScrollWheelDelta);
        }

        private bool ApplyScrollWheel(int wheel)
        {
            if (wheel == 0 || lastScrollFrame == Main.GameUpdateCount)
                return false;

            lastScrollFrame = Main.GameUpdateCount;
            float previousScroll = scrollY;
            scrollY = Math.Clamp(
                scrollY - Math.Sign(wheel) * NPCRowHeight * 3,
                0f,
                MaxScroll);

            if (Math.Abs(previousScroll - scrollY) <= 0.01f)
                return false;

            SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        private void HandleScrollbarDrag(Rectangle listViewport, Point mouse)
        {
            Rectangle thumb = GetScrollThumb(listViewport);
            if (thumb.Contains(mouse) && Main.mouseLeft && !scrollDragging)
            {
                scrollDragging = true;
                scrollDragStartY = mouse.Y;
                scrollDragStartValue = scrollY;
            }

            if (!scrollDragging)
                return;

            if (!Main.mouseLeft)
            {
                scrollDragging = false;
                return;
            }

            Rectangle track = GetScrollTrack(listViewport);
            float scrollPerPixel = MaxScroll / Math.Max(1f, track.Height - thumb.Height);
            scrollY = Math.Clamp(
                scrollDragStartValue + (mouse.Y - scrollDragStartY) * scrollPerPixel,
                0f,
                MaxScroll);
            Main.LocalPlayer.mouseInterface = true;
        }

        private void DrawNPCList(SpriteBatch spriteBatch, Rectangle listViewport, Point mouse)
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

            int firstVisibleOption = Math.Max(0, (int)Math.Floor(scrollY / NPCRowHeight));
            int lastVisibleOption = Math.Min(
                DerpyRodUISystem.NPCOptionCount - 1,
                (int)Math.Ceiling((scrollY + NPCListHeight) / NPCRowHeight));
            for (int optionIndex = firstVisibleOption; optionIndex <= lastVisibleOption; optionIndex++)
            {
                Rectangle rowBounds = GetOptionRowBounds(listViewport, optionIndex);
                if (rowBounds.Bottom <= listViewport.Top || rowBounds.Top >= listViewport.Bottom)
                    continue;

                bool selected = optionIndex == DerpyRodUISystem.SelectedNPCIndex;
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
                    DerpyRodUISystem.GetNPCName(optionIndex),
                    new Rectangle(rowBounds.X + 15, rowBounds.Y, rowBounds.Width - 24, rowBounds.Height),
                    selected ? TitleColor : LabelColor,
                    selected ? 0.71f : 0.66f);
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

        private void DrawScrollbar(SpriteBatch spriteBatch, Rectangle listViewport, Point mouse)
        {
            Rectangle track = GetScrollTrack(listViewport);
            Rectangle thumb = GetScrollThumb(listViewport);
            bool thumbHovered = thumb.Contains(mouse) || scrollDragging;
            DrawRectangle(spriteBatch, track, ScrollTrackColor, Color.Transparent);
            DrawRectangle(
                spriteBatch,
                thumb,
                thumbHovered ? ScrollThumbHover : ScrollThumbColor,
                Color.Transparent);
        }

        private int GetHoveredOption(Rectangle listViewport, Point mouse)
        {
            if (!listViewport.Contains(mouse))
                return -1;

            for (int optionIndex = 0; optionIndex < DerpyRodUISystem.NPCOptionCount; optionIndex++)
            {
                if (GetOptionRowBounds(listViewport, optionIndex).Contains(mouse))
                    return optionIndex;
            }

            return -1;
        }

        private Rectangle GetOptionRowBounds(Rectangle listViewport, int optionIndex)
        {
            return new Rectangle(
                listViewport.X + 2,
                listViewport.Y + (int)(optionIndex * NPCRowHeight - scrollY) + 1,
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

        private Rectangle GetScrollThumb(Rectangle listViewport)
        {
            Rectangle track = GetScrollTrack(listViewport);
            if (MaxScroll <= 0f)
                return track;

            int thumbHeight = Math.Max(
                14,
                (int)(NPCListHeight / ContentHeight * track.Height));
            float scrollFraction = scrollY / MaxScroll;
            int thumbY = track.Y + (int)(scrollFraction * (track.Height - thumbHeight));
            return new Rectangle(track.X, thumbY, track.Width, thumbHeight);
        }

        public void ResetInteractionState()
        {
            scrollDragging = false;
            lastScrollFrame = ulong.MaxValue;
            leftMouseWasDown = Main.mouseLeft;
            anchoredPanelPosition = CalculateInitialPanelPosition();
            hasAnchoredPanelPosition = true;
        }

        public bool ContainsMouse()
        {
            if (!DerpyRodUISystem.IsOpen || Main.gameMenu)
                return false;

            return GetPanelBounds().Contains(GetMouseUiPosition().ToPoint());
        }

        public Rectangle GetPanelBounds()
        {
            if (!hasAnchoredPanelPosition)
            {
                anchoredPanelPosition = CalculateInitialPanelPosition();
                hasAnchoredPanelPosition = true;
            }

            GetUiScreenLimits(out int minX, out int minY, out int maxX, out int maxY);
            int panelX = Math.Clamp(anchoredPanelPosition.X, minX, Math.Max(minX, maxX));
            int panelY = Math.Clamp(anchoredPanelPosition.Y, minY, Math.Max(minY, maxY));
            anchoredPanelPosition = new Point(panelX, panelY);
            return new Rectangle(panelX, panelY, PanelWidth, PanelHeight);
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

        private static void DrawButton(SpriteBatch spriteBatch, Rectangle bounds, string text, bool hovered)
        {
            DrawRectangle(spriteBatch, bounds, hovered ? ButtonHover : ButtonBackground, PanelBorder);
            DrawCenteredText(spriteBatch, text, bounds, LabelColor, 0.72f);
        }

        private static void DrawCenteredText(SpriteBatch spriteBatch, string text, Rectangle bounds, Color color, float scale)
        {
            Vector2 textSize = FontAssets.MouseText.Value.MeasureString(text) * scale;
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
