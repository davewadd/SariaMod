using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using BitOperations = System.Numerics.BitOperations;

namespace SariaMod
{
    // Fit intact artwork once for the frozen pose. Candidate points are search
    // positions, not a rendered grid, and uncovered pixels never trigger resizing.
    internal static class NpcFrozenBodyLayout
    {
        internal const int MaximumPieces = 256;
        internal const float MaximumPlateScale = 0.95f;
        private const byte AlphaThreshold = 48;
        private const int MaximumCandidates = 192;
        private const int MaximumBodyAxis = 128;
        private const int MaximumGridAxis = 256;
        private const int MaximumFootprintWords = 131072;
        private const int AngleCount = 12;

        internal sealed class Artwork
        {
            internal readonly int Width, Height, OpaqueCount;
            private readonly byte[] alpha;
            internal bool Valid => alpha != null && OpaqueCount > 0;

            internal Artwork(Color[] pixels, int width, int height)
            {
                Width = width; Height = height;
                if (pixels == null || width <= 0 || height <= 0 || width > 1024 || height > 1024
                    || (long)width * height > pixels.Length) return;
                alpha = new byte[width * height];
                int opaque = 0;
                for (int i = 0; i < alpha.Length; i++)
                {
                    alpha[i] = pixels[i].A;
                    if (alpha[i] >= AlphaThreshold) opaque++;
                }
                OpaqueCount = opaque;
            }

            internal bool Contains(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height
                && alpha[x + y * Width] >= AlphaThreshold;
        }

        internal readonly struct Diagnostics
        {
            internal readonly int BodySamples, CoveredSamples, OutsideSamples, SmallAdded, LargeAdded;
            internal readonly int CandidateCount, GridWidth, GridHeight, FootprintBytes;
            internal readonly int ExteriorBudget, ExteriorRejections, GainRejections;
            internal readonly int TemplateRasters, TranslatedFootprints;
            internal readonly int RemovedSeeds, RedundantPieces, TripleSamples, MaximumDepth, DenseLargeRejections;
            internal readonly float MinimumUniqueFraction, MeanDepth;
            internal readonly int RefinedPieces, RefinementGain, DisconnectedBefore, DisconnectedAfter, DepthMismatches;
            internal readonly float MaximumRefinementDistance;
            internal readonly float SampleStep;
            internal readonly double PreparationMilliseconds;
            internal Diagnostics(int body, int covered, int outside, int small, int large, int candidates,
                int gridWidth, int gridHeight, int footprintBytes, int exteriorBudget,
                int exteriorRejections, int gainRejections, int templateRasters, int translatedFootprints, float sampleStep,
                double milliseconds, int removedSeeds, int redundantPieces, int tripleSamples,
                int maximumDepth, float minimumUniqueFraction, float meanDepth, int denseLargeRejections,
                int refinedPieces, int refinementGain, int disconnectedBefore, int disconnectedAfter,
                float maximumRefinementDistance, int depthMismatches)
            {
                BodySamples = body; CoveredSamples = covered; OutsideSamples = outside;
                SmallAdded = small; LargeAdded = large; CandidateCount = candidates;
                GridWidth = gridWidth; GridHeight = gridHeight; FootprintBytes = footprintBytes;
                ExteriorBudget = exteriorBudget; ExteriorRejections = exteriorRejections;
                GainRejections = gainRejections; TemplateRasters = templateRasters;
                TranslatedFootprints = translatedFootprints;
                SampleStep = sampleStep;
                PreparationMilliseconds = milliseconds;
                RemovedSeeds = removedSeeds; RedundantPieces = redundantPieces;
                TripleSamples = tripleSamples; MaximumDepth = maximumDepth;
                MinimumUniqueFraction = minimumUniqueFraction; MeanDepth = meanDepth;
                DenseLargeRejections = denseLargeRejections;
                RefinedPieces = refinedPieces; RefinementGain = refinementGain;
                DisconnectedBefore = disconnectedBefore; DisconnectedAfter = disconnectedAfter;
                MaximumRefinementDistance = maximumRefinementDistance; DepthMismatches = depthMismatches;
            }
        }

        internal static Diagnostics LastDiagnostics { get; private set; }
        internal static Vector4 LastPhaseMilliseconds { get; private set; }

        private sealed class Candidate
        {
            internal Vector2 Position;
            internal float Scale, Rotation, InitialScore;
            internal bool Large, Selected;
            internal int Inside, Outside;
            internal int[] Indices;
            internal ulong[] Words;
            internal NpcIceBodyLayout.Attachment Piece;
            internal SpriteEffects Effects;
        }

        private sealed class FootprintTemplate
        {
            internal int ReferenceIndex, MinX, MaxX, MinY, MaxY;
            internal int[] Indices;
            internal ulong[] Words;
            internal SpriteEffects Effects;
        }

        private sealed class Grid
        {
            internal readonly int Width, Height;
            internal readonly float Step;
            internal readonly Vector2 Origin;
            internal readonly ulong[] Body, Boundary, Covered, Scratch, Twice, Thrice;
            internal readonly ushort[] Depth;
            internal int BodyCount, PerimeterEdges;
            internal int OutsideCount, ExteriorBudget, ExteriorRejections, GainRejections;
            internal int TemplateRasters, TranslatedFootprints, DenseLargeRejections;
            internal int RefinedPieces, RefinementGain, DisconnectedBefore;
            internal float MaximumRefinementDistance;
            internal Grid(int width, int height, float step, Vector2 origin)
            {
                Width = width; Height = height; Step = step; Origin = origin;
                int words = (width * height + 63) / 64;
                Body = new ulong[words]; Boundary = new ulong[words];
                Covered = new ulong[words]; Scratch = new ulong[words];
                Twice = new ulong[words]; Thrice = new ulong[words];
                Depth = new ushort[width * height];
            }
            internal Vector2 Center(int index) => Origin
                + new Vector2(index % Width + 0.5f, index / Width + 0.5f) * Step;
            internal bool IsBody(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height
                && (Body[(x + y * Width) >> 6] & (1UL << ((x + y * Width) & 63))) != 0;
        }

