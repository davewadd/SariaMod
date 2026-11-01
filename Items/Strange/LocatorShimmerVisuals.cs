using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Dusts;
using SariaMod.Diagnostics;
using SariaMod.Performance;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    internal sealed class LocatorShimmerVisuals
    {
        internal bool DrawTail = true;
        internal bool DrawRings = true;
        internal bool DrawCore = true;
        internal bool EmitOriginalEffects = true;
        private const int RingDuration = PsychicShimmerDust.Lifetime;
        private const float HeadRadius = 16f;
        private const float RingBaseRadius = 20f;
        private const int RingInterval = RingDuration / 2;
        private const float FirstRingRotationPerTick = MathHelper.TwoPi / 96f;
        private const float SecondRingRotationPerTick = MathHelper.TwoPi / 120f;
        private const float CoreRotationPerTick = MathHelper.TwoPi / 128f;
        private PsychicShimmerDust.PatternHandle[] rings;
        private ulong lastUpdateTick = ulong.MaxValue;
        private ulong nextParticleTick;
        private int age;
        private int particleCount;
        private int triangleSpawnTimer;
        private int effectUpdates;
        internal bool HasVisibleTail => age >= 3 && DrawTail;

        // Draw-only use (reserve pellets, LocatorPellet.Reserve.cs): never updated,
        // so it emits nothing, and its tail shows from the first draw.
        internal static LocatorShimmerVisuals CreateDrawOnly()
            => new() { DrawRings = false, DrawCore = false, EmitOriginalEffects = false, age = 3 };

        internal void Update(Projectile projectile)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu) return;
            using var measurement = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorVisualUpdate);
            int visualTimeLeft = projectile.ModProjectile is LocatorLoop ? 500 - effectUpdates : projectile.timeLeft;
            effectUpdates++;
            // Off-screen pellets spawn no shimmers, triangles or bolts.
            // Age and timing still advance normally.
            bool culled = projectile.ModProjectile is LocatorPellet
                && !LocatorPelletFastPath.NearView(projectile, LocatorPelletFastPath.EmissionMargin);
            if (EmitOriginalEffects && !culled) UpdateOriginalEffects(projectile, visualTimeLeft);
            if (lastUpdateTick == Main.GameUpdateCount) return;
            lastUpdateTick = Main.GameUpdateCount;
            age++;
            if (DrawRings) UpdateRings(projectile);

            if (culled || Main.GameUpdateCount < nextParticleTick) return;
            using var emission = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorShimmerEmission);
            nextParticleTick = Main.GameUpdateCount + (ulong)Main.rand.Next(4, 7);
            if (projectile.velocity.LengthSquared() < 0.01f) return;

            int trailCount = 0;
            int limit = Math.Min(projectile.oldPos.Length, 55);
            while (trailCount < limit && projectile.oldPos[trailCount] != Vector2.Zero)
                trailCount++;
            if (trailCount < 4) return;

            int index = Main.rand.Next(2, trailCount);
            Vector2 center = projectile.oldPos[index] + projectile.Size * 0.5f;
            if (Vector2.DistanceSquared(center, projectile.Center) > 5000f * 5000f) return;
            Vector2 direction = (projectile.oldPos[index - 1] - projectile.oldPos[index])
                .SafeNormalize(projectile.velocity.SafeNormalize(Vector2.UnitX));
            Vector2 normal = new Vector2(-direction.Y, direction.X) * (Main.rand.NextBool() ? 1f : -1f);
            bool onTrail = particleCount++ % 2 == 0;
            center += normal * (onTrail ? Main.rand.NextFloat(0f, 3f) : Main.rand.NextFloat(9f, 22f)) * projectile.scale;
            Vector2 velocity = normal * Main.rand.NextFloat(0.35f, 0.85f)
                + direction * Main.rand.NextFloat(0.15f, 0.55f);
            LocatorVisualDiagnostics.RecordShimmer(PsychicShimmerDust.TrySpawnLoose(center, velocity,
                Main.rand.NextFloat(0.45f, 0.7f) * projectile.scale, Main.rand.NextFloat(0.75f, 1f)));
        }

        // Swarm pellets (PsychicPelletSwarm.cs) reuse one instance per slot; a
        // new pellet starts like a new projectile's visuals.
        internal void ResetForSwarm()
        {
            Clear();
            rings = null;
            lastUpdateTick = ulong.MaxValue;
            nextParticleTick = 0;
            age = 0;
            particleCount = 0;
            triangleSpawnTimer = 0;
            effectUpdates = 0;
            DrawTail = true;
            DrawRings = false;
            DrawCore = false;
            EmitOriginalEffects = false;
        }

        // Update for a swarm pellet, which has no projectile. Same as Update for
        // an ordinary pellet (no original effects, no rings): age once per tick,
        // and every 4 to 6 ticks one loose shimmer beside the tail. The history
        // is the record's, read like oldPos (PsychicPelletSwarm.OldPosition).
        // Above LocatorPelletVisualBudget.FullEmissionPellets the pellets share
        // the sparkles of that many (AdmitSwarmShimmer), and the sparkle lights
        // merge per tile like the other pellet lights.
        internal void UpdateSwarm(int slot, int handle, Vector2 position, Vector2 velocity, float scale, bool culled)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu) return;
            using var measurement = PsychicPelletSwarmDiagnostics.MeasureDetail(PerformanceCategory.LocatorVisualUpdate);
            effectUpdates++;
            if (lastUpdateTick == Main.GameUpdateCount) return;
            lastUpdateTick = Main.GameUpdateCount;
            age++;

            if (culled || Main.GameUpdateCount < nextParticleTick) return;
            using var emission = PsychicPelletSwarmDiagnostics.MeasureDetail(PerformanceCategory.LocatorShimmerEmission);
            nextParticleTick = Main.GameUpdateCount + (ulong)Main.rand.Next(4, 7);
            if (velocity.LengthSquared() < 0.01f) return;
            if (!LocatorPelletVisualBudget.AdmitSwarmShimmer(slot, handle)) return;

            int trailCount = 0;
            int limit = Math.Min(PsychicPelletSwarm.HistoryLength, 55);
            while (trailCount < limit && PsychicPelletSwarm.OldPosition(slot, trailCount) != Vector2.Zero)
                trailCount++;
            if (trailCount < 4) return;

            int index = Main.rand.Next(2, trailCount);
            Vector2 halfSize = PsychicPelletSwarm.PelletSize * 0.5f;
            Vector2 older = PsychicPelletSwarm.OldPosition(slot, index);
            Vector2 center = older + halfSize;
            if (Vector2.DistanceSquared(center, position + halfSize) > 5000f * 5000f) return;
            Vector2 direction = (PsychicPelletSwarm.OldPosition(slot, index - 1) - older)
                .SafeNormalize(velocity.SafeNormalize(Vector2.UnitX));
            Vector2 normal = new Vector2(-direction.Y, direction.X) * (Main.rand.NextBool() ? 1f : -1f);
            bool onTrail = particleCount++ % 2 == 0;
            center += normal * (onTrail ? Main.rand.NextFloat(0f, 3f) : Main.rand.NextFloat(9f, 22f)) * scale;
            Vector2 shimmerVelocity = normal * Main.rand.NextFloat(0.35f, 0.85f)
                + direction * Main.rand.NextFloat(0.15f, 0.55f);
            LocatorVisualDiagnostics.RecordShimmer(PsychicShimmerDust.TrySpawnSwarmLoose(center, shimmerVelocity,
                Main.rand.NextFloat(0.45f, 0.7f) * scale, Main.rand.NextFloat(0.75f, 1f)));
        }

        internal void Draw(Projectile projectile)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server) return;
            using var measurement = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorVisualDraw);
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Texture2D shimmer = ModContent.Request<Texture2D>("SariaMod/Dusts/PsychicShimmerDust").Value;
            DrawVisuals(projectile, pixel, shimmer);
        }

        internal void DrawVisuals(Projectile projectile, Texture2D pixel, Texture2D shimmer)
        {
            using var measurement = LocatorVisualDiagnostics.BeginDraw();
            if (age >= 3 && DrawTail)
                LocatorTrailRenderer.Draw(projectile);

            if (!DrawCore) return;

            using var core = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorCoreDraw);
            int coreAge = Math.Min(age, PsychicShimmerDust.FrameTicks * 2);
            int frame = coreAge / PsychicShimmerDust.FrameTicks;
            if (age >= PsychicShimmerDust.FrameTicks * 2)
                frame = 2 + (age / PsychicShimmerDust.FrameTicks % 2);
            float pulse = 0.97f + 0.03f * MathF.Sin(age * MathHelper.TwoPi / RingDuration);
            float rotation = -Math.Max(0, age - 1) * CoreRotationPerTick;
            DrawShimmer(projectile, shimmer, projectile.Center, frame,
                HeadRadius * 2f / PsychicShimmerDust.FrameSize * projectile.scale * pulse, rotation, 1f);
            Lighting.AddLight(projectile.Center, Color.DeepPink.ToVector3() * 0.65f);
        }

        internal void Clear()
        {
            if (rings == null) return;
            foreach (var ring in rings) PsychicShimmerDust.RetirePattern(ring);
        }

        private void UpdateRings(Projectile projectile)
        {
            using var measurement = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorRingUpdate);
            rings ??= new[] { PsychicShimmerDust.CreatePatternHandle(), PsychicShimmerDust.CreatePatternHandle() };
            int elapsed = Math.Max(0, age - 1);
            for (int layer = 0; layer < rings.Length; layer++)
            {
                int elapsedLayer = elapsed - layer * RingInterval;
                if (elapsedLayer < 0) continue;
                int ringAge = elapsedLayer % RingDuration;
                float rotation = ringAge * (layer == 0 ? FirstRingRotationPerTick : SecondRingRotationPerTick)
                    + layer * MathHelper.PiOver4;
                float progress = ringAge / (float)RingDuration;
                float radius = MathHelper.Lerp(RingBaseRadius, RingBaseRadius * 3.25f, progress) * projectile.scale;
                Color startColor = Color.Lerp(Color.DeepPink, Color.HotPink,
                    MathF.Sin(elapsed / 60f * 2.2f) * 0.5f + 0.5f);
                Color tint = progress < 1f / 3f ? Color.Lerp(startColor, Color.White, progress * 3f)
                    : Color.Lerp(Color.White, Color.MediumPurple, (progress - 1f / 3f) * 1.5f);
                PsychicShimmerDust.UpdateLocatorRing(rings[layer], projectile, radius, rotation, ringAge, tint);
            }
        }

        private static void DrawShimmer(Projectile projectile, Texture2D texture, Vector2 center,
            int frame, float scale, float rotation, float opacity, Color? tint = null)
        {
            Rectangle source = new Rectangle(0, frame * PsychicShimmerDust.FrameSize,
                PsychicShimmerDust.FrameSize, PsychicShimmerDust.FrameSize);
            Vector2 origin = new Vector2(PsychicShimmerDust.FrameSize * 0.5f);
            Vector2 position = center - Main.screenPosition + new Vector2(0f, projectile.gfxOffY);
            Color glow = projectile.GetAlpha(new Color(185, 65, 210, 0) * (opacity * 0.28f));
            Main.spriteBatch.Draw(texture, position, source, glow, rotation, origin, scale * 1.3f, SpriteEffects.None, 0f);
            Main.spriteBatch.Draw(texture, position, source, projectile.GetAlpha((tint ?? Color.White) * opacity),
                rotation, origin, scale, SpriteEffects.None, 0f);
        }

        private void UpdateOriginalEffects(Projectile projectile, int visualTimeLeft)
        {
            using var measurement = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorOriginalEffects);
            // Calculate projectile speed for spawn rate scaling
            float speed = projectile.velocity.Length();

            // Spawn colored dust triangles along trail - spawn less when moving slower
            triangleSpawnTimer++;
            int spawnThreshold = speed < 20f ? 8 : 5; // Slower = less frequent
            
            if (triangleSpawnTimer >= spawnThreshold && projectile.oldPos.Length > 0)
            {
                triangleSpawnTimer = 0;
                
                // Pick random position along trail
                int randomTrailIndex = Main.rand.Next(projectile.oldPos.Length);
                Vector2 trailPos = projectile.oldPos[randomTrailIndex] + projectile.Size * 0.5f;
                
                if (trailPos != Vector2.Zero)
                {
                    float randomSize = Main.rand.NextFloat(2f, 5f);
                    float randomRotation = Main.rand.NextFloat(0f, MathHelper.TwoPi);
                    
                    // Randomly cycle between green, cyan, and purple
                    int color = Main.rand.Next(3);
                    Color triangleColor = color == 0 ? Color.LimeGreen : color == 1 ? Color.Cyan : new Color(200, 100, 255);

                    if (projectile.ModProjectile is LocatorPellet)
                        LocatorLightShapeVisuals.SpawnPelletTriangle(projectile, trailPos,
                            projectile.velocity * 0.15f, randomRotation, randomSize, triangleColor);
                    else
                        LocatorLightShapeVisuals.SpawnSmallDustTriangle(trailPos,
                            projectile.velocity * 0.15f, randomRotation, randomSize, triangleColor);
                }
            }

            // Spawn Locator-style lightning dust only after attack phase (timeLeft <= 400)
            if (visualTimeLeft <= 400 && Main.rand.NextBool(12))
            {
                float lightningSize = Main.rand.NextFloat(8f, 18f);
                Vector2 startPos = projectile.Center + Main.rand.NextVector2Circular(12f, 12f);
                int segments = Main.rand.Next(4, 8);
                if (projectile.ModProjectile is LocatorPellet)
                    LocatorLightShapeVisuals.SpawnPelletLightning(projectile, startPos, projectile.velocity * 0.25f,
                        projectile.velocity.ToRotation(), lightningSize, segments);
                else
                    LocatorLightShapeVisuals.SpawnLightningDust(startPos, projectile.velocity * 0.25f,
                        projectile.velocity.ToRotation(), lightningSize, segments);
            }
        }
    }
}
