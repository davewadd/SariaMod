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
        private static int FieldOptionsHeight => TestingStaffSceneOptions.Visible ? 279
            : TestingStaffPelletOptions.Visible ? PelletOptionsHeight
            : TestingStaffSariaOptions.Visible ? SariaOptionsHeight
            : TestingStaffTileArea.Visible ? TileAreaOptionsHeight : 199;
        // The row of three tile effect checkboxes (fire, ice, psychic) in the
        // psychic field panel and the combined scene panel.
        private const int FieldTileEffectRow = 3, SceneTileEffectRow = 6;
        // The options panel under the main panel: psychic field, combined
        // barrier test, Locator Pellet (TestingStaffUIPanel.Pellets.cs), Test Saria
        // (TestingStaffUIPanel.Saria.cs) or Tile effect area (TestingStaffUIPanel.TileArea.cs).
        private static bool HasOptionsPanel => TestingStaffFieldOptions.Visible || TestingStaffPelletOptions.Visible
            || TestingStaffSariaOptions.Visible || TestingStaffTileArea.Visible;
        private static Rectangle GetFieldOptionsBounds(Rectangle panel)
            => HasOptionsPanel ? new Rectangle(panel.X, panel.Bottom + 4, panel.Width, FieldOptionsHeight) : Rectangle.Empty;
        private static Rectangle FieldRow(Rectangle panel, int row) => new(panel.X + 8, panel.Y + 22 + row * 25, panel.Width - 16, 22);
        private static Rectangle FieldMinus(Rectangle row) => new(row.Right - 126, row.Y, 22, row.Height);
        private static Rectangle FieldPlus(Rectangle row) => new(row.Right - 22, row.Y, 22, row.Height);

        private bool HandleFieldOptions(Rectangle panel, Point mouse)
        {
            Rectangle bounds = GetFieldOptionsBounds(panel);
            if (!bounds.Contains(mouse)) return false;
            if (TestingStaffPelletOptions.Visible) return HandlePelletOptions(bounds, mouse);
            if (TestingStaffSariaOptions.Visible) return HandleSariaOptions(bounds, mouse);
            if (TestingStaffTileArea.Visible) return HandleTileAreaOptions(bounds, mouse);
            if (TestingStaffSceneOptions.Visible) return HandleSceneOptions(bounds, mouse);
            bool shift = Main.keyState.IsKeyDown(Keys.LeftShift) || Main.keyState.IsKeyDown(Keys.RightShift);
            bool control = Main.keyState.IsKeyDown(Keys.LeftControl) || Main.keyState.IsKeyDown(Keys.RightControl);
            for (int i = 0; i < 3; i++)
            {
                Rectangle row = FieldRow(bounds, i);
                int direction = FieldMinus(row).Contains(mouse) ? -1 : FieldPlus(row).Contains(mouse) ? 1 : 0;
                if (direction == 0) continue;
                if (i == 0)
                {
                    int capacity = PsychicFieldAuthority.TestSpiritCapacity(TestingStaffUISystem.SelectedSpawnCount);
                    TestingStaffFieldOptions.Spirits = Math.Clamp(Math.Min(capacity, TestingStaffFieldOptions.Spirits)
                        + direction * (control ? 100 : shift ? 10 : 1), 0, capacity);
                }
                if (i == 1) TestingStaffFieldOptions.Team = (byte)((TestingStaffFieldOptions.Team + direction + 6) % 6);
                if (i == 2) TestingStaffFieldOptions.Spacing = Math.Clamp(TestingStaffFieldOptions.Spacing + direction * (shift ? 250 : 50), 0, 2400);
            }
            if (HandleTileEffectRow(FieldRow(bounds, FieldTileEffectRow), mouse)) return true;
            if (FieldRow(bounds, 4).Contains(mouse))
            { TestingStaffUISystem.SelectedSpawnCount = 12; TestingStaffFieldOptions.Spirits = 320; TestingStaffFieldOptions.Spacing = 900; }
            Rectangle actions = FieldRow(bounds, 5);
            if (actions.Contains(mouse))
                PsychicFieldNetworking.RequestCloseStaffFields(mouse.X < actions.Center.X ? TestingStaffUISystem.SelectedSpawnCount : 0);
            return true;
        }

        private void DrawFieldOptions(SpriteBatch batch, Rectangle panel, Point mouse)
        {
            Rectangle bounds = GetFieldOptionsBounds(panel);
            if (bounds.IsEmpty) return;
            if (TestingStaffPelletOptions.Visible) { DrawPelletOptions(batch, bounds, mouse); return; }
            if (TestingStaffSariaOptions.Visible) { DrawSariaOptions(batch, bounds, mouse); return; }
            if (TestingStaffTileArea.Visible) { DrawTileAreaOptions(batch, bounds, mouse); return; }
            if (TestingStaffSceneOptions.Visible) { DrawSceneOptions(batch, bounds, mouse); return; }
            DrawRectangle(batch, bounds, PanelBackground, PanelBorder);
            DrawCenteredText(batch, "Psychic Field test", new Rectangle(bounds.X, bounds.Y, bounds.Width, 22), TitleColor, .68f);
            int capacity = PsychicFieldAuthority.TestSpiritCapacity(TestingStaffUISystem.SelectedSpawnCount);
            for (int i = 0; i < 3; i++)
            {
                Rectangle row = FieldRow(bounds, i), minus = FieldMinus(row), plus = FieldPlus(row);
                string label = i == 0 ? "Spirits / use" : i == 1 ? "Field team" : "Spacing (pixels)";
                string value = i == 0 ? Math.Min(capacity, TestingStaffFieldOptions.Spirits).ToString()
                    : i == 1 ? TestingStaffFieldOptions.TeamNames[TestingStaffFieldOptions.Team] : TestingStaffFieldOptions.Spacing.ToString();
                DrawCenteredText(batch, label, new Rectangle(row.X, row.Y, 146, row.Height), LabelColor, .57f);
                DrawButton(batch, minus, "-", minus.Contains(mouse)); DrawButton(batch, plus, "+", plus.Contains(mouse));
                DrawCenteredText(batch, value, new Rectangle(minus.Right, row.Y, plus.Left - minus.Right, row.Height), ValueColor, .57f);
            }
            DrawTileEffectRow(batch, FieldRow(bounds, FieldTileEffectRow), mouse, TestingStaffFieldOptions.TileEffects);
            Rectangle preset = FieldRow(bounds, 4), actions = FieldRow(bounds, 5);
            DrawFieldButton(batch, preset, "Preset: 12 fields / 320 spirits", mouse);
            Rectangle close = new(actions.X, actions.Y, actions.Width / 2 - 2, actions.Height);
            Rectangle clear = new(actions.Center.X + 2, actions.Y, actions.Width / 2 - 2, actions.Height);
            DrawFieldButton(batch, close, "Close oldest " + TestingStaffUISystem.SelectedSpawnCount, mouse);
            DrawFieldButton(batch, clear, "Close all test fields", mouse);
            DrawCenteredText(batch, "Click world to place. Shift: 10 spirits, Ctrl: 100",
                new Rectangle(bounds.X + 4, bounds.Bottom - 23, bounds.Width - 8, 18), MutedColor, .48f);
        }

        private static void DrawFieldButton(SpriteBatch batch, Rectangle bounds, string label, Point mouse)
        {
            DrawRectangle(batch, bounds, bounds.Contains(mouse) ? ButtonHover : ButtonBackground, PanelBorder);
            DrawCenteredText(batch, label, bounds, LabelColor, .55f);
        }

        private static Rectangle TileEffectCell(Rectangle row, int index)
            => new(row.X + index * (row.Width / 3), row.Y, row.Width / 3, row.Height);

        private static Rectangle TileEffectBox(Rectangle cell) => new(cell.X + 2, cell.Y + 3, 16, 16);

        // A click on a checkbox flips that effect for the next barriers and for
        // this player's placed test barriers.
        private static bool HandleTileEffectRow(Rectangle row, Point mouse)
        {
            if (!row.Contains(mouse)) return false;
            if (FlipTileEffect(row, mouse, ref TestingStaffFieldOptions.TileEffects))
                PsychicFieldNetworking.RequestStaffFieldEffects(TestingStaffFieldOptions.TileEffects);
            return true;
        }

        private static bool FlipTileEffect(Rectangle row, Point mouse, ref byte effects)
        {
            for (int i = 0; i < 3; i++)
            {
                if (!TileEffectCell(row, i).Contains(mouse)) continue;
                effects ^= TestingStaffFieldOptions.TileEffectBit(i);
                return true;
            }
            return false;
        }

        private static void DrawTileEffectRow(SpriteBatch batch, Rectangle row, Point mouse, byte effects)
        {
            for (int i = 0; i < 3; i++)
            {
                Rectangle cell = TileEffectCell(row, i), box = TileEffectBox(cell);
                bool on = (effects & TestingStaffFieldOptions.TileEffectBit(i)) != 0;
                DrawRectangle(batch, box, on ? SelectedBackground : cell.Contains(mouse) ? ButtonHover : ButtonBackground,
                    on ? SelectedBorder : PanelBorder);
                if (on) DrawRectangle(batch, new Rectangle(box.X + 4, box.Y + 4, 8, 8), SelectedBorder, Color.Transparent);
                DrawCenteredText(batch, TestingStaffFieldOptions.TileEffectNames[i],
                    new Rectangle(box.Right + 2, cell.Y, cell.Width - 20, cell.Height), LabelColor, .5f);
            }
        }
    }
}
