using System;
using Microsoft.Xna.Framework;

namespace SariaMod.Items.Strange
{
    public sealed partial class PsychicFieldReserveVisuals
    {
        private const int HeadGridSize = 1024;
        private const float HeadCellSize = 64f;
        private static readonly int[] headBuckets = new int[HeadGridSize];
        private static readonly int[] headNext = new int[MaximumSpirits];
        private static readonly int[] headSource = new int[MaximumSpirits];
        private static readonly float[] headSourceCover = new float[MaximumSpirits];
        private static readonly float[] headCover = new float[MaximumSpirits];

        private static int HeadBucket(int x, int y) => unchecked(x * 73856093 ^ y * 19349663) & (HeadGridSize - 1);
        private static int HeadCell(float value) => (int)MathF.Floor(value / HeadCellSize);

        private static void PrepareHeadExposure()
        {
            Array.Fill(headBuckets, -1);
            Array.Fill(headSource, -1);
            Array.Clear(headCover, 0, headCover.Length);
            int unresolved = 0;
            for (int i = 0; i < spirits.Length; i++)
            {
                if (!visible[i] || !InView(spirits[i].Position, 24f)) continue;
                Vector2 position = spirits[i].Position;
                int bucket = HeadBucket(HeadCell(position.X), HeadCell(position.Y));
                headNext[i] = headBuckets[bucket]; headBuckets[bucket] = i;
                unresolved++;
            }
            if (unresolved == 0) return;
            for (int source = 0; source < spirits.Length; source++)
            {
                ref Spirit trail = ref spirits[source];
                if (!visible[source] || trail.HistoryCount < 3 || trail.Age < 3) continue;
                float width = 1f + .18f * Math.Min(1f, trail.Age / 600f);
                float opacity = Math.Min(1f, trail.Age / 15f);
                for (int age = 1; age < trail.HistoryCount; age++)
                {
                    float progress = (age - .5f) / trail.HistoryCount;
                    float strength = MathF.Pow(1f - progress, 1.3f) * opacity;
                    if (strength < .25f) break;
                    Vector2 a = History(source, trail, age - 1), b = History(source, trail, age);
                    Vector2 delta = b - a;
                    float lengthSquared = delta.LengthSquared();
                    if (lengthSquared < .001f || lengthSquared > 160f * 160f) continue;
                    float radius = 10f * MathHelper.Lerp(1f, .12f, progress) * width;
                    int minX = HeadCell(Math.Min(a.X, b.X) - radius), maxX = HeadCell(Math.Max(a.X, b.X) + radius);
                    int minY = HeadCell(Math.Min(a.Y, b.Y) - radius), maxY = HeadCell(Math.Max(a.Y, b.Y) + radius);
                    for (int y = minY; y <= maxY; y++)
                    for (int x = minX; x <= maxX; x++)
                    {
                        int bucket = HeadBucket(x, y), previous = -1;
                        for (int head = headBuckets[bucket]; head >= 0;)
                        {
                            int next = headNext[head];
                            if (AccumulateHeadCover(head, source, x, y, age, a, delta, lengthSquared, radius, strength))
                            {
                                if (previous < 0) headBuckets[bucket] = next;
                                else headNext[previous] = next;
                                if (--unresolved == 0) return;
                            }
                            else previous = head;
                            head = next;
                        }
                    }
                }
            }
        }

        private static bool AccumulateHeadCover(int head, int source, int x, int y, int age,
            Vector2 a, Vector2 delta, float lengthSquared, float radius, float strength)
        {
            if (head == source) return false;
            Vector2 position = spirits[head].Position;
            if (head < source && Vector2.DistanceSquared(position, spirits[source].Position) < 1f) return false;
            if (HeadCell(position.X) != x || HeadCell(position.Y) != y) return false;
            float along = MathHelper.Clamp(Vector2.Dot(position - a, delta) / lengthSquared, 0f, 1f);
            float distanceSquared = Vector2.DistanceSquared(position, a + delta * along);
            if (distanceSquared >= radius * radius || age == 1 && along < .05f && head < source) return false;
            float cover = strength * (1f - distanceSquared / (radius * radius));
            if (headSource[head] != source) { headSource[head] = source; headSourceCover[head] = 0f; }
            if (cover <= headSourceCover[head]) return false;
            headCover[head] += cover - headSourceCover[head];
            headSourceCover[head] = cover;
            return headCover[head] >= 1f;
        }

        private static float HeadExposure(int index)
            => 1f - PsychicVisuals.Smooth((headCover[index] - .2f) / .8f);
    }
}
