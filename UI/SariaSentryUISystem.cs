using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SariaMod.Items.Bands;
using SariaMod.Items.Strange;
using SariaMod.Items.zTalking;
using SariaMod.Netcode;
using Terraria;
using Terraria.GameInput;
using Terraria.Graphics.Capture;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod.UI
{
    public sealed class SariaSentryUISystem : ModSystem
    {
        internal sealed class Entry
        {
            internal Projectile Projectile;
            internal int Identity;
            internal ulong SpawnOrder;
            internal string BindingId;
            internal SariaSentryAttribute Definition;
        }

        internal static readonly List<Entry> Entries = new();
        private static readonly List<Entry> EntryPool = new();
        private static SariaSentryUIPanel panel;
        private UserInterface userInterface;
        private KeyboardState previousKeyboard;
        private bool waitingForBindingRelease;
        private static bool keyboardCaptured;
        internal static bool Visible { get; private set; }
        private static bool CanShowPanel => Visible && !Main.gameMenu && !Main.hideUI && !OtherInterfaceOpen;
        internal static bool ShowMapMarkers => CanShowPanel
            && Main.LocalPlayer.active && panel?.IsCollapsed == false;
        public static bool BlocksKeyboard => CanShowPanel && (keyboardCaptured || panel?.IsBindingKey == true);
        public static bool BlocksMouse => !Main.gameMenu && (!Main.gamePaused || Main.mapFullscreen) && Main.hasFocus
            && CanShowPanel && (BlocksKeyboard || panel?.CapturesMouse == true);

        internal static bool TryGetHeaderBounds(out Rectangle bounds)
        {
            bounds = default;
            if (Main.dedServ || !CanShowPanel || panel == null) return false;
            panel.PrepareLayout();
            bounds = panel.HeaderBounds;
            return true;
        }

        private static bool OtherInterfaceOpen
        {
            get
            {
                if (Performance.TrainingDimensionOverlay.IsOpen || Main.ingameOptionsWindow || Main.inFancyUI || Main.InGameUI?.CurrentState != null
                    || Main.drawingPlayerChat || Main.editSign || Main.editChest
                    || PlayerInput.WritingText || Main.blockInput || CaptureManager.Instance.Active)
                    return true;

                // The fullscreen map replaces ordinary panels and keeps its sentry controls.
                if (Main.mapFullscreen) return false;

                Player player = Main.LocalPlayer;
                return Main.playerInventory || Main.npcShop > 0 || player.chest != -1
                    || player.talkNPC >= 0 || player.sign >= 0 || player.tileEntityAnchor.InUse
                    || Main.hairWindow || Main.clothesWindow || Main.InGuideCraftMenu || Main.InReforgeMenu
                    || SariaUISystem.IsDialogueActive || DialogueEditorUISystem.IsEditorActive
                    || PotionAccessoryUISystem.IsOpen || DerpyRodUISystem.IsOpen
                    || FeelingRodUISystem.IsOpen || TestingStaffUISystem.IsOpen
                    || Performance.UI.PerformanceProfilerUIPanel.IsPanelOpen
                    || Diagnostics.NetworkProfilerUISystem.PacketInspectorEnabled
                    || (SariaDebugUISystem.DebugEnabled && player.GetModPlayer<FairyPlayer>().DebugPanelOpen);
            }
        }

        internal static bool CapturesPointer
        {
            get
            {
                if (Main.dedServ || !CanShowPanel || !Main.hasFocus
                    || panel == null || !Main.LocalPlayer.active) return false;
                panel.PrepareLayout();
                return SariaSentryInputCapture.SentryHasMaskedPointer || panel.CapturesMouse;
            }
        }

        public override void Load()
        {
            if (Main.dedServ) return;
            panel = new SariaSentryUIPanel();
            panel.Activate();
            userInterface = new UserInterface();
            userInterface.SetState(panel);
        }

        public override void OnWorldLoad()
        {
            Reset();
            SariaSentryGlobalProjectile.ResetWorld();
        }

        public override void OnWorldUnload() => Reset();

        private void Reset()
        {
            SariaSentryTooltip.Clear();
            Entries.Clear();
            EntryPool.Clear();
            Visible = false;
            keyboardCaptured = false;
            waitingForBindingRelease = false;
            previousKeyboard = Main.keyState;
            panel?.Reset();
        }

        public override void Unload()
        {
            Reset();
            panel = null;
            userInterface = null;
        }

        private static void RefreshEntries()
        {
            Entries.Clear();
            bool hasSaria = false;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (!projectile.active || projectile.owner != Main.myPlayer) continue;
                if (projectile.ModProjectile is Saria) hasSaria = true;
                SariaSentryAttribute definition = SariaSentryGlobalProjectile.GetDefinition(projectile);
                if (definition == null) continue;
                if (Entries.Count == EntryPool.Count) EntryPool.Add(new Entry());
                Entry entry = EntryPool[Entries.Count];
                entry.Projectile = projectile;
                entry.Identity = projectile.identity;
                entry.SpawnOrder = SariaSentryGlobalProjectile.GetSpawnOrder(projectile);
                entry.BindingId = SariaSentryGlobalProjectile.GetBindingId(projectile);
                entry.Definition = definition;
                Entries.Add(entry);
            }
            Entries.Sort((left, right) => left.SpawnOrder.CompareTo(right.SpawnOrder));
            for (int i = Entries.Count; i < EntryPool.Count; i++)
            {
                EntryPool[i].Projectile = null;
                EntryPool[i].Definition = null;
                EntryPool[i].BindingId = null;
            }
            Visible = !Main.LocalPlayer.dead && (hasSaria || Entries.Count > 0);
        }

        public override void PostUpdateInput()
        {
            if (Main.dedServ || panel == null) return;
            SariaSentryTooltip.Clear();
            KeyboardState keyboard = Main.keyState;
            keyboardCaptured = false;
            if (Main.gameMenu || !Main.LocalPlayer.active)
            {
                Visible = false;
                waitingForBindingRelease = false;
                panel.Reset();
                previousKeyboard = keyboard;
                return;
            }

            RefreshEntries();
            PreparePanelState();
            if (OtherInterfaceOpen)
            {
                waitingForBindingRelease = false;
                panel.Hide();
                previousKeyboard = keyboard;
                return;
            }
            if (!Visible)
            {
                waitingForBindingRelease = false;
                panel.Hide();
                // Existing dismissal shortcuts also work while the panel is hidden.
                if (Entries.Count == 0)
                {
                    previousKeyboard = keyboard;
                    return;
                }
            }
            bool mayUseShortcuts = (!Main.gamePaused || Main.mapFullscreen) && Main.hasFocus && !Main.drawingPlayerChat
                && !Main.editSign && !Main.editChest && !PlayerInput.WritingText
                && !Main.blockInput && (!SariaUISystem.IsDialogueActive || Main.mapFullscreen);
            if (!mayUseShortcuts)
            {
                panel.CancelInteractions();
                previousKeyboard = keyboard;
                return;
            }

            if (SariaSentryInputCapture.BlocksLayerInput(SariaSentryInputCapture.LayerName))
            {
                panel.CancelInteractions();
                waitingForBindingRelease = false;
                previousKeyboard = keyboard;
                return;
            }
            bool wasBinding = panel.IsBindingKey;
            if (Visible) panel.ProcessMouseInput();
            if (Main.mapFullscreen && CapturesPointer)
                PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = 0;
            keyboardCaptured = wasBinding || panel.IsBindingKey || waitingForBindingRelease;
            if (keyboardCaptured)
            {
                panel.ProcessBindingInput(keyboard, previousKeyboard);
                if (wasBinding && !panel.IsBindingKey) waitingForBindingRelease = true;
                if (waitingForBindingRelease && keyboard.GetPressedKeys().Length == 0) waitingForBindingRelease = false;
                // Capture mapped game actions as well as Saria's own raw controls.
                // Keep swallowing the assigned key until it is released.
                ClearTriggers(PlayerInput.Triggers.Current);
                ClearTriggers(PlayerInput.Triggers.JustPressed);
                ClearTriggers(PlayerInput.Triggers.JustReleased);
            }
            else
            {
                if (CanShowPanel && SariaSentryKeybinds.TogglePanel?.JustPressed == true)
                {
                    panel.ToggleCollapsed();
                    previousKeyboard = keyboard;
                    return;
                }
                SariaSentryPlayer settings = Main.LocalPlayer.GetModPlayer<SariaSentryPlayer>();
                foreach (Entry entry in Entries)
                {
                    Keys key = settings.GetBinding(entry.BindingId);
                    if (key != Keys.None && keyboard.IsKeyDown(key) && previousKeyboard.IsKeyUp(key))
                        Dismiss(entry);
                }
            }
            previousKeyboard = keyboard;
        }

        private static void ClearTriggers(TriggersSet triggers)
        {
            foreach (string action in triggers.KeyStatus.Keys.ToArray())
                triggers.KeyStatus[action] = false;
        }

        internal static bool IsCurrent(Entry entry)
        {
            Projectile projectile = entry?.Projectile;
            return projectile != null && projectile.active && projectile.identity == entry.Identity
                && projectile.ModProjectile?.FullName == entry.BindingId
                && SariaSentryGlobalProjectile.GetSpawnOrder(projectile) == entry.SpawnOrder;
        }

        internal static void Dismiss(Entry entry)
        {
            // A stale UI row must never act on a projectile that reused its slot.
            if (IsCurrent(entry)) SariaSentryDismissal.Dismiss(entry.Projectile);
        }

        public static bool CanBind(Keys key) => key != Keys.None && key != Keys.Escape
            && key != Keys.Back && key != Keys.Delete && key != Keys.Enter && key != Keys.Tab
            && key != Keys.LeftWindows && key != Keys.RightWindows && key != Keys.Apps
            && key != Keys.LeftShift && key != Keys.RightShift && key != Keys.LeftControl
            && key != Keys.RightControl && key != Keys.LeftAlt && key != Keys.RightAlt;

        public override void UpdateUI(GameTime gameTime)
        {
            if (panel != null && !Main.gameMenu && Main.LocalPlayer.active)
                PreparePanelState();
            if (CanShowPanel)
            {
                userInterface?.Update(gameTime);
            }
            else
            {
                panel?.Hide();
                keyboardCaptured = false;
                waitingForBindingRelease = false;
            }
        }

        private static void PreparePanelState()
        {
            panel.PrepareLayout();
            panel.SetMapOpen(Main.mapFullscreen && Visible);
        }

        public override void PostDrawFullscreenMap(ref string mouseText)
        {
            if (!CanShowPanel || userInterface == null) return;
            bool panelHasPointer = CapturesPointer;
            string previousHoverText = Main.hoverItemName;
            if (panelHasPointer) Main.hoverItemName = string.Empty;

            // Fullscreen maps bypass normal interface layers. This hook runs
            // after the map and its icons, before its cursor and hover text.
            SpriteBatch spriteBatch = Main.spriteBatch;
            Rectangle previousClip = spriteBatch.GraphicsDevice.ScissorRectangle;
            spriteBatch.End();
            spriteBatch.GraphicsDevice.ScissorRectangle = spriteBatch.GraphicsDevice.Viewport.Bounds;
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullCounterClockwise, null, Main.UIScaleMatrix);
            try
            {
                userInterface.Draw(spriteBatch, new GameTime());
                if (panelHasPointer) mouseText = Main.hoverItemName;
                if (!string.IsNullOrEmpty(mouseText)) SariaSentryTooltip.Clear();
                SariaSentryTooltip.Draw(spriteBatch);
            }
            finally
            {
                Main.hoverItemName = previousHoverText;
                spriteBatch.End();
                spriteBatch.GraphicsDevice.ScissorRectangle = previousClip;
                spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.SamplerStateForCursor,
                    DepthStencilState.None, RasterizerState.CullCounterClockwise, null, Main.UIScaleMatrix);
            }
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Main.dedServ) return;
            int index = layers.FindIndex(layer => layer.Name == "Vanilla: Mouse Text");
            if (index < 0) return;
            layers.Insert(index, new LegacyGameInterfaceLayer(SariaSentryInputCapture.LayerName, () =>
            {
                if (CanShowPanel && !Main.mapFullscreen)
                {
                    userInterface?.Draw(Main.spriteBatch, new GameTime());
                    SariaSentryTooltip.Draw(Main.spriteBatch);
                }
                return true;
            }, InterfaceScaleType.UI));
            SariaSentryInputCapture.RegisterLayers(layers);
        }
    }
}
