using System;
using Microsoft.Xna.Framework;
using Terraria;
using SariaMod.Diagnostics;
using SariaMod.Performance;
using SariaMod.Dusts;

namespace SariaMod.Items.Strange
{
    // One Locator shape dust per triangle, guided during intake and the short outward fling.
    internal static class PsychicDustVisuals
    {
        private const int Capacity = 96;
        private const float IntakeTicks = 16f, FlightTicks = 10f, SettleTicks = 4f;
        private sealed class Triangle
        {
            internal Dust Carrier;
            internal Projectile Owner;
            internal int Identity, Type;
            internal Vector2 Anchor, Direction;
            internal Color Color;
            internal float Age, Step, Radius;
            internal bool Outgoing;
        }
        private static readonly Triangle[] pool = CreatePool();
        private static int count;
        private static Triangle[] CreatePool()
        {
            var result = new Triangle[Capacity];
            for (int i = 0; i < result.Length; i++) result[i] = new Triangle();
            return result;
        }

        internal static void Emit(Projectile owner, float previous, float time, float scale, float opacity, bool erupt)
        {
            if (Main.dedServ || Main.gameMenu || opacity < 0.05f || time <= previous) return;
            Vector2 screen = owner.Center - Main.screenPosition;
            float extent = scale * 180f;
            if (screen.X + extent < 0 || screen.Y + extent < 0 || screen.X - extent > Main.screenWidth
                || screen.Y - extent > Main.screenHeight) return;
            for (int i = 0; i < 26; i++)
            {
                float birth = 0.85f + i * 0.155f;
                if (previous < birth && time >= birth && time - birth < 0.35f)
                    SpawnTriangle(owner, scale, false, i * 2.39996f + Main.rand.NextFloat(-0.25f, 0.25f));
            }
            for (int i = 0; i < 6; i++)
            {
                float birth = 1.1f + i * 0.72f;
                if (previous < birth && time >= birth && time - birth < 0.35f)
                    Lightning(owner.Center, scale);
            }
            if (erupt && previous < PsychicVisuals.BurstTime && time >= PsychicVisuals.BurstTime
                && time - PsychicVisuals.BurstTime < 0.35f)
            {
                float rotation = Main.rand.NextFloat(MathHelper.TwoPi);
                for (int i = 0; i < 6; i++)
                    SpawnTriangle(owner, scale, true, rotation + i * MathHelper.TwoPi / 6f + Main.rand.NextFloat(-0.18f, 0.18f));
                Lightning(owner.Center, scale);
            }
        }

        private static void Lightning(Vector2 center, float scale)
        {
            float direction = Main.rand.NextFloat(MathHelper.TwoPi);
            LocatorLightShapeVisuals.SpawnLightningDust(center, direction.ToRotationVector2() * 0.4f,
                direction, Main.rand.NextFloat(8f, 18f) * Math.Min(scale, 2f), Main.rand.Next(4, 8));
        }

        private static void SpawnTriangle(Projectile owner, float scale, bool outgoing, float angle)
        {
            if (count == Capacity) return;
            Triangle group = pool[count];
            group.Anchor = owner.Center;
            group.Direction = angle.ToRotationVector2() * new Vector2(1, 0.92f);
            group.Radius = Main.rand.NextFloat(120f, 155f) * scale;
            Vector2 start = group.Anchor + group.Direction * (outgoing ? 0f : group.Radius);
            group.Color = Main.rand.Next(3) switch { 0 => Color.LimeGreen, 1 => Color.Cyan, _ => new Color(200, 100, 255) };
            group.Carrier = LocatorLightShapeVisuals.SpawnGuidedDustTriangle(start,
                Main.rand.NextFloat(MathHelper.TwoPi), Main.rand.NextFloat(2f, 5f), group.Color, group);
            if (group.Carrier == null) return;
            group.Owner = owner;
            group.Identity = owner.identity;
            group.Type = owner.type;
            group.Outgoing = outgoing;
            group.Age = 0;
            group.Step = owner.ModProjectile is SlowedPsychic
                ? outgoing ? Psychic.FadeTicks / ((PsychicVisuals.Duration - PsychicVisuals.BurstTime) * 60f)
                    : Psychic.BurstTick / (PsychicVisuals.BurstTime * 60f)
                : 1f;
            count++;
        }

        internal static void BeforeDustUpdate()
        {
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.PsychicGuidedDustUpdate);
            for (int g = 0; g < count; g++)
                LocatorLightShapeDust.ResetGuidedTriangle(pool[g].Carrier, pool[g]);
        }

        internal static void AfterDustUpdate()
        {
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.PsychicGuidedDustUpdate);
            for (int g = count - 1; g >= 0; g--)
            {
                Triangle group = pool[g];
                if (!group.Owner.active || group.Owner.identity != group.Identity || group.Owner.type != group.Type)
                { Release(g, false); continue; }
                group.Age += group.Step;
                if (group.Age >= (group.Outgoing ? FlightTicks + SettleTicks : IntakeTicks))
                { Release(g, !group.Outgoing); continue; }
                float u = Math.Clamp(group.Age / (group.Outgoing ? FlightTicks : IntakeTicks), 0f, 1f);
                float radius = group.Outgoing ? group.Radius * (1f - MathF.Pow(1f - u, 3f))
                    : MathHelper.Lerp(group.Radius, 4f, u * u);
                Vector2 center = (group.Outgoing ? group.Anchor : group.Owner.Center) + group.Direction * radius;
                float alpha = PsychicVisuals.Smooth(group.Age / 3f);
                if (!group.Outgoing) alpha *= 1f - PsychicVisuals.Ramp(u, 0.72f, 1f);
                if (!LocatorLightShapeDust.MoveGuidedTriangle(group.Carrier, group, center, group.Color * alpha))
                    Release(g, false);
            }
        }

        private static void Release(int index, bool absorbed)
        {
            Triangle group = pool[index];
            LocatorLightShapeDust.ReleaseGuidedTriangle(group.Carrier, group, absorbed);
            group.Carrier = null;
            group.Owner = null;
            pool[index] = pool[--count];
            pool[count] = group;
        }

        internal static void Clear()
        {
            while (count > 0) Release(count - 1, false);
        }
    }
}
