using System;
using System.IO;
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
    public partial class LocatorPellet
    {
        private const float MinimumPsychicFlightDistance = 1200f;
        private const float PsychicAimOvershoot = 800f;

        // Zero retains the charged field's existing pellet behavior.
        private byte psychicPhase;
        private int psychicDamage = -1;
        private int sariaIdentity = -1, groupIdentity = -1, flightAge, recallFade, hitCount;
        private int volleySerial;
        private bool incoming, recovered;
        private Saria cachedSaria;
        private PsychicPelletGroup cachedGroup;
        private bool playedLaunch;
        private Vector2 flightDirection;
        private float flightDistance, flightDistanceLimit = Psychic.TargetRange * 2f + PsychicAimOvershoot;
        private Vector2 previousRecallDestination;
        private bool hasRecallDestination, previousRecallCenterOnSaria;
        private readonly LocatorShimmerVisuals tailVisuals = new() { DrawRings = false, DrawCore = false };
        internal bool IsPsychicWaiting => psychicPhase == 1;
        internal int PsychicBaselineDamage => Math.Max(1, psychicDamage);
        internal int GroupIdentity => groupIdentity;
        internal bool Incoming { get => incoming; set => incoming = value; }
        internal bool IsPsychicPellet => psychicPhase != 0;
        internal void AssignPsychicVolley(int serial) => volleySerial = serial;
        public override bool ShouldUpdatePosition() => !ExtraRecalling && (psychicPhase == 0 || psychicPhase == 2);
        public override bool? CanDamage()
        {
            bool? result = ExtraRecalling || (IsGoverned && Main.netMode == NetmodeID.MultiplayerClient && !PelletAcknowledged)
                ? false : psychicPhase == 0 ? null : psychicPhase == 2;
            if (result == false) return result;
            // A harmless pellet, or one with no NPC anywhere within reach this
            // update, skips Terraria's per-NPC damage checks. PvP owners keep
            // the full checks so player hits are unaffected.
            if (psychicPhase == 0 && !Projectile.friendly) return false;
            if ((uint)Projectile.owner < Main.maxPlayers && Main.player[Projectile.owner].hostile) return result;
            if (!LocatorPelletFastPath.MayReachNpc(Projectile)) return false;
            // Aggressive mode (permanent since 2026-10-31; it was already the
            // default): only a pellet whose hitbox, grown by a safety margin,
            // overlaps an NPC hitbox runs the native checks.
            if (!LocatorPelletFastPath.TouchesNpc(Projectile)) return false;
            return result;
        }

        internal void InitializePsychic(int saria, int group)
        {
            sariaIdentity = saria;
            groupIdentity = group;
            psychicPhase = 1;
            incoming = true;
            psychicDamage = Math.Max(1, Projectile.damage);
            Projectile.originalDamage = psychicDamage;
            Projectile.DamageType = DamageClass.Summon;
            Projectile.friendly = false;
            Projectile.penetrate = -1;
            Projectile.localNPCHitCooldown = -1;
            Projectile.timeLeft = PelletLifetime;
            Projectile.netUpdate = true;
        }

        internal void LaunchPsychic(bool manual)
        {
            if (Main.myPlayer != Projectile.owner) return;
            Player owner = Main.player[Projectile.owner];
            Saria saria = Psychic.FindSaria(Projectile.owner, sariaIdentity, ref cachedSaria);
            Vector2 aim;
            if (manual && SariaCursorNetworking.TryGetCursor(Projectile.owner, out Vector2 cursor)) aim = cursor;
            else
            {
                int target = Psychic.FindTarget(owner, saria?.Projectile.Center ?? owner.Center);
                if (target < 0) { BeginRecall(); return; }
                aim = Main.npc[target].Center;
            }
            flightDirection = (aim - Projectile.Center).SafeNormalize(Vector2.UnitX * owner.direction);
            flightDistance = 0f;
            flightDistanceLimit = Math.Max(MinimumPsychicFlightDistance,
                Math.Min(Psychic.TargetRange * 2f, Vector2.Distance(Projectile.Center, aim)) + PsychicAimOvershoot);
            Projectile.velocity = flightDirection * 6f;
            psychicPhase = 2;
            EndWaitingOrbit();
            incoming = false;
            flightAge = 0;
            Projectile.timeLeft = PelletLifetime;
            Projectile.friendly = true;
            Projectile.netUpdate = true;
            PlayLaunch();
        }

        internal PsychicPelletGroup FindAssignedGroup()
        {
            if (cachedGroup != null && Psychic.IsCurrentProjectile(cachedGroup.Projectile, Projectile.owner, groupIdentity)
                && ReferenceEquals(cachedGroup.Projectile.ModProjectile, cachedGroup)) return cachedGroup;
            cachedGroup = null;
            foreach (Projectile candidate in Main.projectile)
                if (candidate.active && candidate.owner == Projectile.owner && candidate.identity == groupIdentity
                    && candidate.ModProjectile is PsychicPelletGroup group) { cachedGroup = group; break; }
            return cachedGroup;
        }

        private void PlayLaunch()
        {
            if (playedLaunch || Main.dedServ) return;
            playedLaunch = true;
            if (!LocatorPelletFastPath.AdmitSound(LocatorPelletFastPath.LaunchSound)) return;
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorPelletStartupSound);
            using var playback = LocatorPelletSoundPlayback.Begin();
            SoundEngine.PlaySound(SoundID.DD2_SkyDragonsFuryShot, Projectile.Center);
        }

        internal void BeginRecall()
        {
            if (Main.myPlayer != Projectile.owner || psychicPhase >= 3 || hitCount > 0) return;
            psychicPhase = 3;
            EndWaitingOrbit();
            incoming = false;
            Projectile.friendly = false;
            Projectile.velocity = Vector2.Zero;
            hasRecallDestination = false;
            Projectile.timeLeft = PelletLifetime;
            Projectile.netUpdate = true;
        }

        private void UpdatePsychic()
        {
            if (psychicDamage < 0) psychicDamage = Math.Max(1, Projectile.originalDamage);
            Projectile.damage = psychicDamage;
            Projectile.scale = 0.5f;
            Saria saria = Psychic.FindSaria(Projectile.owner, sariaIdentity, ref cachedSaria);
            if (saria == null)
            { if (Main.myPlayer == Projectile.owner) Projectile.Kill(); return; }
            Projectile.friendly = psychicPhase == 2;
            if (psychicPhase == 1)
            {
                Projectile.timeLeft = PelletLifetime;
                bool groupPresent = FindAssignedGroup() != null;
                if (!groupPresent && Main.myPlayer == Projectile.owner) BeginRecall();
            }
            else if (psychicPhase == 2)
            {
                PlayLaunch();
                flightAge++;
                if (hitCount == 0)
                {
                    Projectile.velocity = flightDirection * Math.Min(70f, 6f + flightAge * 0.75f);
                    flightDistance += Projectile.velocity.Length();
                    if (Main.myPlayer == Projectile.owner && (flightDistance >= flightDistanceLimit
                        || flightAge >= 120 || Projectile.timeLeft <= 60))
                        BeginRecall();
                }
                else
                {
                    Projectile.velocity *= 0.98f;
                    Projectile.velocity.Y = Math.Min(16f, Projectile.velocity.Y + 0.1f);
                }
                Projectile.rotation = Projectile.velocity.ToRotation();
            }
            else if (Projectile.numUpdates == 0)
            {
                Projectile.timeLeft = PelletLifetime;
                PsychicPelletGroup group = saria.FindPsychicGroup();
                Vector2 destination = group?.RecallDestination
                    ?? PsychicPelletGroup.GetDestination(Main.player[Projectile.owner], saria.Projectile.Center);
                Player owner = Main.player[Projectile.owner];
                bool centerOnSaria = group?.CenterOnSaria ?? (PsychicPelletGroup.ShouldStow(owner)
                    || owner.Fairy().LinkCable || PsychicPelletGroup.IsManual(owner));
                if (hasRecallDestination && previousRecallCenterOnSaria == centerOnSaria)
                    Projectile.Center += destination - previousRecallDestination;
                previousRecallDestination = destination;
                previousRecallCenterOnSaria = centerOnSaria;
                hasRecallDestination = true;
                bool waitingForVolley = group != null && group.Projectile.identity == groupIdentity
                    && group.HoldsRecovery(volleySerial);
                Vector2 arrival = waitingForVolley ? destination
                    + ((float)(Main.GameUpdateCount % 1800) * 0.035f + Projectile.identity * 2.39996f).ToRotationVector2() * 44f
                    : destination;
                Projectile.Center = PsychicPelletGroup.Approach(Projectile.Center, arrival);
                if (!waitingForVolley && Vector2.DistanceSquared(Projectile.Center, destination) < 8f * 8f)
                {
                    recallFade++;
                    Projectile.scale *= MathHelper.Clamp(1f - recallFade / 12f, 0f, 1f);
                    Projectile.alpha = Math.Clamp(recallFade * 255 / 12, 0, 255);
                    if (recallFade == 1 && !Main.dedServ)
                    {
                        if (LocatorPelletFastPath.AdmitSound(LocatorPelletFastPath.RecallSound))
                            SoundEngine.PlaySound(SoundID.Item86, Projectile.Center);
                        if (LocatorPelletFastPath.NearView(Projectile, LocatorPelletFastPath.EmissionMargin))
                            PsychicShimmerDust.SpawnSetupFlash(Projectile.Center, 12f, 5);
                    }
                    if (recallFade >= 12 && Main.myPlayer == Projectile.owner && !recovered)
                    {
                        recovered = true;
                        saria.PsychicStoredPellets = PsychicFieldRules.AddStoredPower(saria.PsychicStoredPellets,
                            1, PsychicFieldSystem.CountOwnedFields(Projectile.owner));
                        if (group != null) group.Projectile.netUpdate = true;
                        PsychicAttackDiagnostics.RecordRecovery(saria.PsychicStoredPellets);
                        Projectile.Kill();
                    }
                }
            }
            UpdateOrbitTrail();
            if (!orbitWaiting) tailVisuals.Update(Projectile);
        }

        private void HitPsychic(NPC target)
        {
            Player owner = Main.player[Projectile.owner];
            Psychic.ApplyDebuffs(target);
            if (!Main.dedServ && LocatorPelletFastPath.AdmitSound(LocatorPelletFastPath.HitSound))
                SoundEngine.PlaySound(hitCount == 0 ? SoundID.DD2_WitherBeastDeath
                    : new SoundStyle(hitCount == 1 ? "SariaMod/Sounds/AttackHit" : "SariaMod/Sounds/CriticalHit"), Projectile.Center);
            hitCount++;
            if (Main.myPlayer == Projectile.owner)
            {
                owner.Fairy().AwardSariaXp(1);
                Projectile.NewProjectile(Projectile.GetSource_FromThis(), target.Center, Projectile.velocity,
                    ModContent.ProjectileType<LocatorHitVisual>(), 0, 0f, Projectile.owner);
                if (owner.HasBuff(ModContent.BuffType<Buffs.Overcharged>()) && owner.statMana >= 3)
                {
                    owner.statMana -= 3;
                    owner.manaRegenDelay = 30;
                    Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.Center,
                        Vector2.One.RotatedByRandom(MathHelper.TwoPi) * 4f,
                        ModContent.ProjectileType<LocatorSmall>(), Projectile.damage, 0f,
                        Projectile.owner, owner.whoAmI, Projectile.whoAmI);
                }
                if (owner.HasBuff(ModContent.BuffType<Buffs.StatLower>()))
                {
                    for (int i = 0; i < 3; i++)
                        global::SariaMod.Gores.LocatorShard.Spawn(Projectile.GetSource_FromThis(),
                            Projectile.Center, Vector2.One.RotatedByRandom(MathHelper.TwoPi) * 4f, Projectile.owner);
                    Projectile.Kill();
                }
                Projectile.netUpdate = true;
            }
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(psychicPhase); writer.Write(sariaIdentity); writer.Write(groupIdentity);
            writer.Write(incoming); writer.Write(flightAge); writer.Write(recallFade); writer.Write(hitCount);
            writer.Write(flightDirection.X); writer.Write(flightDirection.Y);
            writer.Write(psychicDamage);
            writer.Write(flightDistance); writer.Write(flightDistanceLimit);
            writer.Write(volleySerial);
            writer.Write(orbitAssigned); writer.Write(orbitPlane); writer.Write(orbitOffset);
            WriteAccount(writer);
        }
        public override void ReceiveExtraAI(BinaryReader reader)
        {
            psychicPhase = reader.ReadByte(); sariaIdentity = reader.ReadInt32(); groupIdentity = reader.ReadInt32();
            incoming = reader.ReadBoolean(); flightAge = reader.ReadInt32(); recallFade = reader.ReadInt32(); hitCount = reader.ReadInt32();
            flightDirection = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            psychicDamage = reader.ReadInt32();
            flightDistance = reader.ReadSingle(); flightDistanceLimit = reader.ReadSingle();
            volleySerial = Math.Max(0, reader.ReadInt32());
            orbitAssigned = reader.ReadBoolean(); orbitPlane = Math.Clamp(reader.ReadInt32(), 0, MaximumOrbitPlane); orbitOffset = reader.ReadSingle();
            hasRecallDestination = false;
            if (psychicPhase != 0)
            {
                Projectile.penetrate = -1;
                Projectile.localNPCHitCooldown = -1;
                Projectile.friendly = psychicPhase == 2;
                psychicDamage = Math.Max(1, psychicDamage);
                Projectile.damage = Projectile.originalDamage = psychicDamage;
                Projectile.DamageType = DamageClass.Summon;
            }
            ReadAccount(reader);
        }
        public override void Kill(int timeLeft)
        {
            ClearOrbitTrail();
            FinishExtra(false);
            tailVisuals.Clear();
        }
    }
}
