using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Dusts;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// One of the six limbs of her cursed form. All of them grow out of her horn, behind her: two rise above her head, two reach
    /// to her sides, two down to her feet. They sway until something comes near, then lash out like the game's whips. Her owner's
    /// game aims them, every game moves them by itself and hurts only its own player.
    /// </summary>
    public class SariaCurseWhip : ModProjectile
    {
        internal const int Count = 6;
        private const int Segments = 20, SwingTicks = 32, GrowTicks = 14;
        private const float Reach = 11f * 16f, Thickness = 26f;
        // Whips lash out one after the other, not all at once.
        private const int BetweenSwings = 7, RestTicks = 26, RestTicksForPlayers = 90;
        // Near her the world turns over now and then.
        private const float TurnsWorldWithin = 9f * 16f;
        private const int UpsideDownTicks = 60, TurnsWorldAbout = 420;
        // Her owner loses a fifth of their life to a hit, everybody else the same amount.
        private const int PartOfOwnersLife = 5;

        // Where their tips are while they only sway, seen from the horn.
        private static readonly Vector2[] RestingTips =
        {
            new(-36f, -63f), new(36f, -63f), new(-57f, -11f), new(57f, -11f), new(-48f, 42f), new(48f, 42f),
        };

        private readonly List<Vector2> points = new List<Vector2>(Segments + 1);
        private int rest, seenSwing;
        private bool hitPlayer;

        private int Limb => (int)Projectile.ai[0];
        /// <summary>Counts her swings, so every game notices a new one.</summary>
        private ref float Swings => ref Projectile.ai[1];
        private ref float Age => ref Projectile.localAI[0];
        /// <summary>Ticks into the swing, 0 while it only sways.</summary>
        private ref float Swing => ref Projectile.localAI[1];
        private bool Strikes => Swing > SwingTicks * 0.2f && Swing < SwingTicks * 0.85f;

        public override string Texture => "Terraria/Images/Projectile_" + ProjectileID.CoolWhip;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Saria");
            Main.projFrames[Projectile.type] = 5;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 18;
            Projectile.friendly = true;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.netImportant = true;
            Projectile.hide = true;  // drawn in DrawBehind
            Projectile.penetrate = -1;
            Projectile.timeLeft = 60;
            Projectile.DamageType = DamageClass.Summon;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = SwingTicks;
        }

        /// <summary>Grows the limbs she does not have. She has all six for as long as the form lasts, whatever clears projectiles away.</summary>
        internal static void Grow(Saria saria)
        {
            Projectile her = saria.Projectile;
            if (Main.myPlayer != her.owner) return;
            int type = ModContent.ProjectileType<SariaCurseWhip>(), grown = 0;
            foreach (Projectile whip in Main.projectile)
                if (whip.active && whip.type == type && whip.owner == her.owner) grown |= 1 << (int)whip.ai[0];
            for (int limb = 0; limb < Count; limb++)
                if ((grown >> limb & 1) == 0) Projectile.NewProjectile(her.GetSource_FromThis(), SariaHornComposite.PositionOn(her), Vector2.Zero, type,
                    her.damage, 2f, her.owner, limb);
        }

        public override bool ShouldUpdatePosition() => false;

        public override void AI()
        {
            bool aims = Main.myPlayer == Projectile.owner && Main.netMode != NetmodeID.Server;
            if (!Main.player[Projectile.owner].Fairy().TryGetOwnedSaria(out Saria saria, out Projectile her) || !saria.InCursedForm)
            {
                // Elsewhere her own news can arrive a little later than this.
                if (aims) Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 60;
            Projectile.Center = SariaHornComposite.PositionOn(her);
            Age++;
            if (Swings != seenSwing) BeginSwing();
            if (Swing > 0 && ++Swing > SwingTicks) { Swing = 0; Age = 0; }
            if (aims)
            {
                Projectile.damage = her.damage;
                if (Swing == 0) LookForSomethingToHit(her);
            }
            Shape();
            if (Swing == SwingTicks / 2) SoundEngine.PlaySound(SoundID.Item153 with { Volume = 0.6f }, points[^1]);
            if (Main.netMode == NetmodeID.Server) return;
            TouchLocalPlayer();
            if (Limb == 0) TurnWorldOver(her);
            if (Swing > 0 ? Main.rand.NextBool(2) : Main.rand.NextBool(12))
                Dust.NewDustPerfect(points[^1], ModContent.DustType<Psychic2>(), Vector2.Zero).noGravity = true;
        }

        private void BeginSwing()
        {
            seenSwing = (int)Swings;
            Swing = 1;
            hitPlayer = false;
        }

        // --- Aiming, only on her owner's game ---

        private void LookForSomethingToHit(Projectile her)
        {
            if (rest > 0) { rest--; return; }
            // Each limb has its turn.
            if (Main.GameUpdateCount / BetweenSwings % Count != Limb) return;
            bool enemy = TryEnemy(out Vector2 target);
            bool player = TryPlayer(out Vector2 person);
            if (!enemy && !player) return;
            // Mostly the enemies. Whoever stands too close to them gets hit along with them anyway.
            bool atPlayer = player && (!enemy || Main.rand.NextBool(5));
            rest = SwingTicks + (atPlayer && !enemy ? RestTicksForPlayers + Main.rand.Next(60) : RestTicks);
            Projectile.velocity = (atPlayer ? person : target) - Projectile.Center;
            Swings++;
            Projectile.netUpdate = true;
        }

        private bool TryEnemy(out Vector2 target)
        {
            target = default;
            float least = Reach * Reach;
            foreach (NPC npc in Main.npc)
            {
                if (!npc.active || !npc.CanBeChasedBy(Projectile)) continue;
                Vector2 near = Vector2.Clamp(Projectile.Center, npc.TopLeft, npc.BottomRight);
                float distance = Vector2.DistanceSquared(near, Projectile.Center);
                if (distance >= least || !CanReach(npc)) continue;
                least = distance;
                target = npc.Center;
            }
            return least < Reach * Reach;
        }

        private bool TryPlayer(out Vector2 target)
        {
            target = default;
            float least = Reach * Reach;
            foreach (Player player in Main.player)
            {
                if (!player.active || player.dead) continue;
                float distance = Vector2.DistanceSquared(player.Center, Projectile.Center);
                if (distance >= least || !CanReach(player)) continue;
                least = distance;
                target = player.Center;
            }
            return least < Reach * Reach;
        }

        private bool CanReach(Terraria.Entity entity) => Collision.CanHitLine(Projectile.Center, 1, 1, entity.position, entity.width, entity.height);

        // --- Moving ---

        private void Shape()
        {
            points.Clear();
            if (Swing > 0) FillSwing(points, Projectile.Center, Projectile.velocity, Swing / SwingTicks);
            else FillSway(points, Projectile.Center, RestingTips[Limb] * Math.Min(1f, Age / GrowTicks), Main.GameUpdateCount * 0.045f + Limb * 1.7f);
        }

        // Reaches from the horn towards its tip and winds a little, each limb in its own time.
        private static void FillSway(List<Vector2> points, Vector2 root, Vector2 tip, float phase)
        {
            Vector2 at = root;
            float step = tip.Length() / Segments, angle = tip.ToRotation();
            for (int i = 0; i <= Segments; i++)
            {
                points.Add(at);
                float along = i / (float)Segments;
                at += (angle + MathF.Sin(phase + along * 4.2f) * along * 0.9f).ToRotationVector2() * step;
            }
        }

        // The way the game moves its whips (Projectile.FillWhipControlPoints). That one needs a player's arm and the item in it.
        private static void FillSwing(List<Vector2> points, Vector2 root, Vector2 toward, float time)
        {
            const float Lag = 0.5f, Unrolled = 1f / (1f + Lag);
            int side = toward.X < 0f ? -1 : 1;
            float rotation = toward.ToRotation() + MathHelper.PiOver2;
            float bend = MathF.PI * 10f * (1f - time * (1f + Lag)) * -side / Segments;
            float reached = time * (1f + Lag), back = 0f;
            if (reached > 1f)
            {
                back = (reached - 1f) / Lag;
                reached = MathHelper.Lerp(1f, 0f, back);
            }
            float step = Reach * (time / Unrolled) * reached / Segments, curl = 1f - reached, open = 1f - curl * curl;
            float turned = rotation + MathHelper.PiOver2 * 3f * back * back * side;
            Vector2 straight = root, left = root, right = root;
            float straightAngle = -MathHelper.PiOver2, leftAngle = MathHelper.PiOver2 + MathHelper.PiOver2 * side, rightAngle = MathHelper.PiOver2;
            points.Add(root);
            for (int i = 0; i < Segments; i++)
            {
                float turn = bend * i / Segments;
                straight += straightAngle.ToRotationVector2() * step;
                right += rightAngle.ToRotationVector2() * step * 2f;
                left += leftAngle.ToRotationVector2() * step * 2f;
                Vector2 point = Vector2.Lerp(left, Vector2.Lerp(right, straight, open * 0.9f + 0.1f), open * 0.7f + 0.3f);
                points.Add((root + (point - root) * new Vector2(1f, 1f + Lag)).RotatedBy(turned, root));
                straightAngle += turn;
                rightAngle += turn;
                leftAngle += turn;
            }
        }

        // --- Hitting ---

        // The game asks about every enemy in the world, so the cheap question comes first.
        public override bool? CanHitNPC(NPC target) => Strikes && Colliding(Projectile.Hitbox, target.Hitbox) == true && CanReach(target) ? null : false;
        public override bool CanHitPvp(Player target) => false;
        public override bool? CanCutTiles() => false;

        public override bool? Colliding(Rectangle own, Rectangle target)
        {
            target.Inflate((int)Thickness / 2, (int)Thickness / 2);
            foreach (Vector2 point in points)
                if (target.Contains(point.ToPoint())) return true;
            return false;
        }

        public override void OnHitNPC(NPC target, int damage, float knockback, bool crit)
        {
            if (target.life <= 0 && Main.player[Projectile.owner].Fairy().TryGetOwnedSaria(out Saria saria, out _)) saria.RefillByKill(target);
        }

        private void TouchLocalPlayer()
        {
            Player player = Main.LocalPlayer;
            if (!Strikes || hitPlayer || !player.active || player.dead || player.immune || Colliding(Projectile.Hitbox, player.Hitbox) != true || !CanReach(player)) return;
            hitPlayer = true;
            SariaFreeRoamPlayer.Of(player).TakeWhip(Projectile, Math.Max(1, Main.player[Projectile.owner].statLifeMax2 / PartOfOwnersLife));
        }

        private static void TurnWorldOver(Projectile her)
        {
            Player player = Main.LocalPlayer;
            if (!player.active || player.dead || !Main.rand.NextBool(TurnsWorldAbout)
                || Vector2.DistanceSquared(player.Center, her.Center) > TurnsWorldWithin * TurnsWorldWithin) return;
            SariaFreeRoamPlayer.Of(player).TurnUpsideDown(UpsideDownTicks);
        }

        // --- Drawing ---

        // Her own picture covers the place where they grow out of her.
        public override void DrawBehind(int index, List<int> behindNPCsAndTiles, List<int> behindNPCs, List<int> behindProjectiles,
            List<int> overPlayers, List<int> overWiresUI) => behindProjectiles.Add(index);

        // The parts of the Cool Whip in the order the game puts them together (Main.DrawWhip_CoolWhip).
        private static int PartAt(int segment) => segment switch { 0 => 0, 3 or 5 or 7 => 1, 9 or 11 or 13 => 2, 15 or 17 => 3, 19 => 4, _ => -1 };

        public override bool PreDraw(ref Color lightColor)
        {
            if (points.Count < 2 || !Main.player[Projectile.owner].Fairy().TryGetOwnedSaria(out _, out Projectile her)) return false;
            // She may have moved after this whip did. It still has to start at her horn.
            Vector2 toScreen = SariaHornComposite.PositionOn(her) - Projectile.Center - Main.screenPosition;
            Texture2D line = TextureAssets.FishingLine.Value, parts = TextureAssets.Projectile[Projectile.type].Value;
            int height = parts.Height / 5;
            for (int i = 0; i < points.Count - 1; i++)
            {
                Vector2 step = points[i + 1] - points[i];
                Main.EntitySpriteDraw(line, points[i] + toScreen, null, Lighting.GetColor(points[i].ToTileCoordinates(), Color.LightBlue),
                    step.ToRotation() - MathHelper.PiOver2, new Vector2(line.Width / 2, 2f), new Vector2(1f, (step.Length() + 2f) / line.Height), SpriteEffects.None, 0);
            }
            for (int i = 0; i < points.Count - 1; i++)
            {
                int part = PartAt(i);
                // Resting they are too short for all of its parts.
                if (part < 0 || Swing == 0 && part is not (0 or 4) && i % 6 != 3) continue;
                var frame = new Rectangle(0, height * part, parts.Width, height - 2);
                Vector2 origin = frame.Size() / 2f - new Vector2(0f, part == 0 ? 4f : 0f);
                Main.EntitySpriteDraw(parts, points[i] + toScreen, frame, Lighting.GetColor(points[i].ToTileCoordinates()),
                    (points[i + 1] - points[i]).ToRotation() - MathHelper.PiOver2, origin, 1f, SpriteEffects.None, 0);
            }
            return false;
        }
    }
}
