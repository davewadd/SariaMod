using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using Terraria;

namespace SariaMod.Items.Ruby
{
    public partial class RovaBeam
    {
        private bool SurfaceContactIsLiquid;
        private Vector2 LiquidContactPosition;
        private readonly FadingSoundPlayer LiquidSizzle = new FadingSoundPlayer(fadeSpeed: 0.06f, fadeOutSpeed: 0.08f)
        { TargetVolume = 0.55f };

        internal bool HasLiquidContact => SurfaceContactReached && SurfaceContactIsLiquid;

        private Vector2 LiquidImpactVisualPosition
        {
            get
            {
                Vector2 direction = GetBeamDirection();
                Vector2 inset = LiquidContactPosition - GetSurfaceNormal() * 8f;
                float distance = System.Math.Max(0f, Vector2.Dot(inset - Projectile.Center, direction));
                return Projectile.Center + direction * distance;
            }
        }

        private bool IsBeyondLiquidContact(Rectangle hitbox)
        {
            if (!HasLiquidContact) return false;
            Vector2 drySide = new Vector2(SurfaceNormal.X >= 0f ? hitbox.Right : hitbox.Left,
                SurfaceNormal.Y >= 0f ? hitbox.Bottom : hitbox.Top);
            return Vector2.Dot(drySide - LiquidContactPosition, SurfaceNormal) <= 0f;
        }

        private float LiquidSafeGlobLength => SurfaceContactIsLiquid
            ? System.Math.Max(0, BeamTravelLength - 28) : BeamTravelLength;

        private bool TryScanForSurfaceContact(Vector2 origin, Vector2 direction, float maximumDistance,
            out float distance, out Vector2 position, out Vector2 normal, out int tileX, out int tileY)
        {
            bool solid = TryScanForTileContact(origin, direction, maximumDistance,
                out distance, out position, out normal, out tileX, out tileY);
            SurfaceContactIsLiquid = WaterBallLiquidSystem.TryRaycastExtinguishingLiquid(origin, direction,
                solid ? distance : maximumDistance, BeamCollisionWidth * 0.5f,
                out float liquidDistance, out Vector2 liquidPoint, out Vector2 liquidNormal);
            if (!SurfaceContactIsLiquid) return solid;
            distance = liquidDistance;
            position = origin + direction * distance;
            normal = liquidNormal;
            LiquidContactPosition = liquidPoint;
            tileX = tileY = -1;
            return true;
        }

        private void UpdateLiquidContactEffects()
        {
            if (Main.dedServ) return;
            if (!HasLiquidContact)
            {
                LiquidSizzle.Stop();
                return;
            }
            LiquidSizzle.TargetVolume = 0.55f * GetBeamVisualAlpha();
            LiquidSizzle.SetSpatialSource(LiquidContactPosition);
            if (!LiquidSizzle.IsPlaying)
                SariaExtinguishSoundSystem.TryPlayLoop(LiquidSizzle,
                    () => Projectile.active && ReferenceEquals(Projectile.ModProjectile, this) && HasLiquidContact);
            RovaLiquidContactVisuals.Touch(Projectile, LiquidContactPosition, SurfaceNormal, GetBeamVisualAlpha());
            WaterBallLiquidSystem.DisturbSurface(LiquidContactPosition, SurfaceNormal, GetBeamVisualAlpha());
        }
    }
}