        internal static NpcIceBodyLayout.Attachment[] Create(byte[] alpha, int width, int height,
            float scaleX, float scaleY, NpcIceBodyLayout.Attachment[] chilled,
            Artwork large, Artwork small, int npcIndex)
            => Create(alpha, width, height, scaleX, scaleY, chilled, large, small, npcIndex, chilled);

        internal static NpcIceBodyLayout.Attachment[] Create(byte[] alpha, int width, int height,
            float scaleX, float scaleY, NpcIceBodyLayout.Attachment[] chilled,
            Artwork large, Artwork small, int npcIndex, NpcIceBodyLayout.Attachment[] sizeReferences)
        {
            long started = Stopwatch.GetTimestamp();
            LastDiagnostics = default;
            LastPhaseMilliseconds = default;
            int seedCount = Math.Min(chilled?.Length ?? 0, NpcIceBodyLayout.MaximumAttachments);
            var pieces = new List<NpcIceBodyLayout.Attachment>(Math.Max(16, seedCount));
            int nextSlot = NpcIceBodyLayout.MaximumAttachments;
            for (int i = 0; i < seedCount; i++)
            {
                pieces.Add(chilled[i]);
                nextSlot = Math.Max(nextSlot, chilled[i].Slot + 1);
            }
            scaleX = Math.Abs(scaleX); scaleY = Math.Abs(scaleY);
            if (alpha == null || width <= 0 || height <= 0 || (long)width * height > alpha.Length
                || !float.IsFinite(scaleX) || !float.IsFinite(scaleY) || scaleX <= 0f || scaleY <= 0f
                || width * scaleX > 1024f || height * scaleY > 1024f
                || large?.Valid != true || small?.Valid != true)
                return pieces.ToArray();

            int left = width, top = height, right = -1, bottom = -1;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (alpha[x + y * width] < AlphaThreshold) continue;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
            }
            if (right < left) return pieces.ToArray();

            float extentX = (right - left + 1) * scaleX, extentY = (bottom - top + 1) * scaleY;
            float[] largeScales = KindScales(chilled, sizeReferences, true);
            float[] smallScales = KindScales(chilled, sizeReferences, false);
            float largeScale = largeScales.Length == 0 ? 0f : largeScales[0];
            float smallScale = smallScales.Length == 0 ? 0f : smallScales[0];
            float radius = Math.Max(Radius(large, largeScale), Radius(small, smallScale));
            for (int i = 0; i < seedCount; i++)
                radius = Math.Max(radius, Radius(chilled[i].Large ? large : small, chilled[i].Scale));
            if (!float.IsFinite(radius) || radius > 1024f) return pieces.ToArray();

            // At native sizes these centers match compositor world-pixel centers.
            // Coarser sampling for large bodies changes only the search, not art.
            float padding = MathF.Ceiling(radius) + 2f;
            Vector2 origin = new Vector2(MathF.Floor(left * scaleX) - padding,
                MathF.Floor(top * scaleY) - padding);
            float worldWidth = MathF.Ceiling((right + 1) * scaleX) - origin.X + padding;
            float worldHeight = MathF.Ceiling((bottom + 1) * scaleY) - origin.Y + padding;
            float step = MathF.Ceiling(Math.Max(1f, Math.Max(Math.Max(extentX, extentY) / MaximumBodyAxis,
                Math.Max(worldWidth, worldHeight) / MaximumGridAxis)));
            int gridWidth = Math.Min(MaximumGridAxis, (int)MathF.Ceiling(worldWidth / step));
            int gridHeight = Math.Min(MaximumGridAxis, (int)MathF.Ceiling(worldHeight / step));
            var grid = new Grid(gridWidth, gridHeight, step, origin);
            var bodyPoints = new List<int>();
            var edgePoints = new List<int>();
            for (int y = 0; y < gridHeight; y++)
            for (int x = 0; x < gridWidth; x++)
            {
                int index = x + y * gridWidth;
                Vector2 point = grid.Center(index);
                int sx = (int)MathF.Floor(point.X / scaleX), sy = (int)MathF.Floor(point.Y / scaleY);
                if ((uint)sx >= (uint)width || (uint)sy >= (uint)height
                    || alpha[sx + sy * width] < AlphaThreshold) continue;
                grid.Body[index >> 6] |= 1UL << (index & 63);
                bodyPoints.Add(index);
            }
            grid.BodyCount = bodyPoints.Count;
            if (grid.BodyCount == 0) return pieces.ToArray();
            foreach (int index in bodyPoints)
            {
                int x = index % gridWidth, y = index / gridWidth;
                int edges = (grid.IsBody(x - 1, y) ? 0 : 1) + (grid.IsBody(x + 1, y) ? 0 : 1)
                    + (grid.IsBody(x, y - 1) ? 0 : 1) + (grid.IsBody(x, y + 1) ? 0 : 1);
                if (edges == 0) continue;
                grid.PerimeterEdges += edges;
                grid.Boundary[index >> 6] |= 1UL << (index & 63);
                edgePoints.Add(index);
            }
            Vector2 bodyScale = new Vector2(scaleX, scaleY);
            var placed = new List<Candidate>();
            for (int i = 0; i < seedCount; i++)
            {
                NpcIceBodyLayout.Attachment seed = chilled[i];
                if (!float.IsFinite(seed.Scale) || seed.Scale <= 0f
                    || !float.IsFinite(seed.Position.X) || !float.IsFinite(seed.Position.Y)) continue;
                BurningBodyFlameVisuals.GetIceGoreTransform(seed.Scale,
                    npcIndex * 23 + seed.Slot * 37, (npcIndex + seed.Slot) % 2 == 0,
                    out float drawScale, out float rotation, out SpriteEffects effects);
                if (seed.Coherent) { rotation = seed.FrozenRotation; effects = seed.FrozenEffects; }
                Raster(grid, seed.Large ? large : small, seed.Position * bodyScale,
                    drawScale, rotation, effects, out int first, out int last);
                Candidate original = CaptureCandidate(grid, first, last, seed.Position, seed.Scale,
                    rotation, seed.Large, 0f);
                original.Piece = seed;
                original.Effects = effects;
                placed.Add(original);
                ChangeCoverage(grid, original, 1);
            }

