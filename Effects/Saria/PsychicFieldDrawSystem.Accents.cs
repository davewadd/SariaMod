using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public sealed partial class PsychicFieldDrawSystem
    {
        private static readonly List<Projectile> linkedForDrawing = new(PsychicFieldRules.MaximumLinkedFields);

        private static void DrawBackgroundDistortion(Vector2 center, float time, bool rear, float opacity, PsychicFieldLayout layout)
        {
            for (int wave = 0; wave < 2; wave++)
            {
                float phase = (time * .11f + layout.Phase * .07f + wave * .5f) % 1f;
                float fade = PsychicVisuals.Smooth(phase / .13f) * (1f - PsychicVisuals.Smooth((phase - .75f) / .25f));
                PsychicSpriteBatch.Sprite(PsychicSpriteBatch.Soft6, center - Main.screenPosition, 14f,
                    Color.White, opacity * fade * (rear ? .065f : .024f), layout.Rotation + wave * .9f + time * .022f,
                    wave == 0 ? 1f : .87f, mask: 4, parameter: phase);
            }
            // Psychic's original two-color shell, kept small and transparent at the center.
            PsychicSpriteBatch.Sprite(2, center - Main.screenPosition, 4.8f, Color.White,
                opacity * (rear ? .11f : .035f), time * .035f + layout.Rotation,
                mask: 2, parameter: time * .45f + layout.Phase);
        }

        private static void DrawEdgeRibbons(Vector2 center, float time, float opacity)
        {
            PreparePaths(time);
            Span<Vector2> points = stackalloc Vector2[18];
            Span<float> exposure = stackalloc float[18];
            for (int strand = 0; strand < 2; strand++)
            {
                float lead = (-MathHelper.PiOver2 - time * .12f) / 3f + strand * MathHelper.TwoPi / 3f;
                for (int i = 0; i < points.Length; i++)
                {
                    Vector2 point = center + edgeRibbonOffsets[strand, i];
                    points[i] = point - Main.screenPosition;
                    exposure[i] = Visible(point, 24f) ? Coverage(point, true) : 0f;
                }
                PsychicSpriteBatch.FieldEdge(points, exposure, .25f, opacity * .8f, lead, .38f / MathHelper.TwoPi);
            }
        }

        private static bool CenterLinkVisible(Vector2 a, Vector2 b)
        {
            float padding = Vector2.Distance(a, b) * .055f + 12f;
            Vector2 min = Vector2.Min(a, b), max = Vector2.Max(a, b);
            return max.X + padding >= viewMin.X && max.Y + padding >= viewMin.Y
                && min.X - padding <= viewMax.X && min.Y - padding <= viewMax.Y;
        }

        private static int DrawCenterLinks(bool draw)
        {
            if (preview) return 0;
            int visible = 0;
            foreach (Projectile field in fields)
            {
                PsychicFieldSystem.GetLinkedFieldsTouching(field, linkedForDrawing);
                if (linkedForDrawing.Count < 2 || linkedForDrawing[0] != field) continue;
                int joined = 1;
                for (int edge = 1; edge < linkedForDrawing.Count; edge++)
                {
                    int from = -1, to = -1;
                    float nearest = float.MaxValue;
                    for (int a = 0; a < linkedForDrawing.Count; a++)
                    {
                        if ((joined & (1 << a)) == 0) continue;
                        for (int b = 0; b < linkedForDrawing.Count; b++)
                        {
                            if ((joined & (1 << b)) != 0) continue;
                            float distance = Vector2.DistanceSquared(linkedForDrawing[a].Center, linkedForDrawing[b].Center);
                            if (distance < nearest) { nearest = distance; from = a; to = b; }
                        }
                    }
                    if (to < 0) break;
                    joined |= 1 << to;
                    var source = (PsychicFieldProjectile)linkedForDrawing[from].ModProjectile;
                    var destination = (PsychicFieldProjectile)linkedForDrawing[to].ModProjectile;
                    if (nearest < 1f || !CenterLinkVisible(source.DrawingCenter, destination.DrawingCenter)) continue;
                    visible++;
                    if (draw) DrawCenterLink(source, destination);
                }
            }
            return visible;
        }

        private static void DrawCenterLink(PsychicFieldProjectile source, PsychicFieldProjectile target)
        {
            Vector2 center = source.DrawingCenter, destination = target.DrawingCenter;
            Vector2 direction = destination - center;
            Vector2 normal = new Vector2(-direction.Y, direction.X).SafeNormalize(Vector2.UnitY);
            Span<Vector2> points = stackalloc Vector2[25];
            float sway = MathF.Sin(Main.GlobalTimeWrappedHourly * .23f + source.VisualLayout) * direction.Length() * .055f;
            for (int i = 0; i < points.Length; i++)
            {
                float p = i / (float)(points.Length - 1);
                points[i] = Vector2.Lerp(center, destination, p) - Main.screenPosition + normal * (MathF.Sin(p * MathHelper.Pi) * sway);
            }
            float opacity = 1f - Math.Max(source.Projectile.alpha, target.Projectile.alpha) / 255f;
            opacity *= Math.Min(OpeningOpacity(source.VisualAge), OpeningOpacity(target.VisualAge));
            PsychicSpriteBatch.Ribbon(points, .22f, opacity * .24f);
        }
    }
}
