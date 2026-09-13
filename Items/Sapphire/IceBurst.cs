using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Dusts;
using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Netcode.FireSoundSync;
using SariaMod.TileGlow;
namespace SariaMod.Items.Sapphire
{
    /// <summary>
    /// Sapphire's low-damage counterpart to the Ruby Eruption projectile.
    /// The hitbox and animation intentionally match Eruption so the frozen
    /// WaterBall burst covers the same radius without reproducing its damage.
    /// </summary>
    public class IceBurst : CircularHitboxProjectile
    {
        internal const int FixedDamage = 1;
        private const int EruptionHitboxDiameter = 800;
        private const int VisualTailTicks = IcyWindVisual.LifetimeTicks;
        private const int TileGlowUpdateInterval = 10;
        private const int InnerWindVisualCount = 4;
        private const int MiddleWindVisualCount = 8;
        private const int OuterWindVisualCount = 10;
        private const int EdgeWindVisualCount = 12;
        private const float InnerWindVisualRadius = 48f;
        private const float MiddleWindVisualRadius = 150f;
        private const float OuterWindVisualRadius = 255f;
        private const float EdgeWindVisualRadius = 350f;
        private const float WindVisualAngleJitter = 0.12f;
        private const float WindVisualRadiusJitter = 12f;
        private bool attackFinished;
        private int visualTailTimeLeft;
        private int lastGlowTick;
        private bool icyWindVisualsSpawned;
        private float coldDustExpansion = 0.05f;

