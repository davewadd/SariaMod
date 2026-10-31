using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameInput;
using Terraria.ModLoader;
using Terraria.UI;
using SariaMod.Items.zTalking;

namespace SariaMod.UI
{
    public sealed class SariaSentryInputCapture : ModSystem
    {
        internal const string LayerName = "SariaMod: Saria Sentries";
        private const int MaskedMouseCoordinate = -1000000;
        private static List<GameInterfaceLayer> interfaceLayers;
        private static GameInterfaceLayer currentLayer;
        private static ConditionalWeakTable<UserInterface, InterfaceOwner> interfaceOwners = new();
        private static int maskDepth;
        internal static bool IsMaskingMouse => maskDepth > 0;
        internal static bool SentryHasMaskedPointer { get; private set; }

        private sealed class InterfaceOwner
        {
            internal string LayerName;
        }

        public override void Load()
        {
            if (Main.dedServ) return;
            On.Terraria.UI.GameInterfaceLayer.Draw += DrawLayer;
            On.Terraria.UI.UserInterface.Update += UpdateInterface;
            On.Terraria.UI.UserInterface.Draw += DrawInterface;
            On.Terraria.GameInput.PlayerInput.SetZoom_UI += SetZoomUI;
            On.Terraria.GameInput.PlayerInput.SetZoom_World += SetZoomWorld;
            On.Terraria.GameInput.PlayerInput.SetZoom_Unscaled += SetZoomUnscaled;
            On.Terraria.GameInput.PlayerInput.SetZoom_MouseInWorld += SetZoomMouseInWorld;
        }

        public override void Unload()
        {
            if (!Main.dedServ)
            {
                On.Terraria.UI.GameInterfaceLayer.Draw -= DrawLayer;
                On.Terraria.UI.UserInterface.Update -= UpdateInterface;
                On.Terraria.UI.UserInterface.Draw -= DrawInterface;
                On.Terraria.GameInput.PlayerInput.SetZoom_UI -= SetZoomUI;
                On.Terraria.GameInput.PlayerInput.SetZoom_World -= SetZoomWorld;
                On.Terraria.GameInput.PlayerInput.SetZoom_Unscaled -= SetZoomUnscaled;
                On.Terraria.GameInput.PlayerInput.SetZoom_MouseInWorld -= SetZoomMouseInWorld;
            }
            interfaceLayers = null;
            currentLayer = null;
            interfaceOwners = new();
            maskDepth = 0;
            SentryHasMaskedPointer = false;
        }

        internal static void RegisterLayers(List<GameInterfaceLayer> layers) => interfaceLayers = layers;

        internal static bool BlocksLayerInput(string layerName)
        {
            if (maskDepth > 0) return true;
            if (IsBelowPanel(layerName, Performance.TrainingDimensionOverlay.LayerName)
                && Performance.TrainingDimensionOverlay.BlocksMouse)
                return true;
            return IsBelowSentries(layerName) && SariaSentryUISystem.CapturesPointer;
        }

        private static bool IsBelowSentries(string layerName)
            => IsBelowPanel(layerName, LayerName);

        private static bool IsBelowPanel(string layerName, string panelLayer)
        {
            if (layerName == panelLayer) return false;
            if (layerName == "Vanilla: Mouse Text" || layerName == "Vanilla: Cursor") return false;
            int sentryIndex = interfaceLayers?.FindIndex(layer => layer.Name == panelLayer) ?? -1;
            int otherIndex = interfaceLayers?.FindIndex(layer => layer.Name == layerName) ?? -1;
            return sentryIndex < 0 || otherIndex < 0 || otherIndex < sentryIndex;
        }

        private static bool DrawLayer(On.Terraria.UI.GameInterfaceLayer.orig_Draw orig, GameInterfaceLayer self)
        {
            GameInterfaceLayer previousLayer = currentLayer;
            currentLayer = self;
            try
            {
                if (!BlocksLayerInput(self.Name)) return orig(self);
                using (MaskMouse()) return orig(self);
            }
            finally
            {
                currentLayer = previousLayer;
            }
        }

