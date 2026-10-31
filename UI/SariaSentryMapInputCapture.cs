using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using Terraria.ModLoader;

namespace SariaMod.UI
{
    public sealed class SariaSentryMapInputCapture : ModSystem
    {
        public override void Load()
        {
            if (!Main.dedServ) On.Terraria.Main.DrawMap += DrawMap;
        }

        public override void Unload()
        {
            if (!Main.dedServ) On.Terraria.Main.DrawMap -= DrawMap;
        }

        private static void DrawMap(On.Terraria.Main.orig_DrawMap orig, Main self, GameTime time)
        {
            if (!Main.mapFullscreen || !SariaSentryUISystem.CapturesPointer)
            {
                orig(self, time);
                return;
            }

            bool left = Main.mouseLeft, right = Main.mouseRight;
            bool leftRelease = Main.mouseLeftRelease, rightRelease = Main.mouseRightRelease;
            int wheel = PlayerInput.ScrollWheelDelta, uiWheel = PlayerInput.ScrollWheelDeltaForUI;
            // DrawMap handles dragging, pings, and icon clicks outside the normal
            // UI layer input routing. Only mask those actions during map drawing;
            // retain pointer coordinates for the panel, cursor, and hover text.
            Main.mouseLeft = Main.mouseRight = false;
            Main.mouseLeftRelease = Main.mouseRightRelease = false;
            Main.grabMapX = Main.mouseX;
            Main.grabMapY = Main.mouseY;
            PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = 0;
            try
            {
                orig(self, time);
            }
            finally
            {
                Main.mouseLeft = left;
                Main.mouseRight = right;
                Main.mouseLeftRelease = leftRelease;
                Main.mouseRightRelease = rightRelease;
                PlayerInput.ScrollWheelDelta = wheel;
                PlayerInput.ScrollWheelDeltaForUI = uiWheel;
            }
        }
    }
}
