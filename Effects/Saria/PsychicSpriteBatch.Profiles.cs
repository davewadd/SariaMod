using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    internal static partial class PsychicSpriteBatch
    {
        private sealed class RibbonProfile
        {
            internal readonly float[] Progress, Fade, Taper;

            internal RibbonProfile(int count)
            {
                Progress = new float[count]; Fade = new float[count]; Taper = new float[count];
                for (int i = 0; i < count; i++)
                {
                    float progress = i / (float)(count - 1);
                    Progress[i] = progress;
                    Fade[i] = MathF.Pow(1f - progress, 1.3f) * PsychicVisuals.Smooth(progress / .12f);
                    Taper[i] = MathHelper.Lerp(1f, .12f, progress);
                }
            }
        }

        private sealed class FieldPaletteProfile
        {
            internal float Angle, Sweep;
            internal int Count;
            internal readonly float[] Buildup = new float[80];
            internal readonly Color[] Colors = new Color[80 * LocatorTrailRenderer.BandCount];
        }

        private static readonly RibbonProfile shortRibbonProfile = new(18);
        private static readonly RibbonProfile interiorRibbonProfile = new(25);
        private static readonly RibbonProfile edgeRibbonProfile = new(80);
        private static readonly FieldPaletteProfile[] fieldPalettes =
            { new(), new(), new(), new() };
        private static float paletteClock = float.NaN;
        private static int paletteCount;

        private static RibbonProfile GetRibbonProfile(int count) => count switch
        {
            18 => shortRibbonProfile, 25 => interiorRibbonProfile, 80 => edgeRibbonProfile, _ => null
        };

        private static void FieldPalette(float progress, float angle, float sweep,
            out Color color, out float buildupFactor, out float highlight)
        {
            angle -= progress * MathHelper.TwoPi * sweep;
            float time = Main.GlobalTimeWrappedHourly;
            float hue = .5f + .5f * MathF.Sin(angle * 2f - time * .18f);
            color = Color.Lerp(new Color(69, 45, 224), new Color(235, 30, 171), hue);
            float dark = .5f + .5f * MathF.Sin(angle * 3f + time * .12f);
            color = Color.Lerp(new Color(89, 22, 137), color, .35f + dark * .65f);
            float buildup = MathF.Pow(Math.Max(0f, MathF.Sin(angle * 3f - time * .5f)), 10f);
            buildupFactor = 1f + buildup * .7f;
            highlight = .18f + buildup * .72f;
        }

        private static Color FieldBandColor(Color color, float highlight, int band, int bands)
        {
            float core = 1f - Math.Abs(band - (bands - 1) * .5f) / ((bands - 1) * .5f);
            return Color.Lerp(color, new Color(255, 236, 251), highlight * core * core);
        }

        private static FieldPaletteProfile GetFieldPalette(RibbonProfile ribbon, float angle, float sweep)
        {
            if (ribbon == null) return null;
            if (paletteClock != Main.GlobalTimeWrappedHourly)
            { paletteClock = Main.GlobalTimeWrappedHourly; paletteCount = 0; }
            int count = ribbon.Progress.Length;
            for (int i = 0; i < paletteCount; i++)
            {
                FieldPaletteProfile existing = fieldPalettes[i];
                if (existing.Count == count && existing.Angle == angle && existing.Sweep == sweep) return existing;
            }
            if (paletteCount == fieldPalettes.Length) return null;
            FieldPaletteProfile profile = fieldPalettes[paletteCount++];
            profile.Count = count; profile.Angle = angle; profile.Sweep = sweep;
            int bands = LocatorTrailRenderer.BandCount;
            for (int i = 0; i < count; i++)
            {
                FieldPalette(ribbon.Progress[i], angle, sweep, out Color color, out profile.Buildup[i], out float highlight);
                for (int band = 0; band < bands; band++)
                    profile.Colors[i * bands + band] = FieldBandColor(color, highlight, band, bands);
            }
            return profile;
        }
    }
}
