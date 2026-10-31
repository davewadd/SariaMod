using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Buffs;
using SariaMod.Dusts;
using System;
using System.Collections.Generic;
using SariaMod.Diagnostics;
using SariaMod.Performance;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
namespace SariaMod.Items.Strange
{
    public partial class LocatorPellet : ModProjectile
    {
        private const int PelletLifetime = 600;
        private const int StartupDuration = 100;
        private const int StartupEndTimeLeft = PelletLifetime - StartupDuration;

        private class GreenLightTriangle
        {
            public Vector2 Position;
            public float Rotation;
            public float Size;
            public float Age;
            public float Lifetime;
        }

        private List<GreenLightTriangle> greenTriangles = new List<GreenLightTriangle>();
        private int triangleSpawnTimer;

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Locator Pellet");
            Main.projFrames[base.Projectile.type] = 1;
            ProjectileID.Sets.MinionShot[base.Projectile.type] = true;
            ProjectileID.Sets.TrailingMode[base.Projectile.type] = 0;
            ProjectileID.Sets.TrailCacheLength[base.Projectile.type] = 30;
        }
        public override void SetDefaults()
        {
            base.Projectile.width = 20;
            base.Projectile.height = 20;
            base.Projectile.netImportant = true;
            base.Projectile.friendly = true;
            base.Projectile.ignoreWater = true;
            base.Projectile.usesLocalNPCImmunity = true;
            base.Projectile.localNPCHitCooldown = 7;
            base.Projectile.minionSlots = 0f;
            base.Projectile.extraUpdates = 1;
            base.Projectile.penetrate = 1;
            base.Projectile.tileCollide = false;
            base.Projectile.timeLeft = PelletLifetime;
            base.Projectile.minion = true;
        }
        public override bool? CanCutTiles()
        {
            return false;
        }
        public override bool MinionContactDamage()
        {
            return true;
        }
        private const int sphereRadius = 3;
        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            MarkExtraHit();
            if (IsPsychicPellet)
            {
                HitPsychic(target);
                knockback /= 4;
                return;
            }
            Player player = Main.player[Projectile.owner];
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
            target.AddBuff(BuffID.Slow, 300);
            target.AddBuff(ModContent.BuffType<SariaCurse2>(), 50);

