using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace SariaMod
{
    // A bounded, reusable distribution over the visible silhouette. No entity
    // identity or behavior participates in choosing an attachment position.
    internal sealed class NpcIceBodyLayout
    {
        internal const int MaximumAttachments = 32;
        internal const int PatternCount = 3;
        private const int MaximumCandidates = 512;
        private const float SpacingFactor = 0.72f;
        private const float LargePromotionScale = 0.44f;
        private const float LargeRetentionScale = 0.34f;
        private readonly Anchor[] anchors;
        private readonly int opaqueWidth, opaqueHeight;

        internal int CacheBytes => anchors.Length == 0 ? 0 : 24 + anchors.Length * 12;
        internal int OpaquePixelCount { get; }

        private readonly struct Anchor
        {
            internal readonly Vector2 Position;
            internal readonly float Clearance;

            internal Anchor(Vector2 position, float clearance)
            {
                Position = position;
                Clearance = clearance;
            }
        }

        internal readonly struct Attachment
        {
            internal readonly Vector2 Position;
            internal readonly float Scale;
            internal readonly bool Large;
            internal readonly int Slot;
            internal readonly bool Coherent;
            internal readonly float FrozenRotation;
            internal readonly SpriteEffects FrozenEffects;

            internal Attachment(Vector2 position, float scale, bool large, int slot)
                : this(position, scale, large, slot, false) { }

            internal Attachment(Vector2 position, float scale, bool large, int slot, bool coherent)
                : this(position, scale, large, slot, coherent, 0f) { }

            internal Attachment(Vector2 position, float scale, bool large, int slot, bool coherent, float frozenRotation)
                : this(position, scale, large, slot, coherent, frozenRotation, SpriteEffects.None) { }

            internal Attachment(Vector2 position, float scale, bool large, int slot, bool coherent,
                float frozenRotation, SpriteEffects frozenEffects)
            {
                Position = position;
                Scale = scale;
                Large = large;
                Slot = slot;
                Coherent = coherent;
                FrozenRotation = frozenRotation;
                FrozenEffects = frozenEffects;
            }
        }

        private NpcIceBodyLayout(Anchor[] anchors, int opaquePixelCount, int width, int height)
        {
            this.anchors = anchors;
            OpaquePixelCount = opaquePixelCount;
            opaqueWidth = width;
            opaqueHeight = height;
        }

        internal static NpcIceBodyLayout Create(byte[] alpha, int width, int height, byte threshold = 48)
        {
            return CreatePattern(alpha, width, height, 0, threshold);
        }

        internal static NpcIceBodyLayout CreatePattern(byte[] alpha, int width, int height, int pattern, byte threshold = 48)
        {
            pattern = Math.Clamp(pattern, 0, PatternCount - 1);
            if (alpha == null || width <= 0 || height <= 0 || (long)width * height > alpha.Length)
                return Empty();

            int left = width, top = height, right = -1, bottom = -1, opaqueCount = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (alpha[x + y * width] < threshold) continue;
                    opaqueCount++;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
            if (opaqueCount == 0) return Empty();

            int boundsWidth = right - left + 1, boundsHeight = bottom - top + 1;
            // Crop to occupied bounds before adding a transparent border. The
            // result and its tie breaks do not depend on texture padding.
            int distanceWidth = boundsWidth + 2, distanceHeight = boundsHeight + 2;
            float[] distances = new float[checked(distanceWidth * distanceHeight)];
            for (int y = 0; y < boundsHeight; y++)
                for (int x = 0; x < boundsWidth; x++)
                    if (alpha[x + left + (y + top) * width] >= threshold)
                        distances[x + 1 + (y + 1) * distanceWidth] = 1e20f;

            BuildSquaredDistances(distances, distanceWidth, distanceHeight);
            int columns = Math.Clamp((int)Math.Sqrt(MaximumCandidates * (double)boundsWidth / boundsHeight),
                1, Math.Min(boundsWidth, MaximumCandidates));
            int rows = Math.Min(boundsHeight, MaximumCandidates / columns);
            Anchor[] cells = new Anchor[columns * rows];
            float[] centerDistances = new float[cells.Length];
            Array.Fill(centerDistances, float.PositiveInfinity);
            for (int y = 0; y < boundsHeight; y++)
            {
                int row = (int)((long)y * rows / boundsHeight);
                for (int x = 0; x < boundsWidth; x++)
                {
                    if (alpha[x + left + (y + top) * width] < threshold) continue;
                    int column = (int)((long)x * columns / boundsWidth);
                    int index = column + row * columns;
                    float clearance = MathF.Sqrt(distances[x + 1 + (y + 1) * distanceWidth]) - 0.5f;
                    float offsetX = x + 0.5f - (column + 0.5f) * boundsWidth / columns;
                    float offsetY = y + 0.5f - (row + 0.5f) * boundsHeight / rows;
                    float centerDistance = offsetX * offsetX + offsetY * offsetY;
                    // Every occupied cell supplies a real opaque pixel, even if
                    // a one-pixel appendage lies between ordinary sample lines.
                    if (clearance > cells[index].Clearance
                        || clearance == cells[index].Clearance && centerDistance < centerDistances[index])
                    {
                        cells[index] = new Anchor(new Vector2(x + left + 0.5f, y + top + 0.5f), clearance);
                        centerDistances[index] = centerDistance;
                    }
                }
            }

            int candidateCount = 0;
            for (int i = 0; i < cells.Length; i++)
                if (cells[i].Clearance > 0f) cells[candidateCount++] = cells[i];
            int anchorCount = Math.Min(MaximumAttachments, candidateCount);
            Anchor[] selected = new Anchor[anchorCount];
            float[] nearestDistances = new float[candidateCount];
            bool[] used = new bool[candidateCount];
            Array.Fill(nearestDistances, float.PositiveInfinity);
            Vector2 center = new Vector2(left + boundsWidth * 0.5f, top + boundsHeight * 0.5f);
            float broadestClearance = 0f;
            for (int i = 0; i < candidateCount; i++)
                broadestClearance = Math.Max(broadestClearance, cells[i].Clearance);
            float preferredInset = Math.Clamp(broadestClearance * 0.2f, 1f, 8f);
            Vector2 patternTarget = center + new Vector2(boundsWidth * 0.18f, boundsHeight * 0.10f)
                * (pattern == 1 ? -1f : 1f);
            float patternDistanceScale = Math.Max(1f, (float)boundsWidth * boundsWidth + (float)boundsHeight * boundsHeight);

            for (int slot = 0; slot < anchorCount; slot++)
            {
                int best = -1;
                float bestScore = float.NegativeInfinity, bestCenterDistance = float.PositiveInfinity;
                for (int i = 0; i < candidateCount; i++)
                {
                    if (used[i]) continue;
                    float score = slot == 0 ? cells[i].Clearance
                        : nearestDistances[i] * Math.Min(1f, cells[i].Clearance / preferredInset);
                    // Each saved pattern starts from a different well-supported
                    // body patch, then uses the same spacing and size fitting.
                    if (slot == 0 && pattern != 0)
                        score = Math.Min(cells[i].Clearance, Math.Max(preferredInset, broadestClearance * 0.7f))
                            / (1f + 12f * Vector2.DistanceSquared(cells[i].Position, patternTarget) / patternDistanceScale);
                    float centerDistance = Vector2.DistanceSquared(cells[i].Position, center);
                    if (score > bestScore || score == bestScore && centerDistance < bestCenterDistance)
                    {
                        best = i;
                        bestScore = score;
                        bestCenterDistance = centerDistance;
                    }
                }
                selected[slot] = cells[best];
                used[best] = true;
                for (int i = 0; i < candidateCount; i++)
                    nearestDistances[i] = Math.Min(nearestDistances[i],
                        Vector2.DistanceSquared(cells[i].Position, cells[best].Position));
            }

            return new NpcIceBodyLayout(selected, opaqueCount, boundsWidth, boundsHeight);
        }

        internal static float GetBodyChunkScale(float extent) => Math.Clamp(0.42f + extent / 220f, 0.48f, 0.95f);

        internal int WriteAttachments(float scaleX, float scaleY, Span<Attachment> destination, Span<byte> variants)
        {
            scaleX = Math.Abs(scaleX);
            scaleY = Math.Abs(scaleY);
            if (!float.IsFinite(scaleX) || !float.IsFinite(scaleY) || scaleX <= 0f || scaleY <= 0f
                || destination.Length == 0 || anchors.Length == 0) return 0;

            double worldArea = OpaquePixelCount * (double)scaleX * scaleY;
            float extent = Math.Max(opaqueWidth * scaleX, opaqueHeight * scaleY);
            int desiredCount = (int)Math.Min(MaximumAttachments,
                Math.Max(3d, Math.Max(2d + Math.Ceiling(worldArea / 1500d), 2d + Math.Ceiling(extent / 80d))));
            desiredCount = Math.Min(desiredCount, destination.Length);
            float bodyScale = GetBodyChunkScale(extent);
            float clearanceScale = Math.Min(scaleX, scaleY);
            int count = 0;
            for (int slot = 0; slot < anchors.Length && count < desiredCount; slot++)
            {
                Anchor anchor = anchors[slot];
                float shardScale = Math.Min(bodyScale, anchor.Clearance * clearanceScale / 6f);
                if (shardScale <= 0f) continue;
                bool fits = true;
                for (int previous = 0; previous < count; previous++)
                {
                    float separation = WorldDistance(anchor.Position, destination[previous].Position, scaleX, scaleY);
                    float minimumDistance = SpacingFactor * 10f * (shardScale + destination[previous].Scale);
                    if (separation < minimumDistance) { fits = false; break; }
                }
                if (!fits) continue;
                destination[count++] = new Attachment(anchor.Position, shardScale, false, slot);
            }

            int largeQuota = Math.Max(1, count / 3), largeCount = 0;
            // Retain existing large slots first. A lower exit threshold prevents
            // marginal animation/scale changes from swapping the shard texture.
            for (int i = 0; i < count && largeCount < largeQuota; i++)
            {
                int slot = destination[i].Slot;
                if (slot >= variants.Length || variants[slot] != 2) continue;
                float fittedScale = GetLargeScale(i, count, destination, scaleX, scaleY, bodyScale, clearanceScale);
                if (fittedScale < LargeRetentionScale) continue;
                destination[i] = new Attachment(destination[i].Position, fittedScale, true, slot);
                largeCount++;
            }

            Span<float> nearestLarge = stackalloc float[MaximumAttachments];
            for (int i = 0; i < count; i++)
            {
                nearestLarge[i] = float.PositiveInfinity;
                for (int j = 0; j < count; j++)
                    if (destination[j].Large)
                        nearestLarge[i] = Math.Min(nearestLarge[i],
                            WorldDistanceSquared(destination[i].Position, destination[j].Position, scaleX, scaleY));
            }
            uint considered = 0;
            while (largeCount < largeQuota)
            {
                int best = -1;
                float bestScore = float.NegativeInfinity;
                for (int i = 0; i < count; i++)
                {
                    if (destination[i].Large || (considered & (1u << i)) != 0) continue;
                    float clearance = anchors[destination[i].Slot].Clearance * clearanceScale;
                    // Spread the broad pieces too, rather than filling only the
                    // thickest central strip of a wide body with large artwork.
                    float score = largeCount == 0 ? clearance
                        : nearestLarge[i] * Math.Min(1f, clearance / (18f * bodyScale));
                    if (score > bestScore)
                    {
                        best = i;
                        bestScore = score;
                    }
                }
                if (best < 0) break;
                considered |= 1u << best;
                // Enlarging another shard can only reduce the remaining fit,
                // so each rejected candidate needs to be checked at most once.
                float fittedScale = GetLargeScale(best, count, destination, scaleX, scaleY, bodyScale, clearanceScale);
                if (fittedScale < LargePromotionScale) continue;
                Attachment old = destination[best];
                destination[best] = new Attachment(old.Position, fittedScale, true, old.Slot);
                for (int i = 0; i < count; i++)
                    nearestLarge[i] = Math.Min(nearestLarge[i],
                        WorldDistanceSquared(destination[i].Position, old.Position, scaleX, scaleY));
                largeCount++;
            }

            for (int i = 0; i < count; i++)
                if (destination[i].Slot < variants.Length)
                    variants[destination[i].Slot] = destination[i].Large ? (byte)2 : (byte)1;
            return count;
        }

        private float GetLargeScale(int index, int count, Span<Attachment> attachments,
            float scaleX, float scaleY, float bodyScale, float clearanceScale)
        {
            Attachment attachment = attachments[index];
            float scale = Math.Min(bodyScale, anchors[attachment.Slot].Clearance * clearanceScale / 18f);
            for (int i = 0; i < count; i++)
            {
                if (i == index) continue;
                float distance = WorldDistance(attachment.Position, attachments[i].Position, scaleX, scaleY);
                float otherRadius = (attachments[i].Large ? 24f : 10f) * attachments[i].Scale;
                scale = Math.Min(scale, (distance / SpacingFactor - otherRadius) / 24f);
            }
            return scale;
        }

        private static float WorldDistance(Vector2 first, Vector2 second, float scaleX, float scaleY)
        {
            return MathF.Sqrt(WorldDistanceSquared(first, second, scaleX, scaleY));
        }

        private static float WorldDistanceSquared(Vector2 first, Vector2 second, float scaleX, float scaleY)
        {
            float x = (first.X - second.X) * scaleX, y = (first.Y - second.Y) * scaleY;
            return x * x + y * y;
        }

        private static NpcIceBodyLayout Empty()
        {
            return new NpcIceBodyLayout(Array.Empty<Anchor>(), 0, 0, 0);
        }

        private static void BuildSquaredDistances(float[] distances, int width, int height)
        {
            int size = Math.Max(width, height);
            float[] input = new float[size], output = new float[size], boundaries = new float[size + 1];
            int[] sites = new int[size];
            for (int y = 0; y < height; y++)
            {
                Array.Copy(distances, y * width, input, 0, width);
                SquaredDistanceLine(input, output, width, sites, boundaries);
                Array.Copy(output, 0, distances, y * width, width);
            }
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++) input[y] = distances[x + y * width];
                SquaredDistanceLine(input, output, height, sites, boundaries);
                for (int y = 0; y < height; y++) distances[x + y * width] = output[y];
            }
        }

        private static void SquaredDistanceLine(float[] input, float[] output, int length, int[] sites, float[] boundaries)
        {
            int envelope = 0;
            sites[0] = 0;
            boundaries[0] = float.NegativeInfinity;
            boundaries[1] = float.PositiveInfinity;
            for (int position = 1; position < length; position++)
            {
                float intersection;
                do
                {
                    int site = sites[envelope];
                    intersection = ((input[position] + (float)position * position)
                        - (input[site] + (float)site * site)) / (2f * (position - site));
                    if (intersection > boundaries[envelope]) break;
                    envelope--;
                }
                while (envelope >= 0);
                envelope++;
                sites[envelope] = position;
                boundaries[envelope] = intersection;
                boundaries[envelope + 1] = float.PositiveInfinity;
            }
            envelope = 0;
            for (int position = 0; position < length; position++)
            {
                while (boundaries[envelope + 1] < position) envelope++;
                float distance = position - sites[envelope];
                output[position] = distance * distance + input[sites[envelope]];
            }
        }
    }
}
