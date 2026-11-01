using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Netcode.FireSoundSync;
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod;

namespace SariaMod.Items.Ruby
{
    public class Explosion3 : CircularHitboxProjectile
    {
        internal const float EmberEruptionMarker = -2f;
        internal const float BeamEmberEruptionMarker = EmberEruptionMarker;
        internal const float BeamImpactEruptionMarker = -3f;
        private const int EmberVisualTailTicks = 43;
        private const int VisualTailTicks = EruptionSmokeVisuals.LifetimeTicks;
        private const int CoreDiskSpawnInterval = 6;
        private const int CoreDiskSampleCount = 5;
        private const int InnerRingSpawnInterval = 4;
        private const int RedRingSpawnInterval = 3;
        private const int SmokeRingSpawnInterval = 5;
        private const int AccentDustSpawnInterval = 4;
        private const float OuterShellAngleJitter = 0.06981317f;
        private const float OuterShellSpeedVariation = 0.04f;
        private const float OuterShellSpawnJitter = 3f;
        private readonly EruptionSmokeVisuals eruptionSmokeVisuals = new EruptionSmokeVisuals(24);
        private bool attackFinished;
        private int visualTailTimeLeft;
        private int smokePatternTick;
        private FireBlastKnockback blastKnockback;

        public override string Texture => "SariaMod/Items/Ruby/Explosion2";

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Saria");
            ProjectileID.Sets.TrailCacheLength[base.Projectile.type] = 6;
            ProjectileID.Sets.TrailingMode[base.Projectile.type] = 0;
            ProjectileID.Sets.DrawScreenCheckFluff[base.Projectile.type] = 1200;
            Main.projFrames[base.Projectile.type] = 5;
        }

        public override void SetDefaults()
        {
            base.Projectile.width = 450;
            base.Projectile.height = 450;
            base.Projectile.alpha = 300;
            base.Projectile.friendly = true;
            base.Projectile.tileCollide = false;
            base.Projectile.penetrate = -1;
            base.Projectile.timeLeft = 200;
            base.Projectile.ignoreWater = true;
            base.Projectile.hide = true;
            base.Projectile.usesLocalNPCImmunity = true;
            base.Projectile.localNPCHitCooldown = 1000;
        }

        private const int sphereRadius = 100;
        private bool RovaCenterEruptionCenterSet;
        private Vector2 RovaCenterEruptionCenter;

        private bool IsRovaCenterEruption => Projectile.ai[0] < -0.5f;

        // Rova shower meteors carry a small pitch shift in the second AI slot,
        // which the spawn packet already sends to every client.
        internal float SoundPitchOffset => Projectile.ai[0] == EmberEruptionMarker
            ? MathHelper.Clamp(Projectile.ai[1], -EruptionClusterEmber.MaximumExplosionPitchOffset,
                EruptionClusterEmber.MaximumExplosionPitchOffset)
            : 0f;

        private SoundStyle WithMeteorPitch(SoundStyle style)
            => SoundPitchOffset == 0f ? style : style with { Pitch = style.Pitch + SoundPitchOffset };

        public override bool? CanCutTiles()
        {
            return false;
        }

        public override bool? CanHitNPC(NPC target)
        {
            // This marker belongs only to the eruption and Rova meteor blasts.
            // The main eruption, beam-impact explosions and other blasts keep
            // their existing ability to reach through terrain.
            if (Projectile.ai[0] == EmberEruptionMarker
                && !Collision.CanHitLine(Projectile.Center, 1, 1, target.position, target.width, target.height)) return false;
            return null;
        }

