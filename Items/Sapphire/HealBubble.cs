using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Dusts;
using Terraria.Audio;
using System.IO;
using SariaMod.Buffs;
using SariaMod.Gores;
using SariaMod.Diagnostics;
using SariaMod.Netcode;
namespace SariaMod.Items.Sapphire
{
    public class HealBubble : ModProjectile
    {
        private const ulong TargetSearchInterval = 15;
        private ulong nextTargetSearchUpdate;
        private bool hasHitEnemy;
        private bool hasSentHitRequest;

        internal bool TrySendOffensiveHitRequest()
        {
            if (hasSentHitRequest)
                return false;
            hasSentHitRequest = true;
            return true;
        }

        internal bool TryConsumeOffensiveHit()
        {
            if (hasHitEnemy)
                return false;
            hasHitEnemy = true;
            Projectile.friendly = false;
            return true;
        }

        // ai[0] retains the healing payload. ai[1] is synced by the owner:
        // zero heals, -1 seeks an enemy, and a positive value is NPC slot + 1.
        internal bool IsOffensiveTarget(NPC target)
        {
            return target != null && Projectile.ai[1] == target.whoAmI + 1;
        }

        public override bool? CanDamage()
        {
            return !hasHitEnemy && TryGetTarget(out _) ? null : false;
        }

