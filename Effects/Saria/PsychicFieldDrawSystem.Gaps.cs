using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public sealed partial class PsychicFieldDrawSystem
    {
        private static readonly PsychicFieldGapMesh[] gapMeshes = new PsychicFieldGapMesh[8];
        private static readonly List<Projectile> gapMembers = new(6);
        private static PsychicFieldGapMesh gapScratch;
        private static readonly PsychicFieldGapGeometry rimGap = new();
        private static bool hasRimGap;

        internal static void PrepareVisualGap(Projectile field, PsychicFieldGapGeometry geometry)
        {
            PsychicFieldSystem.GetLinkedFieldsTouching(field, gapMembers);
            Span<Vector2> centers = stackalloc Vector2[6];
            float radius = PsychicFieldSystem.FieldRadius;
            for (int i = 0; i < gapMembers.Count; i++)
            {
                var member = (PsychicFieldProjectile)gapMembers[i].ModProjectile;
                centers[i] = member.DrawingCenter + new Vector2(0, member.Projectile.gfxOffY);
                radius = Math.Min(radius, PsychicFieldSystem.FieldRadius * OpeningScale(member.VisualAge));
            }
            geometry.PrepareVisual(centers.Slice(0, gapMembers.Count), radius);
        }

        private static void DrawGaps()
        {
            if (preview) return;
            int group = 0;
            Span<Vector2> centers = stackalloc Vector2[6];
            foreach (Projectile field in fields)
            {
                PsychicFieldSystem.GetLinkedFieldsTouching(field, gapMembers);
                if (gapMembers.Count < 3 || gapMembers[0] != field) continue;
                float radius = PsychicFieldSystem.FieldRadius, opacity = 1f;
                for (int i = 0; i < gapMembers.Count; i++)
                {
                    var member = (PsychicFieldProjectile)gapMembers[i].ModProjectile;
                    centers[i] = member.DrawingCenter + new Vector2(0, member.Projectile.gfxOffY);
                    radius = Math.Min(radius, PsychicFieldSystem.FieldRadius * OpeningScale(member.VisualAge));
                    opacity = Math.Min(opacity, OpeningOpacity(member.VisualAge) * (1f - member.Projectile.alpha / 255f));
                }
                PsychicFieldGapMesh mesh = group < gapMeshes.Length ? gapMeshes[group] ??= new() : gapScratch ??= new();
                group++;
                mesh.Geometry.PrepareVisual(centers.Slice(0, gapMembers.Count), radius);
                if (mesh.Geometry.HoleCount == 0) continue;
                Vector2 min = mesh.Geometry.Minimum, max = mesh.Geometry.Maximum;
                if (min.X > viewMax.X || min.Y > viewMax.Y || max.X < viewMin.X || max.Y < viewMin.Y) continue;
                mesh.Draw(opacity);
            }
        }

        private static void ClearGaps()
        {
            Array.Clear(rimMemberMarks, 0, rimMemberMarks.Length); rimMemberStamp = 0;
            Array.Clear(gapMeshes, 0, gapMeshes.Length); gapScratch = null;
            gapMembers.Clear(); hasRimGap = false; rimGap.Prepare(ReadOnlySpan<Vector2>.Empty);
        }
    }
}