        public override void AI()
        {
            bool beamEmberEruption = Projectile.ai[0] == BeamEmberEruptionMarker;
            eruptionSmokeVisuals.Independent = beamEmberEruption;
            eruptionSmokeVisuals.FadeStep = beamEmberEruption ? 6 : 2;
            eruptionSmokeVisuals.Update();
            if (attackFinished)
            {
                Projectile.friendly = false;
                Projectile.damage = 0;
                Projectile.velocity = Vector2.Zero;
                visualTailTimeLeft--;
                if (visualTailTimeLeft <= 0)
                {
                    Projectile.Kill();
                }

                return;
            }

            Player player = Main.player[base.Projectile.owner];
            FairyPlayer modPlayer = player.Fairy();
            bool rovaCenterEruption = IsRovaCenterEruption;
            if (rovaCenterEruption)
            {
                if (!RovaCenterEruptionCenterSet)
                {
                    RovaCenterEruptionCenter = Projectile.Center;
                    RovaCenterEruptionCenterSet = true;
                }

                Projectile.Center = RovaCenterEruptionCenter;
                Projectile.velocity = Vector2.Zero;
            }
            else
            {
                FairyProjectile.HomeInOnNPC(base.Projectile, ignoreTiles: true, 600f, 25f, 20f);
            }

            Lighting.AddLight(base.Projectile.Center, 20f, 5f, 0f);
            if (Projectile.ai[0] != BeamEmberEruptionMarker)
            {
                Projectile.SariaBaseDamage();
                Projectile.damage /= 5;
            }
            Vector2 centerthis = Projectile.Center;
            if (!rovaCenterEruption)
            {
                centerthis.X -= 30;
                centerthis.Y -= 35;
            }

            float identityPhase = EruptionSmokeVisuals.CreatePatternPhase(0, Projectile.identity);
            float patternPhase = EruptionSmokeVisuals.CreatePatternPhase(smokePatternTick, Projectile.identity);
            if (smokePatternTick % CoreDiskSpawnInterval == 0)
            {
                int sampleIndex = smokePatternTick / CoreDiskSpawnInterval;
                Vector2 diskOffset = EruptionSmokeVisuals.CreateSunflowerOffset(
                    sampleIndex,
                    CoreDiskSampleCount,
                    sphereRadius,
                    identityPhase);
                eruptionSmokeVisuals.Spawn(
                    centerthis + new Vector2(0f, -10f) + diskOffset,
                    EruptionSmokeVisuals.CreateDustLikeVelocity() * 0.6f,
                    EruptionSmokeKind.Yellow);
            }

            if (Projectile.frame == 1 && smokePatternTick % InnerRingSpawnInterval == 0)
            {
                eruptionSmokeVisuals.SpawnEvenRing(
                    centerthis,
                    2f,
                    EruptionSmokeKind.YellowOrange,
                    1,
                    patternPhase + MathHelper.PiOver2);
            }

            if (smokePatternTick % RedRingSpawnInterval == 0)
            {
                eruptionSmokeVisuals.SpawnEvenRing(
                    centerthis,
                    3.5f,
                    EruptionSmokeKind.Red,
                    1,
                    patternPhase + MathHelper.Pi / 6f,
                    OuterShellAngleJitter,
                    OuterShellSpeedVariation,
                    OuterShellSpawnJitter);
            }

            if (smokePatternTick % SmokeRingSpawnInterval == 0)
            {
                eruptionSmokeVisuals.SpawnEvenRing(
                    centerthis,
                    5f,
                    EruptionSmokeKind.Smoke,
                    1,
                    patternPhase + MathHelper.PiOver2,
                    OuterShellAngleJitter,
                    OuterShellSpeedVariation,
                    OuterShellSpawnJitter);
            }

            if (smokePatternTick % AccentDustSpawnInterval == 0)
            {
                Vector2 speed = Main.rand.NextVector2CircularEdge(1f, 1f);
                int dustType = beamEmberEruption ? ModContent.DustType<RovaEmberExplosionDust>() : ModContent.DustType<SmokeDust6>();
                Dust d = Dust.NewDustPerfect(centerthis, dustType, speed * 6f, Scale: 2.25f);
                d.noGravity = true;
            }

            smokePatternTick++;
            Lighting.AddLight(Projectile.Center, Color.OrangeRed.ToVector3() * 0.78f);
            {
                Projectile.knockBack = 50;
                if (!rovaCenterEruption)
                {
                    base.Projectile.velocity.X = (1 * player.direction);
                    base.Projectile.velocity.Y = 0;
                }
                base.Projectile.frameCounter++;
                if (base.Projectile.frameCounter >= 5)
                {
                    base.Projectile.frame++;
                    base.Projectile.frameCounter = 0;
                }
                if (base.Projectile.frame >= Main.projFrames[base.Projectile.type])
                {
                    base.Projectile.frame = Main.projFrames[base.Projectile.type] - 1;
                    attackFinished = true;
                    visualTailTimeLeft = beamEmberEruption ? EmberVisualTailTicks : VisualTailTicks;
                    Projectile.friendly = false;
                    Projectile.damage = 0;
                    Projectile.velocity = Vector2.Zero;
                }
            }
            if (Projectile.timeLeft >= 200)
            {
                PlaySyncedFireSound(beamEmberEruption ? FireSoundId.MeteorBomb : FireSoundId.Bomb);
                PlaySyncedFireSound(beamEmberEruption ? FireSoundId.MeteorImpact : FireSoundId.Item116);
            }
            if (Projectile.timeLeft == 2)
            {
                PlaySyncedFireSound(FireSoundId.Dragon);
            }
        }

