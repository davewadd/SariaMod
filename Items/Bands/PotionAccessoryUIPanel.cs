using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.UI;

namespace SariaMod.Items.Bands
{
    public sealed class PotionAccessoryUIPanel : UIState
    {
        private const int SlotSize = 52;
        private const int PanelHeight = 84;
        private const int PanelPadding = 8;
        private const int SlotGap = 4;
        private const int HeaderHeight = 22;
        private const int SlotTopPadding = 4;

        private static readonly Color PanelBackground = new Color(74, 48, 29, 246);
        private static readonly Color PanelBorder = new Color(166, 111, 62, 255);
        private static readonly Color HeaderBackground = new Color(105, 68, 40, 255);
        private static readonly Color HeaderBorder = new Color(198, 139, 79, 255);
        private static readonly Color TitleColor = new Color(255, 222, 166, 255);

        private bool leftMouseWasDown;
        private bool rightMouseWasDown;
        private int hoveredSlot = -1;
        private bool hoveredSlotCanInsert;
        private bool hoveredSlotCanRetrieve;
        private int hoverCandidateSlot = -1;
        private bool hoverCandidateCanInsert;
        private bool hoverCandidateCanRetrieve;
        private int hoverCandidateFrames;
        private int hoverDiagnosticCooldown;

        public void ResetInputState()
        {
            leftMouseWasDown = Main.mouseLeft;
            rightMouseWasDown = Main.mouseRight;
            hoveredSlot = -1;
            hoveredSlotCanInsert = false;
            hoveredSlotCanRetrieve = false;
            hoverCandidateSlot = -1;
            hoverCandidateCanInsert = false;
            hoverCandidateCanRetrieve = false;
            hoverCandidateFrames = 0;
            hoverDiagnosticCooldown = 0;
        }

        public override void Update(GameTime gameTime)
        {
            base.Update(gameTime);

            if (!PotionAccessoryUISystem.IsOpen)
                return;

            bool leftMousePressed = Main.mouseLeft && !leftMouseWasDown;
            bool rightMousePressed = Main.mouseRight && !rightMouseWasDown;
            leftMouseWasDown = Main.mouseLeft;
            rightMouseWasDown = Main.mouseRight;
            if (hoverDiagnosticCooldown > 0)
                hoverDiagnosticCooldown--;

            Rectangle panelBounds = GetPanelBounds();
            Point mousePosition = PotionAccessoryUISystem.GetMouseUiPosition().ToPoint();
            if (!panelBounds.Contains(mousePosition))
            {
                UpdateHoveredSlot(-1, false, false);
                return;
            }

            PotionAccessoryUISystem.CapturePanelInput(panelBounds);
            Main.LocalPlayer.mouseInterface = true;
            if (Main.mouseLeft)
                Main.mouseLeftRelease = false;
            if (Main.mouseRight)
                Main.mouseRightRelease = false;

            PotionAccessoryBase accessory = PotionAccessoryUISystem.ActiveAccessory;
            int slotUnderMouse = -1;
            for (int i = 0; i < accessory.SlotCount; i++)
            {
                if (GetSlotBounds(panelBounds, i).Contains(mousePosition))
                {
                    slotUnderMouse = i;
                    break;
                }
            }

            bool canInsertAtHoveredSlot = slotUnderMouse >= 0
                && PotionAccessoryRules.IsAir(accessory.StoredItems[slotUnderMouse])
                && PotionAccessoryRules.IsValidStoredItem(Main.mouseItem);
            bool canRetrieveHoveredSlot = slotUnderMouse >= 0
                && PotionAccessoryRules.IsAir(Main.mouseItem)
                && !PotionAccessoryRules.IsAir(accessory.StoredItems[slotUnderMouse]);
            UpdateHoveredSlot(slotUnderMouse, canInsertAtHoveredSlot, canRetrieveHoveredSlot);

            if (rightMousePressed)
            {
                PotionAccessoryUISystem.CloseUI();
                Main.mouseRightRelease = false;
                return;
            }

            if (!leftMousePressed)
                return;

            Main.mouseLeftRelease = false;
            if (slotUnderMouse >= 0)
                HandleSlotClick(accessory, slotUnderMouse);
        }

