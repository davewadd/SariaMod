using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod.Items.Bands
{
    public sealed class PotionAccessoryUISystem : ModSystem
    {
        private static PotionAccessoryUIPanel panel;
        private UserInterface potionAccessoryInterface;

        private static Item activeItem;
        private static Item[] activeSourceItems;
        private static PotionAccessoryBase activeAccessory;
        private static Point anchorPosition;
        private static ulong panelInputCaptureUpdate = ulong.MaxValue;
        private static Rectangle capturedPanelBounds;
        private static bool forwardingStoredItemHover;
        private static ulong lastRightClickRouteLogUpdate = ulong.MaxValue;
        private static ulong specialTooltipAnchorUpdate = ulong.MaxValue;
        private static ulong lastTooltipPositionLogUpdate = ulong.MaxValue;
        private static ulong lastTooltipGeometryLogUpdate = ulong.MaxValue;
        private static Item lastDrawnSpecialTooltipSlotItem;
        private static Rectangle lastDrawnSpecialTooltipSlotBounds;
        private static string lastDrawnSpecialTooltipSlotKind = "none";
        private static int lastDrawnSpecialTooltipSlotContext = -1;
        private static int lastDrawnSpecialTooltipSlotIndex = -1;
        private static Vector2 lastDrawnSpecialTooltipSlotPosition;
        private static Vector2 lastDrawnSpecialTooltipSlotSize;
        private static float lastDrawnSpecialTooltipSlotScale;
        private static ulong lastDrawnSpecialTooltipSlotUpdate = ulong.MaxValue;
        private static Item pendingHoveredSpecialTooltipItem;
        private static int pendingHoveredSpecialTooltipContext = -1;
        private static int pendingHoveredSpecialTooltipSlot = -1;
        private static ulong pendingHoveredSpecialTooltipUpdate = ulong.MaxValue;
        private static Rectangle lastHoveredSpecialTooltipSlotBounds;
        private static string lastHoveredSpecialTooltipSlotKind = "none";
        private static int lastHoveredSpecialTooltipSlotContext = -1;
        private static int lastHoveredSpecialTooltipSlotIndex = -1;
        private static int lastHoveredSpecialTooltipSlotItemType = ItemID.None;
        private static Vector2 lastHoveredSpecialTooltipSlotPosition;
        private static Vector2 lastHoveredSpecialTooltipSlotSize;
        private static float lastHoveredSpecialTooltipSlotScale;
        private static ulong lastHoveredSpecialTooltipSlotUpdate = ulong.MaxValue;

        public static bool IsOpen => activeItem != null && activeAccessory != null;
        internal static PotionAccessoryBase ActiveAccessory => activeAccessory;
        internal static Item ActiveItem => activeItem;
        internal static Point AnchorPosition => anchorPosition;

        public override void Load()
        {
            On.Terraria.UI.ItemSlot.LeftClick_ItemArray_int_int += OnItemSlotLeftClick;
            On.Terraria.UI.ItemSlot.LeftClick_refItem_int += OnItemSlotLeftClickRefItem;
            On.Terraria.UI.ItemSlot.MouseHover_ItemArray_int_int += OnItemSlotMouseHover;
            On.Terraria.UI.ItemSlot.MouseHover_refItem_int += OnItemSlotMouseHoverRefItem;
            On.Terraria.UI.ItemSlot.Draw_SpriteBatch_ItemArray_int_int_Vector2_Color += OnItemSlotDraw;
            On.Terraria.UI.ItemSlot.OverrideHover_ItemArray_int_int += OnItemSlotOverrideHover;
            On.Terraria.UI.ItemSlot.RightClick_ItemArray_int_int += OnItemSlotRightClick;
            On.Terraria.UI.ItemSlot.RightClick_refItem_int += OnItemSlotRightClickRefItem;
            IL.Terraria.Main.MouseText_DrawItemTooltip += IL_MouseText_DrawItemTooltip;

            var loadedAssembly = typeof(PotionAccessoryUISystem).Assembly;
            global::SariaMod.SariaMod.Instance?.Logger.Info(
                $"Potion accessory tooltip diagnostics loaded: assembly={loadedAssembly.FullName}, mvid={loadedAssembly.ManifestModule.ModuleVersionId}");

            if (Main.dedServ)
                return;

            panel = new PotionAccessoryUIPanel();
            panel.Activate();
            potionAccessoryInterface = new UserInterface();
            potionAccessoryInterface.SetState(panel);
        }

        public override void Unload()
        {
            On.Terraria.UI.ItemSlot.LeftClick_ItemArray_int_int -= OnItemSlotLeftClick;
            On.Terraria.UI.ItemSlot.LeftClick_refItem_int -= OnItemSlotLeftClickRefItem;
            On.Terraria.UI.ItemSlot.MouseHover_ItemArray_int_int -= OnItemSlotMouseHover;
            On.Terraria.UI.ItemSlot.MouseHover_refItem_int -= OnItemSlotMouseHoverRefItem;
            On.Terraria.UI.ItemSlot.Draw_SpriteBatch_ItemArray_int_int_Vector2_Color -= OnItemSlotDraw;
            On.Terraria.UI.ItemSlot.OverrideHover_ItemArray_int_int -= OnItemSlotOverrideHover;
            On.Terraria.UI.ItemSlot.RightClick_ItemArray_int_int -= OnItemSlotRightClick;
            On.Terraria.UI.ItemSlot.RightClick_refItem_int -= OnItemSlotRightClickRefItem;
            IL.Terraria.Main.MouseText_DrawItemTooltip -= IL_MouseText_DrawItemTooltip;
            CloseUI(playSound: false);
            panelInputCaptureUpdate = ulong.MaxValue;
            capturedPanelBounds = Rectangle.Empty;
            forwardingStoredItemHover = false;
            lastRightClickRouteLogUpdate = ulong.MaxValue;
            specialTooltipAnchorUpdate = ulong.MaxValue;
            lastTooltipPositionLogUpdate = ulong.MaxValue;
            lastTooltipGeometryLogUpdate = ulong.MaxValue;
            lastDrawnSpecialTooltipSlotItem = null;
            lastDrawnSpecialTooltipSlotBounds = Rectangle.Empty;
            lastDrawnSpecialTooltipSlotKind = "none";
            lastDrawnSpecialTooltipSlotContext = -1;
            lastDrawnSpecialTooltipSlotIndex = -1;
            lastDrawnSpecialTooltipSlotUpdate = ulong.MaxValue;
            pendingHoveredSpecialTooltipItem = null;
            pendingHoveredSpecialTooltipContext = -1;
            pendingHoveredSpecialTooltipSlot = -1;
            pendingHoveredSpecialTooltipUpdate = ulong.MaxValue;
            lastHoveredSpecialTooltipSlotBounds = Rectangle.Empty;
            lastHoveredSpecialTooltipSlotKind = "none";
            lastHoveredSpecialTooltipSlotContext = -1;
            lastHoveredSpecialTooltipSlotIndex = -1;
            lastHoveredSpecialTooltipSlotItemType = ItemID.None;
            lastHoveredSpecialTooltipSlotUpdate = ulong.MaxValue;
            panel = null;
            potionAccessoryInterface = null;
        }

        public override void UpdateUI(GameTime gameTime)
        {
            specialTooltipAnchorUpdate = ulong.MaxValue;
            if (Main.dedServ || potionAccessoryInterface == null || !IsOpen)
                return;

            Player player = Main.LocalPlayer;
            if (Main.gameMenu
                || !Main.playerInventory
                || player == null
                || !player.active
                || !IsActiveItemStillAvailable(player))
            {
                CloseUI(playSound: false);
                return;
            }

            potionAccessoryInterface.Update(gameTime);
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Main.dedServ || potionAccessoryInterface == null)
                return;

            int mouseTextIndex = layers.FindIndex(layer => layer.Name.Equals("Vanilla: Mouse Text"));
            if (mouseTextIndex < 0)
                return;

            layers.Insert(mouseTextIndex, new LegacyGameInterfaceLayer(
                "SariaMod: Potion Accessory UI",
                delegate
                {
                    if (IsOpen)
                        potionAccessoryInterface.Draw(Main.spriteBatch, new GameTime());
                    return true;
                },
                InterfaceScaleType.UI));
        }

        public static void Toggle(PotionAccessoryBase accessory, Item item, Item[] sourceItems = null)
        {
            if (Main.dedServ || accessory == null || item == null)
                return;

            if (IsOpen && ReferenceEquals(activeItem, item))
            {
                global::SariaMod.SariaMod.Instance?.Logger.Info(
                    $"Potion accessory UI closed from item right-click: tier={accessory.Tier}, update={Main.GameUpdateCount}");
                CloseUI();
                return;
            }

            activeItem = item;
            activeSourceItems = sourceItems;
            activeAccessory = accessory;
            anchorPosition = CalculateInitialAnchorPosition();
            panel?.ResetInputState();
            global::SariaMod.SariaMod.Instance?.Logger.Info(
                $"Potion accessory UI opened: tier={accessory.Tier}, update={Main.GameUpdateCount}");
            SoundEngine.PlaySound(SoundID.MenuOpen);
        }

        public static void CloseUI()
        {
            CloseUI(playSound: true);
        }

        private static void CloseUI(bool playSound)
        {
            if (playSound && IsOpen)
                SoundEngine.PlaySound(SoundID.MenuClose);

            activeItem = null;
            activeSourceItems = null;
            activeAccessory = null;
            anchorPosition = Point.Zero;
            panel?.ResetInputState();
        }

        internal static void NotifySlotChanged(int slot)
        {
            if (!IsOpen || activeItem == null || activeAccessory == null)
                return;

            Player player = Main.LocalPlayer;
            PotionAccessoryNetworking.SendSlotUpdate(player, activeItem, activeAccessory, slot);
        }

        internal static Rectangle GetPanelBounds()
        {
            return panel?.GetPanelBounds() ?? Rectangle.Empty;
        }

        internal static void CapturePanelInput(Rectangle bounds)
        {
            panelInputCaptureUpdate = Main.GameUpdateCount;
            capturedPanelBounds = bounds;
        }

        internal static void MouseHoverStoredItemSlot(int slot)
        {
            if (activeAccessory == null || slot < 0 || slot >= activeAccessory.SlotCount)
                return;

            Item storedItem = activeAccessory.StoredItems[slot];
            if (!PotionAccessoryRules.IsAir(storedItem))
                specialTooltipAnchorUpdate = Main.GameUpdateCount;

            bool previousForwardingState = forwardingStoredItemHover;
            forwardingStoredItemHover = true;
            try
            {
                ItemSlot.MouseHover(activeAccessory.StoredItems, ItemSlot.Context.BankItem, slot);
            }
            finally
            {
                forwardingStoredItemHover = previousForwardingState;
            }
        }

        private static bool IsPointerOverPanel()
        {
            if (Main.dedServ)
                return false;

            Point mousePosition = GetMouseUiPosition().ToPoint();
            if (IsOpen && GetPanelBounds().Contains(mousePosition))
                return true;

            return panelInputCaptureUpdate == Main.GameUpdateCount
                && capturedPanelBounds.Contains(mousePosition);
        }

        internal static Vector2 GetMouseUiPosition()
        {
            Matrix inverseUi = Matrix.Invert(Main.UIScaleMatrix);
            return Vector2.Transform(
                new Vector2(PlayerInput.MouseX, PlayerInput.MouseY),
                inverseUi);
        }

        internal static void GetUiScreenLimits(
            int panelWidth,
            int panelHeight,
            out int minX,
            out int minY,
            out int maxX,
            out int maxY)
        {
            Matrix inverseUi = Matrix.Invert(Main.UIScaleMatrix);
            Vector2 originalScreenSize = new Vector2(
                PlayerInput.OriginalScreenSize.X,
                PlayerInput.OriginalScreenSize.Y);
            Vector2 uiTopLeft = Vector2.Transform(Vector2.Zero, inverseUi);
            Vector2 uiBottomRight = Vector2.Transform(originalScreenSize, inverseUi);

            const int screenMargin = 8;
            minX = (int)uiTopLeft.X + screenMargin;
            minY = (int)uiTopLeft.Y + screenMargin;
            maxX = (int)uiBottomRight.X - panelWidth - screenMargin;
            maxY = (int)uiBottomRight.Y - panelHeight - screenMargin;
        }

        private static Point CalculateInitialAnchorPosition()
        {
            Vector2 mousePosition = GetMouseUiPosition();
            return new Point((int)mousePosition.X + 44, (int)mousePosition.Y - 38);
        }

        private void OnItemSlotDraw(
            On.Terraria.UI.ItemSlot.orig_Draw_SpriteBatch_ItemArray_int_int_Vector2_Color orig,
            SpriteBatch spriteBatch,
            Item[] items,
            int context,
            int slot,
            Vector2 position,
            Color lightColor)
        {
            Item drawnItem = items != null && slot >= 0 && slot < items.Length
                ? items[slot]
                : null;
            string slotKind = null;
            if (drawnItem != null && drawnItem.ModItem is PotionAccessoryBase
                && IsAccessorySlotContext(context))
            {
                slotKind = "equipped-accessory";
            }
            else if (activeAccessory != null
                && ReferenceEquals(items, activeAccessory.StoredItems))
            {
                slotKind = "stored-item";
            }

            float scale = Main.inventoryScale;
            orig(spriteBatch, items, context, slot, position, lightColor);

            if (slotKind == null)
                return;

            Texture2D slotTexture = TextureAssets.InventoryBack.Value;
            Vector2 drawnSize = new Vector2(slotTexture.Width * scale, slotTexture.Height * scale);
            Rectangle slotBounds = new Rectangle(
                (int)Math.Floor(position.X),
                (int)Math.Floor(position.Y),
                (int)Math.Ceiling(position.X + drawnSize.X) - (int)Math.Floor(position.X),
                (int)Math.Ceiling(position.Y + drawnSize.Y) - (int)Math.Floor(position.Y));

            lastDrawnSpecialTooltipSlotItem = drawnItem;
            lastDrawnSpecialTooltipSlotBounds = slotBounds;
            lastDrawnSpecialTooltipSlotKind = slotKind;
            lastDrawnSpecialTooltipSlotContext = context;
            lastDrawnSpecialTooltipSlotIndex = slot;
            lastDrawnSpecialTooltipSlotPosition = position;
            lastDrawnSpecialTooltipSlotSize = drawnSize;
            lastDrawnSpecialTooltipSlotScale = scale;
            lastDrawnSpecialTooltipSlotUpdate = Main.GameUpdateCount;
            TryRecordHoveredSpecialTooltipSlot();
        }

        private static void RecordHoveredSpecialTooltipSlot(Item item, int context, int slot = -1)
        {
            pendingHoveredSpecialTooltipItem = item;
            pendingHoveredSpecialTooltipContext = context;
            pendingHoveredSpecialTooltipSlot = slot;
            pendingHoveredSpecialTooltipUpdate = Main.GameUpdateCount;
            TryRecordHoveredSpecialTooltipSlot();
        }

        private static void TryRecordHoveredSpecialTooltipSlot()
        {
            // Equipped slots may process hover before drawing; the storage panel draws first.
            // Match the two observations in either order within the same update.
            if (pendingHoveredSpecialTooltipItem == null
                || pendingHoveredSpecialTooltipUpdate != Main.GameUpdateCount
                || lastDrawnSpecialTooltipSlotUpdate != Main.GameUpdateCount
                || !ReferenceEquals(pendingHoveredSpecialTooltipItem, lastDrawnSpecialTooltipSlotItem)
                || pendingHoveredSpecialTooltipContext != lastDrawnSpecialTooltipSlotContext
                || (pendingHoveredSpecialTooltipSlot >= 0
                    && pendingHoveredSpecialTooltipSlot != lastDrawnSpecialTooltipSlotIndex))
            {
                return;
            }

            lastHoveredSpecialTooltipSlotBounds = lastDrawnSpecialTooltipSlotBounds;
            lastHoveredSpecialTooltipSlotKind = lastDrawnSpecialTooltipSlotKind;
            lastHoveredSpecialTooltipSlotContext = lastDrawnSpecialTooltipSlotContext;
            lastHoveredSpecialTooltipSlotIndex = lastDrawnSpecialTooltipSlotIndex;
            lastHoveredSpecialTooltipSlotItemType = pendingHoveredSpecialTooltipItem.type;
            lastHoveredSpecialTooltipSlotPosition = lastDrawnSpecialTooltipSlotPosition;
            lastHoveredSpecialTooltipSlotSize = lastDrawnSpecialTooltipSlotSize;
            lastHoveredSpecialTooltipSlotScale = lastDrawnSpecialTooltipSlotScale;
            lastHoveredSpecialTooltipSlotUpdate = Main.GameUpdateCount;
        }

        private static bool IsActiveItemStillAvailable(Player player)
        {
            if (activeItem == null || activeAccessory == null)
                return false;

            if (!ReferenceEquals(activeItem.ModItem, activeAccessory))
                return false;

            for (int i = 0; i < player.inventory.Length; i++)
            {
                if (ReferenceEquals(player.inventory[i], activeItem))
                    return true;
            }

            for (int i = 0; i < player.armor.Length; i++)
            {
                if (ReferenceEquals(player.armor[i], activeItem))
                    return true;
            }

            if (activeSourceItems != null)
            {
                foreach (Item sourceItem in activeSourceItems)
                {
                    if (ReferenceEquals(sourceItem, activeItem))
                        return true;
                }
            }

            return false;
        }

        private void OnItemSlotRightClick(
            On.Terraria.UI.ItemSlot.orig_RightClick_ItemArray_int_int orig,
            Item[] items,
            int context,
            int slot)
        {
            if (IsPointerOverPanel())
            {
                MarkMouseInterface();
                Main.mouseRightRelease = false;
                return;
            }

            Player player = Main.LocalPlayer;
            bool isPlayerItemArray = player != null
                && (ReferenceEquals(items, player.inventory) || ReferenceEquals(items, player.armor));
            bool isAccessorySlotContext = IsAccessorySlotContext(context);
            if (!Main.dedServ
                && Main.playerInventory
                && player != null
                && player.active
                && items != null
                && slot >= 0
                && slot < items.Length
                && items[slot]?.ModItem is PotionAccessoryBase accessory)
            {
                LogRightClickRoute(
                    isPlayerItemArray
                        ? "player-array"
                        : isAccessorySlotContext ? "accessory-slot-array" : "other-item-array",
                    accessory,
                    context);
                if (Main.mouseRight && Main.mouseRightRelease)
                {
                    Toggle(accessory, items[slot], items);
                    player.mouseInterface = true;
                }

                Main.mouseRightRelease = false;
                return;
            }

            orig(items, context, slot);
        }

        private void OnItemSlotOverrideHover(
            On.Terraria.UI.ItemSlot.orig_OverrideHover_ItemArray_int_int orig,
            Item[] items,
            int context,
            int slot)
        {
            Player player = Main.LocalPlayer;
            if (!IsPointerOverPanel()
                && !Main.dedServ
                && Main.playerInventory
                && player != null
                && player.active
                && Main.mouseRight
                && Main.mouseRightRelease
                && items != null
                && slot >= 0
                && slot < items.Length
                && items[slot]?.ModItem is PotionAccessoryBase accessory)
            {
                bool isPlayerItemArray = ReferenceEquals(items, player.inventory)
                    || ReferenceEquals(items, player.armor);
                LogRightClickRoute(
                    isPlayerItemArray ? "override-hover-player-array" : "override-hover-accessory-array",
                    accessory,
                    context);
                Toggle(accessory, items[slot], items);
                player.mouseInterface = true;
                Main.mouseRightRelease = false;
            }

            orig(items, context, slot);
        }

        private void OnItemSlotRightClickRefItem(
            On.Terraria.UI.ItemSlot.orig_RightClick_refItem_int orig,
            ref Item item,
            int context)
        {
            if (IsPointerOverPanel())
            {
                MarkMouseInterface();
                Main.mouseRightRelease = false;
                return;
            }

            Player player = Main.LocalPlayer;
            if (!Main.dedServ
                && Main.playerInventory
                && player != null
                && player.active
                && item?.ModItem is PotionAccessoryBase accessory
                && IsPlayerInventoryOrArmorItem(player, item))
            {
                LogRightClickRoute("ref", accessory, context);
                if (Main.mouseRight && Main.mouseRightRelease)
                {
                    Toggle(accessory, item);
                    player.mouseInterface = true;
                }

                Main.mouseRightRelease = false;
                return;
            }

            orig(ref item, context);
        }

        private void OnItemSlotMouseHover(
            On.Terraria.UI.ItemSlot.orig_MouseHover_ItemArray_int_int orig,
            Item[] items,
            int context,
            int slot)
        {
            bool isCoveredInventorySlot = IsPointerOverPanel()
                && (activeAccessory == null || !ReferenceEquals(items, activeAccessory.StoredItems));
            bool isOpenAccessorySourceSlot = IsOpen
                && slot >= 0
                && slot < items.Length
                && ReferenceEquals(items[slot], activeItem);
            if (isCoveredInventorySlot || isOpenAccessorySourceSlot)
            {
                Player player = Main.LocalPlayer;
                if (player != null && player.active)
                    player.mouseInterface = true;

                return;
            }

            orig(items, context, slot);
            if (items != null && slot >= 0 && slot < items.Length)
                RecordHoveredSpecialTooltipSlot(items[slot], context, slot);

            if (IsAccessorySlotContext(context)
                && items != null
                && slot >= 0
                && slot < items.Length
                && items[slot]?.ModItem is PotionAccessoryBase)
            {
                specialTooltipAnchorUpdate = Main.GameUpdateCount;
            }
        }

        private void OnItemSlotMouseHoverRefItem(
            On.Terraria.UI.ItemSlot.orig_MouseHover_refItem_int orig,
            ref Item item,
            int context)
        {
            if (forwardingStoredItemHover)
            {
                orig(ref item, context);
                RecordHoveredSpecialTooltipSlot(item, context);
                return;
            }

            if (IsPointerOverPanel() || (IsOpen && ReferenceEquals(item, activeItem)))
            {
                MarkMouseInterface();
                return;
            }

            orig(ref item, context);
            RecordHoveredSpecialTooltipSlot(item, context);
            if (IsAccessorySlotContext(context) && item?.ModItem is PotionAccessoryBase)
                specialTooltipAnchorUpdate = Main.GameUpdateCount;
        }

        private void OnItemSlotLeftClick(
            On.Terraria.UI.ItemSlot.orig_LeftClick_ItemArray_int_int orig,
            Item[] items,
            int context,
            int slot)
        {
            if (IsPointerOverPanel())
            {
                Player player = Main.LocalPlayer;
                if (player != null && player.active)
                    player.mouseInterface = true;

                Main.mouseLeftRelease = false;
                return;
            }

            orig(items, context, slot);
        }

        private void OnItemSlotLeftClickRefItem(
            On.Terraria.UI.ItemSlot.orig_LeftClick_refItem_int orig,
            ref Item item,
            int context)
        {
            if (IsPointerOverPanel())
            {
                MarkMouseInterface();
                Main.mouseLeftRelease = false;
                return;
            }

            orig(ref item, context);
        }

        private static bool IsPlayerInventoryOrArmorItem(Player player, Item item)
        {
            foreach (Item inventoryItem in player.inventory)
            {
                if (ReferenceEquals(inventoryItem, item))
                    return true;
            }

            foreach (Item armorItem in player.armor)
            {
                if (ReferenceEquals(armorItem, item))
                    return true;
            }

            return false;
        }

        private static bool IsAccessorySlotContext(int context)
        {
            return context == ItemSlot.Context.EquipAccessory
                || context == ItemSlot.Context.EquipAccessoryVanity
                || context == ItemSlot.Context.ModdedAccessorySlot
                || context == ItemSlot.Context.ModdedVanityAccessorySlot;
        }

        private void IL_MouseText_DrawItemTooltip(ILContext il)
        {
            // MonoMod makes the instance receiver an explicit parameter in its static clone.
            // Fixed indices 3/4 bind to diff/X there, corrupting opacity and never moving Y.
            ParameterDefinition tooltipXArgument = FindTooltipCoordinateParameter(il, "X");
            ParameterDefinition tooltipYArgument = FindTooltipCoordinateParameter(il, "Y");
            if (tooltipXArgument == null || tooltipYArgument == null)
            {
                global::SariaMod.SariaMod.Instance?.Logger.Error(
                    "Potion accessory tooltip hook could not uniquely bind the Int32 X/Y arguments; retaining vanilla positioning.");
                return;
            }

            int backgroundCallIndex = -1;
            for (int i = 0; i < il.Body.Instructions.Count; i++)
            {
                Instruction instruction = il.Body.Instructions[i];
                if (instruction.OpCode == OpCodes.Call
                    && instruction.Operand is MethodReference method
                    && method.Name == "DrawInvBG"
                    && method.DeclaringType.FullName == "Terraria.Utils")
                {
                    backgroundCallIndex = i;
                    break;
                }
            }

            if (backgroundCallIndex < 0)
            {
                global::SariaMod.SariaMod.Instance?.Logger.Error(
                    "Potion accessory tooltip positioning hook could not find the vanilla tooltip background draw.");
                return;
            }

            Instruction backgroundRectangleConstructor = null;
            for (int i = backgroundCallIndex - 1; i >= Math.Max(0, backgroundCallIndex - 16); i--)
            {
                Instruction instruction = il.Body.Instructions[i];
                if (instruction.OpCode == OpCodes.Newobj
                    && instruction.Operand is MethodReference constructor
                    && constructor.DeclaringType.FullName == typeof(Rectangle).FullName
                    && constructor.Parameters.Count == 4)
                {
                    backgroundRectangleConstructor = instruction;
                    break;
                }
            }

            Instruction positioningClampStart = null;
            VariableDefinition tooltipSize = null;
            int sizeSearchStart = Math.Max(0, backgroundCallIndex - 48);
            for (int i = backgroundCallIndex - 1; i >= sizeSearchStart; i--)
            {
                Instruction instruction = il.Body.Instructions[i];
                if (instruction.OpCode == OpCodes.Ldloc_S
                    && instruction.Operand is VariableDefinition variable
                    && variable.VariableType.FullName == typeof(Vector2).FullName
                    && i + 1 < il.Body.Instructions.Count
                    && il.Body.Instructions[i + 1].OpCode == OpCodes.Ldfld
                    && il.Body.Instructions[i + 1].Operand is FieldReference sizeField
                    && sizeField.Name == nameof(Vector2.X))
                {
                    tooltipSize = variable;
                    break;
                }
            }

            for (int i = 0; i < backgroundCallIndex; i++)
            {
                Instruction instruction = il.Body.Instructions[i];
                if (positioningClampStart == null
                    && instruction.OpCode == OpCodes.Ldsfld
                    && instruction.Operand is FieldReference screenWidthField
                    && screenWidthField.Name == "screenWidth"
                    && screenWidthField.DeclaringType.FullName == "Terraria.Main"
                    && i + 1 < il.Body.Instructions.Count
                    && il.Body.Instructions[i + 1].OpCode == OpCodes.Stloc_S)
                {
                    positioningClampStart = instruction;
                }
            }

            if (positioningClampStart == null || tooltipSize == null)
            {
                global::SariaMod.SariaMod.Instance?.Logger.Error(
                    "Potion accessory tooltip positioning hook could not find the vanilla screen-clamp point or measured tooltip bounds.");
                return;
            }

            global::SariaMod.SariaMod.Instance?.Logger.Info(
                $"Potion accessory tooltip binding: X=parameter[{tooltipXArgument.Index}]/{tooltipXArgument.Name}/{tooltipXArgument.ParameterType.Name}, Y=parameter[{tooltipYArgument.Index}]/{tooltipYArgument.Name}/{tooltipYArgument.ParameterType.Name}, hasThis={il.Method.HasThis}, bounds=V_{tooltipSize.Index}");

            ILCursor cursor = new ILCursor(il);
            cursor.Goto(positioningClampStart, MoveType.Before);
            cursor.Emit(OpCodes.Ldarg_S, tooltipXArgument);
            cursor.Emit(OpCodes.Ldarg_S, tooltipYArgument);
            cursor.Emit(OpCodes.Ldloc_S, tooltipSize);
            cursor.EmitDelegate<Func<int, int, Vector2, Vector2>>(CalculateSpecialTooltipPosition);
            cursor.Emit(OpCodes.Dup);
            cursor.Emit(
                OpCodes.Ldfld,
                il.Method.Module.ImportReference(typeof(Vector2).GetField(nameof(Vector2.Y))));
            cursor.Emit(OpCodes.Conv_I4);
            cursor.Emit(OpCodes.Starg_S, tooltipYArgument);
            cursor.Emit(
                OpCodes.Ldfld,
                il.Method.Module.ImportReference(typeof(Vector2).GetField(nameof(Vector2.X))));
            cursor.Emit(OpCodes.Conv_I4);
            cursor.Emit(OpCodes.Starg_S, tooltipXArgument);

            if (backgroundRectangleConstructor == null)
            {
                global::SariaMod.SariaMod.Instance?.Logger.Error(
                    "Potion accessory tooltip geometry diagnostics could not find the rectangle passed to the vanilla tooltip background draw.");
                return;
            }

            ILCursor geometryCursor = new ILCursor(il);
            geometryCursor.Goto(backgroundRectangleConstructor, MoveType.After);
            geometryCursor.Emit(OpCodes.Dup);
            geometryCursor.Emit(OpCodes.Ldarg_S, tooltipXArgument);
            geometryCursor.Emit(OpCodes.Ldarg_S, tooltipYArgument);
            geometryCursor.Emit(OpCodes.Ldloc_S, tooltipSize);
            geometryCursor.EmitDelegate<Action<Rectangle, int, int, Vector2>>(LogSpecialTooltipGeometry);
        }

        private static ParameterDefinition FindTooltipCoordinateParameter(ILContext il, string name)
        {
            ParameterDefinition result = null;
            foreach (ParameterDefinition parameter in il.Method.Parameters)
            {
                if (!string.Equals(parameter.Name, name, StringComparison.Ordinal))
                    continue;

                if (result != null || parameter.ParameterType.MetadataType != MetadataType.Int32)
                    return null;

                result = parameter;
            }

            return result;
        }

        private static void LogSpecialTooltipGeometry(
            Rectangle tooltipBackgroundBounds,
            int finalTooltipX,
            int finalTooltipY,
            Vector2 tooltipSize)
        {
            if (specialTooltipAnchorUpdate != Main.GameUpdateCount
                || Main.HoverItem == null
                || Main.HoverItem.type <= ItemID.None
                || (lastTooltipGeometryLogUpdate != ulong.MaxValue
                    && Main.GameUpdateCount - lastTooltipGeometryLogUpdate < 30))
            {
                return;
            }

            lastTooltipGeometryLogUpdate = Main.GameUpdateCount;
            Vector2 mouseUi = GetMouseUiPosition();
            bool hasHoveredSlotBounds = lastHoveredSpecialTooltipSlotUpdate == Main.GameUpdateCount
                && lastHoveredSpecialTooltipSlotItemType == Main.HoverItem.type;
            Rectangle hoveredSlotBounds = hasHoveredSlotBounds
                ? lastHoveredSpecialTooltipSlotBounds
                : Rectangle.Empty;
            string slotDetails = hasHoveredSlotBounds
                ? $"kind={lastHoveredSpecialTooltipSlotKind},context={lastHoveredSpecialTooltipSlotContext},slot={lastHoveredSpecialTooltipSlotIndex},item={lastHoveredSpecialTooltipSlotItemType},bounds={FormatRectangle(hoveredSlotBounds)},drawPosition=({lastHoveredSpecialTooltipSlotPosition.X:0.##},{lastHoveredSpecialTooltipSlotPosition.Y:0.##}),drawSize=({lastHoveredSpecialTooltipSlotSize.X:0.##},{lastHoveredSpecialTooltipSlotSize.Y:0.##}),inventoryScale={lastHoveredSpecialTooltipSlotScale:0.###}"
                : "kind=not-captured,bounds=(0,0,0,0)";
            bool tooltipOverlapsSlot = hasHoveredSlotBounds
                && tooltipBackgroundBounds.Intersects(hoveredSlotBounds);
            bool argumentsMatchBackground = tooltipBackgroundBounds.X == finalTooltipX - 14
                && tooltipBackgroundBounds.Y == finalTooltipY - 9;
            Guid loadedAssemblyId = typeof(PotionAccessoryUISystem).Assembly.ManifestModule.ModuleVersionId;

            global::SariaMod.SariaMod.Instance?.Logger.Info(
                $"Potion accessory tooltip geometry: buildMvid={loadedAssemblyId},update={Main.GameUpdateCount},coordinateSpace=UI-layer-before-matrix,tooltipItem={Main.HoverItem.type},finalTooltipArgs=({finalTooltipX},{finalTooltipY}),measuredTooltipSize=({tooltipSize.X:0.##},{tooltipSize.Y:0.##}),actualBackground={FormatRectangle(tooltipBackgroundBounds)},argumentsMatchBackground={argumentsMatchBackground},hoveredSlot=[{slotDetails}],overlapsHoveredSlot={tooltipOverlapsSlot},mouseUI=({mouseUi.X:0.##},{mouseUi.Y:0.##}),mouseRaw=({Main.mouseX},{Main.mouseY}),mouseInput=({PlayerInput.MouseX},{PlayerInput.MouseY}),uiMatrixScale=({Main.UIScaleMatrix.M11:0.###},{Main.UIScaleMatrix.M22:0.###}),screen=({Main.screenWidth},{Main.screenHeight})");
        }

        private static string FormatRectangle(Rectangle rectangle)
        {
            return $"({rectangle.X},{rectangle.Y},{rectangle.Width},{rectangle.Height})";
        }

        private static Vector2 CalculateSpecialTooltipPosition(int vanillaX, int vanillaY, Vector2 tooltipSize)
        {
            if (specialTooltipAnchorUpdate != Main.GameUpdateCount
                || Main.HoverItem == null
                || Main.HoverItem.type <= ItemID.None)
            {
                return new Vector2(vanillaX, vanillaY);
            }

            Vector2 mouseUi = GetMouseUiPosition();
            Rectangle hoveredSlot = lastHoveredSpecialTooltipSlotUpdate == Main.GameUpdateCount
                && lastHoveredSpecialTooltipSlotItemType == Main.HoverItem.type
                ? lastHoveredSpecialTooltipSlotBounds
                : Rectangle.Empty;
            Vector2 textPosition = CalculateTooltipTextPosition(
                mouseUi, tooltipSize, new Point(Main.screenWidth, Main.screenHeight), hoveredSlot,
                out string placement);

            LogSpecialTooltipPosition(
                placement,
                vanillaX,
                vanillaY,
                (int)mouseUi.X,
                (int)mouseUi.Y,
                (int)textPosition.X,
                (int)textPosition.Y,
                (int)tooltipSize.X,
                (int)tooltipSize.Y);

            return textPosition;
        }

        private static Vector2 CalculateTooltipTextPosition(
            Vector2 mouseUi,
            Vector2 tooltipSize,
            Point screenSize,
            Rectangle hoveredSlot,
            out string placement)
        {
            const int cursorGap = 8;
            const int screenMargin = 4;
            // These are the measured DrawInvBG margins, not reconstructed cursor offsets.
            const int backgroundLeftMargin = 14;
            const int backgroundTopMargin = 9;
            int cardWidth = (int)tooltipSize.X + 28;
            int cardHeight = (int)tooltipSize.Y + 13;
            Point mouse = new Point((int)Math.Floor(mouseUi.X), (int)Math.Floor(mouseUi.Y));
            bool hasSlot = hoveredSlot.Contains(mouse);
            // A fixed clearance preserves movement on both axes while clearing the whole slot.
            int horizontalGap = cursorGap + (hasSlot ? hoveredSlot.Width : 0);
            int verticalGap = cursorGap;
            int backgroundX = mouse.X - horizontalGap - cardWidth;
            int backgroundY = mouse.Y - verticalGap - cardHeight;
            string side = "left";
            string verticalSide = "above";

            if (backgroundX < screenMargin)
            {
                int rightX = mouse.X + horizontalGap;
                if (rightX + cardWidth <= screenSize.X - screenMargin)
                {
                    backgroundX = rightX;
                    side = "right";
                }
                else
                {
                    // If neither horizontal side fits, clear the whole slot vertically instead.
                    verticalGap += hasSlot ? hoveredSlot.Height : 0;
                    backgroundY = mouse.Y - verticalGap - cardHeight;
                    side = "vertical-clearance";
                }
            }

            if (backgroundY < screenMargin
                && mouse.Y + verticalGap + cardHeight <= screenSize.Y - screenMargin)
            {
                backgroundY = mouse.Y + verticalGap;
                verticalSide = "below";
            }

            int clampedX = Math.Clamp(backgroundX, screenMargin,
                Math.Max(screenMargin, screenSize.X - cardWidth - screenMargin));
            int clampedY = Math.Clamp(backgroundY, screenMargin,
                Math.Max(screenMargin, screenSize.Y - cardHeight - screenMargin));
            placement = verticalSide + "-" + side;
            if (clampedX != backgroundX || clampedY != backgroundY)
                placement += "/viewport-clamped";

            return new Vector2(clampedX + backgroundLeftMargin, clampedY + backgroundTopMargin);
        }

        private static void LogSpecialTooltipPosition(
            string placement,
            int vanillaX,
            int vanillaY,
            int cursorX,
            int cursorY,
            int tooltipX,
            int tooltipY,
            int tooltipWidth,
            int tooltipHeight)
        {
            if (lastTooltipPositionLogUpdate != ulong.MaxValue
                && Main.GameUpdateCount - lastTooltipPositionLogUpdate < 60)
            {
                return;
            }

            lastTooltipPositionLogUpdate = Main.GameUpdateCount;
            global::SariaMod.SariaMod.Instance?.Logger.Info(
                $"Potion accessory tooltip position: placement={placement}, item={Main.HoverItem?.type ?? ItemID.None}, mouse=({Main.mouseX},{Main.mouseY}), vanilla=({vanillaX},{vanillaY}), cursorAnchor=({cursorX},{cursorY}), target=({tooltipX},{tooltipY}), size=({tooltipWidth},{tooltipHeight}), screen=({Main.screenWidth},{Main.screenHeight}), update={Main.GameUpdateCount}");
        }

        private static void MarkMouseInterface()
        {
            Player player = Main.LocalPlayer;
            if (player != null && player.active)
                player.mouseInterface = true;
        }

        private static void LogRightClickRoute(string route, PotionAccessoryBase accessory, int context)
        {
            if (!Main.mouseRight
                || (lastRightClickRouteLogUpdate != ulong.MaxValue
                    && Main.GameUpdateCount - lastRightClickRouteLogUpdate < 30))
            {
                return;
            }

            lastRightClickRouteLogUpdate = Main.GameUpdateCount;
            global::SariaMod.SariaMod.Instance?.Logger.Info(
                $"Potion accessory right-click route: route={route}, tier={accessory.Tier}, context={context}, pressedEdge={Main.mouseRightRelease}, update={Main.GameUpdateCount}");
        }
    }
}