            var centers = new List<int>(MaximumCandidates);
            var usedCenters = new HashSet<int>();
            AddCenters(edgePoints, MaximumCandidates / 2, centers, usedCenters);
            AddCenters(bodyPoints, MaximumCandidates - centers.Count, centers, usedCenters);
            // Duplicate edge picks must not reduce the intended bounded search.
            for (int i = 0; i < bodyPoints.Count && centers.Count < MaximumCandidates; i++)
                if (usedCenters.Add(bodyPoints[i])) centers.Add(bodyPoints[i]);

            var candidates = new List<Candidate>(centers.Count * 4);
            int footprintWords = 0;
            for (int i = 0; i < grid.Covered.Length; i++)
                grid.OutsideCount += BitOperations.PopCount(grid.Covered[i] & ~grid.Body[i]);
            grid.ExteriorBudget = Math.Max(grid.OutsideCount, grid.BodyCount / 3);
            long phaseStart = Stopwatch.GetTimestamp();
            foreach (float scale in largeScales)
                PrepareCandidates(grid, centers, large, scale, true, bodyScale, candidates, ref footprintWords);
            long largePrepared = Stopwatch.GetTimestamp();
            Select(grid, candidates, true, true, placed, ref nextSlot);
            Select(grid, candidates, true, false, placed, ref nextSlot);
            Refine(grid, candidates, placed, bodyScale);
            int pruneBudget = (int)(grid.BodyCount * 0.02f);
            Prune(grid, placed, ref pruneBudget);
            // Do not let pieces that will be discarded consume the gap-filler
            // budget or hide holes while Small candidates are prepared.
            RemoveDisconnectedSmall(grid, placed);
            long largeSelected = Stopwatch.GetTimestamp();
            foreach (float scale in smallScales)
                if (Math.Max(small.Width, small.Height) * scale >= 4f)
                    PrepareCandidates(grid, centers, small, scale, false, bodyScale, candidates, ref footprintWords);
            long smallPrepared = Stopwatch.GetTimestamp();
            Select(grid, candidates, false, false, placed, ref nextSlot);
            Prune(grid, placed, ref pruneBudget);
            RemoveDisconnectedSmall(grid, placed);
            long smallSelected = Stopwatch.GetTimestamp();
            float tickMilliseconds = 1000f / Stopwatch.Frequency;
            LastPhaseMilliseconds = new Vector4(largePrepared - phaseStart, largeSelected - largePrepared,
                smallPrepared - largeSelected, smallSelected - smallPrepared) * tickMilliseconds;
            pieces.Clear();
            int smallAdded = 0, largeAdded = 0;
            foreach (Candidate candidate in placed)
            {
                pieces.Add(candidate.Piece);
                if (candidate.Piece.Slot < NpcIceBodyLayout.MaximumAttachments) continue;
                if (candidate.Large) largeAdded++; else smallAdded++;
            }
            int covered = 0, outside = 0;
            for (int i = 0; i < grid.Covered.Length; i++)
            {
                covered += BitOperations.PopCount(grid.Covered[i] & grid.Body[i]);
                outside += BitOperations.PopCount(grid.Covered[i] & ~grid.Body[i]);
            }
            int depthSum = 0, tripleSamples = 0, maximumDepth = 0, redundantPieces = 0, keptSeeds = 0;
            float minimumUniqueFraction = 1f;
            int depthMismatches = 0;
            for (int index = 0; index < grid.Depth.Length; index++)
            {
                ulong bit = 1UL << (index & 63);
                if (((grid.Covered[index >> 6] & bit) != 0) != (grid.Depth[index] >= 1)
                    || ((grid.Twice[index >> 6] & bit) != 0) != (grid.Depth[index] >= 2)
                    || ((grid.Thrice[index >> 6] & bit) != 0) != (grid.Depth[index] >= 3)) depthMismatches++;
            }

            foreach (int index in bodyPoints)
            {
                int depth = grid.Depth[index];
                depthSum += depth;
                if (depth >= 3) tripleSamples++;
                maximumDepth = Math.Max(maximumDepth, depth);
            }
            foreach (Candidate candidate in placed)
            {
                int unique = UniqueCoverage(grid, candidate);
                if (unique == 0) redundantPieces++;
                minimumUniqueFraction = Math.Min(minimumUniqueFraction, unique / (float)Math.Max(1, candidate.Inside));
                if (candidate.Piece.Slot < NpcIceBodyLayout.MaximumAttachments) keptSeeds++;
            }
            LastDiagnostics = new Diagnostics(grid.BodyCount, covered, outside, smallAdded, largeAdded,
                centers.Count, gridWidth, gridHeight, footprintWords * (sizeof(int) + sizeof(ulong)),
                grid.ExteriorBudget, grid.ExteriorRejections, grid.GainRejections,
                grid.TemplateRasters, grid.TranslatedFootprints, step,
                (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency,
                seedCount - keptSeeds, redundantPieces, tripleSamples, maximumDepth,
                minimumUniqueFraction, depthSum / (float)grid.BodyCount, grid.DenseLargeRejections,
                grid.RefinedPieces, grid.RefinementGain, grid.DisconnectedBefore, DisconnectedCount(placed),
                grid.MaximumRefinementDistance, depthMismatches);
            return pieces.ToArray();
        }

