using System;
using Microsoft.Xna.Framework;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        private struct MoltenPaletteEntry
        {
            internal int Key;
            internal bool Valid, HasRelief;
            internal float Coverage, Hot, Melt;
            internal Color Foundation, Emission, Relief;
        }
        private static readonly MoltenPaletteEntry[] moltenPalette = new MoltenPaletteEntry[1024];
        private struct MoltenVertexColor
        {
            internal uint Epoch;
            internal int X, Y, Coverage;
            internal Color Color;
        }
        private static readonly MoltenVertexColor[] moltenVertexColors = new MoltenVertexColor[65536];
        private static uint moltenVertexEpoch;

        internal static uint BeginMoltenVertexColors()
        {
            if (++moltenVertexEpoch == 0)
            { Array.Clear(moltenVertexColors, 0, moltenVertexColors.Length); moltenVertexEpoch = 1; }
            return moltenVertexEpoch;
        }

        internal static Color MoltenTerrainVertex(float coverage, int x, int y, int tick, uint epoch)
        {
            int key = BitConverter.SingleToInt32Bits(coverage);
            uint hash = (uint)(x >> 3) * 73856093u ^ (uint)(y >> 3) * 19349663u ^ (uint)key * 83492791u;
            hash ^= hash >> 16;
            ref MoltenVertexColor entry = ref moltenVertexColors[hash & 65535u];
            if (entry.Epoch == epoch && entry.X == x && entry.Y == y && entry.Coverage == key) return entry.Color;
            Color color = MoltenTerrainPigment(coverage, x, y, tick);
            entry = new MoltenVertexColor { Epoch = epoch, X = x, Y = y, Coverage = key, Color = color };
            return color;
        }

        private static ref MoltenPaletteEntry GetMoltenPalette(float coverage)
        {
            int key = BitConverter.SingleToInt32Bits(coverage);
            uint hash = (uint)key;
            hash ^= hash >> 16; hash *= 0x7feb352du; hash ^= hash >> 15;
            ref MoltenPaletteEntry entry = ref moltenPalette[hash & 1023u];
            if (!entry.Valid || entry.Key != key)
            {
                float hot = GetMoltenVisualStrength(MathHelper.Clamp(coverage / .80f, 0f, 1f));
                float melt = MathHelper.Clamp((hot - .52f) / .48f, 0f, 1f);
                entry = new MoltenPaletteEntry { Key = key, Valid = true, Coverage = coverage, Hot = hot,
                    Melt = melt * melt * (3f - 2f * melt),
                    Foundation = MoltenTerrainFoundationWithStrength(coverage, hot),
                    Emission = Color.Lerp(MoltenBodyRed, LavaRed, hot) };
            }
            return ref entry;
        }

        // Dense per-frame vertex grid over the prepared cells, in 8-pixel vertex
        // units. Neighboring cells read neighboring slots instead of random
        // hash slots, and the row-only wave term is evaluated once per row.
        // The foundation pass also stores each vertex's relief color, because
        // a frame has far more distinct coverages than the palette has slots.
        // Pure memoization of MoltenTerrainPigment and MoltenTerrainRelief.
        private struct MoltenGridVertex
        {
            internal uint Epoch;
            internal int Coverage;
            internal Color Color, Relief;
        }
        private const int MaximumMoltenGridVertices = 1 << 18;
        private static MoltenGridVertex[] moltenGridVertices = Array.Empty<MoltenGridVertex>();
        private static float[] moltenGridRowWaves = Array.Empty<float>();
        private static uint moltenGridEpoch;
        private static int moltenGridLeft, moltenGridTop, moltenGridWidth;

        internal static bool BeginMoltenVertexGrid(int left, int top, int right, int bottom, int tick)
        {
            long width = (long)right - left + 1, height = (long)bottom - top + 1;
            if (width <= 0 || height <= 0 || width * height > MaximumMoltenGridVertices) return false;
            int count = (int)(width * height);
            if (moltenGridVertices.Length < count)
            {
                moltenGridVertices = new MoltenGridVertex[Math.Min(MaximumMoltenGridVertices, Math.Max(count, moltenGridVertices.Length * 2))];
                moltenGridEpoch = 0;
            }
            if (moltenGridRowWaves.Length < height) moltenGridRowWaves = new float[Math.Max((int)height, moltenGridRowWaves.Length * 2)];
            if (++moltenGridEpoch == 0)
            { Array.Clear(moltenGridVertices, 0, moltenGridVertices.Length); moltenGridEpoch = 1; }
            moltenGridLeft = left; moltenGridTop = top; moltenGridWidth = (int)width;
            for (int row = 0; row < height; row++)
            {
                float worldY = (top + row) * 8;
                moltenGridRowWaves[row] = MoltenEmissionRowWave(worldY, tick);
            }
            return true;
        }

        internal static Color MoltenTerrainGridVertex(float coverage, int vertexX, int vertexY, int tick)
        {
            int key = BitConverter.SingleToInt32Bits(coverage), row = vertexY - moltenGridTop;
            ref MoltenGridVertex entry = ref moltenGridVertices[row * moltenGridWidth + vertexX - moltenGridLeft];
            if (entry.Epoch == moltenGridEpoch && entry.Coverage == key) return entry.Color;
            Color color = MoltenTerrainPigmentWithRowWave(coverage, vertexX * 8, vertexY * 8, tick, moltenGridRowWaves[row]);
            entry = new MoltenGridVertex { Epoch = moltenGridEpoch, Coverage = key, Color = color, Relief = MoltenTerrainRelief(coverage) };
            return color;
        }

        // Only valid after MoltenTerrainGridVertex filled the grid for the same
        // prepared cells. A coverage that was not stored falls back to the palette.
        internal static Color MoltenTerrainGridRelief(float coverage, int vertexX, int vertexY)
        {
            int key = BitConverter.SingleToInt32Bits(coverage);
            ref MoltenGridVertex entry = ref moltenGridVertices[(vertexY - moltenGridTop) * moltenGridWidth + vertexX - moltenGridLeft];
            return entry.Epoch == moltenGridEpoch && entry.Coverage == key ? entry.Relief : MoltenTerrainRelief(coverage);
        }

        private static float MoltenEmissionRowWave(float worldY, int tick) => MathF.Sin(worldY * .043f + tick * .018f);

        private static Color MoltenPaletteEmission(in MoltenPaletteEntry entry, float worldX, float worldY, int tick, float rowWave)
        {
            if (entry.Coverage <= 0f || !float.IsFinite(worldX) || !float.IsFinite(worldY)) return Color.Transparent;
            float pulse = .94f + MathF.Sin(tick * .035f + worldX * .009f + worldY * .007f) * .06f;
            Color fill = TileMaterialColorMath.Scale(entry.Emission, (.08f + entry.Hot * .22f) * entry.Coverage * pulse);
            // Zero melt scales the highlight to zero whatever the crest, so the
            // flow wave is only evaluated where it can contribute.
            Color highlight = default;
            if (entry.Melt > 0f)
            {
                if (float.IsNaN(rowWave)) rowWave = MoltenEmissionRowWave(worldY, tick);
                float flow = MathF.Sin(worldX * .055f + rowWave * 1.7f + tick * .022f);
                float crest = MathHelper.Clamp((flow - .70f) / .30f, 0f, 1f);
                highlight = TileMaterialColorMath.Scale(MoltenHighlightRed, .075f * entry.Melt * crest * crest * entry.Coverage);
            }
            return TileMaterialColorMath.Pack((byte)Math.Min(255, fill.R + highlight.R), (byte)Math.Min(255, fill.G + highlight.G),
                (byte)Math.Min(255, fill.B + highlight.B), 0);
        }

        private static void ClearMoltenPalette()
        {
            Array.Clear(moltenPalette, 0, moltenPalette.Length);
            Array.Clear(moltenVertexColors, 0, moltenVertexColors.Length); moltenVertexEpoch = 0;
            moltenGridVertices = Array.Empty<MoltenGridVertex>(); moltenGridRowWaves = Array.Empty<float>(); moltenGridEpoch = 0;
        }
    }
}
