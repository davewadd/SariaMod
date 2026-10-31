using Microsoft.Xna.Framework;
using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public partial class RovaBeam
    {
        internal const int ImpactPulseInterval = 90;
        internal const float SpriteScale = 0.65f;
        internal const float NarrowBodyLength = 90f;
        private int LastImpactPulseSequence;
        internal float VisibleTravelLength => BeamTravelLength;
        private float SpriteBaseAlpha => GetBeamVisualAlpha() * RovaBeamSpriteVisual.FadeIn(BeamActiveTimer);
        internal float SpriteAlpha => SpriteBaseAlpha * (BeamEnding ? 1f
            : RovaBeamSpriteVisual.GetIntensity(BeamActiveTimer, Projectile.identity, underlay: false));
        private float SpriteUnderlayAlpha => SpriteBaseAlpha * 0.25f
            * RovaBeamSpriteVisual.GetIntensity(BeamActiveTimer + BeamFadeTimer, Projectile.identity, underlay: true);
        private float SpriteOuterHeatAlpha => SpriteBaseAlpha * 0.08f
            * RovaBeamSpriteVisual.GetIntensity((BeamActiveTimer + BeamFadeTimer) * 3 / 4 + 17, Projectile.identity, underlay: true);
        private float SpriteHeadDistance => Math.Max(0f,
            Vector2.Dot(GetBeamEndpointPosition() - Projectile.Center, GetBeamDirection()));
        private float SpriteBodyEnd(float widthScale)
            => RovaBeamSpriteVisual.BodyEnd(SpriteHeadDistance, widthScale, HasVisualSurfaceContact());
        private float SpriteWidthScale => GetBeamWidthScale() * SpriteScale;

        private void DrawSpriteBodyLayers(int index, float from, float to, float widthScale, float alpha)
        {
            RovaBeamHeatWarp.DrawBody(index, Projectile.Center, CurrentAngle, from, to,
                widthScale, alpha, SpriteUnderlayAlpha, SpriteOuterHeatAlpha,
                BeamActiveTimer, BeamActiveTimer + BeamFadeTimer, Projectile.identity);
        }

        private void UpdateImpactPulses(Player owner)
        {
            int sequence = BeamActiveTimer / ImpactPulseInterval;
            if (sequence <= LastImpactPulseSequence) return;
            LastImpactPulseSequence = sequence;
            if (BeamEnding || !owner.Fairy().HasEruptionClusterUpgrade
                || (Main.netMode != NetmodeID.SinglePlayer
                    && (Main.netMode != NetmodeID.MultiplayerClient || Main.myPlayer != Projectile.owner))) return;

            Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.Center, Vector2.Zero,
                ModContent.ProjectileType<RovaBeamImpactPulse>(), Projectile.damage, 4f, Projectile.owner,
                RovaProjectileLink.GetHandle(Projectile), 0f);
        }

        internal void DrawBodyUnderLayerFour()
        {
            DrawMoltenBeamBody(SpriteAlpha, SpriteWidthScale);
            RovaBeamEndpoint endpointVisual = null;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile pulse = Main.projectile[i];
                if (pulse.active && pulse.ModProjectile is RovaBeamImpactPulse impact && impact.MatchesParent(this))
                    impact.DrawAlongBeam(this);
                else if (pulse.active && pulse.ModProjectile is RovaBeamEndpoint endpoint && endpoint.MatchesParent(this))
                    endpointVisual = endpoint;
            }
            DrawSpriteHead();
            endpointVisual?.DrawWithBeam(this);
        }

        internal void DrawSpriteHead()
        {
            Vector2 position = GetBeamEndpointPosition();
            float scale = SpriteWidthScale;
            RovaBeamSpriteVisual.DrawHead(position, CurrentAngle, scale,
                SpriteAlpha, BeamActiveTimer, SpriteHeadDistance, Projectile.identity, HasVisualSurfaceContact());
        }

        internal void SpawnPulseSplash(Vector2 point)
        {
            if (Main.dedServ) return;
            SpawnCoreSplashGlobs(GetBeamDirection(), 8, point);
            SpawnCoreSplashGlobs(-GetBeamDirection(), 6, point);
        }
    }
}
