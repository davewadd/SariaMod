using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Diagnostics;
using SariaMod.Gores;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private const int Form2PassiveHealingGlowFadeTicks = 30;
        private float _form2PassiveHealingGlowStrength;
        private bool _form2PassiveHealingGlowTarget;
        private bool _form2PassiveHealingGlowTargetInitialized;

        internal float Form2PassiveHealingGlowStrength => _form2PassiveHealingGlowStrength;

        /// <summary>
        /// Returns the same environmental trigger used by the passive-healing buff.
        /// Keeping this in one place prevents the visual and gameplay conditions from
        /// diverging as more water-like sources are added.
        /// </summary>
        internal bool HasPassiveHealingEnvironment()
        {
            bool noCover = !Projectile.HasCover();
            bool exposedRain = SariaZoneRain && !SariaZoneSpace && noCover;
            bool nonLavaLiquid = Collision.WetCollision(
                Projectile.position,
                Projectile.width / 2,
                Projectile.height / 2)
                && !Collision.LavaCollision(
                    Projectile.position,
                    Projectile.width / 2,
                    Projectile.height / 2);

            return exposedRain
                || nonLavaLiquid
                || WaterBall.IsInsideAnyWaterBall(Projectile.Hitbox)
                || Projectile.IsUnderThunderCloud()
                || Projectile.IsTouchingWaterBarrier();
        }

        /// <summary>
        /// Advances the client-side form 2 glow toward the current passive-healing
        /// environment. This is tick-based so it remains stable across draw calls
        /// and reverses smoothly when the source disappears.
        /// </summary>
        internal void UpdateForm2PassiveHealingGlow()
        {
            if (Main.netMode == NetmodeID.Server)
            {
                return;
            }

            bool isOwner = Main.netMode == NetmodeID.SinglePlayer
                || (Main.netMode == NetmodeID.MultiplayerClient
                    && Main.myPlayer == Projectile.owner);
            if (isOwner)
            {
                bool nextTarget = Transform == 1 && HasPassiveHealingEnvironment();
                if (!_form2PassiveHealingGlowTargetInitialized
                    || _form2PassiveHealingGlowTarget != nextTarget)
                {
                    _form2PassiveHealingGlowTarget = nextTarget;
                    _form2PassiveHealingGlowTargetInitialized = true;
                    if (Main.netMode == NetmodeID.MultiplayerClient)
                    {
                        Projectile.netUpdate = true;
                    }

                    SariaDebug.LogSilent(
                        "Form2Glow",
                        $"target={(nextTarget ? "on" : "off")}, authority=owner, "
                        + $"transform={Transform}, rain={SariaZoneRain}, "
                        + $"strength={_form2PassiveHealingGlowStrength:0.000}");
                }
            }

            bool shouldGlow = Transform == 1 && _form2PassiveHealingGlowTarget;
            float step = 1f / Form2PassiveHealingGlowFadeTicks;
            _form2PassiveHealingGlowStrength = MathHelper.Clamp(
                _form2PassiveHealingGlowStrength + (shouldGlow ? step : -step),
                0f,
                1f);
        }

        /// <summary>
        /// Applies the NPC Chilled palette, light, and particles to water-form Saria
        /// while her existing snowy-biome Frostburn condition is active. This is only
        /// a visual treatment and deliberately does not register any frozen gore state.
        /// </summary>
        internal bool HasColdWaterFormChilledVisual()
        {
            if (Projectile.owner < 0 || Projectile.owner >= Main.maxPlayers)
            {
                return false;
            }

            Player player = Main.player[Projectile.owner];
            return Transform == 1
                && SariaZoneSnow
                && player.HasBuff(ModContent.BuffType<Frostburn2>());
        }

        /// <summary>
        /// Keeps glow-in-the-dark body layers inside the blue Chilled palette. Without
        /// this, those layers replace the supplied tint with GhostWhite and leave bright
        /// untinted pieces over the chilled body.
        /// </summary>
        internal static Color ResolveChilledAwareGlowColor(Projectile projectile, Color lightColor)
        {
            if (projectile.ModProjectile is Saria saria && saria.HasColdWaterFormChilledVisual())
            {
                return lightColor;
            }

            return Color.Lerp(lightColor, Color.GhostWhite, 20f);
        }

        private Color ApplyColdWaterFormChilledVisuals(Color lightColor)
        {
            if (!HasColdWaterFormChilledVisual())
            {
                return lightColor;
            }

            const float effectStrength = 1f;
            float lightIntensity = effectStrength * 1.2f;
            Lighting.AddLight(
                Projectile.Center,
                0.6f * lightIntensity,
                0.85f * lightIntensity,
                1f * lightIntensity);

            if (Main.rand.NextBool(25) && VisualDustLimiter.TryReserveColdDustSlot())
            {
                Vector2 dustPosition = Projectile.Center + new Vector2(
                    Main.rand.NextFloat(-Projectile.width / 2f, Projectile.width / 2f),
                    Main.rand.NextFloat(-Projectile.height / 2f, Projectile.height / 2f));
                Vector2 dustVelocity = new Vector2(
                    Main.rand.NextFloat(-1f, 1f),
                    Main.rand.NextFloat(-1.5f, 0.5f));
                Dust fog = Dust.NewDustPerfect(
                    dustPosition,
                    ModContent.DustType<Fog>(),
                    dustVelocity,
                    0,
                    default,
                    1.2f);
                fog.noGravity = true;
            }

            if (Main.rand.NextBool(15) && VisualDustLimiter.TryReserveColdDustSlot())
            {
                Vector2 dustPosition = Projectile.Center + new Vector2(
                    Main.rand.NextFloat(-Projectile.width / 2f, Projectile.width / 2f),
                    Main.rand.NextFloat(-Projectile.height / 2f, Projectile.height / 2f));
                Vector2 dustVelocity = new Vector2(
                    Main.rand.NextFloat(-0.5f, 0.5f),
                    Main.rand.NextFloat(-0.5f, 0.5f));
                Dust snow = Dust.NewDustPerfect(
                    dustPosition,
                    ModContent.DustType<Snow2>(),
                    dustVelocity,
                    0,
                    default,
                    Main.rand.NextFloat(0.8f, 1.4f));
                snow.noGravity = true;
            }

            Color chilledColor = FrozenNPCVisualManager.ApplyFrozenPalette(lightColor);
            return Color.Lerp(lightColor, chilledColor, effectStrength);
        }
    }
}