        public override bool? CanHitNPC(NPC target)
        {
            return !hasHitEnemy && IsOffensiveTarget(target) && IsEligibleTarget(target) ? null : false;
        }

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Saria");
            Main.projFrames[base.Projectile.type] = 2;
            ProjectileID.Sets.TrailingMode[base.Projectile.type] = 0;
            ProjectileID.Sets.TrailCacheLength[base.Projectile.type] = 30;
        }
        public int owner = 255;
        public override bool? CanCutTiles()
        {
            return false;
        }
        public override bool MinionContactDamage()
        {
            return !hasHitEnemy && TryGetTarget(out _);
        }
        public override void SetDefaults()
        {
            Projectile.netUpdate = true;
            Projectile.width = 40;
            Projectile.height = 40;
            Projectile.netImportant = true;
            Projectile.friendly = true;
           Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = 20;
            Projectile.minionSlots = 0f;
           Projectile.extraUpdates = 1;
            Projectile.penetrate = 1;
            Projectile.tileCollide = false;
           Projectile.timeLeft = 10000;
            Projectile.minion = true;
        }
        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            Player player = Main.player[Projectile.owner];
            FairyPlayer modPlayer = player.Fairy();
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
            modPlayer.AwardSariaXp(1);
            if (!Main.dedServ && !target.boss)
            {
                int backGoreType = ModContent.GoreType<IceGore3>();
                for (int G = 0; G < 3; G++)
                {
                    IceGoreTrace.RecordSource(
                        "HealBubble.ModifyHitNPC.IceGore3",
                        target.Center,
                        $"npc={target.whoAmI} projectile={Projectile.whoAmI} owner={Projectile.owner}");
                    Gore B = Gore.NewGorePerfect(Projectile.GetSource_FromThis(), target.position, new Vector2(Main.rand.Next(-6, 7), Main.rand.Next(-6, 7)), backGoreType, 2f);
                    if (B != null)
                    {
                        B.light = .5f;
                        FrozenGoreSystem.RegisterAppearanceOnlyGore(B);
                    }
                }
            }
            damage = 1;
            crit = false;
            knockback /= 4;
        }

        public override void OnHitNPC(NPC target, int damage, float knockback, bool crit)
        {
            TryConsumeOffensiveHit();
            Projectile.Kill();
        }

        private bool IsEligibleTarget(NPC target)
        {
            return target != null && !target.boss && target.life > 0
                && target.CanBeChasedBy(Projectile)
                && !target.HasBuff(ModContent.BuffType<EnemyFrozen>());
        }

        private bool TryGetTarget(out NPC target)
        {
            int slot = (int)Projectile.ai[1] - 1;
            target = slot >= 0 && slot < Main.maxNPCs ? Main.npc[slot] : null;
            return IsEligibleTarget(target);
        }

        private void UpdateOwnedTarget(Player player)
        {
            if (Projectile.owner != Main.myPlayer)
                return;

            float previousMode = Projectile.ai[1];
            if (!player.Fairy().SariaUpgrade9 || !HealBubbleSpawnHelper.IsReserveFull(player))
            {
                Projectile.ai[1] = 0f;
            }
            else
            {
                if (Projectile.ai[1] == 0f)
                {
                    Projectile.ai[1] = -1f;
                    nextTargetSearchUpdate = 0;
                }
                if (!TryGetTarget(out _))
                    Projectile.ai[1] = -1f;

                // extraUpdates runs AI twice per tick. The shared game clock
                // bounds full NPC scans to one search every fifteen real ticks.
                if (Main.GameUpdateCount >= nextTargetSearchUpdate)
                {
                    nextTargetSearchUpdate = Main.GameUpdateCount + TargetSearchInterval;
                    float nearestDistanceSquared = float.MaxValue;
                    int nearest = -1;
                    for (int i = 0; i < Main.maxNPCs; i++)
                    {
                        NPC candidate = Main.npc[i];
                        if (!IsEligibleTarget(candidate))
                            continue;
                        float distanceSquared = Vector2.DistanceSquared(Projectile.Center, candidate.Center);
                        if (distanceSquared < nearestDistanceSquared)
                        {
                            nearestDistanceSquared = distanceSquared;
                            nearest = i;
                        }
                    }
                    Projectile.ai[1] = nearest + 1;
                    if (nearest < 0)
                        Projectile.ai[1] = -1f;
                }
            }

            if (Projectile.ai[1] != previousMode)
                Projectile.netUpdate = true;
        }

        private void MoveToward(Vector2 destination)
        {
            Vector2 direction = destination - Projectile.Center;
            if (direction.LengthSquared() > 0.001f)
                direction.Normalize();
            Projectile.velocity = (Projectile.velocity * 17f + direction * 40f) / 22f;
        }

        public override void AI()
        {
            if (Projectile.owner < 0 || Projectile.owner >= Main.maxPlayers)
            {
                Projectile.Kill();
                return;
            }
            Player player = Main.player[Projectile.owner];
            if (!player.active || player.dead)
            {
                if (Main.netMode != NetmodeID.MultiplayerClient || Projectile.owner == Main.myPlayer)
                    Projectile.Kill();
                return;
            }
            UpdateOwnedTarget(player);
            Projectile.rotation += Projectile.velocity.X * 0.15f;
            if (Projectile.timeLeft >= 400)
            {
                Projectile.rotation += 0.095f;
            }
            if (Projectile.ai[1] != 0f)
            {
                if (TryGetTarget(out NPC target))
                    MoveToward(target.Center);
                else
                    Projectile.velocity *= 0.98f;
            }
            else
            {
                SariaCursorNetworking.PublishLocalCursor(Projectile);
                bool hasCursor = SariaCursorNetworking.TryGetCursor(Projectile.owner, out Vector2 mouse);
                mouse += new Vector2(-20f, -5f);
                if (Projectile.timeLeft <= 9900 && hasCursor)
                {
                    MoveToward(mouse);
                    if (Vector2.DistanceSquared(mouse, Projectile.Center) <= 20f * 20f && Main.myPlayer == Projectile.owner)
                        Projectile.Kill();
                }
            }
            int frameSpeed = 20; //reduced by half due to framecounter speedup
            Projectile.frameCounter += 2;
            if (Projectile.frameCounter >= frameSpeed)
            {
                base.Projectile.frameCounter++;
                if (base.Projectile.frameCounter > 2)
                {
                    base.Projectile.frame++;
                    base.Projectile.frameCounter = 0;
                }
                if (base.Projectile.frame >= Main.projFrames[base.Projectile.type])
                {
                    base.Projectile.frame = 0;
                }
            }
        }
        public override bool PreDraw(ref Color lightColor)
        {
            {
                Vector2 drawPosition;
                for (int i = 1; i < 25; i++)
                {
                    Texture2D texture = TextureAssets.Projectile[ModContent.ProjectileType<HealBubble>()].Value;
                    Vector2 startPos = base.Projectile.oldPos[i] + base.Projectile.Size * 0.5f - Main.screenPosition;
                    int frameHeight = texture.Height / Main.projFrames[base.Projectile.type];
                    int frameY = frameHeight * base.Projectile.frame;
                    float completionRatio = (float)i / (float)base.Projectile.oldPos.Length;
                    Color drawColor = Color.Lerp(lightColor, Color.LightPink, 20f);
                    drawColor = Color.Lerp(drawColor, Color.DarkViolet, completionRatio);
                    drawColor = Color.Lerp(drawColor, Color.Transparent, completionRatio);
                    Rectangle rectangle = new Rectangle(0, frameY, texture.Width, frameHeight);
                    Vector2 origin = rectangle.Size() / 2f;
                    float rotation = base.Projectile.rotation;
                    float scale = base.Projectile.scale;
                    SpriteEffects spriteEffects = SpriteEffects.None;
                    startPos.Y += 1;
                    startPos.X += +17;
                    if (base.Projectile.spriteDirection == -1)
                    {
                        spriteEffects = SpriteEffects.FlipHorizontally;
                    }
                    Main.spriteBatch.Draw(texture, startPos, rectangle, base.Projectile.GetAlpha(drawColor), rotation, origin, scale, spriteEffects, layerDepth: 0f);
                }
                return false;
            }
        }
        public override void Kill(int timeLeft)
        {
            if (Projectile.ai[1] != 0f || hasHitEnemy)
            {
                HealBubbleSpawnHelper.ShowCursorPop(Projectile.Center);
                return;
            }
            int healingValue = Projectile.ai[0] > 0f ? (int)Projectile.ai[0] : HealBubbleSpawnHelper.HealingPerRequest;
            HealBubbleSpawnHelper.PopAndCredit(Projectile.Center, Projectile.owner, healingValue);
        }
    }
}
