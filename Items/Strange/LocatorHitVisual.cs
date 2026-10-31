using System;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Dusts;
using SariaMod.Performance;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public class LocatorHitVisual : ModProjectile
    {
        private bool initialized, admitted;
        private int age;
        private float radius;
        private LocatorLightShapeDust.Handle outer, inner, lightning;
        internal bool HasVisual => admitted && age < 60;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Locator Hit");
            ProjectileID.Sets.MinionShot[Projectile.type] = true;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 20;
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = 60;
            Projectile.penetrate = -1;
            initialized = admitted = false; age = 0;
            outer = inner = lightning = default;
        }

        public override bool? CanHitNPC(NPC target) => false;
        public override bool? CanCutTiles() => false;

        public override void AI()
        {
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.PsychicHitVisualUpdate);
            Projectile.velocity = Vector2.Zero;
            if (Main.dedServ || !float.IsFinite(Projectile.Center.X) || !float.IsFinite(Projectile.Center.Y)) return;
            if (!initialized)
            {
                initialized = true;
                // The existing replicated carrier keeps hit audio independent of visual admission.
                SoundEngine.PlaySound(SoundID.DD2_WitherBeastDeath, Projectile.Center);
                admitted = LocatorHitVisualBudget.Admit(this);
                if (!admitted) return;
                radius = 45f;
                float nearestSquared = 200f * 200f;
                foreach (NPC npc in Main.npc)
                {
                    if (!npc.active || npc.friendly) continue;
                    float distanceSquared = Vector2.DistanceSquared(Projectile.Center, npc.Center);
                    if (distanceSquared >= nearestSquared) continue;
                    nearestSquared = distanceSquared;
                    radius = MathHelper.Clamp((npc.width + npc.height) * .2f, 30f, 60f);
                }
                outer = LocatorLightShapeDust.Capture(LocatorLightShapeDust.SpawnGuidedHexagon(Projectile.Center, this));
                inner = LocatorLightShapeDust.Capture(LocatorLightShapeDust.SpawnGuidedHexagon(Projectile.Center, this, 3.6f));
                LocatorVisualDiagnostics.RecordShapeDust(outer.Dust, false);
                LocatorVisualDiagnostics.RecordShapeDust(inner.Dust, false);
            }
            if (!admitted) return;
            age++;
            if (age >= 60 || Projectile.timeLeft <= 1)
            {
                ReleaseDust();
                LocatorHitVisualBudget.Release(this);
                return;
            }

            float progress = 1f - Projectile.timeLeft / 60f;
            float outerRadius, innerRadius;
            if (progress < .75f)
            {
                float growth = progress / .75f, eased = 1f - MathF.Pow(1f - growth, 3);
                outerRadius = radius * eased + MathF.Sin(age * .5f) * MathHelper.Lerp(12f, 1f, eased);
                float innerGrowth = MathHelper.Clamp(growth - .2f, 0f, 1f) / .8f;
                innerRadius = radius * .55f * eased * .7f
                    + MathF.Sin(age * .4f + 1f) * MathHelper.Lerp(8f, .5f, innerGrowth);
            }
            else
            {
                float remaining = 1f - (progress - .75f) / .25f;
                outerRadius = radius * remaining; innerRadius = radius * .55f * remaining;
            }
            float opacity = progress < .75f ? .6f : .6f * (1f - (progress - .75f) / .25f);
            float time = Main.GlobalTimeWrappedHourly;
            Color color = Color.Lerp(Color.Cyan, Color.MediumPurple, .5f + .5f * MathF.Sin(time * 2.2f));
            color = Color.Lerp(color, Color.White, MathF.Abs(MathF.Sin(time * 3.5f)) * .3f) * opacity;
            LocatorLightShapeDust.TransformGuidedShape(outer.Dust, this, Projectile.Center,
                Math.Max(0, outerRadius), time * 4.5f, color);
            LocatorLightShapeDust.TransformGuidedShape(inner.Dust, this, Projectile.Center,
                Math.Max(0, innerRadius), time * 4.5f, color);

            if (age == 1 || age == 21 || age == 41)
            {
                LocatorLightShapeDust.ReleaseGuidedTriangle(lightning.Dust, this, true);
                float direction = Projectile.identity * 2.39996f + age * .63f;
                lightning = LocatorLightShapeDust.Capture(LocatorLightShapeDust.SpawnImpactLightning(Projectile.Center, direction, 20f, 4));
                LocatorLightShapeDust.ClaimLifetime(lightning.Dust, this, false);
                LocatorVisualDiagnostics.RecordShapeDust(lightning.Dust, true);
            }
            Lighting.AddLight(Projectile.Center, Color.DeepPink.ToVector3() * .5f);
        }

        internal void ReleaseDust()
        {
            LocatorLightShapeDust.ReleaseGuidedTriangle(outer.Dust, this, true);
            LocatorLightShapeDust.ReleaseGuidedTriangle(inner.Dust, this, true);
            LocatorLightShapeDust.ReleaseGuidedTriangle(lightning.Dust, this, true);
            outer = inner = lightning = default;
            admitted = false;
        }

        public override void Kill(int timeLeft)
        {
            ReleaseDust();
            LocatorHitVisualBudget.Release(this);
        }

        public override bool PreDraw(ref Color lightColor) => false;
    }
}
