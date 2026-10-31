using SariaMod.Items.zTalking;
using Terraria;

namespace SariaMod
{
    public partial class FairyPlayer
    {
        private bool meterBarUiPressConsumed;

        private void CaptureMeterBarUiInput()
        {
            if (Main.myPlayer != Player.whoAmI) return;
            bool capturesMouse = SariaUISystem.BlocksMeterBarMouse;
            bool mouseDown = Main.mouseLeft || Main.mouseRight || Main.mouseMiddle;
            if (capturesMouse && mouseDown) meterBarUiPressConsumed = true;
            bool block = capturesMouse || meterBarUiPressConsumed;
            if (!mouseDown) meterBarUiPressConsumed = false;
            if (!block) return;

            Player.mouseInterface = true;
            Player.controlUseItem = false;
            Player.controlUseTile = false;
            Player.channel = false;
        }
    }
}
