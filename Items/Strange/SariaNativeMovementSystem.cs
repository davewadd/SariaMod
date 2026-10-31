using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Performance;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Supplies the native projectile pass with the AI-resolved wall component.
    /// Terraria captures the argument before AI, so this boundary is the only
    /// place where a wet stale component can be corrected without integrating
    /// movement a second time.
    /// </summary>
    public sealed class SariaNativeMovementSystem : ModSystem
    {
        public override void Load()
        {
            On.Terraria.Projectile.UpdatePosition += CorrectProjectileUpdatePosition;
        }

        public override void Unload()
        {
            On.Terraria.Projectile.UpdatePosition -= CorrectProjectileUpdatePosition;
        }

        private static void CorrectProjectileUpdatePosition(
            On.Terraria.Projectile.orig_UpdatePosition orig,
            Projectile projectile,
            Vector2 savedVelocity)
        {
            if (projectile.ModProjectile is Saria saria)
            {
                Vector2 correctedVelocity = saria.CorrectNativeMovementInput(savedVelocity, projectile.wet);
                SariaNativeMovementDiagnostics.RecordNativeInput(saria, savedVelocity, correctedVelocity);
                savedVelocity = correctedVelocity;
            }

            orig(projectile, savedVelocity);
        }
    }
}
