using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public sealed partial class PsychicFieldDrawSystem
    {
        private static float pathClock = float.NaN;
        private static readonly Vector2[,] rimOffsets = new Vector2[2, 80];
        private static readonly Vector2[,] rimNormals = new Vector2[2, 80];
        private static readonly Vector2[,] edgeRibbonOffsets = new Vector2[2, 18];
        private static readonly Vector2[,] interiorRibbonOffsets = new Vector2[3, 25];
        private static readonly float[] interiorEnvelopes = new float[3];

        private static void PreparePaths(float time)
        {
            if (pathClock == time) return;
            pathClock = time;
            for (int strand = 0; strand < 2; strand++)
            {
                float lead = time * .14f + strand * MathHelper.Pi;
                for (int i = 0; i < 80; i++)
                {
                    float progress = i / 79f;
                    float angle = lead - progress * MathHelper.TwoPi * .82f;
                    Vector2 radial = new(MathF.Cos(angle), MathF.Sin(angle));
                    float radius = PsychicFieldSystem.FieldRadius + MathF.Sin(angle * 5f - time * .65f) * 8f
                        + MathF.Sin(angle * 9f + time * .43f) * 3.5f;
                    rimNormals[strand, i] = radial;
                    rimOffsets[strand, i] = radial * radius;
                }
                lead = (-MathHelper.PiOver2 - time * .12f) / 3f + strand * MathHelper.TwoPi / 3f;
                for (int i = 0; i < 18; i++)
                {
                    float p = i / 17f;
                    float angle = lead - p * .38f;
                    float radius = PsychicFieldSystem.FieldRadius + MathF.Sin(angle * 5f - time * .65f) * 8f
                        + MathF.Sin(angle * 9f + time * .43f) * 3.5f + MathF.Sin(p * MathHelper.Pi) * 19f;
                    edgeRibbonOffsets[strand, i] = angle.ToRotationVector2() * radius;
                }
            }
            for (int strand = 0; strand < 3; strand++)
            {
                float cycle = (time * .14f + strand / 3f) % 1f;
                interiorEnvelopes[strand] = PsychicVisuals.Smooth(cycle / .12f)
                    * (1f - PsychicVisuals.Smooth((cycle - .78f) / .22f));
                float leadRadius = MathHelper.Lerp(540f, 70f, PsychicVisuals.Smooth(cycle));
                float angle = strand * 2.39996f + cycle * .8f;
                for (int i = 0; i < 25; i++)
                {
                    float p = i / 24f;
                    float bend = angle + .9f * p * p + .22f * MathF.Sin(time * 2f - p * 5f);
                    float radius = MathHelper.Lerp(leadRadius, 590f, p);
                    interiorRibbonOffsets[strand, i] = new Vector2(MathF.Cos(bend), MathF.Sin(bend) * .9f) * radius;
                }
            }
        }
    }
}
