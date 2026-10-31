using System;
using Microsoft.Xna.Framework;
using SariaMod.Dusts;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterSummonChargeRing
    {
        private readonly ModProjectile source;
        private readonly Vector2 origin;
        private readonly float angle;
        private readonly int stage;
        private int travelAge;
        private int fadeAge;

        private WaterSummonChargeRing(Projectile charge, float angle, int stage)
        {
            source = charge.ModProjectile;
            origin = FieldCenter(charge);
            this.angle = angle;
            this.stage = stage;
        }

        internal static Vector2 FieldCenter(Projectile charge)
            => charge.position + new Vector2(40f, 40f) + new Vector2(5f, -2f);

        internal static float StageRadius(int stage)
        {
            float small = WaterSummonPulseVisuals.FieldVisualRadius(WaterSummonPulseVisuals.SmallChargeRadius);
            float full = WaterSummonPulseVisuals.FieldVisualRadius(WaterSummonPulseVisuals.NormalRadius);
            return stage <= 1 ? small : stage == 2 ? (small + full) * 0.5f : full;
        }

        internal static void Emit(Projectile charge, int stage)
        {
            if (Main.dedServ || WaterSummonChargeCore.For(charge)?.IsReleased == true) return;
            for (int i = 0; i < 50; i++)
            {
                Vector2 direction = Main.rand.NextVector2CircularEdge(1f, 1f);
                Dust dust = Dust.NewDustPerfect(FieldCenter(charge), ModContent.DustType<BubbleDust2>(),
                    Vector2.Zero, Scale: stage <= 1 ? 2.7f : stage == 2 ? 3f : 3.5f);
                dust.noGravity = true;
                var ring = new WaterSummonChargeRing(charge, direction.ToRotation(), stage);
                dust.customData = ring;
                ring.Place(dust);
            }
        }

        private bool IsCharging => source.Projectile.active
            && ReferenceEquals(source.Projectile.ModProjectile, source)
            && WaterSummonChargeCore.For(source.Projectile)?.IsReleased != true
            && (source is Ztarget3 water && water.Stage >= stage
                || source is Ztarget6 alternate && alternate.Stage >= stage);

        private void Place(Dust dust)
        {
            float radius = StageRadius(stage);
            float surface = WaterSummonPulseVisuals.FieldSurfaceRadius(radius, angle, Main.GameUpdateCount);
            float spriteExtent = new Vector2(dust.frame.Width, dust.frame.Height).Length() * dust.scale * 0.5f;
            float remaining = 1f - Math.Min(travelAge / 36f, 1f);
            float progress = 1f - remaining * remaining * remaining;
            dust.position = origin + angle.ToRotationVector2()
                * Math.Max(0f, surface - spriteExtent) * progress;
            dust.velocity = Vector2.Zero;
        }

        internal void Update(Dust dust)
        {
            if (IsCharging)
            {
                travelAge++;
                Place(dust);
            }
            else if (++fadeAge >= 12) dust.active = false;
            dust.velocity = Vector2.Zero;
            if (!dust.noLight)
            {
                float strength = Math.Min(1f, dust.scale * 1.4f) * Opacity;
                Lighting.AddLight(dust.position, new Vector3(0.1f, 0.2f, 0.7f) * strength);
            }
        }

        internal float Opacity => 1f - fadeAge / 12f;
    }
}
