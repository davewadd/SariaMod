using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Items.Strange;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-04): the psychic tiles reach what fire and ice
    // reach. The terrain surface stays in PsychicFieldTileVisuals.cs. Everything
    // else gets the shared sprite coating (IceObjectSpriteRenderer, psychic tag in
    // Effects/IceObjectFrost.fx): platforms, furniture, doors, trees, grass and
    // vines, and the walls. Strength matches heat's: .76 on objects, .58 on walls.
    public sealed partial class PsychicFieldTileVisuals
    {
        internal const float ObjectCoatStrength = .76f, WallCoatStrength = .58f;
        // Past the view by what a fast camera crosses before the next wall rebuild.
        private const int WallMaskMargin = 96;
        // A new barrier's walls ease in over about the same time as its tiles.
        private const int WallFadeTicks = 12;
        private const long MaximumWallMaskCells = 1L << 20;
        private static float[] wallMask = Array.Empty<float>();
        private static int wallMaskLeft, wallMaskTop, wallMaskWidth, wallMaskHeight;
        private static readonly List<Projectile> wallFields = new(12);
        private static readonly List<Rectangle> wallGaps = new(4);

        // Removes barriers with their psychic tiles turned off. True if none were.
        private static bool KeepTintingFields(List<Projectile> list)
        {
            bool allTint = true;
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].ModProjectile is PsychicFieldProjectile field && !field.AppliesPsychicTiles)
                { list.RemoveAt(i); allTint = false; }
            return allTint;
        }

        // The terrain surface test in PrepareMaterial. Everything else is coated.
        private static bool IsTerrainMaterial(Tile tile) => Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]
            && !Main.tileFrameImportant[tile.TileType] && !TileID.Sets.NotReallySolid[tile.TileType];

        internal static float ObjectOpacityAt(int x, int y)
        {
            if (!active || x < 0 || y < 0 || x >= Main.maxTilesX || y >= Main.maxTilesY) return 0f;
            Tile tile = Main.tile[x, y];
            return !tile.HasTile || IsTerrainMaterial(tile) ? 0f : StrengthAt(x, y) * ObjectCoatStrength;
        }

        // Walls have no samples: the wall pass runs once every four frames, so it
        // fills which cells a barrier covers once and reads them per wall.
        internal static void PrepareWallCoverage()
        {
            wallMaskWidth = 0;
            if (!active || Main.dedServ || Main.gameMenu || !PsychicPelletFastMode.Enabled) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.PsychicSpriteCoating);
            TileGlowManager.GetViewBounds(WallMaskMargin, out int left, out int top, out int right, out int bottom);
            long width = (long)right - left + 1, height = (long)bottom - top + 1;
            if (width <= 0 || height <= 0 || width * height > MaximumWallMaskCells) return;
            int length = (int)(width * height), stride = (int)width;
            if (wallMask.Length < length) wallMask = new float[length];
            else Array.Clear(wallMask, 0, length);
            PsychicFieldSystem.CopyActiveFields(wallFields);
            bool allTint = KeepTintingFields(wallFields);
            double radius = PsychicFieldSystem.FieldRadius;
            foreach (Projectile projectile in wallFields)
            {
                Vector2 center = projectile.Center;
                if (!float.IsFinite(center.X) || !float.IsFinite(center.Y)) continue;
                float fade = projectile.ModProjectile is PsychicFieldProjectile field
                    ? Math.Min(1f, field.VisualAge / (float)WallFadeTicks) : 1f;
                int firstRow = Math.Max(top, (int)Math.Floor((center.Y - radius) / 16));
                int lastRow = Math.Min(bottom, (int)Math.Ceiling((center.Y + radius) / 16));
                for (int y = firstRow; y <= lastRow; y++)
                {
                    double dy = y * 16d + 8 - center.Y, squared = radius * radius - dy * dy;
                    if (squared < 0) continue;
                    double reach = Math.Sqrt(squared);
                    int rowLeft = Math.Max(left, (int)Math.Ceiling((center.X - reach - 8) / 16));
                    int rowRight = Math.Min(right, (int)Math.Floor((center.X + reach - 8) / 16));
                    if (rowLeft > rowRight) continue;
                    FillWallRow(wallMask.AsSpan((y - top) * stride + rowLeft - left, rowRight - rowLeft + 1), fade);
                }
            }
            // The Testing Staff's tile effect area tints its whole rectangle.
            Rectangle staffArea = TestingStaffTileArea.PsychicTileBounds;
            int areaLeft = Math.Max(left, staffArea.Left), areaRight = Math.Min(right, staffArea.Right - 1);
            if (!staffArea.IsEmpty && areaLeft <= areaRight)
                for (int y = Math.Max(top, staffArea.Top); y <= Math.Min(bottom, staffArea.Bottom - 1); y++)
                    FillWallRow(wallMask.AsSpan((y - top) * stride + areaLeft - left, areaRight - areaLeft + 1), TestingStaffTileArea.Fade(WallFadeTicks));
            // Gaps are only filled while every barrier tints, as in UpdateSamples.
            if (allTint)
            {
                wallGaps.Clear();
                PsychicFieldSystem.AppendGapTileBounds(wallGaps);
                foreach (Rectangle gap in wallGaps)
                for (int y = Math.Max(top, gap.Top); y <= Math.Min(bottom, gap.Bottom - 1); y++)
                for (int x = Math.Max(left, gap.Left); x <= Math.Min(right, gap.Right - 1); x++)
                {
                    ref float cell = ref wallMask[(y - top) * stride + x - left];
                    if (cell <= 0f && PsychicFieldSystem.ContainsFilledGap(new Vector2(x * 16 + 8, y * 16 + 8))) cell = 1f;
                }
            }
            wallFields.Clear();
            wallMaskLeft = left; wallMaskTop = top; wallMaskHeight = (int)height; wallMaskWidth = stride;
        }

        private static void FillWallRow(Span<float> row, float fade)
        {
            if (fade >= 1f) row.Fill(1f);
            else for (int i = 0; i < row.Length; i++) row[i] = Math.Max(row[i], fade);
        }

        internal static float WallOpacityAt(int x, int y)
        {
            uint column = unchecked((uint)(x - wallMaskLeft)), row = unchecked((uint)(y - wallMaskTop));
            if (column >= (uint)wallMaskWidth || row >= (uint)wallMaskHeight) return 0f;
            float coverage = wallMask[(int)row * wallMaskWidth + (int)column];
            return coverage > 0f && TileGlowManager.EligibleWall(x, y, out _) ? coverage * WallCoatStrength : 0f;
        }
    }
}
