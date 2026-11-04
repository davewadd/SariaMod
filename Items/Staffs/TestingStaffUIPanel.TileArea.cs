using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria.Audio;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class TestingStaffUIPanel
    {
        private const int TileAreaOptionsHeight = 95;

        // Row 0: the tile effect checkboxes, its own choice and not the barriers'.
        // Row 1: whether the area is on. The staff itself turns it on and off.
        private static bool HandleTileAreaOptions(Rectangle bounds, Point mouse)
        {
            if (FlipTileEffect(FieldRow(bounds, 0), mouse, ref TestingStaffTileArea.TileEffects))
                SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        private static void DrawTileAreaOptions(SpriteBatch batch, Rectangle bounds, Point mouse)
        {
            DrawRectangle(batch, bounds, PanelBackground, PanelBorder);
            DrawCenteredText(batch, "Tile effect area", new Rectangle(bounds.X, bounds.Y, bounds.Width, 22), TitleColor, .68f);
            DrawTileEffectRow(batch, FieldRow(bounds, 0), mouse, TestingStaffTileArea.TileEffects);
            DrawCenteredText(batch, TestingStaffTileArea.IsOn ? "Area: on" : "Area: off", FieldRow(bounds, 1),
                TestingStaffTileArea.IsOn ? ValueColor : MutedColor, .57f);
            DrawCenteredText(batch, "Use the staff to turn it on or off. It covers past your screen.",
                new Rectangle(bounds.X + 4, bounds.Bottom - 23, bounds.Width - 8, 18), MutedColor, .48f);
        }
    }
}