        private static void DrawInterface(On.Terraria.UI.UserInterface.orig_Draw orig, UserInterface self,
            SpriteBatch spriteBatch, GameTime time)
        {
            if (currentLayer != null)
                interfaceOwners.GetOrCreateValue(self).LayerName = currentLayer.Name;
            orig(self, spriteBatch, time);
        }

        private static void UpdateInterface(On.Terraria.UI.UserInterface.orig_Update orig, UserInterface self,
            GameTime time)
        {
            if (Performance.TrainingDimensionOverlay.BlocksMouse && maskDepth == 0
                && (!interfaceOwners.TryGetValue(self, out InterfaceOwner trainingOwner)
                    || IsBelowPanel(trainingOwner.LayerName, Performance.TrainingDimensionOverlay.LayerName)))
            {
                using (MaskMouse()) orig(self, time);
                return;
            }
            if (self.CurrentState is SariaSentryUIPanel
                || (self.CurrentState is MeterBarUIState meterBar && meterBar.IsDragging) || maskDepth > 0
                || (interfaceOwners.TryGetValue(self, out InterfaceOwner owner) && !IsBelowSentries(owner.LayerName))
                || !SariaSentryUISystem.CapturesPointer)
            {
                orig(self, time);
                return;
            }
            using (MaskMouse()) orig(self, time);
        }

        // Layer.Draw rebuilds Main's pointer from private native input in SetZoom before it draws.
        private static void SetZoomUI(On.Terraria.GameInput.PlayerInput.orig_SetZoom_UI orig)
        {
            orig();
            ReapplyMask();
        }

        private static void SetZoomWorld(On.Terraria.GameInput.PlayerInput.orig_SetZoom_World orig)
        {
            orig();
            ReapplyMask();
        }

        private static void SetZoomUnscaled(On.Terraria.GameInput.PlayerInput.orig_SetZoom_Unscaled orig)
        {
            orig();
            ReapplyMask();
        }

        private static void SetZoomMouseInWorld(On.Terraria.GameInput.PlayerInput.orig_SetZoom_MouseInWorld orig)
        {
            orig();
            ReapplyMask();
        }

        private static void ReapplyMask()
        {
            if (maskDepth == 0) return;
            Main.mouseX = Main.mouseY = Main.lastMouseX = Main.lastMouseY = MaskedMouseCoordinate;
            PlayerInput.MouseX = PlayerInput.MouseY = MaskedMouseCoordinate;
            PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = 0;
        }

        internal static MouseMask MaskMouse() => new MouseMask(true);

        internal readonly struct MouseMask : IDisposable
        {
            private readonly int mouseX, mouseY, lastMouseX, lastMouseY;
            private readonly int rawMouseX, rawMouseY, wheel, uiWheel;

            internal MouseMask(bool capture)
            {
                mouseX = Main.mouseX;
                mouseY = Main.mouseY;
                lastMouseX = Main.lastMouseX;
                lastMouseY = Main.lastMouseY;
                rawMouseX = PlayerInput.MouseX;
                rawMouseY = PlayerInput.MouseY;
                wheel = PlayerInput.ScrollWheelDelta;
                uiWheel = PlayerInput.ScrollWheelDeltaForUI;
                if (maskDepth == 0) SentryHasMaskedPointer = SariaSentryUISystem.CapturesPointer;
                maskDepth++;
                ReapplyMask();
            }

            public void Dispose()
            {
                Main.mouseX = mouseX;
                Main.mouseY = mouseY;
                Main.lastMouseX = lastMouseX;
                Main.lastMouseY = lastMouseY;
                PlayerInput.MouseX = rawMouseX;
                PlayerInput.MouseY = rawMouseY;
                PlayerInput.ScrollWheelDelta = wheel;
                PlayerInput.ScrollWheelDeltaForUI = uiWheel;
                maskDepth--;
                if (maskDepth == 0) SentryHasMaskedPointer = false;
            }
        }
    }
}