        protected override float GetCircularHitboxDiameter()
        {
            return EruptionHitboxDiameter;
        }

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Ice Burst");
            ProjectileID.Sets.TrailCacheLength[base.Projectile.type] = 6;
            ProjectileID.Sets.TrailingMode[base.Projectile.type] = 0;
            ProjectileID.Sets.DrawScreenCheckFluff[base.Projectile.type] = 1200;
            Main.projFrames[base.Projectile.type] = 5;
        }
        private int HitBomb;
        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(HitBomb);
        }
        public override void ReceiveExtraAI(BinaryReader reader)
        {
            HitBomb = reader.ReadInt32();
        }
        public override void SetDefaults()
        {
            // Keep the same 800x800 bounds as Eruption. Colliding below
            // resolves those bounds as the same 400px-radius circle.
            base.Projectile.width = EruptionHitboxDiameter;
            base.Projectile.height = EruptionHitboxDiameter;
            base.Projectile.alpha = 300;
            base.Projectile.friendly = true;
            base.Projectile.tileCollide = false;
            base.Projectile.penetrate = -1;
            base.Projectile.timeLeft = 200;
            base.Projectile.ignoreWater = true;
            base.Projectile.hide = true;
            base.Projectile.usesLocalNPCImmunity = true;
            base.Projectile.localNPCHitCooldown = 1000;
            base.Projectile.damage = FixedDamage;
        }

        public override void OnSpawn(IEntitySource source)
        {
            Projectile.damage = FixedDamage;
            Projectile.originalDamage = FixedDamage;
        }
        public override bool? CanCutTiles()
        {
            return false;
        }
        public override void AI()
        {
            if (!icyWindVisualsSpawned)
            {
                icyWindVisualsSpawned = true;
                if (!Main.dedServ && Main.myPlayer == Projectile.owner)
                {
                    SpawnIcyWindVisuals();
                }
            }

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
            FairyProjectile.HomeInOnNPC(base.Projectile, ignoreTiles: true, 600f, 25f, 20f);
            Projectile.SariaBaseDamage();
            Projectile.damage = FixedDamage;
            SpawnColdDust();
            ApplyTileGlow();
            Lighting.AddLight(Projectile.Center, TorchID.Ice);
            {
                Projectile.knockBack = 50;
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
                    visualTailTimeLeft = VisualTailTicks;
                    Projectile.friendly = false;
                    Projectile.damage = 0;
                    Projectile.velocity = Vector2.Zero;
                }
                if (base.Projectile.timeLeft == 199)
                {
                    if (Main.myPlayer == Projectile.owner)
                    {
                        FireSoundId soundId = Main.rand.NextBool()
                            ? FireSoundId.IceBurst1
                            : FireSoundId.IceBurst2;
                        PlaySyncedIceBurstSound(soundId);
                    }
                }
            }
        }

        private void SpawnIcyWindVisuals()
        {
            int visualType = ModContent.ProjectileType<IcyWindVisual>();
            float phase = Main.rand.NextFloat(0f, MathHelper.TwoPi);

            SpawnIcyWindVisualRing(
                visualType,
                InnerWindVisualCount,
                InnerWindVisualRadius,
                1.15f,
                1.65f,
                phase);
            SpawnIcyWindVisualRing(
                visualType,
                MiddleWindVisualCount,
                MiddleWindVisualRadius,
                0.85f,
                1.45f,
                phase + 0.3f);
            SpawnIcyWindVisualRing(
                visualType,
                OuterWindVisualCount,
                OuterWindVisualRadius,
                0.65f,
                1.25f,
                phase + 0.6f);
            SpawnIcyWindVisualRing(
                visualType,
                EdgeWindVisualCount,
                EdgeWindVisualRadius,
                0.55f,
                1.1f,
                phase + 0.9f);
        }

        private void SpawnIcyWindVisualRing(
            int visualType,
            int count,
            float ringRadius,
            float minimumScale,
            float maximumScale,
            float phase)
        {
            if (count <= 0)
                return;

            for (int i = 0; i < count; i++)
            {
                float angle = phase
                    + MathHelper.TwoPi * i / count
                    + Main.rand.NextFloat(-WindVisualAngleJitter, WindVisualAngleJitter);
                float scale = Main.rand.NextFloat(minimumScale, maximumScale);
                float radius = Math.Max(
                    0f,
                    ringRadius + Main.rand.NextFloat(-WindVisualRadiusJitter, WindVisualRadiusJitter));
                float maximumCenterRadius = Math.Max(
                    0f,
                    GetCircularHitboxRadius() - 49f * scale);
                radius = Math.Min(radius, maximumCenterRadius);
                Vector2 position = Projectile.Center + Vector2.UnitX.RotatedBy(angle) * radius;
                float rotation = Main.rand.NextFloat(0f, MathHelper.TwoPi);

                Projectile.NewProjectile(
                    Projectile.GetSource_FromThis(),
                    position.X,
                    position.Y,
                    0f,
                    0f,
                    visualType,
                    0,
                    0f,
                    Projectile.owner,
                    scale,
                    rotation);
            }
        }

        private void SpawnColdDust()
        {
            int radius = Math.Max(1, (int)GetCircularHitboxRadius());

            if (Main.rand.NextBool(12) && VisualDustLimiter.TryReserveColdDustSlot())
            {
                Dust.NewDust(
                    Projectile.Center + CreateColdDustOffset(radius),
                    0,
                    0,
                    ModContent.DustType<Cold>(),
                    0f,
                    0f,
                    0,
                    default(Color),
                    1f);
            }

            if (Main.rand.NextBool(15) && VisualDustLimiter.TryReserveColdDustSlot())
            {
                Dust.NewDust(
                    Projectile.Center + CreateColdDustOffset(radius),
                    0,
                    0,
                    ModContent.DustType<SnowRingFog>(),
                    0f,
                    0f,
                    0,
                    default(Color),
                    2.5f);
            }

            coldDustExpansion += 0.003f;
            for (int i = 0; i < 1 && VisualDustLimiter.TryReserveColdDustSlot(); i++)
            {
                Vector2 speed = Main.rand.NextVector2CircularEdge(
                    coldDustExpansion,
                    coldDustExpansion);
                Dust dust = Dust.NewDustPerfect(
                    Projectile.Center,
                    ModContent.DustType<SnowRingFog>(),
                    speed * 15f,
                    Scale: 4f);
                dust.noGravity = true;
            }

            for (int i = 0; i < 3 && VisualDustLimiter.TryReserveColdDustSlot(); i++)
            {
                Vector2 speed = Main.rand.NextVector2CircularEdge(
                    coldDustExpansion,
                    coldDustExpansion);
                Dust dust = Dust.NewDustPerfect(
                    Projectile.Center,
                    ModContent.DustType<SnowRing>(),
                    speed * -18f,
                    Scale: 5.2f);
                dust.noGravity = true;
            }
        }

        private static Vector2 CreateColdDustOffset(int radius)
        {
            int radiusSquared = Math.Max(1, radius * radius);
            float distance = (float)Math.Sqrt(Main.rand.Next(radiusSquared));
            double angle = Main.rand.NextDouble() * 5.0 * Math.PI;
            return new Vector2(
                distance * (float)Math.Cos(angle),
                distance * (float)Math.Sin(angle));
        }

        private void ApplyTileGlow()
        {
            int currentTick = (int)Main.GameUpdateCount;
            if (currentTick - lastGlowTick < TileGlowUpdateInterval)
                return;

            lastGlowTick = currentTick;
            TileGlowManager.ApplyGlowInRadius(
                Projectile.Center,
                GetCircularHitboxRadius(),
                TileGlowManager.DefaultGlowDuration);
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
            // The circular projectile is a hidden hitbox. IcyWindVisual owns the
            // visible burst so the copied projectile texture is never drawn.
            return false;
        }

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            Player player = Main.player[base.Projectile.owner];
            FairyPlayer modPlayer = player.Fairy();
            target.buffImmune[BuffID.CursedInferno] = false;
            target.buffImmune[BuffID.Confused] = false;
            target.buffImmune[BuffID.Slow] = false;
            target.buffImmune[BuffID.ShadowFlame] = false;
            target.buffImmune[BuffID.Ichor] = false;
            target.buffImmune[BuffID.Frostburn] = false;
            target.buffImmune[BuffID.Poisoned] = false;
            target.buffImmune[BuffID.Venom] = false;
            target.buffImmune[BuffID.Electrified] = false;
            target.buffImmune[ModContent.BuffType<Frostburn2>()] = false;
            target.AddBuff(ModContent.BuffType<Frostburn2>(), 200);
            modPlayer.AwardSariaXp(1);
            knockback = 20f;
            if (target.type == NPCID.Mothron || target.type == NPCID.MourningWood || target.type == NPCID.Everscream)
            {
                damage *= 6;
            }
            damage = FixedDamage;
            int myPlayer = Main.myPlayer;
            if (Main.player[myPlayer].position.X + (float)(Main.player[myPlayer].width / 2) < Projectile.position.X + (float)(Projectile.width / 2))
            {
                hitDirection = 1;
            }
            else
            {
                hitDirection = -1;
            }
        }
        private void PlaySyncedIceBurstSound(FireSoundId soundId)
        {
            if (Main.netMode == NetmodeID.SinglePlayer)
            {
                SoundStyle style = soundId switch
                {
                    FireSoundId.IceBurst1 => new SoundStyle("SariaMod/Sounds/IceBurst1"),
                    FireSoundId.IceBurst2 => new SoundStyle("SariaMod/Sounds/IceBurst2"),
                    _ => default
                };

                if (style != default)
                    SoundEngine.PlaySound(style, Projectile.Center);

                return;
            }

            // In multiplayer, always let the local client hear the sound if this is their projectile.
            if (Main.myPlayer == Projectile.owner)
            {
                SoundStyle localStyle = soundId switch
                {
                    FireSoundId.IceBurst1 => new SoundStyle("SariaMod/Sounds/IceBurst1"),
                    FireSoundId.IceBurst2 => new SoundStyle("SariaMod/Sounds/IceBurst2"),
                    _ => default
                };

                if (localStyle != default)
                    SoundEngine.PlaySound(localStyle, Projectile.Center);
            }

            // Clients (including host-and-play) send to the server; the server then broadcasts.
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (Main.myPlayer != Projectile.owner)
                    return;

                ModPacket packet = Mod.GetPacket();
                FireSoundSyncMessage.Write(packet, Projectile, soundId);
                packet.Send();
                return;
            }

            // Dedicated server: broadcast directly.
            if (Main.netMode == NetmodeID.Server)
            {
                ModPacket packet = Mod.GetPacket();
                FireSoundSyncMessage.Write(packet, Projectile, soundId);
                packet.Send();
            }
        }
    }
}
