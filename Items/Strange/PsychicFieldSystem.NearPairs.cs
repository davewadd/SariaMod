using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    // Barrier pairs close enough to touch (2026-11-01). The link and separation
    // passes used to test every pair of barriers, several times per tick:
    // 6.5 ms per tick with 709 barriers (PsychicFieldRuntimeHarness, "Cluster
    // advancing updates"), shown as unattributed update time in the recording
    // with about 600 barriers. A pair more than one diameter apart never changes
    // anything there, so only barriers in the same or a neighbouring grid cell
    // are paired, listed in the (first, second) order of the old double loop.
    // The passes run exactly the same steps, in the same order, as before.
    public static partial class PsychicFieldSystem
    {
        // A little over one diameter, so rounding never puts a touching pair two cells apart.
        private const float PairCell = FieldRadius * 2f + 64f;
        private const int PairIndexBits = 11, PairCellBits = 20;
        private const long PairIndexMask = (1L << PairIndexBits) - 1, PairCellMask = (1L << PairCellBits) - 1;
        private static readonly long[] pairCellKeys = new long[Main.maxProjectiles];
        private static readonly int[] pairUnplaced = new int[Main.maxProjectiles];
        private static long[] nearPairs = new long[2048];
        private static long[] nearGroupPairs = new long[1024];
        private static int nearPairCount, nearGroupPairCount;

        private static long PairCellOf(float value)
            => (long)Math.Clamp(MathF.Floor(value / PairCell), -(1 << (PairCellBits - 1)), (1 << (PairCellBits - 1)) - 1)
                + (1L << (PairCellBits - 1));

        private static int FirstPairKey(int count, long key)
        {
            int low = 0, high = count;
            while (low < high)
            {
                int middle = (low + high) >> 1;
                if (pairCellKeys[middle] < key) low = middle + 1; else high = middle;
            }
            return low;
        }

        private static void AddPair(ref long[] pairs, ref int count, long first, long second)
        {
            if (count == pairs.Length) Array.Resize(ref pairs, pairs.Length * 2);
            pairs[count++] = (first << PairIndexBits) | second;
        }

        private static void SortUniquePairs(long[] pairs, ref int count)
        {
            Array.Sort(pairs, 0, count);
            int kept = 0;
            for (int i = 0; i < count; i++)
                if (kept == 0 || pairs[kept - 1] != pairs[i]) pairs[kept++] = pairs[i];
            count = kept;
        }

        // nearPairs: positions (first < second) in activeFieldIndices whose centers
        // may be within one diameter, sorted. Uses the current projectile centers.
        private static void FindNearFieldPairs()
        {
            nearPairCount = 0;
            int count = activeFieldIndices.Count, placed = 0, unplaced = 0;
            // A few barriers: every pair, already in order, is cheaper than the grid.
            if (count <= 24)
            {
                for (int a = 0; a < count; a++)
                    for (int b = a + 1; b < count; b++) AddPair(ref nearPairs, ref nearPairCount, a, b);
                return;
            }
            for (int i = 0; i < count; i++)
            {
                Vector2 center = Main.projectile[activeFieldIndices[i]].Center;
                if (!float.IsFinite(center.X) || !float.IsFinite(center.Y)) { pairUnplaced[unplaced++] = i; continue; }
                pairCellKeys[placed++] = (((PairCellOf(center.X) << PairCellBits) | PairCellOf(center.Y)) << PairIndexBits) | (long)i;
            }
            Array.Sort(pairCellKeys, 0, placed);
            for (int start = 0; start < placed;)
            {
                long cell = pairCellKeys[start] >> PairIndexBits;
                int end = start + 1;
                while (end < placed && pairCellKeys[end] >> PairIndexBits == cell) end++;
                long x = cell >> PairCellBits, y = cell & PairCellMask;
                for (long nx = x - 1; nx <= x + 1; nx++)
                for (long ny = y - 1; ny <= y + 1; ny++)
                {
                    if (nx < 0 || ny < 0 || nx > PairCellMask || ny > PairCellMask) continue;
                    long neighbor = (nx << PairCellBits) | ny;
                    int first = FirstPairKey(placed, neighbor << PairIndexBits);
                    for (int a = start; a < end; a++)
                    {
                        long i = pairCellKeys[a] & PairIndexMask;
                        for (int b = first; b < placed && pairCellKeys[b] >> PairIndexBits == neighbor; b++)
                        {
                            long j = pairCellKeys[b] & PairIndexMask;
                            if (j > i) AddPair(ref nearPairs, ref nearPairCount, i, j);
                        }
                    }
                }
                start = end;
            }
            // A barrier without a finite center was compared with every other one.
            for (int u = 0; u < unplaced; u++)
                for (int other = 0; other < count; other++)
                    if (other != pairUnplaced[u])
                        AddPair(ref nearPairs, ref nearPairCount, Math.Min(other, pairUnplaced[u]), Math.Max(other, pairUnplaced[u]));
            SortUniquePairs(nearPairs, ref nearPairCount);
        }

        // nearGroupPairs: link groups (first < second) with at least one barrier
        // pair in nearPairs, sorted. Groups without one cannot overlap.
        private static void FindNearGroupPairs()
        {
            nearGroupPairCount = 0;
            for (int pair = 0; pair < nearPairCount; pair++)
            {
                int a = clusterIdByFieldIndex[activeFieldIndices[(int)(nearPairs[pair] >> PairIndexBits)]];
                int b = clusterIdByFieldIndex[activeFieldIndices[(int)(nearPairs[pair] & PairIndexMask)]];
                if (a > 0 && b > 0 && a != b) AddPair(ref nearGroupPairs, ref nearGroupPairCount, Math.Min(a, b), Math.Max(a, b));
            }
            SortUniquePairs(nearGroupPairs, ref nearGroupPairCount);
        }
    }
}
