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

        private static Color MoltenPaletteEmission(in MoltenPaletteEntry entry, float worldX, float worldY, int tick)
        {
            if (entry.Coverage <= 0f || !float.IsFinite(worldX) || !float.IsFinite(worldY)) return Color.Transparent;
            float pulse = .94f + MathF.Sin(tick * .035f + worldX * .009f + worldY * .007f) * .06f;
            float flow = MathF.Sin(worldX * .055f + MathF.Sin(worldY * .043f + tick * .018f) * 1.7f + tick * .022f);
            float crest = MathHelper.Clamp((flow - .70f) / .30f, 0f, 1f);
            Color fill = TileMaterialColorMath.Scale(entry.Emission, (.08f + entry.Hot * .22f) * entry.Coverage * pulse);
            Color highlight = TileMaterialColorMath.Scale(MoltenHighlightRed, .075f * entry.Melt * crest * crest * entry.Coverage);
            return TileMaterialColorMath.Pack((byte)Math.Min(255, fill.R + highlight.R), (byte)Math.Min(255, fill.G + highlight.G),
                (byte)Math.Min(255, fill.B + highlight.B), 0);
        }

        private static void ClearMoltenPalette()
        {
            Array.Clear(moltenPalette, 0, moltenPalette.Length);
            Array.Clear(moltenVertexColors, 0, moltenVertexColors.Length); moltenVertexEpoch = 0;
        }
    }
}
