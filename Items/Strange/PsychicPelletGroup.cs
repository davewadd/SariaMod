using System;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Netcode;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed class PsychicPelletGroup : ModProjectile
    {
        // Attack pellets from Psychic and stored power (3, 5 upgraded, up to 10).
        internal const int MaximumPellets = 10;
        // With Saria in her Psychic form, barrier pellets join her group as
        // attack pellets instead of flying free (the user, 2026-11-01): up to
        // the player's barrier allowance on top of the 10.
        internal const int GroupCapacity = MaximumPellets + PsychicFieldRules.HardExtraCapacity;
        internal const int MaximumStoredPellets = SariaProgressionProtocol.MaximumStoredPower;
        internal const int ShotIntervalTicks = 7;
        internal const int NoTargetLingerTicks = 180;
        internal const float IdleRadius = 52f;
        internal const string ReleaseSoundPath = "SariaMod/Sounds/Psychic";
        private static readonly SoundStyle ReleaseSound = new(ReleaseSoundPath) { MaxInstances = 0, PitchVariance = 0f };
        private readonly int[] identities = new int[GroupCapacity];
        private readonly int[] slots = new int[GroupCapacity];
        // Made by a barrier: counts toward the player's barrier allowance, not
        // the 10, and cannot make more pellets (it has a pellet account).
        private readonly bool[] barrierMade = new bool[GroupCapacity];
        private int count, incomingAge, noTargetTicks;
        private int volleySerial, volleyRemaining, volleyTotal, volleyAge, volleyShots;
        private int playedVolleySerial;
        private bool manual, initialized, firing, waitingForBatch, hasIncoming;
        // A volley just ended: Saria's next attack is a Psychic, then the one
        // after releases everything gathered (the user, 2026-11-01).
        private bool psychicNext;
        private Vector2 incomingCenter;
        private Vector2 previousDestination;
        private bool hasDestination, previousCenterOnSaria;
        private float incomingRadius, rotation, orbitRotation;
        internal int SariaIdentity => (int)Projectile.ai[0] - 1;
        internal int WaitingCount => count;
        internal bool HasIncoming => hasIncoming;
        internal bool WaitingForBatch => waitingForBatch;
        internal bool Firing => firing;
        internal bool HoldsRecovery(int serial) => serial > 0 && serial == volleySerial && firing && volleyRemaining > 0;
        internal int NormalCount
        {
            get { int normal = 0; for (int i = 0; i < count; i++) if (!barrierMade[i]) normal++; return normal; }
        }
        internal bool HasBarrierRoom => count < GroupCapacity;
        // Saria casts a Psychic before releasing again, unless her normal
        // attack pellets are already full and a Psychic could add none.
        internal bool PrefersPsychic => psychicNext && NormalCount < MaximumPellets;
        internal void ClearPsychicNext()
        {
            if (!psychicNext) return;
            psychicNext = false;
            RequestOwnerSync();
        }
        internal static int GetShotInterval(int pellets)
            => Math.Clamp((int)MathF.Ceiling(ShotIntervalTicks * 3f / Math.Max(1, pellets)), 2, ShotIntervalTicks);
        // Up to 10 pellets keep today's spacing. More than 10 fire faster, so
        // any volley lasts at most as long as 10 do today (9 gaps of 3 ticks,
        // 27 ticks); flight speed is unchanged (the user, 2026-11-01).
        internal static int FullVolleyTicks => (MaximumPellets - 1) * GetShotInterval(MaximumPellets);
        internal static int ShotsDue(int total, int age)
        {
            if (total <= 0) return 0;
            if (total <= MaximumPellets) return Math.Min(total, age / GetShotInterval(total) + 1);
            return Math.Min(total, (int)((long)age * (total - 1) / FullVolleyTicks) + 1);
        }
        internal Vector2 RecallDestination => Destination;
        internal bool ReadyToRelease => count > 0 && !hasIncoming && !waitingForBatch
            && Vector2.DistanceSquared(Projectile.Center, Destination) < 24f * 24f;
        public override string Texture => "Terraria/Images/Projectile_0";
        private bool Authority => Main.myPlayer == Projectile.owner;
        private Saria cachedSaria;
        private Saria Saria => Psychic.FindSaria(Projectile.owner, SariaIdentity, ref cachedSaria);
        internal bool CenterOnSaria => manual || StaysWithSaria(Main.player[Projectile.owner], Saria);
        private Vector2 Destination => CenterOnSaria
            || !SariaCursorNetworking.TryGetCursor(Projectile.owner, out Vector2 cursor)
            ? Saria?.Projectile.Center ?? Main.player[Projectile.owner].Center : cursor;

        // On guard or left behind she fights without the Heal Ball, so her pellets do not wait for it either.
        internal static bool ShouldStow(Player owner, Saria saria)
            => !owner.Fairy().LinkCable && owner.HeldItem.type != ModContent.ItemType<HealBall>()
                && saria is not { AttacksOnHerOwn: true };

        /// <summary>The pellets circle Saria and not the cursor. While she moves on her own the cursor can be anywhere.</summary>
        internal static bool StaysWithSaria(Player owner, Saria saria)
            => ShouldStow(owner, saria) || owner.Fairy().LinkCable || saria is { FreeRoaming: true };

        internal static bool UsesCursorAim(Player owner)
            => owner.Fairy().LinkCable ? owner.Fairy().LinkCableControlActive : IsManual(owner);

        internal static bool IsManual(Player owner)
        {
            if (owner.Fairy().LinkCable && owner.HeldItem.type != ModContent.ItemType<HealBall>()) return false;
            if (owner.Fairy().HealBallRightHoldActive) return true;
            if (owner.HeldItem.ModItem is HealBall ball && ball.RightCharging) return true;
            foreach (Projectile p in Main.projectile)
                if (p.active && p.owner == owner.whoAmI && p.ModProjectile is ZtargetReal) return true;
            return false;
        }

        internal static Vector2 GetDestination(Player owner, Saria saria)
            => StaysWithSaria(owner, saria) || IsManual(owner)
                || !SariaCursorNetworking.TryGetCursor(owner.whoAmI, out Vector2 cursor)
                ? saria.Projectile.Center : cursor;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 2;
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.hide = false;
            Projectile.timeLeft = 2;
            Projectile.netImportant = true;
        }
        // Saria, a Psychic and the pellet authority change the group from outside
        // its own update, where Terraria would clear netUpdate before sending it.
        // The request is kept and raised again in PostAI (see LocatorPellet.RequestOwnerSync).
        private bool ownerSyncRequested;

        internal void RequestOwnerSync()
        {
            if (!Authority) return;
            Projectile.netUpdate = true;
            ownerSyncRequested = true;
        }

        public override void PostAI()
        {
            if (!ownerSyncRequested) return;
            ownerSyncRequested = false;
            if (Authority) Projectile.netUpdate = true;
        }

        public override bool ShouldUpdatePosition() => false;
        public override bool? CanDamage() => false;
        public override bool? CanCutTiles() => false;
        public override bool PreDraw(ref Color lightColor)
        {
            Saria?.DrawPsychicCursorOrbitIfOffscreen();
            return false;
        }

        internal void RefreshControlMode()
        {
            if (!Authority) return;
            Player owner = Main.player[Projectile.owner];
            bool nextManual = !ShouldStow(owner, Saria) && IsManual(owner);
            if (initialized && nextManual && !manual && count > 0)
            {
                firing = false;
                volleyRemaining = 0;
                waitingForBatch = true;
                PsychicAttackDiagnostics.RecordRegroup(count);
            }
            if (!initialized || manual != nextManual) RequestOwnerSync();
            manual = nextManual;
            initialized = true;
        }

        internal void BeginVolley()
        {
            RefreshControlMode();
            if (!Authority || firing || ShouldStow(Main.player[Projectile.owner], Saria) || !ReadyToRelease) return;
            if (!HasLaunchTarget(true)) return;
            Player owner = Main.player[Projectile.owner];
            if (owner.Fairy().LinkCable && !owner.Fairy().LinkCableControlActive) FillAutomaticReserve();
            if (count == 0) return;
            firing = true;
            psychicNext = false;
            volleySerial = volleySerial == int.MaxValue ? 1 : volleySerial + 1;
            volleyRemaining = volleyTotal = count;
            volleyAge = volleyShots = 0;
            RequestOwnerSync();
        }

        private void FillAutomaticReserve()
        {
            Saria saria = Saria;
            if (saria == null || saria.PsychicStoredPellets <= 0) return;
            for (int i = count - 1; i >= 0; i--) if (GetMember(i) == null) RemoveAt(i);
            int normal = NormalCount;
            if (count == 0 || normal >= MaximumPellets) return;
            LocatorPellet parent = GetMember(0);
            if (parent == null) return;
            int take = Math.Min(Math.Min(MaximumPellets - normal, GroupCapacity - count), saria.PsychicStoredPellets), added = 0;
            for (int i = 0; i < take; i++)
            {
                // No pellets while all 1000 projectile slots are used (the user, 2026-10-31).
                if (!LocatorPelletFastPath.HasFreeProjectileSlot()) break;
                int index = Projectile.NewProjectile(parent.Projectile.GetSource_FromThis(), Projectile.Center,
                    Vector2.Zero, ModContent.ProjectileType<LocatorPellet>(), parent.PsychicBaselineDamage,
                    2.5f, Projectile.owner);
                if ((uint)index >= Main.maxProjectiles || !Main.projectile[index].active
                    || Main.projectile[index].ModProjectile is not LocatorPellet pellet) break;
                pellet.InitializePsychic(SariaIdentity, Projectile.identity);
                pellet.Incoming = false;
                barrierMade[count] = false;
                identities[count] = pellet.Projectile.identity;
                slots[count++] = index;
                saria.PsychicStoredPellets--;
                added++;
            }
            PsychicAttackDiagnostics.RecordBatch(added, saria.PsychicStoredPellets);
        }

        private bool HasLaunchTarget(bool useCursor)
        {
            Player owner = Main.player[Projectile.owner];
            if (useCursor && UsesCursorAim(owner)
                && SariaCursorNetworking.TryGetCursor(Projectile.owner, out Vector2 cursor))
                return Psychic.IsWithinAttackView(owner, cursor);
            return Psychic.FindTarget(owner, Saria?.Projectile.Center ?? owner.Center) >= 0;
        }

        internal void AddBatch(Projectile source, int produced, Vector2 enemySize)
        {
            if (!Authority || Saria is not Saria saria) return;
            RefreshControlMode();
            noTargetTicks = 0;
            int storedBefore = Math.Max(0, saria.PsychicStoredPellets);
            int ownedFields = PsychicFieldSystem.CountOwnedFields(Projectile.owner);
            long available = (long)Math.Max(0, produced) + Math.Max(0, saria.PsychicStoredPellets);
            int take = (int)Math.Min(Math.Min(MaximumPellets - NormalCount, GroupCapacity - count), available);
            saria.PsychicStoredPellets = PsychicFieldRules.StoredPowerAfterBatch(storedBefore, produced, take, ownedFields);
            if (count == 0) Projectile.Center = source.Center;
            incomingCenter = source.Center;
            incomingRadius = Math.Max(44f, Math.Max(enemySize.X, enemySize.Y) * 0.5f + 20f);
            incomingAge = 0;
            int added = 0;
            int sourceDamage = source.ModProjectile is Psychic psychic ? psychic.SourceDamage
                : source.originalDamage > 0 ? source.originalDamage : source.damage;
            int pelletDamage = Math.Max(1, sourceDamage / 3);
            for (int i = 0; i < take; i++)
            {
                // No pellets while all 1000 projectile slots are used (the user,
                // 2026-10-31): a full pool still builds each requested projectile
                // in the spare slot and throws it away. Stored power is settled
                // for what was made, as for a failed spawn.
                int index = LocatorPelletFastPath.HasFreeProjectileSlot()
                    ? Projectile.NewProjectile(source.GetSource_FromThis(), source.Center,
                        Vector2.Zero, ModContent.ProjectileType<LocatorPellet>(),
                        pelletDamage, 2.5f, Projectile.owner)
                    : Main.maxProjectiles;
                if (index < 0 || index >= Main.maxProjectiles || !Main.projectile[index].active
                    || Main.projectile[index].ModProjectile is not LocatorPellet pellet)
                {
                    saria.PsychicStoredPellets = PsychicFieldRules.StoredPowerAfterBatch(storedBefore, produced, i, ownedFields);
                    break;
                }
                pellet.InitializePsychic(SariaIdentity, Projectile.identity);
                barrierMade[count] = false;
                identities[count] = pellet.Projectile.identity;
                slots[count++] = index;
                added++;
            }
            hasIncoming |= added > 0;
            // A full existing group still received the new batch as reserve.
            if (!hasIncoming) waitingForBatch = false;
            RequestOwnerSync();
            PsychicAttackDiagnostics.RecordBatch(added, saria.PsychicStoredPellets);
        }

        // A barrier pellet made while Saria is in her Psychic form joins as an
        // attack pellet with the attack's damage. It flies from the enemy to its
        // waiting place and waits there, also during a volley that already began.
        internal bool AddBarrierMember(LocatorPellet pellet)
        {
            if (!Authority || pellet == null || count >= GroupCapacity) return false;
            pellet.InitializePsychic(SariaIdentity, Projectile.identity);
            pellet.Incoming = false;
            barrierMade[count] = true;
            identities[count] = pellet.Projectile.identity;
            slots[count++] = pellet.Projectile.whoAmI;
            noTargetTicks = 0;
            RequestOwnerSync();
            return true;
        }

        private LocatorPellet GetMember(int index)
        {
            Projectile candidate = Main.projectile.IndexInRange(slots[index]) ? Main.projectile[slots[index]] : null;
            bool Matches(Projectile p) => p != null && p.active && p.owner == Projectile.owner
                && p.identity == identities[index] && p.ModProjectile is LocatorPellet lp
                && lp.IsPsychicWaiting && lp.GroupIdentity == Projectile.identity;
            if (Matches(candidate)) return (LocatorPellet)candidate.ModProjectile;
            foreach (Projectile p in Main.projectile)
                if (Matches(p)) { slots[index] = p.whoAmI; return (LocatorPellet)p.ModProjectile; }
            return null;
        }

        private void RemoveAt(int index)
        {
            if (index < volleyRemaining) volleyRemaining--;
            for (int i = index; i < count - 1; i++)
            { identities[i] = identities[i + 1]; slots[i] = slots[i + 1]; barrierMade[i] = barrierMade[i + 1]; }
            count--;
        }

        private void RecallWaiting()
        {
            for (int i = 0; i < count; i++) GetMember(i)?.BeginRecall();
            count = 0;
            firing = hasIncoming = waitingForBatch = psychicNext = false;
            volleyRemaining = 0;
            noTargetTicks = 0;
            RequestOwnerSync();
        }

        public override void AI()
        {
            using var timing = PsychicAttackDiagnostics.MeasureGroup();
            Saria saria = Saria;
            if (saria == null || !Main.player[Projectile.owner].active || Main.player[Projectile.owner].dead)
            { if (Authority) Projectile.Kill(); return; }
            Projectile.timeLeft = 2;
            // Only Saria's Psychic form uses her attack pellets. In any other
            // form the waiting pellets fade out where they wait and the group
            // closes (the user, 2026-11-02); a later Psychic makes a new one.
            if (saria.Transform != 0)
            {
                if (Authority) { RecallWaiting(); Projectile.Kill(); }
                return;
            }
            SariaCursorNetworking.PublishLocalCursor(Projectile);
            RefreshControlMode();
            PlayVolleySound(saria);
            Vector2 destination = Destination;
            Vector2 destinationMovement = hasDestination && previousCenterOnSaria == CenterOnSaria
                ? destination - previousDestination : Vector2.Zero;
            previousDestination = destination;
            previousCenterOnSaria = CenterOnSaria;
            hasDestination = true;
            Projectile.Center += destinationMovement;
            Projectile.Center = Main.player[Projectile.owner].Fairy().LinkCable || saria.FreeRoaming
                ? destination : Approach(Projectile.Center, destination);
            rotation = MathHelper.WrapAngle(rotation + 0.035f);
            orbitRotation = MathHelper.WrapAngle(orbitRotation + LocatorPellet.OrbitStep);
            if (hasIncoming)
            {
                incomingAge++;
                if (incomingAge > 18)
                    incomingCenter = Approach(incomingCenter + destinationMovement, Projectile.Center);
                if (incomingAge > 18 && Vector2.DistanceSquared(incomingCenter, Projectile.Center) < 16f * 16f
                    && Vector2.DistanceSquared(Projectile.Center, destination) < 24f * 24f)
                {
                    hasIncoming = false;
                    waitingForBatch = false;
                    for (int i = 0; i < count; i++)
                    {
                        LocatorPellet pellet = GetMember(i);
                        if (pellet != null) pellet.Incoming = false;
                    }
                    if (Authority) RequestOwnerSync();
                }
            }

            int incomingCount = 0, readyCount = 0;
            for (int i = count - 1; i >= 0; i--)
            {
                LocatorPellet pellet = GetMember(i);
                if (pellet == null)
                { if (Authority) { RemoveAt(i); RequestOwnerSync(); } continue; }
                if (!hasIncoming) pellet.Incoming = false;
                if (pellet.Incoming && hasIncoming) incomingCount++; else readyCount++;
            }
            int incomingSlot = 0, readySlot = 0;
            for (int i = 0; i < count; i++)
            {
                LocatorPellet pellet = GetMember(i);
                if (pellet == null) continue;
                bool incoming = pellet.Incoming && hasIncoming;
                int slot = incoming ? incomingSlot++ : readySlot++;
                int total = incoming ? incomingCount : readyCount;
                float radius = incoming
                    ? MathHelper.Lerp(incomingRadius, 44f, MathHelper.Clamp((incomingAge - 18) / 30f, 0f, 1f))
                        * MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp(incomingAge / 18f, 0f, 1f))
                    : IdleRadius;
                if (!incoming)
                {
                    pellet.CursorOrbit = !CenterOnSaria;
                    pellet.SetWaitingOrbit(saria, Projectile.Center, slot, total, orbitRotation);
                }
                else
                {
                    pellet.Projectile.Center = (incoming ? incomingCenter : Projectile.Center)
                        + (rotation + MathHelper.TwoPi * slot / Math.Max(1, total)).ToRotationVector2() * radius;
                    pellet.SetIncomingOrbit(saria, incomingCenter,
                        rotation + MathHelper.TwoPi * slot / Math.Max(1, total));
                }
                pellet.Projectile.velocity = Vector2.Zero;
            }
            if (!Authority) return;
            if (volleyRemaining == 0 && firing) EndVolley();
            if (count == 0) { firing = false; hasIncoming = false; noTargetTicks = 0; return; }
            Player owner = Main.player[Projectile.owner];
            bool idleLinkCable = owner.Fairy().LinkCable && (!firing || waitingForBatch);
            if (ShouldStow(owner, saria) || idleLinkCable
                || !HasLaunchTarget(firing))
            {
                if (hasIncoming) { noTargetTicks = 0; return; }
                if (++noTargetTicks == 1) RequestOwnerSync();
                if (noTargetTicks < NoTargetLingerTicks) return;
                RecallWaiting();
                return;
            }
            if (noTargetTicks > 0) { noTargetTicks = 0; RequestOwnerSync(); }
            if (!firing || waitingForBatch) return;
            // Shots fall due on a fixed schedule from the volley start (ShotsDue),
            // so more than 10 can leave in one tick; members that joined after the
            // volley began sit past volleyRemaining and wait for the next one.
            int due = ShotsDue(volleyTotal, volleyAge++);
            bool aimCursor = UsesCursorAim(Main.player[Projectile.owner]);
            while (volleyShots < due && volleyRemaining > 0)
            {
                bool shot = false;
                for (int i = 0; i < volleyRemaining; i++)
                {
                    LocatorPellet pellet = GetMember(i);
                    if (pellet == null || pellet.Incoming && hasIncoming) continue;
                    pellet.AssignPsychicVolley(volleySerial);
                    pellet.LaunchPsychic(aimCursor);
                    RemoveAt(i);
                    volleyShots++;
                    shot = true;
                    RequestOwnerSync();
                    PsychicAttackDiagnostics.RecordShot(count);
                    break;
                }
                if (!shot) break;
            }
            if (volleyRemaining == 0) EndVolley();
        }

        private void EndVolley()
        {
            firing = false;
            psychicNext = true;
            RequestOwnerSync();
        }

        private void PlayVolleySound(Saria saria)
        {
            if (Main.dedServ || volleySerial <= 0 || playedVolleySerial == volleySerial) return;
            playedVolleySerial = volleySerial;
            if (firing) SoundEngine.PlaySound(ReleaseSound, saria.Projectile.Center);
        }

        internal static Vector2 Approach(Vector2 center, Vector2 destination)
        {
            Vector2 offset = destination - center;
            float distance = offset.Length();
            if (distance <= 24f) return destination;
            return center + offset / distance * Math.Min(distance, Math.Max(24f, distance * 0.35f));
        }

        public override void Kill(int timeLeft)
        {
            if (!Authority) return;
            for (int i = 0; i < count; i++) GetMember(i)?.Projectile.Kill();
        }
        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(count); writer.Write(incomingAge);
            writer.Write(manual); writer.Write(initialized); writer.Write(firing);
            writer.Write(waitingForBatch); writer.Write(hasIncoming); writer.Write(psychicNext);
            writer.Write(incomingCenter.X); writer.Write(incomingCenter.Y);
            writer.Write(incomingRadius); writer.Write(rotation);
            for (int i = 0; i < count; i++) { writer.Write(identities[i]); writer.Write(barrierMade[i]); }
            writer.Write(noTargetTicks);
            writer.Write(volleySerial); writer.Write(volleyRemaining);
            writer.Write(volleyTotal); writer.Write(volleyAge); writer.Write(volleyShots);
            writer.Write(orbitRotation);
        }
        public override void ReceiveExtraAI(BinaryReader reader)
        {
            count = Math.Clamp(reader.ReadInt32(), 0, GroupCapacity);
            incomingAge = reader.ReadInt32();
            manual = reader.ReadBoolean(); initialized = reader.ReadBoolean(); firing = reader.ReadBoolean();
            waitingForBatch = reader.ReadBoolean(); hasIncoming = reader.ReadBoolean(); psychicNext = reader.ReadBoolean();
            incomingCenter = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            incomingRadius = reader.ReadSingle(); rotation = reader.ReadSingle();
            for (int i = 0; i < count; i++) { identities[i] = reader.ReadInt32(); barrierMade[i] = reader.ReadBoolean(); slots[i] = -1; }
            noTargetTicks = Math.Clamp(reader.ReadInt32(), 0, NoTargetLingerTicks);
            volleySerial = Math.Max(0, reader.ReadInt32());
            volleyRemaining = Math.Clamp(reader.ReadInt32(), 0, count);
            volleyTotal = Math.Clamp(reader.ReadInt32(), 0, GroupCapacity);
            volleyAge = Math.Max(0, reader.ReadInt32());
            volleyShots = Math.Clamp(reader.ReadInt32(), 0, GroupCapacity);
            orbitRotation = reader.ReadSingle();
            hasDestination = false;
        }
    }
}
