using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SariaMod.Netcode;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class TestingStaffUIPanel
    {
        private bool HandleSceneOptions(Rectangle bounds, Point mouse)
        {
            bool shift = Main.keyState.IsKeyDown(Keys.LeftShift) || Main.keyState.IsKeyDown(Keys.RightShift);
            bool control = Main.keyState.IsKeyDown(Keys.LeftControl) || Main.keyState.IsKeyDown(Keys.RightControl);
            for (int i = 0; i < 6; i++)
            {
                Rectangle row = FieldRow(bounds, i);
                int direction = FieldMinus(row).Contains(mouse) ? -1 : FieldPlus(row).Contains(mouse) ? 1 : 0;
                if (direction == 0) continue;
                int step = direction * (control ? 100 : shift ? 10 : 1);
                if (i == 0) TestingStaffSceneOptions.Water = Math.Clamp(TestingStaffSceneOptions.Water + step, 0, 999);
                if (i == 1) TestingStaffSceneOptions.Fields = Math.Clamp(TestingStaffSceneOptions.Fields + step, 0, 999);
                if (i == 2) TestingStaffSceneOptions.Rova = Math.Clamp(TestingStaffSceneOptions.Rova + step, 0, 999);
                if (i == 3) TestingStaffFieldOptions.Spirits = Math.Clamp(TestingStaffFieldOptions.Spirits + step, 0,
                    TestingStaffSceneOptions.Fields == 0 ? 0 : PsychicFieldAuthority.TestSpiritCapacity(TestingStaffSceneOptions.Fields));
                if (i == 4) TestingStaffFieldOptions.Team = (byte)((TestingStaffFieldOptions.Team + direction + 6) % 6);
                if (i == 5) TestingStaffFieldOptions.Spacing = Math.Clamp(TestingStaffFieldOptions.Spacing + direction * (shift ? 250 : 50), 0, 2400);
            }
            if (HandleTileEffectRow(FieldRow(bounds, SceneTileEffectRow), mouse)) return true;
            Rectangle preset = FieldRow(bounds, 7);
            if (preset.Contains(mouse)) TestingStaffSceneOptions.Preset(mouse.X >= preset.Center.X);
            if (FieldRow(bounds, 8).Contains(mouse)) PsychicFieldNetworking.RequestCloseStaffScene();
            return true;
        }

        private void DrawSceneOptions(SpriteBatch batch, Rectangle bounds, Point mouse)
        {
            DrawRectangle(batch, bounds, PanelBackground, PanelBorder);
            DrawCenteredText(batch, "Combined barrier test", new Rectangle(bounds.X, bounds.Y, bounds.Width, 22), TitleColor, .68f);
            for (int i = 0; i < 6; i++)
            {
                Rectangle row = FieldRow(bounds, i), minus = FieldMinus(row), plus = FieldPlus(row);
                string label = i switch { 0 => "Water barriers", 1 => "Psychic barriers", 2 => "Rova (upward)", 3 => "Spirits / use", 4 => "Field team", _ => "Spacing (pixels)" };
                int capacity = TestingStaffSceneOptions.Fields == 0 ? 0 : PsychicFieldAuthority.TestSpiritCapacity(TestingStaffSceneOptions.Fields);
                string value = i switch { 0 => TestingStaffSceneOptions.Water.ToString(), 1 => TestingStaffSceneOptions.Fields.ToString(),
                    2 => TestingStaffSceneOptions.Rova.ToString(), 3 => Math.Min(capacity, TestingStaffFieldOptions.Spirits).ToString(),
                    4 => TestingStaffFieldOptions.TeamNames[TestingStaffFieldOptions.Team], _ => TestingStaffFieldOptions.Spacing.ToString() };
                DrawCenteredText(batch, label, new Rectangle(row.X, row.Y, 146, row.Height), LabelColor, .57f);
                DrawButton(batch, minus, "-", minus.Contains(mouse)); DrawButton(batch, plus, "+", plus.Contains(mouse));
                DrawCenteredText(batch, value, new Rectangle(minus.Right, row.Y, plus.Left - minus.Right, row.Height), ValueColor, .57f);
            }
            DrawTileEffectRow(batch, FieldRow(bounds, SceneTileEffectRow), mouse, TestingStaffFieldOptions.TileEffects);
            Rectangle presets = FieldRow(bounds, 7);
            DrawFieldButton(batch, new Rectangle(presets.X, presets.Y, presets.Width / 2 - 2, presets.Height), "1 water + 1 Rova", mouse);
            DrawFieldButton(batch, new Rectangle(presets.Center.X + 2, presets.Y, presets.Width / 2 - 2, presets.Height), "3 water + 3 Rova", mouse);
            DrawFieldButton(batch, FieldRow(bounds, 8), "Close all test summons", mouse);
            DrawCenteredText(batch, "6 psychic in both presets. Click world to place.",
                new Rectangle(bounds.X + 4, bounds.Bottom - 23, bounds.Width - 8, 18), MutedColor, .46f);
        }
    }
}
