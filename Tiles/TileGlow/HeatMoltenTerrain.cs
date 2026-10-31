using System;
using SariaMod.Performance;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        private struct PreparedMoltenCell
        {
            internal int X, Y, Shape;
            internal float PsychicOpacity;
            internal IceFrostMaterial.Grid Grid;
            internal Texture2D Texture;
            internal Rectangle Frame;
        }
        private static readonly List<PreparedMoltenCell> preparedMoltenCells = new(4096);
        private static bool moltenDrawPrepared;
        internal readonly struct MoltenDrawScope : IDisposable
        {
            private readonly bool owns;
            internal MoltenDrawScope(bool owns) { this.owns = owns; }
            public void Dispose()
            {
                if (!owns) return;
                preparedMoltenCells.Clear(); moltenDrawPrepared = false;
            }
        }

        internal static MoltenDrawScope PrepareMoltenDraw()
        {
            if (moltenDrawPrepared) return new MoltenDrawScope(false);
            preparedMoltenCells.Clear();
            try
            {
                float blend = HeatVisualBlend;
                foreach (HeatMaterialCell cell in HeatMaterialCells)
                {
                    if (!CanDrawMoltenTerrainCell(cell.X, cell.Y)) continue;
                    IceFrostMaterial.Grid grid = IceFrostMaterial.Grid.Lerp(cell.Previous, cell.Current, blend);
                    float psychic = PsychicFieldTileVisuals.ThermalOpacity(cell.X, cell.Y);
                    bool visible = false;
                    for (int y = 0; y < 3; y++)
                    for (int x = 0; x < 3; x++) visible |= grid.At(x, y) * psychic > 1f / 255f;
                    if (!visible) continue;
                    Tile tile = Main.tile[cell.X, cell.Y];
                    if (!TryGetMoltenTerrainTexture(tile, cell.X, cell.Y, out Texture2D texture, out Rectangle frame)) texture = null;
                    preparedMoltenCells.Add(new PreparedMoltenCell { X = cell.X, Y = cell.Y,
                        Shape = tile.IsHalfBlock ? 5 : (int)tile.Slope, PsychicOpacity = psychic,
                        Grid = grid, Texture = texture, Frame = frame });
                }
                moltenDrawPrepared = true;
                return new MoltenDrawScope(true);
            }
            catch
            {
                preparedMoltenCells.Clear(); moltenDrawPrepared = false;
                throw;
            }
        }

        // Six immutable CPU masks. Runs never cross the shared eight-pixel grid
        // divisions, so native detail and the molten foundation use identical
        // interpolation. No tile texture readback, new atlas, or per-frame arrays.
        private static readonly Rectangle[][] moltenTerrainRuns = BuildMoltenTerrainRuns();

        private static Rectangle[][] BuildMoltenTerrainRuns()
        {
            var shapes = new Rectangle[IceFrostMaterial.ShapeCount][];
            for (int shape = 0; shape < shapes.Length; shape++)
            {
                var runs = new List<Rectangle>(12);
                for (int qy = 0; qy < 16; qy += 8)
                for (int qx = 0; qx < 16; qx += 8)
                {
                    int start = -1, lastLeft = -1, lastRight = -1;
                    for (int y = qy; y <= qy + 8; y++)
                    {
                        int left = qx + 8, right = qx - 1;
                        if (y < qy + 8)
                        {
                            for (int x = qx; x < qx + 8; x++)
                                if (IceFrostMaterial.Contains(shape, x, y))
                                { left = Math.Min(left, x); right = x; }
                        }
                        if (start >= 0 && left == lastLeft && right == lastRight) continue;
                        if (start >= 0) runs.Add(new Rectangle(lastLeft, start, lastRight - lastLeft + 1, y - start));
                        start = left <= right ? y : -1;
                        lastLeft = left; lastRight = right;
                    }
                }
                shapes[shape] = runs.ToArray();
            }
            return shapes;
        }

        internal static ReadOnlySpan<Rectangle> MoltenTerrainRuns(int shape) =>
            (uint)shape < moltenTerrainRuns.Length ? moltenTerrainRuns[shape] : ReadOnlySpan<Rectangle>.Empty;

        private static float MoltenTerrainCoverage(float coverage) =>
            float.IsFinite(coverage) ? MathHelper.Clamp(coverage, 0f, 1f) : 0f;

        internal static Color MoltenTerrainFoundation(float coverage)
        {
            coverage = MoltenTerrainCoverage(coverage);
            float hot = GetMoltenVisualStrength(MathHelper.Clamp(coverage / 0.80f, 0f, 1f));
            return MoltenTerrainFoundationWithStrength(coverage, hot);
        }

        private static Color MoltenTerrainFoundationWithStrength(float coverage, float hot) =>
            Color.Lerp(MoltenShadowRed, MoltenBodyRed, hot) * ((0.24f + hot * 0.42f) * coverage);

        internal static Color MoltenTerrainRelief(float coverage)
        {
            coverage = MoltenTerrainCoverage(coverage);
            if (coverage == 0f) return Color.Transparent;
            ref MoltenPaletteEntry entry = ref GetMoltenPalette(coverage);
            if (entry.HasRelief) return entry.Relief;
            float intensity = MathHelper.Clamp(coverage / 0.80f, 0f, 1f);
            float hot = GetMoltenVisualStrength(intensity);
            Color tint = GetMoltenBodyColor(intensity) * ((0.30f + hot * 0.62f) * coverage);
            // Native pixels contribute red light without painting over their
            // own transparent gaps. AlphaBlend with zero vertex alpha is additive.
            tint.A = 0;
            entry.Relief = tint; entry.HasRelief = true;
            return tint;
        }

        internal static Color MoltenTerrainEmission(float coverage, float worldX, float worldY, int tick)
        {
            coverage = MoltenTerrainCoverage(coverage);
            float hot = GetMoltenVisualStrength(MathHelper.Clamp(coverage / 0.80f, 0f, 1f));
            return MoltenTerrainEmissionWithStrength(coverage, hot, worldX, worldY, tick);
        }

        private static Color MoltenTerrainEmissionWithStrength(float coverage, float hot, float worldX, float worldY, int tick)
        {
            if (coverage <= 0f || !float.IsFinite(worldX) || !float.IsFinite(worldY)) return Color.Transparent;
            // World-coordinate phase keeps every shared tile edge identical.
            float pulse = 0.94f + MathF.Sin(tick * 0.035f + worldX * 0.009f + worldY * 0.007f) * 0.06f;
            float flow = MathF.Sin(worldX * 0.055f + MathF.Sin(worldY * 0.043f + tick * 0.018f) * 1.7f + tick * 0.022f);
            float crest = MathHelper.Clamp((flow - 0.70f) / 0.30f, 0f, 1f);
            float melt = MathHelper.Clamp((hot - 0.52f) / 0.48f, 0f, 1f);
            melt = melt * melt * (3f - 2f * melt);
            Color fill = Color.Lerp(MoltenBodyRed, LavaRed, hot)
                * ((0.08f + hot * 0.22f) * coverage * pulse);
            Color highlight = MoltenHighlightRed * (0.075f * melt * crest * crest * coverage);
            return new Color(Math.Min(255, fill.R + highlight.R), Math.Min(255, fill.G + highlight.G),
                Math.Min(255, fill.B + highlight.B), 0);
        }

        internal static Color MoltenTerrainPigment(float coverage, float worldX, float worldY, int tick)
        {
            coverage = MoltenTerrainCoverage(coverage);
            if (coverage == 0f) return Color.Transparent;
            ref MoltenPaletteEntry entry = ref GetMoltenPalette(coverage);
            Color foundation = entry.Foundation;
            Color emission = MoltenPaletteEmission(in entry, worldX, worldY, tick);
            // Combine the modest fill/highlight with the foundation submission,
            // rather than stacking another full-area pass or a hard outer contour.
            return TileMaterialColorMath.Pack((byte)Math.Min(255, foundation.R + emission.R), (byte)Math.Min(255, foundation.G + emission.G),
                (byte)Math.Min(255, foundation.B + emission.B), foundation.A);
        }

        internal static Color SampleMoltenTerrainColor(ReadOnlySpan<Color> colors, int x, int y)
        {
            // Native full/half-tile runs end directly on the nine color anchors.
            // The original lerps at these points have only zero/one weights.
            if ((uint)x <= 16u && (uint)y <= 16u && ((x | y) & 7) == 0)
                return colors[(y / 8) * 3 + x / 8];
            int gx = Math.Min(x / 8, 1), gy = Math.Min(y / 8, 1);
            float fx = (x - gx * 8) / 8f, fy = (y - gy * 8) / 8f;
            return Color.Lerp(Color.Lerp(colors[gy * 3 + gx], colors[gy * 3 + gx + 1], fx),
                Color.Lerp(colors[(gy + 1) * 3 + gx], colors[(gy + 1) * 3 + gx + 1], fx), fy);
        }

        internal static bool CanDrawMoltenTerrainCell(int x, int y) => CanDrawHeatAt(x, y)
            && IsHeatMaterialTile(Main.tile[x, y]);

        internal static bool MoltenTerrainFrameFits(int frameX, int frameY, int width, int height) =>
            frameX >= 0 && frameY >= 0 && width >= 16 && height >= 16
            && frameX <= width - 16 && frameY <= height - 16;

        internal static bool TryGetMoltenTerrainTexture(Tile tile, int x, int y, out Texture2D texture, out Rectangle frame)
        {
            texture = null; frame = default;
            int type = tile.TileType;
            if (type >= TextureAssets.Tile.Length || TextureAssets.Tile[type] == null
                || !TextureAssets.Tile[type].IsLoaded) return false;
            texture = TextureAssets.Tile[type].Value;
            if (texture == null || texture.IsDisposed) return false;
            int frameX = tile.TileFrameX, frameY = tile.TileFrameY;
            if (type < Main.tileFrame.Length && Main.tileFrame[type] > 0)
                frameY += Main.tileFrame[type] * ModContent.GetInstance<TileHeatManager>().GetAnimationFrameOffset(type, x, y);
            if (!MoltenTerrainFrameFits(frameX, frameY, texture.Width, texture.Height)) return false;
            frame = new Rectangle(frameX, frameY, 16, 16);
            return true;
        }

        internal static void DrawMoltenTerrain(TileBatch batch)
            => DrawMoltenTerrainPass(batch, false);

        internal static void DrawMoltenTerrainRelief(TileBatch batch)
            => DrawMoltenTerrainPass(batch, true);

        private static void DrawMoltenTerrainPass(TileBatch batch, bool nativeRelief)
        {
            if (batch == null || Main.dedServ || Main.gameMenu) return;
            using var measurement = PerformanceProfiler.Measure(nativeRelief
                ? PerformanceCategory.HeatTerrainRelief : PerformanceCategory.HeatTerrainFoundation);
            int submitted = 0;
            using var prepared = PrepareMoltenDraw();
            Span<Color> vertexColors = stackalloc Color[9];
            int tick = (int)Main.GameUpdateCount;
            uint colorEpoch = BeginMoltenVertexColors();
            // The cache union is capped at8192 cells. Each ordinary cell has
            // four quads per layer, and each slope at most twelve. No world scan.
            foreach (PreparedMoltenCell cell in preparedMoltenCells)
            {
                if (nativeRelief && cell.Texture == null) continue;
                IceFrostMaterial.Grid grid = cell.Grid;
                for (int y = 0; y < 3; y++)
                for (int x = 0; x < 3; x++)
                {
                    float coverage = grid.At(x, y) * cell.PsychicOpacity;
                    vertexColors[y * 3 + x] = nativeRelief ? MoltenTerrainRelief(coverage)
                        : MoltenTerrainVertex(coverage, cell.X * 16 + x * 8, cell.Y * 16 + y * 8, tick, colorEpoch);
                }
                int shape = cell.Shape;
                ReadOnlySpan<Rectangle> runs = MoltenTerrainRuns(shape);
                Texture2D texture;
                Rectangle frame;
                if (nativeRelief)
                {
                    texture = cell.Texture; frame = cell.Frame;
                }
                else { texture = TextureAssets.MagicPixel.Value; frame = new Rectangle(0, 0, 1, 1); }
                Vector2 position = new Vector2(cell.X * 16, cell.Y * 16) - Main.screenPosition;
                if (TileMaterialDraw.TryDrawUniform(batch, texture, position, frame, shape, nativeRelief, vertexColors, out int merged))
                { submitted += merged; continue; }
                ReadOnlySpan<VertexColors> cached = TileMaterialColors.ForRuns(shape, vertexColors);
                for (int runIndex = 0; runIndex < runs.Length; runIndex++)
                {
                    Rectangle run = runs[runIndex];
                    var destination = new Vector4(position.X + run.X, position.Y + run.Y, run.Width, run.Height);
                    var colors = cached.IsEmpty ? new VertexColors(SampleMoltenTerrainColor(vertexColors, run.Left, run.Top),
                        SampleMoltenTerrainColor(vertexColors, run.Right, run.Top), SampleMoltenTerrainColor(vertexColors, run.Right, run.Bottom),
                        SampleMoltenTerrainColor(vertexColors, run.Left, run.Bottom)) : cached[runIndex];
                    if (!TileMaterialDraw.HasColor(in colors)) continue;
                    Rectangle source = nativeRelief ? new Rectangle(frame.X + run.X, frame.Y + run.Y, run.Width, run.Height) : frame;
                    TileMaterialBatch.Draw(batch, texture, destination, source, colors);
                    submitted++;
                }
            }
            if (PerformanceProfiler.Enabled)
                PerformanceProfiler.IncrementCounter(PerformanceCounter.HeatTerrainDraws, submitted);
        }
    }
}
