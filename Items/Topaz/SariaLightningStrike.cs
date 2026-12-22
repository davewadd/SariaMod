using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Branch = SariaMod.Items.Topaz.SariaLightningBranches.Branch;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// Saria's electric attack. While she winds up it shows the finished line, which does no
    /// damage. On the frame her arm is fully out, lightning runs from her hand to the start of
    /// the line and along it, in the same shape. She stays turned to it meanwhile. ai[1] is her identity.
    /// </summary>
    public class SariaLightningStrike : ModProjectile
    {
        // Her arm takes 36 ticks from the line to the strike. Only the fading uses this number, the strike waits for her frame.
        private const int LineFadeTicks = 36;
        private const int StrikeRunTicks = 5;
        private const int StrikeLifetimeTicks = 26;
        private const int BranchLifetimeTicks = 12;
        private const float BranchThickness = 0.6f;
        private const float JagStep = 24f;
        private const float JagWidth = 14f;
        private const float SoundRange = 2000f;
        private const float LineThickness = 2f;

        private int side;
        private Vector2[] line = Array.Empty<Vector2>();
        private Vector2[] fromHand = Array.Empty<Vector2>();
        private Branch[] branches = Array.Empty<Branch>();
        // The strike and its branches, once she threw it.
        private SariaLightningArc[] arcs = Array.Empty<SariaLightningArc>();

        private ref float LineAge => ref Projectile.localAI[0];
        private ref float StrikeAge => ref Projectile.localAI[1];
        internal bool IsStriking => arcs.Length > 0;

        // The strike is drawn with the lightning Terraria uses for the Vortex and Cultist bolts.
        public override string Texture => "Terraria/Images/Extra_33";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Saria");
            ProjectileID.Sets.MinionShot[Projectile.type] = true;
            // The line can reach far across the screen while its start is off it.
            ProjectileID.Sets.DrawScreenCheckFluff[Projectile.type] = (int)SariaLightningPlanner.MaxLength * 2;
        }

        public override void SetDefaults()
        {
            Projectile.width = 12;
            Projectile.height = 12;
            Projectile.friendly = true;
            Projectile.ignoreWater = true;
            Projectile.tileCollide = false;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 180;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
            Projectile.DamageType = DamageClass.Summon;
        }

        internal static SariaLightningStrike Launch(Projectile saria, SariaLightningPlanner.Route plan, int side)
        {
            int index = Projectile.NewProjectile(saria.GetSource_FromThis(), plan.Points[0], Vector2.Zero,
                ModContent.ProjectileType<SariaLightningStrike>(), saria.damage, 0f, saria.owner, saria.owner, saria.identity);
            if (index >= Main.maxProjectiles || Main.projectile[index].ModProjectile is not SariaLightningStrike strike) return null;
            strike.side = side;
            strike.line = SariaLightningArc.Jag(plan.Points, Main.rand, JagStep, JagWidth);
            return strike;
        }

        /// <summary>Throws the lightning from her hand, on the owner. It fails if tiles are between her and the line.</summary>
        internal void Strike(Vector2 sariaCenter, Vector2 hand)
        {
            if (!SariaLightningPlanner.HasSight(sariaCenter, line[0]) || !SariaLightningPlanner.HasSight(hand, line[0]))
            {
                Projectile.Kill();
                return;
            }
            fromHand = SariaLightningArc.Jag(new[] { hand, line[0] }, Main.rand, JagStep, JagWidth)[..^1];
            branches = SariaLightningBranches.Find(StrikePoints(), StrikeRunTicks, Main.rand);
            Projectile.SariaBaseDamage();
            BuildArcs();
        }

        private Vector2[] StrikePoints()
        {
            var points = new Vector2[fromHand.Length + line.Length];
            fromHand.CopyTo(points, 0);
            line.CopyTo(points, fromHand.Length);
            return points;
        }

        private void BuildArcs()
        {
            arcs = new SariaLightningArc[branches.Length + 1];
            arcs[0] = new SariaLightningArc(StrikePoints(), 1f, 0f, StrikeRunTicks, StrikeLifetimeTicks);
            for (int i = 0; i < branches.Length; i++)
                arcs[i + 1] = new SariaLightningArc(branches[i].Points, BranchThickness, StrikeRunTicks * branches[i].Root / arcs[0].Length,
                    SariaLightningBranches.BranchRunTicks, BranchLifetimeTicks);
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((byte)LineAge);
            writer.Write((sbyte)side);
            WritePoints(writer, line);
            writer.Write(IsStriking);
            if (!IsStriking) return;
            WritePoints(writer, fromHand);
            writer.Write((byte)branches.Length);
            foreach (Branch branch in branches) branch.Write(writer);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            LineAge = reader.ReadByte();
            side = reader.ReadSByte();
            line = ReadPoints(reader);
            if (!reader.ReadBoolean()) return;
            fromHand = ReadPoints(reader);
            branches = new Branch[reader.ReadByte()];
            for (int i = 0; i < branches.Length; i++) branches[i] = Branch.Read(reader);
            BuildArcs();
        }

        private static void WritePoints(BinaryWriter writer, Vector2[] points)
        {
            writer.Write((short)points.Length);
            foreach (Vector2 point in points) writer.WriteVector2(point);
        }

        private static Vector2[] ReadPoints(BinaryReader reader)
        {
            var points = new Vector2[reader.ReadInt16()];
            for (int i = 0; i < points.Length; i++) points[i] = reader.ReadVector2();
            return points;
        }

        public override bool ShouldUpdatePosition() => false;
        public override bool? CanCutTiles() => false;
        public override bool? CanDamage() => Array.Exists(arcs, arc => arc.Damages(StrikeAge)) ? null : false;

        public override void AI()
        {
            // Other players get the line with the first sync.
            if (line.Length < 2) return;
            bool isOwner = Main.myPlayer == Projectile.owner;
            var saria = FindProjectile(Projectile.owner, (int)Projectile.ai[1])?.ModProjectile as Saria;
            saria?.FaceLightning(side);
            if (IsStriking)
            {
                // Set in here because the game clears it before every update.
                if (isOwner && StrikeAge == 0f) Projectile.netUpdate = true;
                UpdateStrike();
                return;
            }
            // NewProjectile already sent this projectile before it had its line.
            if (isOwner && LineAge == 0f) Projectile.netUpdate = true;
            // When something interrupts her attack, the strike never comes.
            if (isOwner && saria is not { IsWindingUpLightning: true }) Projectile.Kill();
            else if (LineAge < byte.MaxValue) LineAge++;
        }

        private static Projectile FindProjectile(int owner, int identity)
            => Array.Find(Main.projectile, p => p.active && p.owner == owner && p.identity == identity);

        private void UpdateStrike()
        {
            StrikeAge++;
            if (StrikeAge >= StrikeLifetimeTicks)
            {
                Projectile.Kill();
                return;
            }
            for (int i = 0; i < branches.Length; i++)
                if (arcs[i + 1].Arrived(StrikeAge) && !arcs[i + 1].Arrived(StrikeAge - 1f)) DestroyProjectiles(branches[i]);
            if (Main.dedServ) return;

            bool heard = Vector2.Distance(Main.LocalPlayer.Center, Projectile.Center) < SoundRange;
            if (StrikeAge == 1f && heard) SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Lightning"));
            (Color color, int spark, int burst) = GetCharge();
            foreach (SariaLightningArc arc in arcs)
            {
                Vector3 light = color.ToVector3() * arc.Brightness(StrikeAge) * arc.Thickness;
                float passed = 0f, reachedBefore = arc.Reached(StrikeAge - 1f);
                foreach ((Vector2 from, Vector2 to) in arc.Pieces(StrikeAge))
                {
                    Lighting.AddLight(from, light);
                    if (passed >= reachedBefore && arc.Damages(StrikeAge))
                        Dust.NewDustPerfect(from + Main.rand.NextVector2Circular(8f, 8f), spark, Main.rand.NextVector2Circular(2f, 2f));
                    passed += Vector2.Distance(from, to);
                }
            }
            if (StrikeAge != StrikeRunTicks || !EndsAtTiles) return;

            if (heard) SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Lightning2"));
            for (int i = 0; i < 100; i++)
            {
                Dust.NewDustPerfect(line[^1], burst, Main.rand.NextVector2CircularEdge(7f, 1f) * -0.5f);
                Dust.NewDustPerfect(line[^1], burst, Main.rand.NextVector2CircularEdge(1f, 7f) * -0.5f);
            }
        }

        // Only the machine that owns a projectile can remove it for everyone, so each one does this for itself.
        private static void DestroyProjectiles(Branch branch)
        {
            foreach ((byte owner, short identity) in branch.Projectiles)
            {
                Projectile struck = FindProjectile(owner, identity);
                if (struck != null && FlashBarrier.IsThreat(struck)) struck.Kill();
            }
        }

        // The colors her electric attack has always had for each state she can be in.
        private (Color color, int spark, int burst) GetCharge()
        {
            Player player = Main.player[Projectile.owner];
            if (player.ZoneSnow)
                return (Color.HotPink, ModContent.DustType<StaticDustNormalPink>(), ModContent.DustType<StaticDustPink>());
            if (player.HasBuff(ModContent.BuffType<Overcharged>()))
                return (Color.MediumOrchid, ModContent.DustType<StaticDustNormalPurple>(), ModContent.DustType<StaticDustPurple>());
            if (player.HasBuff(ModContent.BuffType<StatRaise>()))
                return (Color.DeepSkyBlue, ModContent.DustType<StaticDustNormalBlue>(), ModContent.DustType<StaticDustBlue>());
            if (player.HasBuff(ModContent.BuffType<StatLower>()))
                return (Color.Red, ModContent.DustType<StaticDustNormalRed>(), ModContent.DustType<StaticDustRed>());
            return (Color.Yellow, ModContent.DustType<StaticDustNormal>(), ModContent.DustType<StaticDust>());
        }

        private bool EndsAtTiles
        {
            get
            {
                Vector2 ahead = (line[^1] - line[Math.Max(0, line.Length - 4)]).SafeNormalize(Vector2.Zero) * 16f;
                return Collision.SolidCollision(line[^1] + ahead - new Vector2(8f), 16, 16);
            }
        }

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
            => Array.Exists(arcs, arc => arc.Hits(StrikeAge, targetHitbox));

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
            target.AddBuff(BuffID.Electrified, 300);
            Main.player[Projectile.owner].Fairy().AwardSariaXp(1);
            target.velocity = Vector2.Zero;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (IsStriking) DrawStrike();
            else DrawLine();
            return false;
        }

        private void DrawLine()
        {
            float brightness = 1f - LineAge / LineFadeTicks;
            if (brightness <= 0f) return;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            for (int i = 1; i < line.Length; i++)
            {
                Vector2 piece = line[i] - line[i - 1];
                Main.EntitySpriteDraw(pixel, line[i - 1] - Main.screenPosition, new Rectangle(0, 0, 1, 1), Color.White * brightness,
                    piece.ToRotation(), new Vector2(0f, 0.5f), new Vector2(piece.Length() + 1f, LineThickness), SpriteEffects.None, 0);
            }
        }

        private void DrawStrike()
        {
            Color color = GetCharge().color;
            Color core = Color.White;
            color.A = core.A = 0;
            foreach (SariaLightningArc arc in arcs)
            {
                DrawArc(arc, 0.7f, color * 0.5f);
                DrawArc(arc, 0.45f, Color.Lerp(color, core, 0.4f) * 0.6f);
                DrawArc(arc, 0.2f, core * 0.9f);
            }
        }

        private void DrawArc(SariaLightningArc arc, float scale, Color color)
        {
            float brightness = arc.Brightness(StrikeAge);
            if (brightness <= 0f) return;
            Texture2D texture = TextureAssets.Extra[33].Value;
            float width = scale * arc.Thickness * (0.5f + 0.5f * brightness + arc.Burst(StrikeAge));
            DelegateMethods.c_1 = color * brightness;
            DelegateMethods.f_1 = 1f;
            foreach ((Vector2 from, Vector2 to) in arc.Pieces(StrikeAge))
                Utils.DrawLaser(Main.spriteBatch, texture, from - Main.screenPosition, to - Main.screenPosition,
                    new Vector2(width), DelegateMethods.LightningLaserDraw);
        }
    }
}
