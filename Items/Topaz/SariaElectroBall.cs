using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// The ball of electricity around the player and Saria during her electric dash. It
    /// throws enemies aside and lets small bolts jump to enemies and tiles close by.
    /// ai[0] is the direction, or Crashed, and ai[1] her identity. SariaElectricDashPlayer steers it.
    /// </summary>
    public class SariaElectroBall : ModProjectile
    {
        internal const float Radius = 58f;
        // How far the small bolts reach beyond the ball.
        internal const float BoltRange = 110f;
        internal const int BoltInterval = 5;
        internal const float LaunchSpeed = 11f;
        internal const float CarrySpeed = 5f;
        // Part of the damage her lightning does. It is there to throw enemies, not to kill them.
        internal const float DamageShare = 0.5f;
        private const int Crashed = 5;
        private const int BurstBolts = 8;
        private const int BurstTicks = 14;
        private const int RingPoints = 26;
        private const int RingTicks = 3;
        private const int RingLifetimeTicks = 8;
        private const float RingThickness = 0.32f;
        private const float CrossingThickness = 0.2f;

        // Bolts to tiles only show, so every machine makes its own.
        private readonly List<(SariaLightningArc arc, float start)> arcs = new List<(SariaLightningArc, float)>();
        private readonly HashSet<int> thrown = new HashSet<int>();
        private readonly HashSet<int> zapped = new HashSet<int>();
        private float sentState = -1f;
        private int boltDamage;
        private bool hasBurst;

        private ref float State => ref Projectile.ai[0];
        private ref float Age => ref Projectile.localAI[0];
        private bool HasCrashed => (int)State == Crashed;
        private DashDirection Direction => (DashDirection)(int)State;
        private Player Owner => Main.player[Projectile.owner];

        // Drawn entirely with the lightning of her other attacks.
        public override string Texture => "Terraria/Images/Extra_33";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Saria");
            ProjectileID.Sets.MinionShot[Projectile.type] = true;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = (int)(Radius * 2f);
            Projectile.friendly = true;
            Projectile.ignoreWater = true;
            Projectile.tileCollide = false;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 60;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
            Projectile.DamageType = DamageClass.Summon;
        }

        internal static SariaElectroBall Launch(Player player, Projectile saria, DashDirection direction)
        {
            int index = Projectile.NewProjectile(saria.GetSource_FromThis(), player.Center, Vector2.Zero, ModContent.ProjectileType<SariaElectroBall>(),
                saria.damage, 0f, player.whoAmI, (float)direction, saria.identity);
            if (index >= Main.maxProjectiles || Main.projectile[index].ModProjectile is not SariaElectroBall ball) return null;
            ball.Projectile.SariaBaseDamage();
            ball.boltDamage = Math.Max(1, (int)(ball.Projectile.damage * SariaDashBolt.DamageShare));
            ball.Projectile.damage = Math.Max(1, (int)(ball.Projectile.damage * DamageShare));
            ball.FindSaria()?.StayInElectricBall();
            return ball;
        }

        // Its slot may belong to another projectile by now.
        private bool IsAlive => Projectile.active && Projectile.ModProjectile == this;

        internal void SetDirection(DashDirection direction) => State = (float)direction;

        internal void Dismiss()
        {
            if (IsAlive) Projectile.Kill();
        }

        // The ball is spent in a crash, but it stays so that the other machines keep holding the player.
        internal void Burst()
        {
            if (!IsAlive) return;
            State = Crashed;
            foreach (NPC target in NearestTargets(Projectile.Center, new HashSet<int>()).Take(BurstBolts)) SariaDashBolt.Launch(Projectile, target, boltDamage);
        }

        internal bool IsCarrying(Player player)
            => IsAlive && FindSaria() is Saria saria && saria.CanElectricDash(player);

        private Saria FindSaria() => SariaElectricity.FindProjectile(Projectile.owner, (int)Projectile.ai[1])?.ModProjectile as Saria;

        public override bool ShouldUpdatePosition() => false;
        public override bool? CanCutTiles() => false;
        public override bool? CanDamage() => HasCrashed ? false : null;
        public override bool? CanHitNPC(NPC target) => thrown.Contains(SariaElectricity.BodyOf(target)) ? false : null;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
            => Vector2.Distance(Projectile.Center, Vector2.Clamp(Projectile.Center, targetHitbox.TopLeft(), targetHitbox.BottomRight())) <= Radius;

        public override void AI()
        {
            Player player = Owner;
            var dash = player.GetModPlayer<SariaElectricDashPlayer>();
            bool isOwner = Main.myPlayer == Projectile.owner;
            if (!player.active || player.dead || isOwner && !dash.IsDashing && !dash.IsHeldByCrash)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 60;
            Projectile.Center = player.Center;
            dash.Mirror(Direction, HasCrashed);
            if (!HasCrashed) FindSaria()?.StayInElectricBall();
            if (isOwner && State != sentState)
            {
                Projectile.netUpdate = true;
                sentState = State;
            }

            if (HasCrashed && !hasBurst)
            {
                hasBurst = true;
                Age = 0f;
                arcs.Clear();
            }
            Age++;
            if (isOwner && !HasCrashed && Age % BoltInterval == 0f) ZapNearest();
            if (Main.dedServ) return;
            if (HasCrashed) UpdateCrashLook();
            else UpdateLook();
        }

        private void ZapNearest()
        {
            NPC target = NearestTargets(Projectile.Center, zapped).FirstOrDefault();
            if (target == null) return;
            zapped.Add(SariaElectricity.BodyOf(target));
            SariaDashBolt.Launch(Projectile, target, boltDamage);
        }

        // Enemies the small bolts can reach from the outside of the ball, one per body and nearest first.
        internal static IEnumerable<NPC> NearestTargets(Vector2 center, HashSet<int> done)
            => Main.npc.Where(npc => npc.active && npc.CanBeChasedBy() && Vector2.Distance(center, npc.Center) <= Radius + BoltRange
                    && !done.Contains(SariaElectricity.BodyOf(npc)) && SariaLightningPlanner.HasSight(center, npc.Center))
                .OrderBy(npc => Vector2.DistanceSquared(center, npc.Center))
                .GroupBy(SariaElectricity.BodyOf).Select(body => body.First());

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            thrown.Add(SariaElectricity.BodyOf(target));
            SariaElectricity.Electrify(Projectile, target);
        }

        // After the hit, or its own knockback would replace this. Enemies too heavy to be knocked back stay where they are.
        public override void OnHitNPC(NPC target, int damage, float knockback, bool crit)
        {
            if (!target.active || target.knockBackResist <= 0f) return;
            bool onGround = target.velocity.Y == 0f || Collision.SolidCollision(target.BottomLeft, target.width, 8, true);
            SariaElectricity.Push(target, ThrowVelocity(SariaElectricDashInput.VectorOf(Direction), target.Center - Projectile.Center, onGround));
        }

        /// <summary>Out of the way to the side they are on. From the ground they fly up and over the player.</summary>
        internal static Vector2 ThrowVelocity(Vector2 heading, Vector2 offset, bool onGround)
        {
            if (heading.X != 0f)
            {
                float side = onGround || offset.Y <= 0f ? -1f : 1f;
                return new Vector2(heading.X * CarrySpeed, side * LaunchSpeed);
            }
            return new Vector2((offset.X < 0f ? -1f : 1f) * LaunchSpeed, onGround ? -CarrySpeed : heading.Y * CarrySpeed);
        }

        public override void Kill(int timeLeft) => Owner.GetModPlayer<SariaElectricDashPlayer>().StopMirroring();

        private void RemoveFadedArcs() => arcs.RemoveAll(shown => shown.arc.Brightness(Age - shown.start) <= 0f && Age > shown.start + 1f);

        private void UpdateCrashLook()
        {
            RemoveFadedArcs();
            if (Age == 1f)
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Lightning2"), Projectile.Center);
                int burst = SariaElectricity.GetCharge(Owner).burst;
                for (int i = 0; i < 60; i++) Dust.NewDustPerfect(Projectile.Center, burst, Main.rand.NextVector2CircularEdge(7f, 7f));
            }
            if (Age > BurstTicks) return;
            for (int i = 0; i < 3; i++) TryBoltToTile(Main.rand.NextVector2Unit());
        }

        private void UpdateLook()
        {
            (Color color, int spark, _) = SariaElectricity.GetCharge(Owner);
            RemoveFadedArcs();
            if (Age == 1f) SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Lightning"), Projectile.Center);
            Lighting.AddLight(Projectile.Center, color.ToVector3());
            if (Age % RingTicks == 1f)
            {
                arcs.Add((Ring(), Age - 1f));
                arcs.Add((Crossing(), Age - 1f));
            }
            // Trailing: mostly to the back and the sides.
            Vector2 back = -SariaElectricDashInput.VectorOf(Direction);
            if (Age % 2f == 0f) TryBoltToTile(back.RotatedByRandom(MathHelper.ToRadians(110f)));
            Vector2 edge = Main.rand.NextVector2CircularEdge(Radius, Radius);
            Dust.NewDustPerfect(Projectile.Center + edge, spark, edge.RotatedBy(MathHelper.PiOver2) * 0.05f);
        }

        // Points are kept relative to the ball, which moves on while they are visible.
        private SariaLightningArc Ring()
        {
            var points = new Vector2[RingPoints + 1];
            float turn = Main.rand.NextFloat(MathHelper.TwoPi);
            for (int i = 0; i < RingPoints; i++)
                points[i] = (turn + MathHelper.TwoPi * i / RingPoints).ToRotationVector2() * Radius * (i % 2 == 0 ? Main.rand.NextFloat(0.78f, 0.96f) : Main.rand.NextFloat(0.94f, 1.12f));
            points[RingPoints] = points[0];
            return new SariaLightningArc(points, RingThickness, 0f, 1, RingLifetimeTicks);
        }

        // From one side of the ball to the other.
        private SariaLightningArc Crossing()
        {
            Vector2 from = Main.rand.NextVector2CircularEdge(Radius, Radius) * 0.9f, to = from.RotatedBy(Main.rand.NextFloat(1.6f, 4.6f));
            return new SariaLightningArc(SariaDashBolt.Shape(from, to, Projectile.Center), CrossingThickness, 0f, 1, RingLifetimeTicks);
        }

        private void TryBoltToTile(Vector2 outward)
        {
            Vector2 edge = Projectile.Center + outward * Radius * 0.9f, far = edge + outward * BoltRange;
            if (!SariaLightningPlanner.HasSight(Projectile.Center, edge)) return;
            Vector2 tile = SariaLightningPlanner.FarthestClear(edge, far, SariaDashBolt.TileGap);
            if (tile == far || tile == edge) return;
            arcs.Add((new SariaLightningArc(SariaDashBolt.Shape(edge - Projectile.Center, tile - Projectile.Center, Projectile.Center),
                SariaDashBolt.Thickness, 0f, SariaDashBolt.RunTicks, SariaDashBolt.LifetimeTicks), Age - 1f));
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Vector2 center = Owner.Center + new Vector2(0f, Owner.gfxOffY);
            foreach ((SariaLightningArc arc, float start) in arcs) SariaElectricity.Draw(arc, Age - start, Owner, center);
            return false;
        }
    }
}
