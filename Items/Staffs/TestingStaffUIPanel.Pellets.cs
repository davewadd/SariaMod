using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace SariaMod.Items.Strange
{
    public partial class TestingStaffUIPanel
    {
        private const int PelletOptionsHeight = 72;

        private static bool HandlePelletOptions(Rectangle bounds, Point mouse)
        {
            if (FieldRow(bounds, 0).Contains(mouse))
                TestingStaffPelletOptions.KeepOnScreen = !TestingStaffPelletOptions.KeepOnScreen;
            return true;
        }

        private static void DrawPelletOptions(SpriteBatch batch, Rectangle bounds, Point mouse)
        {
            DrawRectangle(batch, bounds, PanelBackground, PanelBorder);
            DrawCenteredText(batch, "Locator Pellet test", new Rectangle(bounds.X, bounds.Y, bounds.Width, 22), TitleColor, .68f);
            Rectangle toggle = FieldRow(bounds, 0);
            bool on = TestingStaffPelletOptions.KeepOnScreen;
            DrawRectangle(batch, toggle, on ? SelectedBackground : toggle.Contains(mouse) ? ButtonHover : ButtonBackground,
                on ? SelectedBorder : PanelBorder);
            DrawCenteredText(batch, on ? "Keep on screen: ON" : "Keep on screen: OFF", toggle, LabelColor, .55f);
            DrawCenteredText(batch, "Staff pellets bounce at your screen edge.",
                new Rectangle(bounds.X + 4, bounds.Bottom - 23, bounds.Width - 8, 18), MutedColor, .48f);
        }
    }
}
