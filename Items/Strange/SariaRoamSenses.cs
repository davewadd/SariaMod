using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    internal enum RoamSight : byte { None, Threat, Animal, Person }

    /// <summary>Somebody she saw, and where she last saw them. That is all she knows: once out of sight, they can be somewhere else.</summary>
    internal struct RoamSighting
    {
        internal RoamSight Kind;
        internal short Npc;
        internal int Type;
        internal Vector2 At, Speed;
        internal Point Size;
        internal uint FirstSeen, LastSeen, LastFast;
        internal bool Visible, Noticed;

        internal Vector2 Expected(uint now) => Visible ? At : At + Speed * Math.Min(now - LastSeen, 40u);
    }

    /// <summary>A shot in the air that could hit her.</summary>
    internal struct RoamShot
    {
        internal short Index;
        internal int Type, Identity;
        internal uint FirstSeen;
        internal bool Noticed;
        /// <summary>How its speed changes, seen by watching it: gravity, or a shot that slows down.</summary>
        internal Vector2 Speed, Pull;
    }

    /// <summary>
    /// Saria's eyes and ears. She sees what is in front of her and not behind a wall, hears what is close behind her,
    /// needs a moment to notice something new, and forgets. The scan is spread out and asks for few lines of sight.
    /// </summary>
    internal sealed class SariaRoamSenses
    {
        internal const float SightRange = 44f * 16f, HearingRange = 9f * 16f;
        private const int ScanTicks = 5, NoticeTicks = 12, ForgetTicks = 420, SightChecksPerScan = 4;
        private const int OwnerCheckTicks = 7;
        private const uint AlertTicks = 600;
        private const float ChargeSpeed = 5.5f;
        private const uint ChargeMemory = 360;
        // Shots are quick: all of them are looked through every four ticks, and a glance is enough to judge one.
        private const int ShotsPerTick = Main.maxProjectiles / 4 + 1, ShotNoticeTicks = 7, ShotSightChecks = 4;
        private const float ShotHearingRange = 18f * 16f;
        private const float OwnerSightRange = 62f * 16f, OwnerNoiseRange = 34f * 16f;

        private readonly RoamSighting[] known = new RoamSighting[10];
        private readonly RoamShot[] shots = new RoamShot[20];
        private int nextNpc, nextShot, shotCount;
        private uint now;

        internal bool SeesOwner { get; private set; }
        internal uint OwnerSeenAt { get; private set; }
        internal Vector2 OwnerLastAt { get; private set; }
        internal Vector2 OwnerLastSpeed { get; private set; }
        /// <summary>Set when a new enemy was noticed in this tick.</summary>
        internal int NewThreat { get; private set; } = -1;

        internal ReadOnlySpan<RoamSighting> Known => known;
        internal ReadOnlySpan<RoamShot> Shots => shots.AsSpan(0, shotCount);
        private uint lastShotAt;
        /// <summary>In a fight she watches all around her, like somebody at a screen. Otherwise she can be surprised from behind.</summary>
        private bool Alert => lastDangerAt != 0 && now - lastDangerAt < AlertTicks;
        private uint lastDangerAt;

        /// <summary>Somebody shoots at them. Two shots can lie some time apart, so this stays for a while.</summary>
        internal bool UnderFire => lastShotAt != 0 && now - lastShotAt < 200;

        internal void Clear()
        {
            Array.Clear(known, 0, known.Length);
            shotCount = 0;
            lastShotAt = lastDangerAt = 0;
            SeesOwner = false;
            OwnerSeenAt = 0;
        }

        internal void Update(uint tick, Vector2 eyes, int facing, Player followed)
        {
            now = tick;
            NewThreat = -1;
            if (tick % OwnerCheckTicks == 0) LookForOwner(eyes, facing, followed);
            if (SeesOwner) { OwnerSeenAt = tick; OwnerLastAt = followed.Center; OwnerLastSpeed = followed.velocity; }
            if (tick % ScanTicks == 0) Scan(eyes, facing);
            WatchShots();
            ScanShots(eyes, facing);
        }

        private void WatchShots()
        {
            for (int i = 0; i < shotCount; i++)
            {
                ref RoamShot shot = ref shots[i];
                Projectile projectile = Main.projectile[shot.Index];
                if (!projectile.active || projectile.type != shot.Type || projectile.identity != shot.Identity || !projectile.hostile) { shots[i--] = shots[--shotCount]; continue; }
                Vector2 change = projectile.velocity - shot.Speed;
                shot.Pull = change.LengthSquared() < 1f ? Vector2.Lerp(shot.Pull, change, 0.4f) : default;
                shot.Speed = projectile.velocity;
                if (now - shot.FirstSeen < ShotNoticeTicks) continue;
                shot.Noticed = true;
                lastShotAt = lastDangerAt = now;
            }
        }

        private void ScanShots(Vector2 eyes, int facing)
        {
            int checks = ShotSightChecks;
            for (int looked = 0; looked < ShotsPerTick && shotCount < shots.Length && checks > 0; looked++)
            {
                nextShot = (nextShot + 1) % Main.maxProjectiles;
                Projectile projectile = Main.projectile[nextShot];
                if (!projectile.active || !projectile.hostile || projectile.damage <= 0) continue;
                Vector2 away = projectile.Center - eyes;
                if (Math.Abs(away.X) > SightRange || Math.Abs(away.Y) > SightRange) continue;
                // One that flies away from her is none of her business.
                if (away.X * projectile.velocity.X + away.Y * projectile.velocity.Y > 0f && away.LengthSquared() > 160f * 160f) continue;
                if (!Alert && away.X * facing < -24f && away.LengthSquared() > ShotHearingRange * ShotHearingRange) continue;
                if (KnowsShot(projectile)) continue;
                checks--;
                if (!HasSight(eyes, projectile.Center)) continue;
                shots[shotCount++] = new RoamShot { Index = (short)nextShot, Type = projectile.type, Identity = projectile.identity, FirstSeen = now, Speed = projectile.velocity };
            }
        }

        private bool KnowsShot(Projectile projectile)
        {
            for (int i = 0; i < shotCount; i++)
                if (shots[i].Index == projectile.whoAmI && shots[i].Identity == projectile.identity) return true;
            return false;
        }

        private void LookForOwner(Vector2 eyes, int facing, Player followed)
        {
            float distance = Vector2.Distance(eyes, followed.Center);
            bool heard = distance < HearingRange || followed.itemAnimation > 0 && distance < OwnerNoiseRange;
            SeesOwner = heard || distance < OwnerSightRange
                && (HasSight(eyes, followed.Center) || HasSight(eyes, followed.Center - new Vector2(0f, 14f)));
        }

        private static bool HasSight(Vector2 from, Vector2 to) => Collision.CanHitLine(from, 1, 1, to, 1, 1);

        // What moves through the ground is drawn in front of it, so everybody at the screen sees it coming. She does too.
        private static bool ShowsThroughTiles(NPC npc) => npc.noTileCollide && !npc.behindTiles && !npc.hide;

        private void Scan(Vector2 eyes, int facing)
        {
            for (int i = 0; i < known.Length; i++)
            {
                ref RoamSighting sighting = ref known[i];
                if (sighting.Kind == RoamSight.None) continue;
                NPC npc = Main.npc[sighting.Npc];
                bool gone = !npc.active || npc.type != sighting.Type;
                // She only learns that it is gone when she looks at the place where it was.
                if (now - sighting.LastSeen > ForgetTicks || gone && (sighting.Visible || HasSight(eyes, sighting.At))) { sighting = default; continue; }
                if (gone) { sighting.Visible = false; continue; }
                sighting.Visible = Vector2.DistanceSquared(eyes, npc.Center) < SightRange * SightRange && (ShowsThroughTiles(npc) || HasSight(eyes, npc.Center));
                if (!sighting.Visible) continue;
                sighting.At = npc.Center;
                sighting.Speed = npc.velocity;
                sighting.LastSeen = now;
                if (npc.boss) lastDangerAt = now;
                if (npc.noGravity && npc.velocity.LengthSquared() > ChargeSpeed * ChargeSpeed) sighting.LastFast = now;
                if (sighting.Noticed || now - sighting.FirstSeen < NoticeTicks) continue;
                sighting.Noticed = true;
                if (sighting.Kind == RoamSight.Threat) { NewThreat = i; lastDangerAt = now; }
            }

            int checks = SightChecksPerScan;
            for (int count = 0; count < Main.maxNPCs && checks > 0; count++)
            {
                nextNpc = (nextNpc + 1) % Main.maxNPCs;
                NPC npc = Main.npc[nextNpc];
                if (!npc.active) continue;
                Vector2 away = npc.Center - eyes;
                if (Math.Abs(away.X) > SightRange || Math.Abs(away.Y) > SightRange) continue;
                RoamSight kind = KindOf(npc);
                if (kind == RoamSight.None || Knows(nextNpc)) continue;
                bool inFront = Alert || npc.boss || away.X * facing > -24f;
                if (!inFront && away.LengthSquared() > HearingRange * HearingRange) continue;
                checks--;
                if (npc.boss && ShowsThroughTiles(npc) || HasSight(eyes, npc.Center)) Remember(kind, npc);
            }
        }

        private static RoamSight KindOf(NPC npc)
        {
            if (npc.townNPC) return RoamSight.Person;
            if (NPCID.Sets.CountsAsCritter[npc.type] || npc.catchItem > 0) return RoamSight.Animal;
            return npc.damage > 0 && npc.CanBeChasedBy() ? RoamSight.Threat : RoamSight.None;
        }

        private bool Knows(int npc)
        {
            foreach (ref RoamSighting sighting in known.AsSpan())
                if (sighting.Kind != RoamSight.None && sighting.Npc == npc) return true;
            return false;
        }

        private void Remember(RoamSight kind, NPC npc)
        {
            // Enemies push out everything else, and the oldest memory goes first.
            int slot = -1;
            for (int i = 0; i < known.Length; i++)
            {
                if (known[i].Kind == RoamSight.None) { slot = i; break; }
                if (known[i].Kind == RoamSight.Threat && kind != RoamSight.Threat) continue;
                if (slot < 0 || known[i].LastSeen < known[slot].LastSeen) slot = i;
            }
            if (slot < 0) return;
            known[slot] = new RoamSighting
            {
                Kind = kind, Npc = (short)npc.whoAmI, Type = npc.type, At = npc.Center, Speed = npc.velocity,
                Size = new Point(npc.width, npc.height), FirstSeen = now, LastSeen = now, Visible = true,
            };
        }

        /// <summary>The nearest enemy she knows of, seen in the last few seconds.</summary>
        internal bool TryNearestThreat(Vector2 from, float range, out RoamSighting nearest)
        {
            nearest = default;
            float best = range * range;
            foreach (ref RoamSighting sighting in known.AsSpan())
            {
                if (sighting.Kind != RoamSight.Threat || !sighting.Noticed || now - sighting.LastSeen > 150) continue;
                float distance = Vector2.DistanceSquared(sighting.Expected(now), from);
                if (distance >= best) continue;
                best = distance;
                nearest = sighting;
            }
            return nearest.Kind == RoamSight.Threat;
        }

        /// <summary>A boss she has noticed is about.</summary>
        internal bool KnowsBoss
        {
            get
            {
                foreach (ref readonly RoamSighting sighting in known.AsSpan())
                    if (sighting.Kind == RoamSight.Threat && sighting.Noticed && Main.npc[sighting.Npc].boss) return true;
                return false;
            }
        }

        /// <summary>One that flies at people at high speed is about. Whoever stands still is hit by it.</summary>
        internal bool KnowsCharger(Vector2 from, float range)
        {
            foreach (ref RoamSighting sighting in known.AsSpan())
                if (sighting.Kind == RoamSight.Threat && sighting.Noticed && sighting.LastFast != 0 && now - sighting.LastFast < ChargeMemory
                    && Vector2.DistanceSquared(sighting.Expected(now), from) < range * range) return true;
            return false;
        }

        /// <summary>One that charges has just shot past and is on its way out. That is the moment to turn around or to breathe.</summary>
        internal bool ChargerIsLeaving(Vector2 her)
        {
            bool leaves = false;
            foreach (ref RoamSighting sighting in known.AsSpan())
            {
                if (sighting.Kind != RoamSight.Threat || !sighting.Noticed || sighting.LastFast == 0 || now - sighting.LastFast > 60) continue;
                NPC npc = Main.npc[sighting.Npc];
                if (npc.velocity.LengthSquared() < 9f) continue;
                if (Vector2.Dot(npc.velocity, her - npc.Center) > 0f) return false;
                leaves = true;
            }
            return leaves;
        }

        /// <summary>How near the closest known enemy is to a place, in tiles. Large when there is none.</summary>
        internal float ThreatTilesFrom(Vector2 place)
        {
            float best = 60f * 60f * 256f;
            foreach (ref RoamSighting sighting in known.AsSpan())
                if (sighting.Kind == RoamSight.Threat && sighting.Noticed && now - sighting.LastSeen <= 150)
                    best = Math.Min(best, Vector2.DistanceSquared(sighting.Expected(now), place));
            return MathF.Sqrt(best) / 16f;
        }
    }
}
