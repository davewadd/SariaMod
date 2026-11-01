using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    // Rim reuse (2026-11-01). The thin edge drawn over actors (foreground pass)
    // follows exactly the rim points the rear pass used earlier in the same
    // frame, with the same exposure (overlap with neighbours, filled gaps,
    // linked barriers). Before, the foreground pass prepared each barrier's
    // neighbours and gap again and recomputed every point's ripple and
    // exposure. Now the rear pass keeps each barrier's rim points and exposure
    // and the foreground pass reads them back; only its visibility test, with
    // the thin edge's smaller margin, is redone. Every point the thin edge can
    // show was visible to the rear pass (larger margin, same view), so the
    // picture is unchanged. The item preview and closing barriers do not use it.
    public sealed partial class PsychicFieldDrawSystem
    {
        private sealed class RimRecord
        {
            internal uint Frame;
            internal ulong FieldId, Tick;
            internal int Fields;
            internal Vector2 Center, ViewMin, ViewMax;
            internal float Scale, Time, Margin;
            internal readonly Vector2[] Points = new Vector2[160];
            internal readonly float[] Exposure = new float[160];
        }

        private static readonly RimRecord[] rimRecords = new RimRecord[Main.maxProjectiles];
        private static RimRecord recordingRim, replayingRim;
        private static uint rimFrame;

        private static float RimMargin(float width) => Math.Max(24f, width * 24f * 1.7f + 2f);

        // DrawField, rear pass: where this barrier's rim is kept.
        private static RimRecord StartRimRecord(PsychicFieldProjectile field, Vector2 center, float scale)
        {
            if (preview) return null;
            RimRecord record = rimRecords[field.Projectile.whoAmI] ??= new RimRecord();
            record.Frame = 0; // valid once DrawRim has filled it
            record.FieldId = field.FieldId; record.Tick = Main.GameUpdateCount; record.Fields = fields.Count;
            record.Center = center; record.ViewMin = viewMin; record.ViewMax = viewMax;
            record.Scale = scale; record.Time = Main.GlobalTimeWrappedHourly;
            return record;
        }

        // DrawField, foreground pass: this frame's rear rim for the same barrier and pose, or null.
        private static RimRecord RecordedRim(PsychicFieldProjectile field, Vector2 center, float scale, float margin)
        {
            if (preview) return null;
            RimRecord record = rimRecords[field.Projectile.whoAmI];
            return record != null && record.Frame == rimFrame && record.FieldId == field.FieldId
                && record.Tick == Main.GameUpdateCount && record.Fields == fields.Count
                && record.Center == center && record.Scale == scale && record.Time == Main.GlobalTimeWrappedHourly
                && record.ViewMin == viewMin && record.ViewMax == viewMax && margin <= record.Margin ? record : null;
        }

        private static void ClearRimRecords()
        {
            Array.Clear(rimRecords, 0, rimRecords.Length);
            recordingRim = replayingRim = null;
        }
    }
}