        public override void Draw(SpriteBatch spriteBatch)
        {
            if (!PotionAccessoryUISystem.IsOpen)
                return;

            PotionAccessoryBase accessory = PotionAccessoryUISystem.ActiveAccessory;
            Rectangle panelBounds = GetPanelBounds();
            Point mousePosition = PotionAccessoryUISystem.GetMouseUiPosition().ToPoint();
            Rectangle headerBounds = new Rectangle(
                panelBounds.X + 1,
                panelBounds.Y + 1,
                panelBounds.Width - 2,
                HeaderHeight);

            DrawRectangle(spriteBatch, panelBounds, PanelBackground, PanelBorder);
            DrawRectangle(spriteBatch, headerBounds, HeaderBackground, HeaderBorder);

            string title = accessory.Tier switch
            {
                PotionAccessoryTier.PotionPouch => "Potion Pouch",
                PotionAccessoryTier.AlchemistsBandolier => "Alchemist's Bandolier",
                PotionAccessoryTier.PhilosophersSatchel => "Philosopher's Satchel",
                _ => "Potion Storage",
            };
            Vector2 titleSize = FontAssets.MouseText.Value.MeasureString(title) * 0.72f;
            Vector2 titlePosition = new Vector2(
                panelBounds.X + (panelBounds.Width - titleSize.X) * 0.5f,
                panelBounds.Y + 4);
            Utils.DrawBorderString(spriteBatch, title, titlePosition, TitleColor, 0.72f);

            for (int i = 0; i < accessory.SlotCount; i++)
            {
                Rectangle slotBounds = GetSlotBounds(panelBounds, i);
                float previousInventoryScale = Main.inventoryScale;
                try
                {
                    // Keep the visible tile aligned with its 52px hit area instead of shrinking it with the inventory setting.
                    Main.inventoryScale = 1f;
                    ItemSlot.Draw(
                        spriteBatch,
                        accessory.StoredItems,
                        ItemSlot.Context.BankItem,
                        i,
                        new Vector2(slotBounds.X, slotBounds.Y),
                        Color.White);
                }
                finally
                {
                    Main.inventoryScale = previousInventoryScale;
                }

                if (slotBounds.Contains(mousePosition))
                    PotionAccessoryUISystem.MouseHoverStoredItemSlot(i);

                if (hoveredSlot == i && hoveredSlotCanInsert)
                    DrawSlotBorder(spriteBatch, slotBounds, new Color(66, 43, 27, 255), 2);
            }
        }

        private void UpdateHoveredSlot(int slot, bool canInsert, bool canRetrieve)
        {
            if (slot != hoverCandidateSlot
                || canInsert != hoverCandidateCanInsert
                || canRetrieve != hoverCandidateCanRetrieve)
            {
                hoverCandidateSlot = slot;
                hoverCandidateCanInsert = canInsert;
                hoverCandidateCanRetrieve = canRetrieve;
                hoverCandidateFrames = 1;
                return;
            }

            if (hoverCandidateFrames < 2)
                hoverCandidateFrames++;
            if (hoverCandidateFrames < 2)
                return;

            if (slot == hoveredSlot
                && canInsert == hoveredSlotCanInsert
                && canRetrieve == hoveredSlotCanRetrieve)
            {
                return;
            }

            if (slot >= 0 && (canInsert || canRetrieve))
                SoundEngine.PlaySound(SoundID.MenuTick);

            if (hoverDiagnosticCooldown == 0)
            {
                global::SariaMod.SariaMod.Instance?.Logger.Info(
                    $"Potion accessory UI hover changed: slot={slot}, insertReady={canInsert}, retrieveReady={canRetrieve}, storedType={(slot >= 0 ? PotionAccessoryUISystem.ActiveAccessory?.StoredItems[slot]?.type ?? 0 : 0)}, cursorType={Main.mouseItem?.type ?? 0}, slotSize={SlotSize}, mouse={Main.mouseX},{Main.mouseY}");
                hoverDiagnosticCooldown = 30;
            }

            hoveredSlot = slot;
            hoveredSlotCanInsert = canInsert;
            hoveredSlotCanRetrieve = canRetrieve;
        }