        public override void DrawBehind(
            int index,
            List<int> behindNPCsAndTiles,
            List<int> behindNPCs,
            List<int> behindProjectiles,
            List<int> overPlayers,
            List<int> overWiresUI)
        {
            overPlayers.Add(index);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (!attackFinished)
            {
                FairyProjectile.DrawCenteredAndAfterimage(base.Projectile, lightColor, ProjectileID.Sets.TrailingMode[base.Projectile.type]);
            }

            eruptionSmokeVisuals.Draw();
            return false;
        }

        public override void Kill(int timeLeft)
        {
            eruptionSmokeVisuals.Clear();
        }

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            Player player = Main.player[base.Projectile.owner];
            FairyPlayer modPlayer = player.Fairy();
            Vector2 direction = Projectile.ai[0] == BeamImpactEruptionMarker
                ? Projectile.ai[1].ToRotationVector2() : target.Center - Projectile.Center;
            blastKnockback.Begin(target, direction, ref hitDirection);
            target.buffImmune[BuffID.CursedInferno] = false;
            target.buffImmune[BuffID.Confused] = false;
            target.buffImmune[BuffID.Slow] = false;
            target.buffImmune[BuffID.ShadowFlame] = false;
            target.buffImmune[BuffID.Ichor] = false;
            target.buffImmune[BuffID.Frostburn] = false;
            target.buffImmune[BuffID.Poisoned] = false;
            target.buffImmune[BuffID.Venom] = false;
            target.buffImmune[BuffID.Electrified] = false;
            target.buffImmune[ModContent.BuffType<Burning2>()] = false;
            target.AddBuff(ModContent.BuffType<Burning2>(), 200);
            modPlayer.AwardSariaXp(1);
            if (target.type == NPCID.Mothron || target.type == NPCID.MourningWood || target.type == NPCID.Everscream)
            {
                damage *= 4;
            }
        }

        public override void OnHitNPC(NPC target, int damage, float knockback, bool crit)
            => blastKnockback.Complete(Projectile, target);

        private void PlaySyncedFireSound(FireSoundId soundId)
        {
            // These explosions originate on the owner. Its sound packet is
            // relayed by the server, so the server AI must not emit a second copy.
            if (Main.netMode == NetmodeID.Server) return;
            if (Main.netMode == NetmodeID.SinglePlayer)
            {
                SoundStyle style = FireSoundSyncMessage.GetSoundStyle(soundId);

                if (style != default)
                    SoundEngine.PlaySound(WithMeteorPitch(style), Projectile.Center);

                return;
            }

            if (Main.myPlayer == Projectile.owner)
            {
                SoundStyle localStyle = FireSoundSyncMessage.GetSoundStyle(soundId);

                if (localStyle != default)
                    SoundEngine.PlaySound(WithMeteorPitch(localStyle), Projectile.Center);
            }

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (Main.myPlayer != Projectile.owner)
                    return;

                ModPacket packet = Mod.GetPacket();
                FireSoundSyncMessage.Write(packet, Projectile, soundId);
                packet.Send();
                return;
            }

        }
    }
}
