using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// The ball of electricity around the player and Saria during her electric dash. It
    /// throws enemies aside and lets small bolts jump to enemies and tiles close by. A crash
    /// ends it with lightning over a larger area, see SariaCrashLightning. Otherwise it comes
    /// apart, which only shows.
    /// ai[0] is the state of the dash and ai[1] her identity. SariaElectricDashPlayer steers it.
    /// </summary>
    public partial class SariaElectroBall : ModProjectile
    {
        internal const float Radius = 40f;
        // How far the small bolts reach beyond the ball.
        internal const float BoltRange = 110f;
        internal const int BoltInterval = 3;
        internal const float LaunchSpeed = 11f;
        internal const float CarrySpeed = 5f;
        // Part of the damage her lightning does. It is there to throw enemies, not to kill them.
        internal const float DamageShare = 0.5f;
        // She is in front of the player, so the ball is a little too.
        private const float Lead = 13f;
        private const float LeadPull = 0.35f;
        private const int Directions = 5;

        private readonly HashSet<int> thrown = new HashSet<int>();
        private readonly HashSet<int> zapped = new HashSet<int>();
        private Vector2 lead;
        // Where tiles are judged from: the player, or where they were when the dash ended.
        private Vector2 middle;
        private float sentState = -1f;
        private int boltDamage;
        private bool isApart;
        // The thick bolt of a crash, once there is one.
        private SariaLightningArc strike;

        private ref float State => ref Projectile.ai[0];
        private ref float Age => ref Projectile.localAI[0];
        private DashDirection Direction => (DashDirection)((int)State % Directions);
        private DashPhase Phase => (DashPhase)((int)State / Directions);
        private bool HasCrashed => Phase == DashPhase.Crashed;
        private Vector2 Heading => SariaElectricDashInput.VectorOf(Direction);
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
            Projectile.hide = true; // DrawBehind puts it over the players.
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
                saria.damage, 0f, player.whoAmI, Encode(direction, DashPhase.Dashing), saria.identity);
            if (index >= Main.maxProjectiles || Main.projectile[index].ModProjectile is not SariaElectroBall ball) return null;
            ball.Projectile.SariaBaseDamage();
            ball.boltDamage = Math.Max(1, (int)(ball.Projectile.damage * SariaDashBolt.DamageShare));
            ball.Projectile.damage = Math.Max(1, (int)(ball.Projectile.damage * DamageShare));
            ball.FindSaria()?.StayInElectricBall(ball.Heading);
            return ball;
        }

        private static float Encode(DashDirection direction, DashPhase phase) => (int)phase * Directions + (int)direction;

        // Its slot may belong to another projectile by now.
        private bool IsAlive => Projectile.active && Projectile.ModProjectile == this;

        // It stays in a crash, so that the other machines keep holding the player.
        internal void Follow(DashDirection direction, DashPhase phase)
        {
            if (IsAlive) State = Encode(direction, phase);
        }

        // Without a crash it comes apart where it is.
        internal void Dismiss()
        {
            if (!IsAlive) return;
            if (HasCrashed) Projectile.Kill();
            else Follow(Direction, DashPhase.None);
        }

        internal bool IsCarrying(Player player)
            => IsAlive && FindSaria() is Saria saria && saria.CanElectricDash(player);

        private Saria FindSaria() => SariaElectricity.FindProjectile(Projectile.owner, (int)Projectile.ai[1])?.ModProjectile as Saria;

        public override bool ShouldUpdatePosition() => false;
        public override bool? CanCutTiles() => false;
        public override bool? CanDamage()
        {
            bool isCrashOver = Age > SariaCrashLightning.StrikeRunTicks + SariaCrashLightning.SpreadTicks;
            if (Phase == DashPhase.None || HasCrashed && (strike == null || isCrashOver)) return false;
            return null;
        }

        public override bool? CanHitNPC(NPC target) => HasThrown(target) ? false : null;
        internal bool HasThrown(NPC target) => thrown.Contains(SariaElectricity.BodyOf(target));

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (HasCrashed) return strike.Hits(Age, targetHitbox) || SariaCrashLightning.HasReached(Owner.Center, targetHitbox, Age);
            return Vector2.Distance(Projectile.Center, Vector2.Clamp(Projectile.Center, targetHitbox.TopLeft(), targetHitbox.BottomRight())) <= Radius;
        }

        public override void AI()
        {
            Player player = Owner;
            var dash = player.GetModPlayer<SariaElectricDashPlayer>();
            bool isOwner = Main.myPlayer == Projectile.owner;
            if (isOwner && State != sentState)
            {
                Projectile.netUpdate = true;
                sentState = State;
            }
            if (Phase == DashPhase.None)
            {
                ComeApart(dash);
                return;
            }
            if (!player.active || player.dead || isOwner && !dash.IsDashing && !dash.IsHeldByCrash)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 60;
            middle = player.Center;
            lead = HasCrashed ? Vector2.Zero : Vector2.Lerp(lead, Heading * Lead, LeadPull);
            Projectile.Center = player.Center + lead;
            dash.Mirror(Direction, Phase);
            if (!HasCrashed) FindSaria()?.StayInElectricBall(Heading);
            else if (strike == null) BeginCrash();
            Age++;
            if (isOwner && !HasCrashed && Age % BoltInterval == 0f) ZapNearest();
            if (!Main.dedServ) UpdateLook();
        }

        private void ComeApart(SariaElectricDashPlayer dash)
        {
            if (!isApart)
            {
                isApart = true;
                Projectile.timeLeft = BreakTicks;
                dash.StopMirroring();
                KeepEchoes();
                Age = 0f;
            }
            Age++;
            if (!Main.dedServ) UpdateLook();
        }

        // The ball itself is spent. What follows is another attack, so it can hit everybody once more.
        private void BeginCrash()
        {
            KeepEchoes();
            Age = 0f;
            thrown.Clear();
            Array.Clear(Projectile.localNPCImmunity, 0, Projectile.localNPCImmunity.Length);
            Projectile.damage = boltDamage;
            // On another machine the player can be a few pixels off, where the bolt may be cut shorter.
            SariaCrashLightning.TryFindStart(Owner.Center, Heading, out Vector2 start);
            strike = SariaCrashLightning.Strike(start, Owner.Center, Main.rand);
        }

        private void ZapNearest()
        {
            NPC target = NearestTarget();
            if (target == null) return;
            zapped.Add(SariaElectricity.BodyOf(target));
            SariaDashBolt.Launch(this, target, boltDamage);
        }

        // The nearest enemy a small bolt can reach from the outside of the ball. Each gets only one.
        private NPC NearestTarget()
            => Main.npc.Where(npc => npc.active && npc.CanBeChasedBy() && Vector2.Distance(Projectile.Center, npc.Center) <= Radius + BoltRange
                    && !zapped.Contains(SariaElectricity.BodyOf(npc)) && SariaLightningPlanner.HasSight(Owner.Center, npc.Center))
                .MinBy(npc => Vector2.DistanceSquared(Projectile.Center, npc.Center));

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            thrown.Add(SariaElectricity.BodyOf(target));
            SariaElectricity.Electrify(Projectile, target);
            if (HasCrashed) SariaElectricity.Nudge(target, Owner.Center);
        }

        // After the hit, or its own knockback would replace this. Enemies too heavy to be knocked back stay where they are.
        public override void OnHitNPC(NPC target, int damage, float knockback, bool crit)
        {
            if (HasCrashed || !target.active || target.knockBackResist <= 0f) return;
            bool onGround = target.velocity.Y == 0f || Collision.SolidCollision(target.BottomLeft, target.width, 8, true);
            SariaElectricity.Push(target, ThrowVelocity(Heading, target.Center - Projectile.Center, onGround));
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
    }
}
