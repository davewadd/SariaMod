using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// A small bolt that jumps from Saria's electric ball to one enemy: weak, with a little
    /// knockback. ai[0] is that enemy, and nobody else is hit.
    /// </summary>
    public class SariaDashBolt : ModProjectile
    {
        internal const float Thickness = 0.3f;
        internal const int RunTicks = 2;
        internal const int LifetimeTicks = 10;
        internal const int TileGap = 2;
        // Part of the damage her lightning does.
        internal const float DamageShare = 0.25f;
        private const float JagStep = 13f;
        private const float JagWidth = 7f;

        private SariaLightningArc arc;
        // Only the owner has it.
        private SariaElectroBall ball;
        private ref float Age => ref Projectile.localAI[0];

        public override string Texture => "Terraria/Images/Extra_33";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Saria");
            ProjectileID.Sets.MinionShot[Projectile.type] = true;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 8;
            Projectile.friendly = true;
            Projectile.ignoreWater = true;
            Projectile.tileCollide = false;
            Projectile.penetrate = -1;
            Projectile.timeLeft = LifetimeTicks + 2;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
            Projectile.DamageType = DamageClass.Summon;
        }

        internal static void Launch(SariaElectroBall source, NPC target, int damage)
        {
            Projectile ball = source.Projectile;
            Vector2 center = ball.Center, outward = (target.Center - center).SafeNormalize(-Vector2.UnitY);
            float edge = Math.Min(SariaElectroBall.Radius * 0.9f, Vector2.Distance(center, target.Center) * 0.5f);
            int index = Projectile.NewProjectile(ball.GetSource_FromThis(), center + outward * edge, Vector2.Zero, ModContent.ProjectileType<SariaDashBolt>(),
                damage, 0f, ball.owner, target.whoAmI);
            if (index < Main.maxProjectiles && Main.projectile[index].ModProjectile is SariaDashBolt bolt)
            {
                bolt.ball = source;
                bolt.SetShape(Shape(bolt.Projectile.Center, target.Center));
            }
        }

        internal static Vector2[] Shape(params Vector2[] way) => SariaLightningArc.Jag(way, Main.rand, JagStep, JagWidth);

        private void SetShape(Vector2[] points) => arc = new SariaLightningArc(points, Thickness, 0f, RunTicks, LifetimeTicks);

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((byte)(arc?.Points.Length ?? 0));
            foreach (Vector2 point in arc?.Points ?? Array.Empty<Vector2>()) writer.WriteVector2(point);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            var points = new Vector2[reader.ReadByte()];
            for (int i = 0; i < points.Length; i++) points[i] = reader.ReadVector2();
            if (points.Length > 1) SetShape(points);
        }

        public override bool ShouldUpdatePosition() => false;
        public override bool? CanCutTiles() => false;
        public override bool? CanDamage() => arc != null && arc.Damages(Age) ? null : false;
        public override bool? CanHitNPC(NPC target) => target.whoAmI == (int)Projectile.ai[0] ? null : false;
        // It was aimed at this one, who may have moved a little since.
        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox) => arc != null && arc.Arrived(Age);

        public override void AI()
        {
            // NewProjectile already sent this projectile before it had its shape.
            if (Age == 0f && Main.myPlayer == Projectile.owner) Projectile.netUpdate = true;
            Age++;
            if (Main.dedServ || arc == null || Age > RunTicks) return;
            SariaElectricColors colors = SariaElectricity.GetColors(Main.player[Projectile.owner]);
            foreach ((Vector2 from, _) in arc.Pieces(Age)) SariaElectricity.ThrowSpark(from, colors.Spark, Main.rand.NextVector2Circular(1f, 1f));
        }

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            SariaElectricity.Electrify(Projectile, target);
            // The ball is fast. If it was there first, the enemy keeps flying.
            if (ball?.HasThrown(target) != true) SariaElectricity.Nudge(target, Main.player[Projectile.owner].Center);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (arc != null) SariaElectricity.Draw(arc, Age, SariaElectricity.GetColors(Main.player[Projectile.owner]).Color);
            return false;
        }
    }
}