        private static float[] KindScales(NpcIceBodyLayout.Attachment[] seeds,
            NpcIceBodyLayout.Attachment[] references, bool large)
        {
            var scales = new List<float>();
            void Collect(NpcIceBodyLayout.Attachment[] source)
            {
                if (source == null) return;
                foreach (var piece in source)
                    if (piece.Large == large && float.IsFinite(piece.Scale) && piece.Scale > 0f
                        && !scales.Contains(piece.Scale)) scales.Add(piece.Scale);
            }
            Collect(seeds);
            if (scales.Count == 0) Collect(references);
            scales.Sort((a, b) => b.CompareTo(a));
            // A few existing sizes are sufficient; never invent a size to fill a hole.
            if (scales.Count > 3) scales.RemoveRange(3, scales.Count - 3);
            return scales.ToArray();
        }

        private static float Radius(Artwork art, float scale)
            => float.IsFinite(scale) && scale > 0f
                ? MathF.Sqrt((float)art.Width * art.Width + (float)art.Height * art.Height) * scale * 0.5f : 0f;

        private static void AddCenters(List<int> points, int count, List<int> result, HashSet<int> used)
        {
            count = Math.Min(count, points.Count);
            for (int i = 0; i < count; i++)
            {
                int point = points[count == 1 ? points.Count / 2 : i * (points.Count - 1) / (count - 1)];
                if (used.Add(point)) result.Add(point);
            }
        }

        private static Candidate CaptureCandidate(Grid grid, int first, int last, Vector2 position,
            float scale, float rotation, bool large, float score)
        {
            int count = 0, inside = 0, outside = 0;
            for (int word = first; word <= last; word++)
            {
                ulong bits = grid.Scratch[word];
                if (bits == 0) continue;
                count++;
                inside += BitOperations.PopCount(bits & grid.Body[word]);
                outside += BitOperations.PopCount(bits & ~grid.Body[word]);
            }
            var result = new Candidate { Position = position, Scale = scale, Rotation = rotation,
                Large = large, InitialScore = score, Inside = inside, Outside = outside,
                Indices = new int[count], Words = new ulong[count] };
            int entry = 0;
            for (int word = first; word <= last; word++)
                if (grid.Scratch[word] != 0)
                { result.Indices[entry] = word; result.Words[entry++] = grid.Scratch[word]; }
            return result;
        }

        private static void ChangeCoverage(Grid grid, Candidate candidate, int delta)
        {
            for (int i = 0; i < candidate.Words.Length; i++)
            {
                int word = candidate.Indices[i];
                ulong bits = candidate.Words[i];
                while (bits != 0)
                {
                    int bit = BitOperations.TrailingZeroCount(bits), index = word * 64 + bit;
                    ushort before = grid.Depth[index];
                    grid.Depth[index] = (ushort)(before + delta);
                    if (before == 0 && delta > 0) grid.Covered[word] |= 1UL << bit;
                    else if (before == 1 && delta < 0) grid.Covered[word] &= ~(1UL << bit);
                    if (grid.Depth[index] >= 2) grid.Twice[word] |= 1UL << bit;
                    else grid.Twice[word] &= ~(1UL << bit);
                    if (grid.Depth[index] >= 3) grid.Thrice[word] |= 1UL << bit;
                    else grid.Thrice[word] &= ~(1UL << bit);
                    bits &= bits - 1;
                }
            }
        }

        private static void Measure(Grid grid, Candidate candidate, out int fresh, out int boundary,
            out int outside, out int overlap, out int triple, out int fourth)
        {
            fresh = boundary = outside = overlap = triple = fourth = 0;
            for (int i = 0; i < candidate.Words.Length; i++)
            {
                int word = candidate.Indices[i];
                ulong bits = candidate.Words[i], exposed = bits & ~grid.Covered[word];
                fresh += BitOperations.PopCount(exposed & grid.Body[word]);
                boundary += BitOperations.PopCount(exposed & grid.Boundary[word]);
                outside += BitOperations.PopCount(exposed & ~grid.Body[word]);
                overlap += BitOperations.PopCount(bits & grid.Covered[word] & grid.Body[word]);
                triple += BitOperations.PopCount(bits & grid.Body[word] & grid.Twice[word]);
                fourth += BitOperations.PopCount(bits & grid.Body[word] & grid.Thrice[word]);
            }
        }

