using System;
using Microsoft.Xna.Framework;
using Terraria.Graphics;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    public sealed class TileMaterialColors : ModSystem
    {
        private const int Capacity = 1024, RunsPerShape = 32;
        private static readonly Color[] keys = new Color[Capacity * 9];
        private static readonly byte[] shapes = new byte[Capacity];
        private static readonly bool[] valid = new bool[Capacity];
        private static readonly VertexColors[] values = new VertexColors[Capacity * RunsPerShape];
        internal static bool Enabled = true;

        internal static ReadOnlySpan<VertexColors> ForRuns(int shape, ReadOnlySpan<Color> colors)
        {
            if (!Enabled) return ReadOnlySpan<VertexColors>.Empty;
            ReadOnlySpan<Rectangle> runs = TileHeatManager.MoltenTerrainRuns(shape);
            if (runs.Length == 0 || runs.Length > RunsPerShape) return ReadOnlySpan<VertexColors>.Empty;
            uint hash = (uint)shape;
            for (int i = 0; i < 9; i++) hash = unchecked(hash * 16777619u ^ colors[i].PackedValue);
            hash ^= hash >> 16;
            int slot = (int)(hash & (Capacity - 1)), keyOffset = slot * 9, valueOffset = slot * RunsPerShape;
            bool match = valid[slot] && shapes[slot] == shape;
            for (int i = 0; match && i < 9; i++) match = keys[keyOffset + i] == colors[i];
            if (!match)
            {
                for (int i = 0; i < runs.Length; i++)
                {
                    Rectangle run = runs[i];
                    values[valueOffset + i] = new VertexColors(
                        TileHeatManager.SampleMoltenTerrainColor(colors, run.Left, run.Top),
                        TileHeatManager.SampleMoltenTerrainColor(colors, run.Right, run.Top),
                        TileHeatManager.SampleMoltenTerrainColor(colors, run.Right, run.Bottom),
                        TileHeatManager.SampleMoltenTerrainColor(colors, run.Left, run.Bottom));
                }
                for (int i = 0; i < 9; i++) keys[keyOffset + i] = colors[i];
                shapes[slot] = (byte)shape; valid[slot] = true;
            }
            return values.AsSpan(valueOffset, runs.Length);
        }

        private static void Clear() => Array.Clear(valid, 0, valid.Length);
        public override void OnWorldLoad() => Clear();
        public override void OnWorldUnload() => Clear();
        public override void Unload() { Clear(); Enabled = true; }
    }
}
