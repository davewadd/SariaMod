using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SariaMod.Diagnostics;
using SariaMod.Netcode;
using System.IO;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterSummonField : WaterBall
    {
        private const int ParentArrivalGraceTicks = 120;
        private const int GrowthDelayTicks = 2;
        private const int GrowthTicks = WaterSummonPulseVisuals.GrowthTicks;
        private int parentSlot = -1;
        private int missingParentTicks;
        private int visualAge;
        private int growthAge;
        private WaterSummon boundCore;
        private readonly WaterSummonFieldRipples surfaceRipples = new();
        private readonly WaterSummonFieldDroplets surfaceDroplets = new();
        internal readonly WaterSummonFieldLights AccentLights = new();

        internal Vector4[] SurfaceRipples => surfaceRipples.Waves;

        internal override void DisturbSurface(Vector2 position, float strength)
            => surfaceRipples.AddBeamImpact(Projectile, position, strength);

        public override string Texture => "SariaMod/Items/Sapphire/WaterBall";

        protected override bool UsesStartupAnimation => false;

        protected override bool UsesExpirationAnimation => false;

        protected override bool ReactsToEntityTransitions => false;

        protected override bool UsesWaterBallVisualLayers => false;

        protected override bool UsesWaterBallDroplets => false;

        protected override float VisualOpacityMultiplier => 0.12f;

        protected override int VisualAgeTicks => visualAge;

        internal override bool IsWaterActive => base.IsWaterActive
            && TryGetCore(out Projectile core) && !((WaterSummon)core.ModProjectile).IsExpiring;

        internal override void DrawWorldBaseLayer(Color lightColor, SpriteBatch spriteBatch)
            => WaterSummonFieldRenderer.Draw(Projectile, spriteBatch, lightColor, false);

        internal override void DrawWorldForegroundLayers(Color lightColor, SpriteBatch spriteBatch)
        {
            WaterSummonFieldRenderer.Draw(Projectile, spriteBatch, lightColor, true);
            surfaceRipples.DrawSplashes(lightColor);
            surfaceDroplets.Draw(this, lightColor);
            if (IsExpiring)
                DrawDropletVisuals(lightColor);
        }

        public override void SetDefaults()
        {
            base.SetDefaults();
            Projectile.scale = 0f;
        }

        public override void OnSpawn(IEntitySource source)
        {
            if (TryGetCore(out Projectile core))
            {
                SynchronizeWithCore(core);
                WaterSummonDiagnostics.RecordField(Projectile, core);
            }
            base.OnSpawn(source);
        }

        public override bool? CanDamage() => false;

        public override bool ShouldUpdatePosition() => false;

        private bool MatchesCore(Projectile core)
            => core != null && core.active && core.ModProjectile is WaterSummon
                && core.owner == Projectile.owner && core.identity >= 0 && core.identity == Projectile.ai[0]
                && (boundCore == null || ReferenceEquals(core.ModProjectile, boundCore));

        private bool TryGetCore(out Projectile core)
        {
            core = Main.projectile.IndexInRange(parentSlot) ? Main.projectile[parentSlot] : null;
            if (MatchesCore(core))
                return true;
            if (boundCore == null)
            {
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    if (!MatchesCore(Main.projectile[i]))
                        continue;
                    core = Main.projectile[i];
                    return true;
                }
            }
            core = null;
            return false;
        }

        private void SynchronizeWithCore(Projectile core)
        {
            parentSlot = core.whoAmI;
            boundCore = (WaterSummon)core.ModProjectile;
            missingParentTicks = 0;
            Projectile.Center = boundCore.PulseCenter;
            Projectile.velocity = Vector2.Zero;
            float targetScale = boundCore.WaterFieldScale;
            Projectile.ai[1] = targetScale;
            Projectile.scale = targetScale * WaterSummonPulseVisuals.GrowthProgress(growthAge - GrowthDelayTicks);
            Projectile.gfxOffY = core.gfxOffY;
            Projectile.timeLeft = 2;
        }

        public override void AI()
        {
            if (IsExpiring)
            {
                base.AI();
                UpdateSurfaceVisuals(false);
                return;
            }
            if (!TryGetCore(out Projectile core))
            {
                Projectile.timeLeft = 2;
                if (boundCore != null || ++missingParentTicks > ParentArrivalGraceTicks)
                    BeginUnsummon();
                return;
            }

            if (((WaterSummon)core.ModProjectile).IsExpiring)
            {
                BeginUnsummon();
                return;
            }

            bool firstBinding = boundCore == null;
            growthAge++;
            SynchronizeWithCore(core);
            if (firstBinding)
                WaterSummonDiagnostics.RecordField(Projectile, core);
            visualAge++;
            base.AI();
            UpdateSurfaceVisuals(growthAge >= GrowthDelayTicks + GrowthTicks);
            WaterSummonDiagnostics.RecordFieldProgress(Projectile, growthAge);
        }

        private void UpdateSurfaceVisuals(bool formed)
        {
            if (Main.dedServ) return;
            surfaceRipples.Update(Projectile, formed);
            surfaceDroplets.Update(this, formed);
            AccentLights.Update(this, formed);
            float opacity = IsExpiring ? ExpirationVisualOpacity : 1f;
            if (opacity <= 0f || Projectile.scale <= 0f) return;
            float radius = HitboxRadius * Projectile.scale;
            float shimmer = 0.94f + 0.06f * MathHelper.Clamp(
                (float)System.Math.Sin(visualAge * 0.045f), -1f, 1f);
            Vector3 glow = new Vector3(0.13f, 0.40f, 0.57f) * opacity * shimmer;
            const int spacing = 80;
            int extent = (int)(radius / spacing);
            for (int y = -extent; y <= extent; y++)
            for (int x = -extent; x <= extent; x++)
            {
                Vector2 offset = new Vector2(x, y) * spacing;
                if (offset.LengthSquared() <= radius * radius)
                    Lighting.AddLight(Projectile.Center + offset, glow);
            }
            int edgeLights = System.Math.Max(8, (int)(MathHelper.TwoPi * radius / spacing));
            for (int i = 0; i < edgeLights; i++)
            {
                float angle = MathHelper.TwoPi * i / edgeLights;
                Lighting.AddLight(Projectile.Center + new Vector2(
                    (float)System.Math.Cos(angle), (float)System.Math.Sin(angle)) * (radius - 6f), glow * 0.85f);
            }
        }

        internal void BeginUnsummon()
        {
            if (IsExpiring)
                return;
            BeginExpiration("FieldUnsummon");
            WaterSummonNetworking.PublishUnsummon(Projectile);
            WaterSummonDiagnostics.RecordUnsummon(Projectile);
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            base.SendExtraAI(writer);
            writer.Write(growthAge);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            base.ReceiveExtraAI(reader);
            growthAge = reader.ReadInt32();
        }
    }
}
