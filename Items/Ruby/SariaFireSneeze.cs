using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public class SariaFireSneeze : ModProjectile
    {
        internal const float Speed = 5f;
        private const float NearbyRadius = 96f;
        public override string Texture => "SariaMod/Items/Ruby/Flame";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Saria's Fire Sneeze");
            ProjectileID.Sets.MinionShot[Type] = true;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 18;
            Projectile.friendly = true;
            Projectile.hostile = false;
            Projectile.DamageType = DamageClass.Summon;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 12;
            Projectile.aiStyle = -1;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        internal static bool IsEligibleTarget(NPC npc)
        {
            return npc != null && npc.active && !npc.townNPC && npc.catchItem <= 0
                && !NPCID.Sets.CountsAsCritter[npc.type]
                && (npc.type == NPCID.TargetDummy || (!npc.dontTakeDamage && !npc.immortal && npc.life > 0));
        }

        internal static bool HasNearbyTarget(Vector2 position)
        {
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!IsEligibleTarget(npc)) continue;
                Vector2 closest = new Vector2(MathHelper.Clamp(position.X, npc.Left.X, npc.Right.X),
                    MathHelper.Clamp(position.Y, npc.Top.Y, npc.Bottom.Y));
                if (Vector2.DistanceSquared(position, closest) <= NearbyRadius * NearbyRadius) return true;
            }
            return false;
        }

        public override bool? CanHitNPC(NPC target) => IsEligibleTarget(target);
        public override bool CanHitPvp(Player target) => false;
        public override bool? CanCutTiles() => false;

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            target.buffImmune[ModContent.BuffType<Burning2>()] = false;
            target.AddBuff(ModContent.BuffType<Burning2>(), 200);
        }

        // The existing flame dust at her sneeze point supplies the visible puff.
        public override bool PreDraw(ref Color lightColor) => false;
    }
}