            if (LocatorPelletFastPath.AdmitSound(LocatorPelletFastPath.HitSound))
                SoundEngine.PlaySound(SoundID.DD2_WitherBeastDeath, base.Projectile.Center);
            FairyPlayer modPlayer = player.Fairy();
            modPlayer.AwardSariaXp(1);
            for (int j = 0; j < 1; j++)
            {
                if (Main.myPlayer == Projectile.owner)
                {
                    global::SariaMod.Gores.LocatorShard.Spawn(
                        Projectile.GetSource_FromThis(),
                        base.Projectile.Center + Utils.RandomVector2(Main.rand, 0f, 0f),
                        Vector2.One.RotatedByRandom(MathHelper.TwoPi) * 4f,
                        Projectile.owner);
                }
            }
            knockback /= 4;
            // A swarm stand-in (LocatorPellet.Swarm.cs) is not a real projectile:
            // its record ends instead. Projectile.Kill would also clear the
            // identity map entry of whichever real projectile shares its identity.
            if (SwarmStandIn) { EndSwarmStandInHit(); return; }
            Projectile.Kill();
        }
        public override void AI()
        {
            using var timing = PsychicAttackDiagnostics.MeasurePellet();
            if (UpdateFieldExtra()) return;
            if (IsPsychicPellet) { UpdatePsychic(); return; }
            tailVisuals.EmitOriginalEffects = false;
            tailVisuals.Update(Projectile);
            Projectile.scale = .5f;
            Projectile.knockBack = 10;
            // Off-screen pellets skip their triangles and bolts.
            bool emitEffects = LocatorPelletFastPath.NearView(Projectile, LocatorPelletFastPath.EmissionMargin);

            // Calculate projectile speed for spawn rate scaling
            float speed = Projectile.velocity.Length();

            // Spawn colored dust triangles along trail - spawn less when moving slower
            triangleSpawnTimer++;
            int spawnThreshold = speed < 20f ? 8 : 5; // Slower = less frequent
            
            if (emitEffects && triangleSpawnTimer >= spawnThreshold && Projectile.oldPos.Length > 0)
            {
                triangleSpawnTimer = 0;
                
                // Pick random position along trail
                int randomTrailIndex = Main.rand.Next(Projectile.oldPos.Length);
                Vector2 trailPos = Projectile.oldPos[randomTrailIndex] + Projectile.Size * 0.5f;
                
                if (trailPos != Vector2.Zero)
                {
                    float randomSize = Main.rand.NextFloat(1f, 2.5f);
                    float randomRotation = Main.rand.NextFloat(0f, MathHelper.TwoPi);
                    
                    // Randomly cycle between green, cyan, and purple
                    int color = Main.rand.Next(3);
                    Color triangleColor = color == 0 ? Color.LimeGreen : color == 1 ? Color.Cyan : new Color(200, 100, 255);

                    LocatorLightShapeVisuals.SpawnPelletTriangle(Projectile,
                        trailPos,
                        Projectile.velocity * 0.15f,
                        randomRotation,
                        randomSize,
                        triangleColor);
                }
            }

            // Spawn Locator-style lightning dust only after the startup phase.
            if (emitEffects && Projectile.timeLeft <= StartupEndTimeLeft && Main.rand.NextBool(12))
            {
                float lightningSize = Main.rand.NextFloat(4f, 9f);
                Vector2 startPos = Projectile.Center + Main.rand.NextVector2Circular(6f, 6f);
                int segments = Main.rand.Next(4, 8);
                LocatorLightShapeVisuals.SpawnPelletLightning(Projectile, startPos, Projectile.velocity * .25f,
                    Projectile.velocity.ToRotation(), lightningSize, segments, true);
            }

            bool startupComplete = Projectile.timeLeft <= StartupEndTimeLeft;
            if (!startupComplete)
            {
                Projectile.rotation += 0.095f;
            }

            float overlapVelocity = 0.04f;
            Vector2 position = Projectile.position;
            int owner = Projectile.owner, width = Projectile.width, index = Projectile.whoAmI;
            LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorPelletSeparationSearches);
            using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorPelletSeparation))
            {
                Vector2 separationVelocity = Projectile.velocity;
                try
                {
                    // Nearby grid cells only; the full scan remains for sizes the grid cannot hold.
                    if (!LocatorPelletFastPath.TrySeparate(Projectile, overlapVelocity, ref separationVelocity))
                    for (int i = 0; i < Main.maxProjectiles; i++)
                    {
                        Projectile other = Main.projectile[i];
                        if (i == index) continue;
                        float horizontalDistance = Math.Abs(position.X - other.position.X);
                        if (horizontalDistance < width
                            && horizontalDistance + Math.Abs(position.Y - other.position.Y) < width
                            && other.active && other.owner == owner)
                        {
                            if (position.X < other.position.X) separationVelocity.X -= overlapVelocity;
                            else separationVelocity.X += overlapVelocity;
                            if (position.Y < other.position.Y) separationVelocity.Y -= overlapVelocity;
                            else separationVelocity.Y += overlapVelocity;
                        }
                    }
                }
                finally { Projectile.velocity = separationVelocity; }
            }

            if (Projectile.timeLeft == PelletLifetime && LocatorPelletFastPath.AdmitSound(LocatorPelletFastPath.LaunchSound))
            {
                using var soundTiming = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorPelletStartupSound);
                using var playback = LocatorPelletSoundPlayback.Begin();
                SoundEngine.PlaySound(SoundID.DD2_SkyDragonsFuryShot, base.Projectile.Center);
            }

            if (!startupComplete)
            {
                Projectile.friendly = false;
                Projectile.velocity *= 0.985f;
                return;
            }

            NPC target;
            LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorPelletTargetSearches);
            using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorPelletTargeting))
                target = LocatorPelletFastPath.ChaseTarget(Projectile, ref fastTarget, 1000f);
            Projectile.friendly = target != null;
            if (TryRecallFieldExtra(target == null)) return;
            if (target == null)
            {
                Projectile closestField = FindClosestField();
                if (closestField != null)
                {
                    OrbitFieldClockwise(closestField);
                }
                else
                {
                    Projectile.velocity *= 0.985f;
                }
                return;
            }

            Projectile.ai[0] = 0f;
            Projectile.ai[1] = 0f;
            const float homingSpeed = 70f;
            const float inertia = 20f;
            Vector2 desiredVelocity = Projectile.DirectionTo(target.Center) * homingSpeed;
            Projectile.velocity = (Projectile.velocity * (inertia - 2f) + desiredVelocity) / inertia;
            Projectile.rotation = Projectile.velocity.ToRotation();
        }

        private Projectile FindClosestField()
        {
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorPelletFieldSearch);
            Projectile field = LocatorPelletFastPath.KeepOrFindField(Projectile.Center, (int)Projectile.ai[1],
                ModContent.ProjectileType<PsychicFieldProjectile>(), out bool searched);
            if (searched) LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorPelletFieldSearches);
            return field;
        }

        private void OrbitFieldClockwise(Projectile field)
        {
            int fieldMarker = field.whoAmI + 1;
            Vector2 radialOffset = Projectile.Center - field.Center;
            float distance = radialOffset.Length();

            if ((int)Projectile.ai[1] != fieldMarker || Projectile.ai[0] <= 0f)
            {
                Projectile.ai[0] = MathHelper.Clamp(distance, 96f, PsychicFieldSystem.FieldRadius * 0.85f);
                Projectile.ai[1] = fieldMarker;
                Projectile.netUpdate = true;
            }

            Vector2 radialDirection = radialOffset.SafeNormalize(Vector2.UnitX);
            Vector2 clockwiseTangent = radialDirection.RotatedBy(MathHelper.PiOver2);
            float radialError = distance - Projectile.ai[0];
            Vector2 radialCorrection = -radialDirection * MathHelper.Clamp(radialError * 0.12f, -8f, 8f);

            const float orbitSpeed = 22f;
            const float orbitInertia = 20f;
            Vector2 desiredVelocity = clockwiseTangent * orbitSpeed + radialCorrection;
            Projectile.velocity = (Projectile.velocity * (orbitInertia - 1f) + desiredVelocity) / orbitInertia;
            Projectile.rotation = Projectile.velocity.ToRotation();
        }
        
        public override bool PreDraw(ref Color lightColor)
        {
            if (HasOrbitVisual) return false;
            // Nothing of an off-screen pellet can be seen or lit.
            if (!LocatorPelletFastPath.NearView(Projectile, LocatorPelletFastPath.DrawMargin))
                return false;
            if (LocatorTrailRenderer.TryDrawFlightPellet(this, tailVisuals)) return false;
            tailVisuals.Draw(Projectile);
            DrawHexagonHeadWithSparks();
            return false;
        }

        private void DrawGreenLightTriangles(Texture2D pixelTexture)
        {
            foreach (GreenLightTriangle tri in greenTriangles)
            {
                float ageProgress = tri.Age / tri.Lifetime;
                float alpha = MathHelper.Lerp(1f, 0f, ageProgress);
                
                Vector2 screenPos = tri.Position - Main.screenPosition + new Vector2(0f, Projectile.gfxOffY);
                float size = tri.Size;
                float rot = tri.Rotation;
                
                Vector2 p1 = screenPos + new Vector2((float)Math.Cos(rot), (float)Math.Sin(rot)) * size;
                Vector2 p2 = screenPos + new Vector2((float)Math.Cos(rot + MathHelper.TwoPi / 3f), (float)Math.Sin(rot + MathHelper.TwoPi / 3f)) * size;
                Vector2 p3 = screenPos + new Vector2((float)Math.Cos(rot + MathHelper.TwoPi * 2f / 3f), (float)Math.Sin(rot + MathHelper.TwoPi * 2f / 3f)) * size;
                
                Color greenColor = Color.LimeGreen * alpha;
                
                DrawTriangleLine(p1, p2, greenColor, 1.5f, pixelTexture);
                DrawTriangleLine(p2, p3, greenColor, 1.5f, pixelTexture);
                DrawTriangleLine(p3, p1, greenColor, 1.5f, pixelTexture);
                
                Lighting.AddLight(tri.Position, greenColor.ToVector3() * 0.3f);
            }
        }

        private void DrawTriangleLine(Vector2 a, Vector2 b, Color color, float width, Texture2D texture)
        {
            Vector2 diff = b - a;
            float len = diff.Length();
            if (len <= 0.001f)
                return;

            float rot = diff.ToRotation();
            Vector2 mid = (a + b) * 0.5f;

            Main.spriteBatch.Draw(
                texture,
                mid,
                new Rectangle(0, 0, 1, 1),
                Projectile.GetAlpha(color),
                rot,
                new Vector2(0.5f, 0.5f),
                new Vector2(len, width),
                SpriteEffects.None,
                0f);
        }

        private void DrawHexagonHeadWithSparks()
        {
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorHeadDraw);
            LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorHeadDraws);
            // Aggressive mode: the same head from pre-drawn pieces (LocatorPelletHeadAtlas).
            if (PsychicPelletFastMode.Enabled && DrawAtlasHead()) return;
            Texture2D trailTexture = TextureAssets.MagicPixel.Value;
            float t = Main.GlobalTimeWrappedHourly;

            Vector2 hexCenter = Projectile.Center;
            float hexRadius = 8f * Projectile.scale;
            float polyRotation = t * 4.5f;
            float lineWidth = 1.75f * Projectile.scale;

            Color hexColor = Color.Lerp(Color.DeepPink, Color.HotPink, (float)Math.Sin(t * 2.2f) * 0.5f + 0.5f);
            
            const int sides = 6;
            Span<Vector2> pts = stackalloc Vector2[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = polyRotation + MathHelper.TwoPi * (i / (float)sides);
                pts[i] = hexCenter + new Vector2(hexRadius, 0f).RotatedBy(a);
            }

            Color filledColor = Color.MediumPurple * 0.7f;
            
            for (int i = 1; i < sides - 1; i++)
            {
                DrawLightLine(hexCenter, pts[i], filledColor * 0.5f, lineWidth * 2f, trailTexture);
            }

            Color innerColor = Color.Lerp(hexColor, Color.White, 0.5f) * 0.9f;
            DrawOutlinedPolygon(pts, hexColor, innerColor, lineWidth, lineWidth * .45f, trailTexture);

            if (!SkipDrawLights) Lighting.AddLight(hexCenter, hexColor.ToVector3() * 0.65f);

            DrawExpandingHexagon(hexCenter, hexRadius, polyRotation, sides, trailTexture, lineWidth);
        }

        internal void DrawFlightHead() => DrawHexagonHeadWithSparks();

        private static void DrawHeadLine(Texture2D texture, Vector2 position, Color color, float rotation, Vector2 scale)
        {
            if (LocatorTrailRenderer.TryDrawFlightHeadLine(position, color, rotation, scale)) return;
            Main.spriteBatch.Draw(texture, position, new Rectangle(0, 0, 1, 1), color, rotation,
                new Vector2(.5f), scale, SpriteEffects.None, 0f);
        }

        private void DrawExpandingHexagon(Vector2 center, float baseRadius, float rotation, int sides, Texture2D texture, float baseLineWidth)
        {
            float t = Main.GlobalTimeWrappedHourly;
            
            float animationTime = (PelletLifetime - Projectile.timeLeft) * 0.01f;
            float expandProgress = animationTime % 1.5f;
            
            float expandingRadius = MathHelper.Lerp(baseRadius, baseRadius * 2.5f, expandProgress);
            float expandingAlpha = MathHelper.Clamp(1f - (expandProgress * 0.8f), 0f, 1f);
            
            Color expandingColor;
            if (expandProgress < 0.5f)
            {
                float colorT = expandProgress * 2f;
                Color startColor = Color.Lerp(Color.DeepPink, Color.HotPink, (float)Math.Sin(t * 2.2f) * 0.5f + 0.5f);
                expandingColor = Color.Lerp(startColor, Color.White, colorT);
            }
            else
            {
                float colorT = (expandProgress - 0.5f) * 2f;
                expandingColor = Color.Lerp(Color.White, Color.MediumPurple, colorT);
            }
            
            expandingColor *= expandingAlpha;
            
            Span<Vector2> expandPts = stackalloc Vector2[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = rotation + MathHelper.TwoPi * (i / (float)sides);
                expandPts[i] = center + new Vector2(expandingRadius, 0f).RotatedBy(a);
            }

            Color innerExpanding = Color.Lerp(expandingColor, Color.White, 0.4f) * (expandingAlpha * 0.6f);
            DrawOutlinedPolygon(expandPts, expandingColor, innerExpanding,
                baseLineWidth * .8f, baseLineWidth * .3f, texture);

            if (!SkipDrawLights) Lighting.AddLight(center, expandingColor.ToVector3() * expandingAlpha * 0.4f);
        }

        private void DrawOutlinedPolygon(ReadOnlySpan<Vector2> points, Color outer, Color inner,
            float outerWidth, float innerWidth, Texture2D texture)
        {
            Span<Vector4> lines = stackalloc Vector4[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                Vector2 a = points[i], b = points[(i + 1) % points.Length];
                Vector2 difference = b - a;
                float length = difference.Length();
                Vector2 mid = (a + b) * .5f - Main.screenPosition + new Vector2(0f, Projectile.gfxOffY);
                lines[i] = new Vector4(mid.X, mid.Y, difference.ToRotation(), length);
                if (length <= .001f) continue;
                DrawHeadLine(texture, mid, LocatorTrailRenderer.ApplyAlpha(Projectile, outer), lines[i].Z, new Vector2(length, outerWidth));
            }
            // Draw every outer edge first, as before. The inner edges reuse the
            // same positions and angles without recalculating each line.
            foreach (Vector4 line in lines)
            {
                if (line.W <= .001f) continue;
                DrawHeadLine(texture, new Vector2(line.X, line.Y), LocatorTrailRenderer.ApplyAlpha(Projectile, inner), line.Z,
                    new Vector2(line.W, innerWidth));
            }
        }

        private void DrawLightLine(Vector2 a, Vector2 b, Color color, float width, Texture2D texture)
        {
            Vector2 diff = b - a;
            float len = diff.Length();
            if (len <= 0.001f)
                return;

            float rot = diff.ToRotation();
            Vector2 mid = (a + b) * 0.5f - Main.screenPosition + new Vector2(0f, Projectile.gfxOffY);

            DrawHeadLine(texture, mid, LocatorTrailRenderer.ApplyAlpha(Projectile, color), rot, new Vector2(len, width));
        }
    }
}