        internal Rectangle GetPanelBounds()
        {
            PotionAccessoryBase accessory = PotionAccessoryUISystem.ActiveAccessory;
            if (accessory == null)
                return Rectangle.Empty;

            int panelWidth = PanelPadding * 2
                + accessory.SlotCount * SlotSize
                + Math.Max(0, accessory.SlotCount - 1) * SlotGap;

            PotionAccessoryUISystem.GetUiScreenLimits(
                panelWidth,
                PanelHeight,
                out int minX,
                out int minY,
                out int maxX,
                out int maxY);

            Point anchor = PotionAccessoryUISystem.AnchorPosition;
            int panelX = Math.Clamp(anchor.X, minX, Math.Max(minX, maxX));
            int panelY = Math.Clamp(anchor.Y, minY, Math.Max(minY, maxY));
            return new Rectangle(panelX, panelY, panelWidth, PanelHeight);
        }

        private static Rectangle GetSlotBounds(Rectangle panelBounds, int slot)
        {
            return new Rectangle(
                panelBounds.X + PanelPadding + slot * (SlotSize + SlotGap),
                panelBounds.Y + HeaderHeight + SlotTopPadding,
                SlotSize,
                SlotSize);
        }

        private static void HandleSlotClick(PotionAccessoryBase accessory, int slot)
        {
            Item storedItem = accessory.StoredItems[slot];
            Item cursorItem = Main.mouseItem;

            if (PotionAccessoryRules.IsAir(cursorItem))
            {
                if (PotionAccessoryRules.IsAir(storedItem))
                    return;

                Main.mouseItem = storedItem;
                accessory.SetStoredItem(slot, new Item());
                PotionAccessoryUISystem.NotifySlotChanged(slot);
                SoundEngine.PlaySound(SoundID.Grab);
                PotionAccessoryUISystem.CloseUI();
                return;
            }

            if (!PotionAccessoryRules.IsValidStoredItem(cursorItem)
                || !PotionAccessoryRules.IsAir(storedItem))
            {
                SoundEngine.PlaySound(SoundID.MenuTick);
                return;
            }

            Item storedCopy = cursorItem.Clone();
            storedCopy.stack = 1;
            accessory.SetStoredItem(slot, storedCopy);

            if (cursorItem.stack > 1)
            {
                cursorItem.stack--;
            }
            else
            {
                Main.mouseItem = new Item();
            }

            PotionAccessoryUISystem.NotifySlotChanged(slot);
            SoundEngine.PlaySound(SoundID.Grab);
        }

        private static void DrawSlotBorder(SpriteBatch spriteBatch, Rectangle bounds, Color color, int thickness)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, bounds.Width, thickness), color);
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Bottom - thickness, bounds.Width, thickness), color);
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, thickness, bounds.Height), color);
            spriteBatch.Draw(pixel, new Rectangle(bounds.Right - thickness, bounds.Y, thickness, bounds.Height), color);
        }

        private static void DrawRectangle(SpriteBatch spriteBatch, Rectangle bounds, Color fill, Color border)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            spriteBatch.Draw(pixel, bounds, fill);
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, bounds.Width, 1), border);
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Bottom - 1, bounds.Width, 1), border);
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, 1, bounds.Height), border);
            spriteBatch.Draw(pixel, new Rectangle(bounds.Right - 1, bounds.Y, 1, bounds.Height), border);
        }
    }
}
