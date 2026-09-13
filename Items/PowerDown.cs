using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Diagnostics;
using SariaMod.Dusts;
using System;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
namespace SariaMod.Items
{
    public class PowerDown : ModProjectile
    {
        public const int Lifetime = 220;
        public const int ExtraUpdates = 1;
        public const int LifetimeInGameTicks = Lifetime / (ExtraUpdates + 1);
        public const float SuppressDustFlag = -1f;

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Saria");
            Main.projFrames[base.Projectile.type] = 1;
            ProjectileID.Sets.MinionShot[base.Projectile.type] = true;
        }
        private const int sphereRadius = 1;
        public override void SetDefaults()
        {
            base.Projectile.width = 20;
            base.Projectile.height = 20;
            base.Projectile.netImportant = true;
            base.Projectile.friendly = false;
            base.Projectile.ignoreWater = true;
            base.Projectile.usesLocalNPCImmunity = true;
            base.Projectile.localNPCHitCooldown = 7;
            base.Projectile.minionSlots = 0f;
            base.Projectile.extraUpdates = ExtraUpdates;
            Projectile.alpha = 300;
            base.Projectile.penetrate = -1;
            base.Projectile.tileCollide = false;
            base.Projectile.timeLeft = Lifetime;
            base.Projectile.minion = true;
        }
        public override bool? CanCutTiles()
        {
            return false;
        }
        public override bool MinionContactDamage()
        {
            return false;
        }

        public override void OnSpawn(IEntitySource source)
        {
#if DEBUG
            SariaDebug.LogSilent(
                "StatLowerNet",
                $"PowerDown received: net={Main.netMode}, owner={Projectile.owner}, identity={Projectile.identity}, ai0={(int)Projectile.ai[0]}, ai1={(int)Projectile.ai[1]}");
#endif
        }
        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            target.buffImmune[BuffID.CursedInferno] = false;
            target.buffImmune[BuffID.Confused] = false;
            target.buffImmune[BuffID.Slow] = false;
            target.buffImmune[BuffID.ShadowFlame] = false;
            target.buffImmune[BuffID.Ichor] = false;
            target.buffImmune[ModContent.BuffType<Burning2>()] = false;
            target.buffImmune[BuffID.Frostburn] = false;
            target.buffImmune[BuffID.Poisoned] = false;
            target.buffImmune[BuffID.Venom] = false;
            target.buffImmune[BuffID.Electrified] = false;
            target.AddBuff(ModContent.BuffType<Burning2>(), 200);
        }
        public override void AI()
        {
            Player player = Main.player[Projectile.owner];
            float speed = 2;
            if (Projectile.ai[0] != SuppressDustFlag && Main.rand.NextBool())
            {
                float radius = (float)Math.Sqrt(Main.rand.Next(sphereRadius * sphereRadius));
                double angle = Main.rand.NextDouble() * 5.0 * Math.PI;
                Dust.NewDust(new Vector2(Projectile.Center.X + radius * (float)Math.Cos(angle), (Projectile.Center.Y + 34) + radius * (float)Math.Sin(angle)), 0, 0, ModContent.DustType<Powerdowndust>(), 0f, 0f, 0, default(Color), 1.5f);
            }//end of dust stuff
            Vector2 idlePosition = player.Center;
            idlePosition.Y = 80f;
            Vector2 vectorToIdlePosition = idlePosition - Projectile.Center;
            float distanceToIdlePosition = vectorToIdlePosition.Length();
            {
                Projectile sariaProjectile = SariaEffectProjectileAnchor.FindSaria(Projectile);
                Vector2 anchorPosition = sariaProjectile?.position ?? player.position;
                // Matches Saria's head node: anchor X 20, width 14.
                float nodeCenterX = SariaEffectProjectileAnchor.GetVerticalNodeCenterX(
                    sariaProjectile,
                    20f,
                    14);
                Projectile.position.Y = anchorPosition.Y - 76;
                Projectile.position.X = anchorPosition.X + nodeCenterX - Projectile.width * 0.5f;
            }
            // friendly needs to be set to true so the minion can deal contact damage
            // friendly needs to be set to false so it doesn't damage things like target dummies while idling
            // Both things depend on if it has a target or not, so it's just one assignment here
            // You don't need this assignment if your minion is shooting things instead of dealing contact damage
            Lighting.AddLight(Projectile.Center, Color.LightBlue.ToVector3() * 0.78f);
            // Default movement parameters (here for attacking)
        }
    }
}