        private static void PrepareCandidates(Grid grid, List<int> centers, Artwork art, float scale,
            bool large, Vector2 bodyScale, List<Candidate> output, ref int storedWords)
        {
            var templates = CreateTemplateSet(grid, art, scale, centers[0]);
            int ordinal = 0;
            foreach (int index in centers)
            {
                int centerOrdinal = ordinal++;
                Candidate best = null, second = null;
                Vector2 center = grid.Center(index);
                for (int angle = 0; angle < AngleCount; angle++)
                {
                    float rotation = angle * MathHelper.TwoPi / AngleCount;
                    SpriteEffects effects = (SpriteEffects)((centerOrdinal + angle * 3) & 3);
                    RasterOrientedCandidate(grid, art, scale, rotation,
                        templates[(int)effects * AngleCount + angle], index, effects,
                        out int first, out int last);
                    int inside = 0, outside = 0, fresh = 0, boundary = 0;
                    for (int word = first; word <= last; word++)
                    {
                        ulong bits = grid.Scratch[word], exposed = bits & ~grid.Covered[word];
                        inside += BitOperations.PopCount(bits & grid.Body[word]);
                        outside += BitOperations.PopCount(bits & ~grid.Body[word]);
                        fresh += BitOperations.PopCount(exposed & grid.Body[word]);
                        boundary += BitOperations.PopCount(exposed & grid.Boundary[word]);
                    }
                    if (inside == 0 || inside < (inside + outside) * 0.60f) continue;
                    if (fresh < Math.Max(2f, inside * (large ? 0.25f : 0.35f))) continue;
                    float score = fresh + boundary * 0.75f - outside * 0.5f;
                    if (score <= 0f || second != null && score <= second.InitialScore) continue;
                    Candidate candidate = CaptureCandidate(grid, first, last, center / bodyScale,
                        scale, rotation, large, score);
                    candidate.Effects = effects;
                    if (storedWords + candidate.Words.Length > MaximumFootprintWords) continue;
                    if (best == null || score > best.InitialScore) { second = best; best = candidate; }
                    else second = candidate;
                }
                if (best != null && storedWords + best.Words.Length <= MaximumFootprintWords)
                { output.Add(best); storedWords += best.Words.Length; }
                if (second != null && storedWords + second.Words.Length <= MaximumFootprintWords)
                { output.Add(second); storedWords += second.Words.Length; }
            }
        }

        private static void Select(Grid grid, List<Candidate> candidates, bool large, bool outline,
            List<Candidate> placed, ref int nextSlot)
        {
            int covered = 0;
            for (int word = 0; word < grid.Body.Length; word++)
                covered += BitOperations.PopCount(grid.Covered[word] & grid.Body[word]);
            while (placed.Count < MaximumPieces && covered < grid.BodyCount * (outline ? 0.75f : 0.98f))
            {
                int largeCount = 0, smallCount = 0;
                foreach (Candidate piece in placed) { if (piece.Large) largeCount++; else smallCount++; }
                if (!large && smallCount + 1 >= largeCount) break;
                bool[] connected = large ? null : Connected(placed);
                Candidate best = null;
                float bestScore = 0f;
                int bestFresh = 0, bestOutside = 0;
                foreach (Candidate candidate in candidates)
                {
                    if (candidate.Selected || candidate.Large != large) continue;
                    Measure(grid, candidate, out int fresh, out int boundary, out int outside,
                        out int overlap, out int triple, out int fourth);
                    if (large && fourth > candidate.Inside * 0.25f) grid.DenseLargeRejections++;
                    if (fresh < Math.Max(2f, candidate.Inside * (large ? 0.25f : 0.35f))
                        || !large && overlap < 2 || outline && boundary < 3
                        || fourth > candidate.Inside * 0.25f)
                    { grid.GainRejections++; continue; }
                    if (grid.OutsideCount + outside > grid.ExteriorBudget)
                    { grid.ExteriorRejections++; continue; }
                    float score = fresh + (outline ? boundary * 1.5f : 0f)
                        - outside * 0.5f - triple * 1.5f;
                    if (score <= bestScore) continue;
                    if (SimilarNeighbor(candidate, placed) || !large && !TouchesConnected(candidate, placed, connected)) continue;
                    bestScore = score; best = candidate; bestFresh = fresh; bestOutside = outside;
                }
                if (best == null) break;
                best.Selected = true;
                best.Piece = new NpcIceBodyLayout.Attachment(best.Position, best.Scale, best.Large,
                    nextSlot++, true, best.Rotation, best.Effects);
                placed.Add(best);
                ChangeCoverage(grid, best, 1);
                covered += bestFresh;
                grid.OutsideCount += bestOutside;
            }
        }

        private static bool Overlaps(Candidate a, Candidate b)
        {
            int left = 0, right = 0, overlap = 0;
            while (left < a.Indices.Length && right < b.Indices.Length)
            {
                int difference = a.Indices[left] - b.Indices[right];
                if (difference < 0) { left++; continue; }
                if (difference > 0) { right++; continue; }
                overlap += BitOperations.PopCount(a.Words[left++] & b.Words[right++]);
                if (overlap >= 2) return true;
            }
            return false;
        }

        private static bool[] Connected(List<Candidate> placed)
        {
            var result = new bool[placed.Count];
            for (int i = 0; i < placed.Count; i++) result[i] = placed[i].Large;
            bool changed;
            do
            {
                changed = false;
                for (int i = 0; i < placed.Count; i++)
                {
                    if (result[i]) continue;
                    for (int j = 0; j < placed.Count; j++)
                    {
                        if (!result[j] || !Overlaps(placed[i], placed[j])) continue;
                        result[i] = true; changed = true; break;
                    }
                }
            } while (changed);
            return result;
        }

        private static int DisconnectedCount(List<Candidate> placed)
        {
            bool[] connected = Connected(placed);
            int count = 0;
            for (int i = 0; i < connected.Length; i++)
                if (!placed[i].Large && !connected[i]) count++;
            return count;
        }

        private static bool TouchesConnected(Candidate candidate, List<Candidate> placed, bool[] connected)
        {
            for (int i = 0; i < placed.Count; i++)
                if (connected[i] && Overlaps(candidate, placed[i])) return true;
            return false;
        }

