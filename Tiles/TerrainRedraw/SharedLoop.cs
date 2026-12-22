using System;
using System.Threading.Tasks;

namespace SariaMod.Tiles.TerrainRedraw
{
    // A loop shared between the processor's cores. Only for work whose parts neither
    // write where another reads nor depend on their order. Unlike the loops Terraria's
    // lighting uses, the calling thread takes parts too until none are left, so a core
    // that is busy with something else does not hold up the frame.
    internal static class SharedLoop
    {
        // With fewer cores, handing the work out costs more than sharing it saves.
        private const int FewestProcessors = 4, MostThreads = 8, PartsPerThread = 3;
        private static readonly ParallelOptions options = new() { MaxDegreeOfParallelism = Math.Min(MostThreads, Environment.ProcessorCount) };

        internal static int MostParts => options.MaxDegreeOfParallelism * PartsPerThread;

        internal static bool Shares(int count, int sharedFrom) => count >= sharedFrom && Environment.ProcessorCount >= FewestProcessors;

        // Runs body(first, end) over 0 to count, in one part when there are fewer than sharedFrom.
        internal static void Run(int count, int sharedFrom, Action<int, int> body)
        {
            if (count <= 0) return;
            if (!Shares(count, sharedFrom)) { body(0, count); return; }
            int parts = Math.Min(count, MostParts);
            Parallel.For(0, parts, options, part => body((int)((long)count * part / parts), (int)((long)count * (part + 1) / parts)));
        }
    }
}
