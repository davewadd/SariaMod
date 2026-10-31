using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Netcode;
using Terraria;
using Terraria.Audio;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class TestingStaffUIPanel
    {
        private const int SariaOptionsHeight = 120;

        // Row 0: Sentry / Attack / Stand / Follow. Row 1: attached player (multiplayer). Row 2: Remove all.
        private static bool HandleSariaOptions(Rectangle bounds, Point mouse)
        {
            if (FieldRow(bounds, 0).Contains(mouse))
            {
                TestingStaffSariaOptions.CycleMode();
                SoundEngine.PlaySound(SoundID.MenuTick);
            }
            Rectangle player = FieldRow(bounds, 1);
            int direction = FieldMinus(player).Contains(mouse) ? -1 : FieldPlus(player).Contains(mouse) ? 1 : 0;
            if (direction != 0 && Main.netMode == NetmodeID.MultiplayerClient)
            {
                TestingStaffSariaOptions.CycleAttachedPlayer(direction);
                SoundEngine.PlaySound(SoundID.MenuTick);
            }
            if (FieldRow(bounds, 2).Contains(mouse))
            {
                TestSariaNetworking.RequestRemoveAll();
                SoundEngine.PlaySound(SoundID.MenuClose);
            }
            return true;
        }

        private static void DrawSariaOptions(SpriteBatch batch, Rectangle bounds, Point mouse)
        {
            DrawRectangle(batch, bounds, PanelBackground, PanelBorder);
            DrawCenteredText(batch, "Test Saria", new Rectangle(bounds.X, bounds.Y, bounds.Width, 22), TitleColor, .68f);

            Rectangle mode = FieldRow(bounds, 0);
            DrawRectangle(batch, mode, mode.Contains(mouse) ? ButtonHover : ButtonBackground, PanelBorder);
            DrawCenteredText(batch, TestingStaffSariaOptions.Mode switch
            {
                TestSariaMode.Sentry => "Mode: Sentry (attacks on her own)",
                TestSariaMode.Attack => "Mode: Attack (owner holds HealBall)",
                TestSariaMode.Stand => "Mode: Stand (never attacks)",
                _ => "Mode: Follow (follows in a line)",
            }, mode, LabelColor, .55f);

            Rectangle row = FieldRow(bounds, 1), minus = FieldMinus(row), plus = FieldPlus(row);
            bool multiplayer = Main.netMode == NetmodeID.MultiplayerClient;
            int attached = TestingStaffSariaOptions.AttachedPlayer;
            string name = attached == Main.myPlayer ? "You" : Main.player[attached].name;
            DrawCenteredText(batch, "Attached to", new Rectangle(row.X, row.Y, 146, row.Height), LabelColor, .57f);
            if (multiplayer)
            {
                DrawButton(batch, minus, "<", minus.Contains(mouse));
                DrawButton(batch, plus, ">", plus.Contains(mouse));
            }
            DrawCenteredText(batch, name, new Rectangle(minus.Right, row.Y, plus.Left - minus.Right, row.Height),
                multiplayer ? ValueColor : MutedColor, .57f);

            DrawFieldButton(batch, FieldRow(bounds, 2), "Remove all test Sarias", mouse);
            DrawCenteredText(batch, multiplayer ? "Click world to place. The attached player owns her."
                : "Click world to place. Not limited by your Saria.",
                new Rectangle(bounds.X + 4, bounds.Bottom - 23, bounds.Width - 8, 18), MutedColor, .48f);
        }
    }
}