        private static void RemoveDisconnectedSmall(Grid grid, List<Candidate> placed)
        {
            bool hasLarge = false;
            foreach (Candidate candidate in placed) hasLarge |= candidate.Large;
            // A tiny body with no valid Large donor cannot form this graph.
            if (!hasLarge) return;
            bool[] connected = Connected(placed);
            for (int i = placed.Count - 1; i >= 0; i--)
                if (!placed[i].Large && !connected[i])
                { ChangeCoverage(grid, placed[i], -1); placed.RemoveAt(i); }
            RefreshOutside(grid);
        }

        private static bool SimilarNeighbor(Candidate candidate, List<Candidate> placed)
        {
            Vector2 x = Axis(candidate.Rotation, candidate.Effects, false);
            Vector2 y = Axis(candidate.Rotation, candidate.Effects, true);
            foreach (Candidate other in placed)
            {
                if (ReferenceEquals(candidate, other) || candidate.Large != other.Large || !Overlaps(candidate, other)) continue;
                if (Vector2.Dot(x, Axis(other.Rotation, other.Effects, false)) > 0.9659f
                    && Vector2.Dot(y, Axis(other.Rotation, other.Effects, true)) > 0.9659f) return true;
            }
            return false;
        }

        private static Vector2 Axis(float rotation, SpriteEffects effects, bool vertical)
        {
            Vector2 axis = vertical ? new Vector2(-MathF.Sin(rotation), MathF.Cos(rotation))
                : new Vector2(MathF.Cos(rotation), MathF.Sin(rotation));
            SpriteEffects flip = vertical ? SpriteEffects.FlipVertically : SpriteEffects.FlipHorizontally;
            return (effects & flip) != 0 ? -axis : axis;
        }

        private static void RefreshOutside(Grid grid)
        {
            grid.OutsideCount = 0;
            for (int word = 0; word < grid.Body.Length; word++)
                grid.OutsideCount += BitOperations.PopCount(grid.Covered[word] & ~grid.Body[word]);
        }

        private static void Refine(Grid grid, List<Candidate> candidates, List<Candidate> placed, Vector2 bodyScale)
        {
            grid.DisconnectedBefore = DisconnectedCount(placed);
            for (int sweep = 0; sweep < 2 && grid.RefinedPieces < 8; sweep++)
            for (int i = 0; i < placed.Count && i < 32 && grid.RefinedPieces < 8; i++)
            {
                Candidate original = placed[i];
                if (!original.Large || original.Piece.Slot < NpcIceBodyLayout.MaximumAttachments) continue;
                int lost = UniqueCoverage(grid, original), disconnected = DisconnectedCount(placed);
                ChangeCoverage(grid, original, -1);
                RefreshOutside(grid);
                Candidate best = null;
                float bestScore = 0f;
                int bestGain = 0;
                foreach (Candidate candidate in candidates)
                {
                    if (candidate.Selected || !candidate.Large || candidate.Scale != original.Scale
                        || Vector2.DistanceSquared(candidate.Position * bodyScale, original.Position * bodyScale)
                            > 64f * original.Scale * original.Scale) continue;
                    Measure(grid, candidate, out int fresh, out _, out int outside, out _, out _, out int fourth);
                    int gain = fresh - lost;
                    if (gain < 0 || fourth > candidate.Inside * 0.25f
                        || grid.OutsideCount + outside > grid.ExteriorBudget) continue;
                    placed[i] = candidate;
                    if (SimilarNeighbor(candidate, placed)) { placed[i] = original; continue; }
                    ChangeCoverage(grid, candidate, 1);
                    bool valid = UniqueCoverage(grid, candidate) >= Math.Max(2f, candidate.Inside * 0.08f);
                    foreach (Candidate other in placed)
                        if (other.Large && UniqueCoverage(grid, other) < Math.Max(2f, other.Inside * 0.08f)) valid = false;
                    int joined = disconnected - DisconnectedCount(placed);
                    float score = gain + joined * grid.BodyCount * 0.015f;
                    if (valid && (gain > 0 || joined > 0) && score > bestScore)
                    { best = candidate; bestScore = score; bestGain = gain; }
                    ChangeCoverage(grid, candidate, -1);
                    placed[i] = original;
                }
                if (best == null) ChangeCoverage(grid, original, 1);
                else
                {
                    best.Selected = true;
                    best.Piece = new NpcIceBodyLayout.Attachment(best.Position, best.Scale, true,
                        original.Piece.Slot, true, best.Rotation, best.Effects);
                    placed[i] = best;
                    ChangeCoverage(grid, best, 1);
                    grid.RefinedPieces++;
                    grid.RefinementGain += bestGain;
                    grid.MaximumRefinementDistance = Math.Max(grid.MaximumRefinementDistance,
                        Vector2.Distance(best.Position * bodyScale, original.Position * bodyScale));
                }
                RefreshOutside(grid);
            }
        }
        private static int UniqueCoverage(Grid grid, Candidate candidate)
        {
            int unique = 0;
            for (int i = 0; i < candidate.Words.Length; i++)
            {
                int word = candidate.Indices[i];
                unique += BitOperations.PopCount(candidate.Words[i] & grid.Body[word]
                    & grid.Covered[word] & ~grid.Twice[word]);
            }
            return unique;
        }

