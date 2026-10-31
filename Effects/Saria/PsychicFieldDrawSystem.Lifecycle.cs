using System;
using Microsoft.Xna.Framework;
using SariaMod.Netcode;
using Terraria;

namespace SariaMod.Items.Strange
{
    public sealed partial class PsychicFieldDrawSystem
    {
        private const uint CollapseTicks = 36, RetirementTicks = 90;
        private struct Retirement
        {
            internal ulong World, Id;
            internal uint Session, Tick;
            internal Vector2 Center;
            internal byte Layout;
            internal float Scale, Opacity;
        }
        private static readonly Retirement[] retirements = new Retirement[64];
        private static int retirementCount;
        private static bool lifecycleEnabled;
        private static float fieldScale = 1f;
        private static Vector2 fieldPivot;

        private static float OpeningScale(byte age) => MathHelper.Lerp(.08f, 1f, PsychicVisuals.Smooth(age / 72f));
        private static float OpeningOpacity(byte age) => PsychicVisuals.Smooth(age / 24f);

        internal static void ClearRetirements()
        { Array.Clear(retirements, 0, retirements.Length); retirementCount = 0; }

        internal static void CaptureRetirement(PsychicFieldProjectile field)
        {
            if (!lifecycleEnabled || Main.dedServ || Main.gameMenu || !field.Acknowledged || field.RetirementVisualCaptured
                || field.FieldId == 0 || field.OwnerSession == 0 || field.FieldWorld == 0
                || field.FieldWorld != PsychicFieldAuthority.WorldSession) return;
            Vector2 center = field.DrawingCenter + new Vector2(0f, field.Projectile.gfxOffY);
            if (!float.IsFinite(center.X) || !float.IsFinite(center.Y)) return;
            field.RetirementVisualCaptured = true;
            PruneRetirements();
            for (int i = 0; i < retirementCount; i++)
                if (retirements[i].World == field.FieldWorld && retirements[i].Session == field.OwnerSession
                    && retirements[i].Id == field.FieldId) return;
            int slot = retirementCount;
            if (slot < retirements.Length) retirementCount++;
            else
            {
                slot = 0;
                for (int i = 1; i < retirements.Length; i++)
                    if (unchecked(PsychicFieldAuthority.Tick - retirements[i].Tick)
                        > unchecked(PsychicFieldAuthority.Tick - retirements[slot].Tick)) slot = i;
            }
            byte age = field.VisualAge;
            retirements[slot] = new Retirement { World = field.FieldWorld, Session = field.OwnerSession, Id = field.FieldId,
                Center = center, Tick = PsychicFieldAuthority.Tick, Layout = field.VisualLayout,
                Scale = OpeningScale(age), Opacity = OpeningOpacity(age) * (1f - field.Projectile.alpha / 255f) };
        }

        public override void PostUpdateEverything() => PruneRetirements();

        private static void PruneRetirements()
        {
            for (int i = retirementCount - 1; i >= 0; i--)
                if (retirements[i].World != PsychicFieldAuthority.WorldSession
                    || unchecked(PsychicFieldAuthority.Tick - retirements[i].Tick) >= RetirementTicks)
                {
                    retirements[i] = retirements[--retirementCount];
                    retirements[retirementCount] = default;
                }
        }

        private static bool HasVisibleRetirement()
        {
            PruneRetirements();
            for (int i = 0; i < retirementCount; i++)
                if (Visible(retirements[i].Center, DrawPadding)) return true;
            return false;
        }

        private static void DrawRetirements(bool rear, bool foreground)
        {
            for (int i = 0; i < retirementCount; i++)
            {
                ref Retirement effect = ref retirements[i];
                uint age = unchecked(PsychicFieldAuthority.Tick - effect.Tick);
                if (age >= RetirementTicks || !Visible(effect.Center, DrawPadding)) continue;
                neighborCount = 0;
                if (age < CollapseTicks)
                {
                    float progress = PsychicVisuals.Smooth(age / (float)CollapseTicks);
                    DrawFieldPose(effect.Center, PsychicFieldLayout.For(effect.Layout), effect.Opacity * (1f - progress * .4f),
                        effect.Scale * (1f - progress * .94f), rear, foreground);
                }
                else if (!rear && !foreground)
                {
                    using var space = new PsychicSpriteBatch.LocalSpace(effect.Center - Main.screenPosition, 2.6f, effect.Opacity);
                    PsychicVisuals.Eruption(4.85f + (age - CollapseTicks) * (2.7f / (RetirementTicks - CollapseTicks)));
                }
            }
        }
    }
}
