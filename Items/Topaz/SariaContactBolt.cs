using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// The first upgrade of Saria's electric form: when she touches an enemy, a small instant
    /// bolt goes through it and jumps to every enemy that touches the bolt or the one it hit.
    /// It stops them without knocking them back. Her charge decides how long it is.
    /// </summary>
    public class SariaContactBolt : ModProjectile
    {
        // Part of the damage her lightning does, like the small bolts of her dash.
        internal const float DamageShare = 0.25f;
        // The same enemy gets hit by her bolts as often as by her touch.
        internal const int HitCooldown = 50;
        private const float Thickness = 0.5f;
        private const float SparkThickness = 0.35f;
        // Behind the enemy it leans aside when tiles would leave less than this part of its length.
        private const float EnoughShare = 0.6f;
        private const float WidestLean = 90f;
        private const int RunTicks = 1;
        private const int LifetimeTicks = 14;

        // The bolt itself comes first, then the sparks to the others.
        private SariaLightningArc[] arcs = Array.Empty<SariaLightningArc>();
        // Only the owner has these.
        private readonly HashSet<int> targets = new HashSet<int>();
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
            Projectile.usesIDStaticNPCImmunity = true;
            Projectile.idStaticNPCHitCooldown = HitCooldown;
            Projectile.DamageType = DamageClass.Summon;
        }

        internal static void Launch(Projectile saria, NPC touched, float length)
        {
            // She can float inside tiles. Then the bolt starts at the enemy.
            Vector2 from = SariaLightningPlanner.HasSight(saria.Center, touched.Center) ? saria.Center : touched.Center;
            Vector2 heading = (touched.Center - saria.Center).SafeNormalize(new Vector2(saria.spriteDirection, 0f));
            Vector2[] points = SariaDashBolt.Shape(FindWay(from, touched.Center, heading, length));
            if (points.Length < 2) return;

            List<NPC> hit = FindHit(points, touched);
            List<(int npc, Vector2[] spark)> connected = SariaLightningSpread.Find(hit.ConvertAll(npc => new SariaLightningSpread.Struck(npc)), Main.rand);

            int index = Projectile.NewProjectile(saria.GetSource_FromThis(), from, Vector2.Zero, ModContent.ProjectileType<SariaContactBolt>(),
                saria.damage, 0f, saria.owner);
            if (index >= Main.maxProjectiles || Main.projectile[index].ModProjectile is not SariaContactBolt bolt) return;
            bolt.Projectile.SariaBaseDamage();
            bolt.Projectile.damage = Math.Max(1, (int)(bolt.Projectile.damage * DamageShare));
            foreach (NPC npc in hit) bolt.targets.Add(npc.whoAmI);
            foreach ((int npc, _) in connected) bolt.targets.Add(npc);
            bolt.SetShape(connected.Take(byte.MaxValue - 1).Select(spark => spark.spark).Prepend(points).ToArray());
        }

        // Into the enemy and out behind it. She is mostly above it, so it has to follow the ground from there.
        private static Vector2[] FindWay(Vector2 from, Vector2 enemy, Vector2 heading, float length)
        {
            float onward = length - Vector2.Distance(from, enemy);
            if (onward <= 0f) return new[] { from, from + heading * length };
            return new[] { from, enemy, SariaLightningPlanner.LeanClear(enemy, heading, onward, onward * EnoughShare, WidestLean, SariaDashBolt.TileGap) };
        }

        // The one she touched and everybody else on the bolt, one piece of each worm.
        private static List<NPC> FindHit(Vector2[] points, NPC touched)
        {
            var hit = new List<NPC> { touched };
            var bodies = new HashSet<int> { SariaElectricity.BodyOf(touched) };
            foreach (NPC npc in Main.npc)
                if (npc.active && npc.CanBeChasedBy() && IsOn(points, npc.Hitbox) && bodies.Add(SariaElectricity.BodyOf(npc))) hit.Add(npc);
            return hit;
        }

        private static bool IsOn(Vector2[] points, Rectangle hitbox)
        {
            for (int i = 1; i < points.Length; i++)
                if (SariaLightningPlanner.Crosses(points[i - 1], points[i], hitbox)) return true;
            return false;
        }

        private void SetShape(Vector2[][] shapes)
        {
            arcs = new SariaLightningArc[shapes.Length];
            for (int i = 0; i < arcs.Length; i++)
                arcs[i] = new SariaLightningArc(shapes[i], i == 0 ? Thickness : SparkThickness, 0f, RunTicks, LifetimeTicks);
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((byte)arcs.Length);
            foreach (SariaLightningArc arc in arcs)
            {
                writer.Write((byte)arc.Points.Length);
                foreach (Vector2 point in arc.Points) writer.WriteVector2(point);
            }
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            var shapes = new Vector2[reader.ReadByte()][];
            for (int i = 0; i < shapes.Length; i++)
            {
                shapes[i] = new Vector2[reader.ReadByte()];
                for (int j = 0; j < shapes[i].Length; j++) shapes[i][j] = reader.ReadVector2();
            }
            SetShape(shapes);
        }

        public override bool ShouldUpdatePosition() => false;
        public override bool? CanCutTiles() => false;
        public override bool? CanDamage() => arcs.Length > 0 && arcs[0].Damages(Age) ? null : false;
        public override bool? CanHitNPC(NPC target) => targets.Contains(target.whoAmI) ? null : false;
        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox) => true;

        public override void AI()
        {
            // NewProjectile already sent this projectile before it had its shape.
            if (Age == 0f && Main.myPlayer == Projectile.owner) Projectile.netUpdate = true;
            Age++;
            if (Main.dedServ || Age > RunTicks) return;
            SariaElectricColors colors = SariaElectricity.GetColors(Main.player[Projectile.owner]);
            foreach (SariaLightningArc arc in arcs)
                foreach ((Vector2 from, _) in arc.Pieces(Age)) SariaElectricity.ThrowSpark(from, colors.Spark, Main.rand.NextVector2Circular(1f, 1f));
        }

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            targets.Remove(target.whoAmI);
            SariaElectricity.Electrify(Projectile, target);
            SariaElectricity.Stop(target);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Color color = SariaElectricity.GetColors(Main.player[Projectile.owner]).Color;
            foreach (SariaLightningArc arc in arcs) SariaElectricity.Draw(arc, Age, color);
            return false;
        }
    }
}
