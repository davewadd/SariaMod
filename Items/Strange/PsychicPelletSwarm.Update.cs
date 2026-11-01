using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Dusts;
using SariaMod.Netcode;
using SariaMod.Performance;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // The per-tick update. A projectile pellet has extraUpdates = 1, so each
    // record runs two updates per tick in the same order as Projectile.Update:
    //   1. UpdateFieldExtra (owner check, recall), then the ordinary pellet AI
    //      (LocatorPellet.cs: visuals, startup, separation, launch sound,
    //      target, recall start, barrier orbit after targeting, homing)
    //   2. the staff screen bounce (LocatorPellet.StaffScreen.cs, PostAI)
    //   3. the move (skipped while recalling)
    //   4. the hit test for this update (PsychicPelletSwarm.Hits.cs)
    //   5. the history push, timeLeft--, and the end at 0
    // The first update sees numUpdates 0 and the second -1, as in vanilla, so
    // the once-per-tick recall step runs in the first. timeLeft counts updates.
    public sealed partial class PsychicPelletSwarm
    {
        private static Vector2 viewMinimum, viewMaximum;

        private static void UpdateSwarm()
        {
            if (count == 0) { carrier = null; return; }
            // The swarm is single player only; a world in another mode starts empty.
            if (Main.netMode != NetmodeID.SinglePlayer) { ResetStorage(); return; }
            using var timing = PsychicAttackDiagnostics.MeasurePellet();
            EnsureCarrier();
            PrepareView();
            BuildSeparationGrid();
            strikesThisTick = 0;
            updating = true;
            try
            {
                // highWater is read live: a pellet spawned in a later slot during
                // the pass also updates this tick, as a projectile in a later slot would.
                for (int slot = 0; slot < highWater; slot++)
                    if (alive[slot]) UpdateRecord(slot, Handle(slot));
            }
            finally
            {
                updating = false;
                FlushReleased();
            }
        }

        private static void UpdateRecord(int slot, int handle)
        {
            // LocatorPelletFastPath.NearView(EmissionMargin) at the start of the
            // tick; the first update reads exactly this, the second reuses it.
            bool nearEmission = NearView(slot, LocatorPelletFastPath.EmissionMargin);
            bool separated = false;
            Vector2 separation = Vector2.Zero;
            if (!RunUpdate(slot, handle, 0, nearEmission, ref separated, ref separation)) return;
            RunUpdate(slot, handle, -1, nearEmission, ref separated, ref separation);
        }

        // One vanilla update. Returns false when the record ended.
        private static bool RunUpdate(int slot, int handle, int numUpdates, bool nearEmission,
            ref bool separated, ref Vector2 separation)
        {
            // Projectile.Update drops a projectile at the world edge without its
            // Kill hook; the authority then retires the grant as missing.
            Vector2 start = positions[slot];
            if (!float.IsFinite(start.X) || !float.IsFinite(start.Y)
                || start.X <= Main.leftWorld || start.X + PelletWidth >= Main.rightWorld
                || start.Y <= Main.topWorld || start.Y + PelletHeight >= Main.bottomWorld)
            { Release(slot); return false; }

            // ---- LocatorPellet.UpdateFieldExtra ----
            int owner = accounts[slot].Owner;
            if ((uint)owner >= Main.maxPlayers || !Main.player[owner].active || Main.player[owner].dead)
            { Kill(slot); return false; }
            if (extraRecalling[slot])
            {
                if (!UpdateRecall(slot, owner, numUpdates, nearEmission)) return false;
            }
            else
            {
                UpdateOrdinary(slot, handle, numUpdates, nearEmission, ref separated, ref separation);
                if (TestingStaffPelletOptions.KeepOnScreen)
                    using (PsychicPelletSwarmDiagnostics.MeasureDetail(PerformanceCategory.SwarmKeepOnScreen))
                        KeepStaffPelletOnScreen(slot);
            }

            // ---- Vanilla: move, hit, history, lifetime ----
            // The hit test sweeps this update's move only.
            using (PsychicPelletSwarmDiagnostics.MeasureDetail(PerformanceCategory.SwarmMoveHit))
            {
                Vector2 moveStart = positions[slot];
                if (!extraRecalling[slot]) positions[slot] += velocities[slot];
                if (friendly[slot] && TryHit(slot, numUpdates, moveStart, positions[slot])) return false;
            }
            using (PsychicPelletSwarmDiagnostics.MeasureDetail(PerformanceCategory.SwarmHistory))
            {
                PushHistory(slot, positions[slot]);
                if (--timeLeft[slot] <= 0) { Kill(slot); return false; }
            }
            return true;
        }

        // LocatorPellet.UpdateFieldExtra while ExtraRecalling. Returns false when
        // the recall finished and the record ended.
        private static bool UpdateRecall(int slot, int owner, int numUpdates, bool nearEmission)
        {
            timeLeft[slot] = PelletLifetime;
            friendly[slot] = false;
            velocities[slot] = Vector2.Zero;
            scales[slot] = .5f;
            if (numUpdates == 0)
            {
                Vector2 destination = Main.player[owner].Center;
                Vector2 center = PsychicPelletGroup.Approach(positions[slot] + HalfSize, destination);
                positions[slot] = center - HalfSize;
                if (Vector2.DistanceSquared(center, destination) < 64f)
                {
                    extraRecallFade[slot] = (byte)Math.Min(12, extraRecallFade[slot] + 1);
                    if (extraRecallFade[slot] == 1 && !Main.dedServ)
                    {
                        if (LocatorPelletFastPath.AdmitSound(LocatorPelletFastPath.RecallSound))
                            SoundEngine.PlaySound(SoundID.Item86, center);
                        if (nearEmission) PsychicShimmerDust.SpawnSetupFlash(center, 12f, 5);
                    }
                    if (extraRecallFade[slot] == 12 && Main.myPlayer == owner)
                    {
                        FinishExtra(slot, true);
                        Kill(slot);
                        return false;
                    }
                }
            }
            scales[slot] *= 1f - extraRecallFade[slot] / 12f;
            alphas[slot] = extraRecallFade[slot] * 255 / 12;
            visuals[slot].UpdateSwarm(slot, Handle(slot), positions[slot], velocities[slot], scales[slot], !nearEmission);
            return true;
        }

        // LocatorPellet.AI, the ordinary path (barrier, bonus and staff pellets).
        private static void UpdateOrdinary(int slot, int handle, int numUpdates, bool nearEmission,
            ref bool separated, ref Vector2 separation)
        {
            visuals[slot].UpdateSwarm(slot, handle, positions[slot], velocities[slot], scales[slot], !nearEmission);
            scales[slot] = .5f;
            Vector2 velocity = velocities[slot];
            Vector2 center = positions[slot] + HalfSize;
            float speed = velocity.Length();

            triangleTimers[slot]++;
            int spawnThreshold = speed < 20f ? 8 : 5;
            using (PsychicPelletSwarmDiagnostics.MeasureDetail(PerformanceCategory.SwarmShapes))
            {
            if (nearEmission && triangleTimers[slot] >= spawnThreshold)
            {
                triangleTimers[slot] = 0;
                // Same draws as the projectile, including unwritten history
                // entries (zero), which it also picks.
                int randomTrailIndex = Main.rand.Next(HistoryLength);
                Vector2 trailPos = OldPosition(slot, randomTrailIndex) + HalfSize;
                if (trailPos != Vector2.Zero)
                {
                    float randomSize = Main.rand.NextFloat(1f, 2.5f);
                    float randomRotation = Main.rand.NextFloat(0f, MathHelper.TwoPi);
                    int color = Main.rand.Next(3);
                    Color triangleColor = color == 0 ? Color.LimeGreen : color == 1 ? Color.Cyan : new Color(200, 100, 255);
                    LocatorLightShapeVisuals.SpawnSwarmPelletTriangle(slot, handle, positions[slot], trailPos,
                        velocity * 0.15f, randomRotation, randomSize, triangleColor);
                }
            }

            if (nearEmission && timeLeft[slot] <= StartupEndTimeLeft && Main.rand.NextBool(12))
            {
                float lightningSize = Main.rand.NextFloat(4f, 9f);
                Vector2 startPos = center + Main.rand.NextVector2Circular(6f, 6f);
                int segments = Main.rand.Next(4, 8);
                LocatorLightShapeVisuals.SpawnSwarmPelletLightning(slot, handle, positions[slot], startPos, velocity * .25f,
                    velocity.ToRotation(), lightningSize, segments, true);
            }
            }

            bool startupComplete = timeLeft[slot] <= StartupEndTimeLeft;
            if (!startupComplete) rotations[slot] += 0.095f;

            // Separation: neighbours are found once per tick and the same push is
            // applied in both updates (the grid was already up to a tick stale).
            LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorPelletSeparationSearches);
            if (!separated)
            {
                separated = true;
                using var separationTiming = PsychicPelletSwarmDiagnostics.MeasureDetail(PerformanceCategory.LocatorPelletSeparation);
                separation = Separation(slot);
            }
            velocity += separation;

            if (timeLeft[slot] == PelletLifetime && LocatorPelletFastPath.AdmitSound(LocatorPelletFastPath.LaunchSound))
            {
                using var soundTiming = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorPelletStartupSound);
                using var playback = LocatorPelletSoundPlayback.Begin();
                SoundEngine.PlaySound(SoundID.DD2_SkyDragonsFuryShot, center);
            }

            if (!startupComplete)
            {
                friendly[slot] = false;
                velocities[slot] = velocity * 0.985f;
                return;
            }

            NPC target;
            LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorPelletTargetSearches);
            using (PsychicPelletSwarmDiagnostics.MeasureDetail(PerformanceCategory.LocatorPelletTargeting))
                target = LocatorPelletFastPath.ChaseSwarmTarget(center, slot, numUpdates, ref fastTargets[slot], 1000f);
            friendly[slot] = target != null;
            velocities[slot] = velocity;
            if (TryRecallFieldExtra(slot, target == null)) return;
            if (target == null)
            {
                // After targeting, as in the projectile (a detoured search may
                // create or remove fields).
                Projectile closestField;
                using (PsychicPelletSwarmDiagnostics.MeasureDetail(PerformanceCategory.LocatorPelletFieldSearch))
                {
                    closestField = LocatorPelletFastPath.KeepOrFindField(center, orbitFields[slot],
                        ModContent.ProjectileType<PsychicFieldProjectile>(), out bool searched);
                    if (searched) LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorPelletFieldSearches);
                }
                if (closestField != null) OrbitFieldClockwise(slot, closestField);
                else velocities[slot] = velocity * 0.985f;
                return;
            }

            orbitRadii[slot] = 0f;
            orbitFields[slot] = 0;
            const float homingSpeed = 70f;
            const float inertia = 20f;
            // Projectile.DirectionTo is Vector2.Normalize(destination - Center).
            Vector2 desiredVelocity = Vector2.Normalize(target.Center - center) * homingSpeed;
            velocity = (velocity * (inertia - 2f) + desiredVelocity) / inertia;
            velocities[slot] = velocity;
            rotations[slot] = velocity.ToRotation();
        }

        // LocatorPellet.OrbitFieldClockwise; ai[0]/ai[1] are orbitRadii/orbitFields.
        private static void OrbitFieldClockwise(int slot, Projectile field)
        {
            int fieldMarker = field.whoAmI + 1;
            Vector2 radialOffset = positions[slot] + HalfSize - field.Center;
            float distance = radialOffset.Length();
            if (orbitFields[slot] != fieldMarker || orbitRadii[slot] <= 0f)
            {
                orbitRadii[slot] = MathHelper.Clamp(distance, 96f, PsychicFieldSystem.FieldRadius * 0.85f);
                orbitFields[slot] = fieldMarker;
            }
            Vector2 radialDirection = radialOffset.SafeNormalize(Vector2.UnitX);
            Vector2 clockwiseTangent = radialDirection.RotatedBy(MathHelper.PiOver2);
            float radialError = distance - orbitRadii[slot];
            Vector2 radialCorrection = -radialDirection * MathHelper.Clamp(radialError * 0.12f, -8f, 8f);
            const float orbitSpeed = 22f;
            const float orbitInertia = 20f;
            Vector2 desiredVelocity = clockwiseTangent * orbitSpeed + radialCorrection;
            Vector2 velocity = (velocities[slot] * (orbitInertia - 1f) + desiredVelocity) / orbitInertia;
            velocities[slot] = velocity;
            rotations[slot] = velocity.ToRotation();
        }

        // LocatorPellet.TryRecallFieldExtra.
        private static bool TryRecallFieldExtra(int slot, bool noTarget)
        {
            if (!accounts[slot].CanRecover || extraHit[slot] || extraRecalling[slot]
                || accounts[slot].Owner != Main.myPlayer || (!noTarget && timeLeft[slot] > 60)) return false;
            extraRecalling[slot] = true;
            friendly[slot] = false;
            velocities[slot] = Vector2.Zero;
            timeLeft[slot] = PelletLifetime;
            return true;
        }

        // LocatorPellet.FinishExtra: the owner reports the end once.
        private static void FinishExtra(int slot, bool recover)
        {
            PsychicPelletAccount account = accounts[slot];
            if (extraFinished[slot] || account.Owner != Main.myPlayer) return;
            extraFinished[slot] = true;
            // Single player: PsychicFieldNetworking.FinishPellet calls the authority directly.
            PsychicPelletAuthority.Finish(worlds[slot], account.OwnerSession, account.Ticket, account.Owner,
                recover && !extraHit[slot]);
        }

        // The Kill hook of LocatorPellet (Psychic.cs): finish, clear the tail,
        // end. Finish may already have ended the record through Retire.
        private static void Kill(int slot)
        {
            FinishExtra(slot, false);
            visuals[slot].Clear();
            Release(slot);
        }

        // LocatorPellet.KeepStaffPelletOnScreen (Testing Staff "Keep on screen").
        private static void KeepStaffPelletOnScreen(int slot)
        {
            if (Main.dedServ || accounts[slot].Owner != Main.myPlayer || extraRecalling[slot]
                || accounts[slot].Kind != PsychicPelletKind.Ordinary) return;
            Vector2 screen = new Vector2(Main.screenWidth, Main.screenHeight);
            Vector2 zoom = Main.GameViewMatrix?.Zoom ?? Vector2.One;
            Vector2 size = screen / new Vector2(Math.Max(.01f, zoom.X), Math.Max(.01f, zoom.Y));
            float inset = PelletWidth * .5f + 8f;
            Vector2 min = Main.screenPosition + (screen - size) * .5f + new Vector2(inset);
            Vector2 max = min + size - new Vector2(inset * 2f);
            if (max.X <= min.X || max.Y <= min.Y) return;

            Vector2 center = positions[slot] + HalfSize, velocity = velocities[slot], next = center + velocity;
            bool changed = false;
            if ((next.X < min.X && velocity.X < 0f) || (next.X > max.X && velocity.X > 0f))
            { velocity.X = -velocity.X; changed = true; }
            if ((next.Y < min.Y && velocity.Y < 0f) || (next.Y > max.Y && velocity.Y > 0f))
            { velocity.Y = -velocity.Y; changed = true; }
            Vector2 clamped = Vector2.Clamp(center, min, max);
            if (clamped != center) { positions[slot] = clamped - HalfSize; changed = true; }
            if (changed) velocities[slot] = velocity;
        }

        // ---- View culling ----------------------------------------------------
        // The zoomed view LocatorPelletFastPath.NearView builds, once per pass.
        private static void PrepareView()
        {
            Vector2 screen = new Vector2(Main.screenWidth, Main.screenHeight);
            Vector2 zoom = Main.GameViewMatrix?.Zoom ?? Vector2.One;
            Vector2 size = screen / new Vector2(Math.Max(.01f, zoom.X), Math.Max(.01f, zoom.Y));
            viewMinimum = Main.screenPosition + (screen - size) * .5f;
            viewMaximum = viewMinimum + size;
        }

        // LocatorPelletFastPath.NearView: the pellet or its history reaches the
        // view grown by margin.
        private static bool NearView(int slot, float margin)
        {
            if (Main.dedServ) return false;
            float minX = positions[slot].X + HalfSize.X, maxX = minX;
            float minY = positions[slot].Y + HalfSize.Y, maxY = minY;
            int written = historyCounts[slot];
            for (int i = 0; i < written; i++)
            {
                Vector2 point = OldPosition(slot, i);
                if (point == Vector2.Zero) break;
                float x = point.X + HalfSize.X, y = point.Y + HalfSize.Y;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
            return maxX >= viewMinimum.X - margin && minX <= viewMaximum.X + margin
                && maxY >= viewMinimum.Y - margin && minY <= viewMaximum.Y + margin;
        }

        // ---- Separation ------------------------------------------------------
        // The rule of LocatorPelletFastPath.TrySeparate: every same-owner
        // neighbour whose top-left is closer than the pellet width (horizontal
        // and Manhattan) pushes by 0.04 per axis. Swarm neighbours come from a
        // 20 px grid built once per tick; the owner's real projectiles come from
        // the projectile grid. Aggressive mode keeps the 32-neighbour cap.
        private const int SeparationCell = LocatorPelletFastPath.SeparationCell;
        private static readonly Dictionary<long, int> separationHeads = new(2048);
        private static readonly int[] separationNext = new int[Capacity];

        private static long SeparationKey(int x, int y) => ((long)x << 32) | (uint)y;
        private static int SeparationCellOf(float value) => (int)MathF.Floor(value / SeparationCell);

        private static void ClearSeparationGrid() => separationHeads.Clear();

        private static void BuildSeparationGrid()
        {
            separationHeads.Clear();
            for (int slot = 0; slot < highWater; slot++)
            {
                if (!alive[slot]) continue;
                long key = SeparationKey(SeparationCellOf(positions[slot].X), SeparationCellOf(positions[slot].Y));
                separationNext[slot] = separationHeads.TryGetValue(key, out int head) ? head : -1;
                separationHeads[key] = slot;
            }
        }

        private static Vector2 Separation(int slot)
        {
            const float overlapVelocity = 0.04f;
            Vector2 push = Vector2.Zero;
            Vector2 position = positions[slot];
            int owner = accounts[slot].Owner;
            int remaining = LocatorPelletFastPath.SeparationNeighborLimit;
            int cellX = SeparationCellOf(position.X), cellY = SeparationCellOf(position.Y);
            for (int x = cellX - 1; x <= cellX + 1 && remaining > 0; x++)
            for (int y = cellY - 1; y <= cellY + 1 && remaining > 0; y++)
            {
                if (!separationHeads.TryGetValue(SeparationKey(x, y), out int other)) continue;
                for (; other >= 0 && remaining > 0; other = separationNext[other])
                {
                    if (other == slot || !alive[other]) continue;
                    Vector2 otherPosition = positions[other];
                    float horizontalDistance = Math.Abs(position.X - otherPosition.X);
                    if (horizontalDistance < PelletWidth
                        && horizontalDistance + Math.Abs(position.Y - otherPosition.Y) < PelletWidth
                        && accounts[other].Owner == owner)
                    {
                        if (position.X < otherPosition.X) push.X -= overlapVelocity;
                        else push.X += overlapVelocity;
                        if (position.Y < otherPosition.Y) push.Y -= overlapVelocity;
                        else push.Y += overlapVelocity;
                        remaining--;
                    }
                }
            }
            if (remaining > 0)
                LocatorPelletFastPath.SeparateFromProjectiles(position, owner, PelletWidth, overlapVelocity, ref push, ref remaining);
            return push;
        }
    }
}