        private static void Prune(Grid grid, List<Candidate> placed, ref int lossBudget)
        {
            // Re-evaluate after each removal. Two duplicate pieces must not both
            // disappear just because neither was unique in the original set.
            while (true)
            {
                Candidate worst = null;
                int worstUnique = int.MaxValue;
                foreach (Candidate candidate in placed)
                {
                    int unique = UniqueCoverage(grid, candidate);
                    if (unique >= Math.Max(2f, candidate.Inside * 0.08f) || unique > lossBudget) continue;
                    if (unique < worstUnique || unique == worstUnique && !candidate.Large)
                    { worst = candidate; worstUnique = unique; }
                }
                if (worst == null) break;
                lossBudget -= worstUnique;
                ChangeCoverage(grid, worst, -1);
                placed.Remove(worst);
            }
            grid.OutsideCount = 0;
            for (int word = 0; word < grid.Body.Length; word++)
                grid.OutsideCount += BitOperations.PopCount(grid.Covered[word] & ~grid.Body[word]);
        }
        private static FootprintTemplate[] CreateTemplateSet(Grid grid, Artwork art, float scale, int referenceIndex)
        {
            var templates = new FootprintTemplate[AngleCount * 4];
            if (grid.Step <= 0f || grid.Step != MathF.Floor(grid.Step)
                || grid.Origin.X != MathF.Floor(grid.Origin.X) || grid.Origin.Y != MathF.Floor(grid.Origin.Y)
                || Math.Abs(grid.Origin.X) + grid.Width * grid.Step > 8192f
                || Math.Abs(grid.Origin.Y) + grid.Height * grid.Step > 8192f
                || (uint)referenceIndex >= (uint)(grid.Width * grid.Height)) return templates;
            int referenceX = referenceIndex % grid.Width, referenceY = referenceIndex / grid.Width;
            float radius = Radius(art, scale);
            int margin = (int)MathF.Ceiling(radius / grid.Step) + 1;
            if (referenceX - margin < 0 || referenceY - margin < 0
                || referenceX + margin >= grid.Width || referenceY + margin >= grid.Height) return templates;
            Vector2 center = grid.Center(referenceIndex);
            int left = Math.Max(0, (int)MathF.Floor((center.X - radius - grid.Origin.X) / grid.Step));
            int right = Math.Min(grid.Width - 1, (int)MathF.Ceiling((center.X + radius - grid.Origin.X) / grid.Step));
            int top = Math.Max(0, (int)MathF.Floor((center.Y - radius - grid.Origin.Y) / grid.Step));
            int bottom = Math.Min(grid.Height - 1, (int)MathF.Ceiling((center.Y + radius - grid.Origin.Y) / grid.Step));
            var masks = new ulong[4][];
            for (int flip = 0; flip < 4; flip++) masks[flip] = new ulong[grid.Scratch.Length];
            for (int angle = 0; angle < AngleCount; angle++)
            {
                float rotation = angle * MathHelper.TwoPi / AngleCount;
                float sin = MathF.Sin(rotation), cos = MathF.Cos(rotation);
                foreach (ulong[] mask in masks) Array.Clear(mask, 0, mask.Length);
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                {
                    int index = x + y * grid.Width, word = index >> 6;
                    ulong bit = 1UL << (index & 63);
                    Vector2 point = grid.Center(index) - center;
                    float u = (cos * point.X + sin * point.Y) / scale + art.Width * 0.5f;
                    float v = (-sin * point.X + cos * point.Y) / scale + art.Height * 0.5f;
                    int normalX = (int)MathF.Floor(u), normalY = (int)MathF.Floor(v);
                    int flippedX = (int)MathF.Floor(art.Width - u), flippedY = (int)MathF.Floor(art.Height - v);
                    if (art.Contains(normalX, normalY)) masks[0][word] |= bit;
                    if (art.Contains(flippedX, normalY)) masks[1][word] |= bit;
                    if (art.Contains(normalX, flippedY)) masks[2][word] |= bit;
                    if (art.Contains(flippedX, flippedY)) masks[3][word] |= bit;
                }
                for (int flip = 0; flip < 4; flip++)
                {
                    ulong[] mask = masks[flip];
                    int count = 0;
                    foreach (ulong bits in mask) if (bits != 0) count++;
                    grid.TemplateRasters++;
                    if (count == 0) continue;
                    var template = new FootprintTemplate { ReferenceIndex = referenceIndex,
                        Effects = (SpriteEffects)flip, Indices = new int[count], Words = new ulong[count],
                        MinX = int.MaxValue, MinY = int.MaxValue, MaxX = int.MinValue, MaxY = int.MinValue };
                    int entry = 0;
                    for (int word = 0; word < mask.Length; word++)
                    {
                        ulong bits = mask[word];
                        if (bits == 0) continue;
                        template.Indices[entry] = word; template.Words[entry++] = bits;
                        while (bits != 0)
                        {
                            int pixel = word * 64 + BitOperations.TrailingZeroCount(bits);
                            int dx = pixel % grid.Width - referenceX, dy = pixel / grid.Width - referenceY;
                            template.MinX = Math.Min(template.MinX, dx); template.MaxX = Math.Max(template.MaxX, dx);
                            template.MinY = Math.Min(template.MinY, dy); template.MaxY = Math.Max(template.MaxY, dy);
                            bits &= bits - 1;
                        }
                    }
                    templates[flip * AngleCount + angle] = template;
                }
            }
            return templates;
        }
        private static FootprintTemplate CreateTemplate(Grid grid, Artwork art, float scale,
            float rotation, int referenceIndex)
            => CreateOrientedTemplate(grid, art, scale, rotation, referenceIndex, SpriteEffects.None);

