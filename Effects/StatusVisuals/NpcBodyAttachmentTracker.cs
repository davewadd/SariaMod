using System;
using Microsoft.Xna.Framework;

namespace SariaMod
{
    // Keep an attachment's source-canvas identity across animation frames. A
    // silhouette change can hide a slot, but cannot transfer it to another limb.
    internal sealed class NpcBodyAttachmentTracker
    {
        private const byte AlphaThreshold = 48;
        private readonly Anchor[] anchors;
        private readonly int sourceWidth, sourceHeight;

        private struct Anchor
        {
            internal readonly Vector2 Seed;
            internal Vector2 PreviousNormalized;

            internal Anchor(Vector2 seed, int width, int height)
            {
                Seed = seed;
                PreviousNormalized = new Vector2(seed.X / width, seed.Y / height);
            }
        }

        internal NpcBodyAttachmentTracker(ReadOnlySpan<Vector2> points, int width, int height)
        {
            sourceWidth = width;
            sourceHeight = height;
            if (width <= 0 || height <= 0)
            {
                anchors = Array.Empty<Anchor>();
                return;
            }

            anchors = new Anchor[points.Length];
            for (int i = 0; i < points.Length; i++)
                anchors[i] = new Anchor(points[i], width, height);
        }

        internal bool TryResolve(byte[] alpha, int width, int height, int slot, out Vector2 position)
        {
            position = default;
            if (alpha == null || width <= 0 || height <= 0 ||
                (long)width * height > alpha.Length || (uint)slot >= (uint)anchors.Length)
                return false;

            ref Anchor anchor = ref anchors[slot];
            Vector2 source = anchor.Seed;
            if (!float.IsFinite(source.X) || !float.IsFinite(source.Y) ||
                source.X < 0f || source.Y < 0f || source.X >= sourceWidth || source.Y >= sourceHeight)
                return false;

            Vector2 seed = new Vector2(source.X * ((float)width / sourceWidth),
                source.Y * ((float)height / sourceHeight));
            int seedX = (int)seed.X, seedY = (int)seed.Y;
            if (seedX < width && seedY < height && alpha[seedX + seedY * width] >= AlphaThreshold)
            {
                position = seed;
                anchor.PreviousNormalized = new Vector2(seed.X / width, seed.Y / height);
                return true;
            }

            float radius = Math.Clamp(Math.Min(width, height) * 0.06f, 2f, 6f);
            float radiusSquared = radius * radius;
            int left = Math.Max(0, (int)Math.Floor(seed.X - radius));
            int top = Math.Max(0, (int)Math.Floor(seed.Y - radius));
            int right = Math.Min(width - 1, (int)Math.Floor(seed.X + radius));
            int bottom = Math.Min(height - 1, (int)Math.Floor(seed.Y + radius));
            Vector2 previous = new Vector2(anchor.PreviousNormalized.X * width,
                anchor.PreviousNormalized.Y * height);
            float bestDistance = float.MaxValue, bestPreviousDistance = float.MaxValue;
            bool found = false;

            for (int y = top; y <= bottom; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    if (alpha[x + y * width] < AlphaThreshold)
                        continue;

                    Vector2 candidate = new Vector2(x + 0.5f, y + 0.5f);
                    float distance = Vector2.DistanceSquared(seed, candidate);
                    if (distance > radiusSquared || distance > bestDistance)
                        continue;

                    float previousDistance = Vector2.DistanceSquared(previous, candidate);
                    if (distance == bestDistance && previousDistance >= bestPreviousDistance)
                        continue;

                    found = true;
                    position = candidate;
                    bestDistance = distance;
                    bestPreviousDistance = previousDistance;
                }
            }

            if (found)
                anchor.PreviousNormalized = new Vector2(position.X / width, position.Y / height);
            return found;
        }
    }
}
