using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public static partial class PsychicFieldSystem
    {
        private static readonly PsychicFieldGapGeometry[] gaps = new PsychicFieldGapGeometry[Main.maxProjectiles + 1];

        private static void PrepareGaps()
        {
            Span<Vector2> centers = stackalloc Vector2[PsychicFieldRules.MaximumLinkedFields];
            for (int cluster = 1; cluster <= clusterCount; cluster++)
            {
                int count = clusterCounts[cluster];
                if (count < 3) { gaps[cluster]?.Prepare(ReadOnlySpan<Vector2>.Empty); continue; }
                for (int i = 0; i < count; i++) centers[i] = Main.projectile[clusterMembers[cluster, i]].Center;
                (gaps[cluster] ??= new PsychicFieldGapGeometry()).Prepare(centers.Slice(0, count));
            }
        }

        private static bool ClusterContains(int cluster, Vector2 point)
        {
            Vector2 min = clusterMinimum[cluster], max = clusterMaximum[cluster];
            if (point.X < min.X - FieldRadius || point.Y < min.Y - FieldRadius
                || point.X > max.X + FieldRadius || point.Y > max.Y + FieldRadius) return false;
            for (int i = 0; i < clusterCounts[cluster]; i++)
                if (Vector2.DistanceSquared(point, Main.projectile[clusterMembers[cluster, i]].Center) <= FieldRadius * FieldRadius) return true;
            return gaps[cluster]?.Contains(point) == true;
        }

        internal static bool IsFilledGap(Projectile field, Vector2 point)
        {
            if (!IsActiveField(field)) return false;
            EnsureFieldClusterCache();
            int cluster = clusterIdByFieldIndex[field.whoAmI];
            return cluster > 0 && gaps[cluster]?.Contains(point) == true;
        }

        internal static bool ContainsActiveCoverage(Vector2 point)
        {
            EnsureFieldClusterCache();
            for (int cluster = 1; cluster <= clusterCount; cluster++)
                if (ClusterContains(cluster, point)) return true;
            return false;
        }

        // Only the filled gaps, for a caller that already knows the point is
        // outside every barrier's circle.
        internal static bool ContainsFilledGap(Vector2 point)
        {
            EnsureFieldClusterCache();
            for (int cluster = 1; cluster <= clusterCount; cluster++)
                if (gaps[cluster]?.Contains(point) == true) return true;
            return false;
        }

        internal static void AppendGapTileBounds(List<Rectangle> bounds)
        {
            EnsureFieldClusterCache();
            for (int cluster = 1; cluster <= clusterCount; cluster++)
            {
                PsychicFieldGapGeometry gap = gaps[cluster];
                if (gap == null || gap.HoleCount == 0) continue;
                int left = (int)Math.Floor(gap.Minimum.X / 16), top = (int)Math.Floor(gap.Minimum.Y / 16);
                int right = (int)Math.Ceiling(gap.Maximum.X / 16), bottom = (int)Math.Ceiling(gap.Maximum.Y / 16);
                bounds.Add(new Rectangle(left, top, right - left + 1, bottom - top + 1));
            }
        }
    }
}