        private static FootprintTemplate CreateOrientedTemplate(Grid grid, Artwork art, float scale,
            float rotation, int referenceIndex, SpriteEffects effects)
        {
            if (grid.Step <= 0f || grid.Step != MathF.Floor(grid.Step)
                || grid.Origin.X != MathF.Floor(grid.Origin.X) || grid.Origin.Y != MathF.Floor(grid.Origin.Y)
                || Math.Abs(grid.Origin.X) + grid.Width * grid.Step > 8192f
                || Math.Abs(grid.Origin.Y) + grid.Height * grid.Step > 8192f
                || (uint)referenceIndex >= (uint)(grid.Width * grid.Height)) return null;
            int referenceX = referenceIndex % grid.Width, referenceY = referenceIndex / grid.Width;
            int margin = (int)MathF.Ceiling(Radius(art, scale) / grid.Step) + 1;
            if (referenceX - margin < 0 || referenceY - margin < 0
                || referenceX + margin >= grid.Width || referenceY + margin >= grid.Height) return null;

            // Integral sample steps and origins give exactly representable
            // half-integer centers. Translation retains the existing inverse
            // raster's samples, including its nearest-pixel edge decisions.
            Raster(grid, art, grid.Center(referenceIndex), scale, rotation, effects,
                out int first, out int last);
            grid.TemplateRasters++;
            int count = 0;
            for (int word = first; word <= last; word++)
                if (grid.Scratch[word] != 0) count++;
            if (count == 0) return null;
            var template = new FootprintTemplate { ReferenceIndex = referenceIndex,
                Effects = effects,
                Indices = new int[count], Words = new ulong[count],
                MinX = int.MaxValue, MinY = int.MaxValue, MaxX = int.MinValue, MaxY = int.MinValue };
            int entry = 0;
            for (int word = first; word <= last; word++)
            {
                ulong bits = grid.Scratch[word];
                if (bits == 0) continue;
                template.Indices[entry] = word; template.Words[entry++] = bits;
                while (bits != 0)
                {
                    int pixel = word * 64 + BitOperations.TrailingZeroCount(bits);
                    int dx = pixel % grid.Width - referenceX, dy = pixel / grid.Width - referenceY;
                    template.MinX = Math.Min(template.MinX, dx); template.MaxX = Math.Max(template.MaxX, dx);
                    template.MinY = Math.Min(template.MinY, dy); template.MaxY = Math.Max(template.MaxY, dy);
                    bits &= bits - 1;
                }
            }
            return template;
        }

        private static bool RasterCandidate(Grid grid, Artwork art, float scale, float rotation,
            FootprintTemplate template, int targetIndex, out int first, out int last)
            => RasterOrientedCandidate(grid, art, scale, rotation, template, targetIndex,
                SpriteEffects.None, out first, out last);

        private static bool RasterOrientedCandidate(Grid grid, Artwork art, float scale, float rotation,
            FootprintTemplate template, int targetIndex, SpriteEffects effects, out int first, out int last)
        {
            int x = targetIndex % grid.Width, y = targetIndex / grid.Width;
            if (template == null || grid.Step != MathF.Floor(grid.Step)
                || x + template.MinX < 0 || x + template.MaxX >= grid.Width
                || y + template.MinY < 0 || y + template.MaxY >= grid.Height)
            {
                Raster(grid, art, grid.Center(targetIndex), scale, rotation, effects,
                    out first, out last);
                return false;
            }
            Array.Clear(grid.Scratch, 0, grid.Scratch.Length);
            int delta = targetIndex - template.ReferenceIndex, wordDelta = delta >> 6, shift = delta & 63;
            first = grid.Scratch.Length; last = -1;
            for (int i = 0; i < template.Words.Length; i++)
            {
                int word = template.Indices[i] + wordDelta;
                ulong low = template.Words[i] << shift;
                if (low != 0 && (uint)word < (uint)grid.Scratch.Length)
                {
                    grid.Scratch[word] |= low; first = Math.Min(first, word); last = Math.Max(last, word);
                }
                if (shift == 0) continue;
                ulong high = template.Words[i] >> (64 - shift);
                if (high != 0 && (uint)(word + 1) < (uint)grid.Scratch.Length)
                {
                    grid.Scratch[word + 1] |= high;
                    first = Math.Min(first, word + 1); last = Math.Max(last, word + 1);
                }
            }
            grid.TranslatedFootprints++;
            return true;
        }

        private static void Raster(Grid grid, Artwork art, Vector2 center, float scale, float rotation,
            SpriteEffects effects, out int first, out int last)
        {
            Array.Clear(grid.Scratch, 0, grid.Scratch.Length);
            float radius = Radius(art, scale);
            int left = Math.Max(0, (int)MathF.Floor((center.X - radius - grid.Origin.X) / grid.Step));
            int right = Math.Min(grid.Width - 1, (int)MathF.Ceiling((center.X + radius - grid.Origin.X) / grid.Step));
            int top = Math.Max(0, (int)MathF.Floor((center.Y - radius - grid.Origin.Y) / grid.Step));
            int bottom = Math.Min(grid.Height - 1, (int)MathF.Ceiling((center.Y + radius - grid.Origin.Y) / grid.Step));
            first = grid.Scratch.Length; last = -1;
            float sin = MathF.Sin(rotation), cos = MathF.Cos(rotation);
            for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
            {
                int index = x + y * grid.Width;
                Vector2 point = grid.Center(index) - center;
                float u = (cos * point.X + sin * point.Y) / scale + art.Width * 0.5f;
                float v = (-sin * point.X + cos * point.Y) / scale + art.Height * 0.5f;
                if ((effects & SpriteEffects.FlipHorizontally) != 0) u = art.Width - u;
                if ((effects & SpriteEffects.FlipVertically) != 0) v = art.Height - v;
                if (!art.Contains((int)MathF.Floor(u), (int)MathF.Floor(v))) continue;
                int word = index >> 6;
                grid.Scratch[word] |= 1UL << (index & 63);
                first = Math.Min(first, word); last = Math.Max(last, word);
            }
        }
    }
}
