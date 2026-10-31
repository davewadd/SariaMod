using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    internal static class PsychicFieldTileGeometry
    {
        private const int Size = 16, Halo = 3, Rows = Size + Halo * 2, Capacity = 512;
        private sealed class Chunk
        {
            internal readonly byte[] Depth = new byte[Size * Size];
            internal long Key;
            internal ulong Tick;
            internal bool Used;
        }
        private static readonly Chunk[] chunks = new Chunk[Capacity];
        private static readonly Dictionary<long, int> slots = new(Capacity);
        private static readonly uint[] blockers = new uint[Rows];
        private static int next;

        internal static void Clear()
        {
            slots.Clear(); next = 0;
            foreach (Chunk chunk in chunks) if (chunk != null) chunk.Used = false;
        }

        private static bool Loaded(int x, int y) => Main.netMode != NetmodeID.MultiplayerClient
            || Main.sectionManager != null && Main.sectionManager.TileLoaded(Math.Clamp(x, 0, Main.maxTilesX - 1), Math.Clamp(y, 0, Main.maxTilesY - 1));

        internal static int Depth(int x, int y, out ulong tick)
        {
            int left = x / Size * Size, top = y / Size * Size;
            tick = Main.GameUpdateCount;
            if (!Loaded(left - Halo, top - Halo) || !Loaded(left + Size + Halo - 1, top - Halo)
                || !Loaded(left - Halo, top + Size + Halo - 1) || !Loaded(left + Size + Halo - 1, top + Size + Halo - 1))
                return TileGlowManager.GetBuriedDepth(x, y);
            long key = ((long)(uint)left << 32) | (uint)top;
            if (!slots.TryGetValue(key, out int slot))
            {
                slot = next; next = (next + 1) % Capacity;
                Chunk old = chunks[slot];
                if (old?.Used == true) slots.Remove(old.Key);
                Chunk added = chunks[slot] ??= new Chunk();
                added.Key = key; added.Used = false; slots[key] = slot;
            }
            Chunk chunk = chunks[slot];
            if (!chunk.Used || tick - chunk.Tick >= 30)
            {
                Build(chunk, left, top); chunk.Tick = tick; chunk.Used = true;
            }
            tick = chunk.Tick;
            return chunk.Depth[(y - top) * Size + x - left];
        }

        private static void Build(Chunk chunk, int left, int top)
        {
            for (int y = 0; y < Rows; y++)
            {
                uint row = 0;
                for (int x = 0; x < Rows; x++)
                    if (TileGlowManager.BlocksFrost(left + x - Halo, top + y - Halo)) row |= 1u << x;
                blockers[y] = row;
            }
            for (int y = Halo; y < Halo + Size; y++)
            {
                uint near = blockers[y - 1] & blockers[y] & blockers[y + 1];
                uint middle = near & blockers[y - 2] & blockers[y + 2];
                uint far = middle & blockers[y - 3] & blockers[y + 3];
                near &= (near << 1) & (near >> 1);
                middle &= (middle << 1) & (middle >> 1) & (middle << 2) & (middle >> 2);
                far &= (far << 1) & (far >> 1) & (far << 2) & (far >> 2) & (far << 3) & (far >> 3);
                for (int x = Halo; x < Halo + Size; x++)
                {
                    uint bit = 1u << x;
                    chunk.Depth[(y - Halo) * Size + x - Halo] = (byte)((near & bit) == 0 ? 0 : (middle & bit) == 0 ? 1 : (far & bit) == 0 ? 2 : 3);
                }
            }
        }
    }
}
