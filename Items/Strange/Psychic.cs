using System;
using System.IO;
using Microsoft.Xna.Framework;
using ReLogic.Utilities;
using SariaMod.Buffs;
using SariaMod.Diagnostics;
using SariaMod.Netcode;
using SariaMod.Performance;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed class Psychic : ModProjectile
    {
        internal const int FormationTicks = 12;
        internal const int HoldTicks = 72;
        internal const int ImplosionTicks = 12;
        internal const int BurstTick = FormationTicks + HoldTicks + ImplosionTicks;
        internal const float TargetRange = 2000f;
        internal const int DefaultDiameter = 48;
        internal const float AcquisitionRadius = DefaultDiameter * 0.5f + 18f;
        internal const float ManualAcquisitionRadius = 120f;
        internal const float FadeTicks = 28f;
        internal const string SoundPath = "SariaMod/Sounds/Psychic1";
        internal const string MissSoundPath = "SariaMod/Sounds/Psychup";
        // The sharp burst in the authored cue begins at 1.578 seconds. Sound
        // starts before age increments, so tick 96 lands at 95 / 60 seconds.
        internal const float SoundBurstSeconds = 1.578f;
        // Quieter, with a different pitch per cast (the user, 2026-11-01).
        // FNA plays a raised pitch faster, which would bring the burst early,
        // so a cast picks a start delay of 0 to CastSoundDelayMax ticks and the
        // pitch that lands its burst exactly where an undelayed cue's lands.
        // Only higher pitches for that reason: a lower one would land late. The
        // miss cue has no burst to meet and goes either way. Both are chosen
        // from the Psychic's identity, so Main.rand is not drawn.
        internal const float SoundVolume = 0.6f;
        internal const int CastSoundDelayMax = 12;
        internal const float MissPitchRange = 0.15f;
        private static readonly SoundStyle CastSound = new(SoundPath)
        {
            Volume = SoundVolume,
            MaxInstances = 4,
            SoundLimitBehavior = SoundLimitBehavior.IgnoreNew,
            PitchVariance = 0f
        };
        private static readonly SoundStyle MissSound = new(MissSoundPath)
            { Volume = SoundVolume, MaxInstances = 0, PitchVariance = 0f };
        private SlotId soundSlot = SlotId.Invalid;
        private int soundDelay = -1;
        private float soundPitch;
        private readonly PsychicVisuals visuals = new();
        private readonly bool[] hitEnemies = new bool[Main.maxNPCs];
        private bool[] visualizedHeads;
        private int age, targetType = -1, hitCount, targetBarriers;
        private bool primaryHit, burstResolved;
        private bool emptyCast;
        private bool targetLost;
        private bool manualCast, pelletsResolved;
        private int fadeStart = -1;
        private int sourceDamage = -1;
        private Vector2 targetSize = new(48f);
        internal int SariaIdentity => (int)Projectile.ai[1] - 1;
        internal bool HasBurst => burstResolved;
        internal int Age => age;
        internal Vector2 TargetSize => targetSize;
        internal bool IsEmptyCast => emptyCast;
        internal int FadeStart => fadeStart;
        internal int SourceDamage => Math.Max(0, sourceDamage);
        internal void SetManualCast()
        {
            manualCast = true;
            Projectile.netUpdate = true;
        }
        public override string Texture => "SariaMod/Items/Strange/Locator";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Psychic");
            ProjectileID.Sets.MinionShot[Type] = true;
            ProjectileID.Sets.TrailCacheLength[Type] = 8;
            ProjectileID.Sets.DrawScreenCheckFluff[Type] = 1600;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 48;
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = BurstTick + (int)FadeTicks + 4;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
            Projectile.DamageType = DamageClass.Summon;
            Projectile.netImportant = true;
        }

        // At most SoundLimit Psychic sounds (cast or miss) may start within
        // SoundWindow ticks of each other in the same area (centres within
        // SoundArea pixels, about a screen); Psychics elsewhere play their own
        // (the user, 2026-10-31). A Psychic over the limit plays silently.
        private const int SoundLimit = 2, SoundWindow = 10, SoundLog = 32;
        private const float SoundArea = 1000f;
        private static readonly uint[] soundTicks = new uint[SoundLog];
        private static readonly Vector2[] soundPositions = new Vector2[SoundLog];
        private static int soundCursor;

        private static bool AdmitSound(Vector2 position)
        {
            uint now = Main.GameUpdateCount;
            int nearby = 0;
            for (int i = 0; i < SoundLog; i++)
                if (soundTicks[i] != 0 && unchecked(now - soundTicks[i]) < SoundWindow
                    && Vector2.DistanceSquared(position, soundPositions[i]) < SoundArea * SoundArea) nearby++;
            if (nearby >= SoundLimit) return false;
            soundTicks[soundCursor] = Math.Max(1u, now);
            soundPositions[soundCursor] = position;
            soundCursor = (soundCursor + 1) % SoundLog;
            return true;
        }

        public override bool ShouldUpdatePosition() => false;
        public override void OnSpawn(IEntitySource source) => InitializeSourceDamage(Projectile.damage);

        private void InitializeSourceDamage(int damage)
        {
            sourceDamage = Math.Max(0, damage);
            Projectile.originalDamage = sourceDamage;
        }
        public override bool? CanCutTiles() => false;
        // Burst hit budget (the user, 2026-10-31): 100 Psychics bursting together
        // on 200 clustered enemies ran 20,000 enemy hits (each with its hit sound)
        // in one tick: 3.4 s, and 999 Psychics an 88 s tick. All bursts together
        // now run at most BurstHitBudget hits per tick; a burst over the budget
        // keeps hitting its remaining enemies on the next ticks. Each enemy is
        // still hit once per Psychic, and the pellets follow the last hit. A burst
        // still unfinished after BurstSpreadLimit ticks ends there.
        private const int BurstHitBudget = 200, BurstSpreadLimit = 600;
        private static int burstHits;
        private static uint burstHitTick = uint.MaxValue;
        private bool burstIncomplete;

        private static bool TakeBurstHit()
        {
            if (burstHitTick != Main.GameUpdateCount) { burstHitTick = Main.GameUpdateCount; burstHits = 0; }
            if (burstHits >= BurstHitBudget) return false;
            burstHits++;
            return true;
        }

        public override bool? CanDamage() => !emptyCast && age >= BurstTick && !burstResolved;
        public override bool? CanHitNPC(NPC target)
        {
            if (emptyCast || age < BurstTick || burstResolved || hitEnemies[target.whoAmI]
                || !target.CanBeChasedBy(Projectile)) return false;
            // tModLoader asks before the hitbox test; Psychic uses the default
            // rectangle test, so only touching enemies take from the budget.
            if (!Projectile.Hitbox.Intersects(target.Hitbox)) return false;
            if (TakeBurstHit()) return true;
            burstIncomplete = true;
            return false;
        }

        public override void AI()
        {
            using var timing = PsychicAttackDiagnostics.MeasureBody();
            if (sourceDamage < 0)
                InitializeSourceDamage(Projectile.originalDamage > 0 ? Projectile.originalDamage : Projectile.damage);
            Projectile.damage = Math.Max(1, sourceDamage * 4 / 6);
            Projectile.velocity = Vector2.Zero;
            if (age == 0)
            {
                int index = (int)Projectile.ai[0] - 1;
                if (index < 0 || index >= Main.maxNPCs || !Main.npc[index].CanBeChasedBy(Projectile))
                {
                    index = Main.myPlayer == Projectile.owner ? FindTargetAtCastPosition(Projectile.Center,
                        manualCast ? ManualAcquisitionRadius : AcquisitionRadius, manualCast) : -1;
                    Projectile.ai[0] = index + 1;
                }
                emptyCast = index < 0;
                targetType = emptyCast ? -1 : Main.npc[index].type;
                if (Main.myPlayer == Projectile.owner) Projectile.netUpdate = true;
                if (!Main.dedServ && AdmitSound(Projectile.Center)) ChooseSound();
            }
            if (soundDelay >= 0 && age >= soundDelay)
            {
                soundDelay = -1;
                soundSlot = SoundEngine.PlaySound((emptyCast ? MissSound : CastSound) with { Pitch = soundPitch },
                    Projectile.Center);
            }
            age++;
            int targetIndex = (int)Projectile.ai[0] - 1;
            NPC target = targetIndex >= 0 && targetIndex < Main.maxNPCs ? Main.npc[targetIndex] : null;
            if (!emptyCast && !targetLost && !burstResolved
                && (target == null || !target.active || target.type != targetType || target.life <= 0))
            {
                targetLost = true;
                Projectile.ai[0] = 0;
                if (Main.myPlayer == Projectile.owner) Projectile.netUpdate = true;
            }
            if (emptyCast)
            {
                targetSize = new Vector2(DefaultDiameter);
                Vector2 center = Projectile.Center;
                Projectile.width = Projectile.height = DefaultDiameter;
                Projectile.Center = center;
                if (fadeStart < 0 && age >= FormationTicks + HoldTicks) fadeStart = age;
                burstResolved = fadeStart >= 0;
                if (burstResolved) ResolveManualMiss();
                UpdateCastSound();
                visuals.Update(Projectile, age, targetSize);
                if (fadeStart >= 0 && age >= fadeStart + FadeTicks && Main.myPlayer == Projectile.owner)
                    Projectile.Kill();
                return;
            }
            if (!burstResolved && !targetLost)
            {
                Projectile.Center = target.Center;
                targetSize = target.Size;
                Vector2 center = Projectile.Center;
                Projectile.width = target.width + 12;
                Projectile.height = target.height + 12;
                Projectile.Center = center;
                if (age < BurstTick)
                    using (LocatorVisualDiagnostics.Measure(PerformanceCategory.PsychicLift))
                        LiftAffectedEnemies(target);
                // Barriers around the target add to the batch (the user,
                // 2026-11-01). Kept from the lift, so a target that dies first
                // still counts them. Marks are synced, so this works for every owner.
                if (Main.myPlayer == Projectile.owner && target.GetGlobalNPC<global::SariaMod.NPCs.PsychicFieldGlobalNPC>().Marks is PsychicFieldMarks marks)
                    targetBarriers = Math.Max(targetBarriers, marks.UsableCount(Main.player[Projectile.owner].team));
            }
            UpdateCastSound();
            if (age >= BurstTick && !burstResolved)
            {
                if (Main.myPlayer == Projectile.owner)
                {
                    Projectile.damage = Math.Max(1, sourceDamage * 4 / 6);
                    // With this tick's budget already used, the damage pass would
                    // only ask every mod about every NPC to be refused; wait instead.
                    burstIncomplete = burstHitTick == Main.GameUpdateCount && burstHits >= BurstHitBudget;
                    if (!burstIncomplete)
                    {
                        using var damageTiming = LocatorVisualDiagnostics.Measure(PerformanceCategory.PsychicBurstDamage);
                        Projectile.friendly = true;
                        Projectile.Damage();
                        Projectile.friendly = false;
                    }
                    if (burstIncomplete && age < BurstTick + BurstSpreadLimit)
                    {
                        // Over this tick's budget: stay until the burst is finished.
                        Projectile.timeLeft = Math.Max(Projectile.timeLeft, 2);
                        visuals.Update(Projectile, age, targetSize);
                        return;
                    }
                    using var batchTiming = LocatorVisualDiagnostics.Measure(PerformanceCategory.PsychicPelletBatch);
                    // A target that died before the burst still gives the batch
                    // (the user, 2026-11-01); it used to give none.
                    if (primaryHit || targetLost)
                    {
                        Saria saria = FindSaria(Projectile.owner, SariaIdentity);
                        PsychicPelletGroup group = saria?.GetOrCreatePsychicGroup(Projectile.Center);
                        int count = GetPelletCount(Main.player[Projectile.owner].Fairy().SariaUpgrade5,
                            Math.Max(1, hitCount) + targetBarriers);
                        group?.AddBatch(Projectile, count, targetSize);
                        pelletsResolved = true;
                    }
                    else ResolveManualMiss();
                    burstResolved = true;
                    Projectile.netUpdate = true;
                }
            }
            visuals.Update(Projectile, age, targetSize);
        }

        private void ChooseSound()
        {
            uint hash = unchecked((uint)Projectile.identity * 2654435761u ^ (uint)Projectile.owner * 2246822519u);
            hash ^= hash >> 15;
            hash = unchecked(hash * 2246822519u);
            hash ^= hash >> 13;
            if (emptyCast)
            {
                soundDelay = 0;
                soundPitch = ((hash >> 8) / 16777216f * 2f - 1f) * MissPitchRange;
                return;
            }
            // Pitch is a power of two of the playback rate. Started d ticks
            // late, the burst still lands at SoundBurstSeconds when the rate is
            // T / (T - d / 60).
            soundDelay = (int)(hash % (CastSoundDelayMax + 1));
            float burst = SoundBurstSeconds;
            soundPitch = MathF.Log2(burst / (burst - soundDelay / 60f));
        }

        internal float CastSoundVolume => emptyCast && fadeStart >= 0
            ? Math.Clamp(1f - (age - fadeStart) / 8f, 0f, 1f) : 1f;

        private void UpdateCastSound()
        {
            if (Main.dedServ || !SoundEngine.TryGetActiveSound(soundSlot, out ActiveSound sound)) return;
            sound.Position = Projectile.Center;
            sound.Volume = CastSoundVolume;
            if (sound.Volume <= 0f)
            {
                sound.Stop();
                soundSlot = SlotId.Invalid;
            }
        }

        private void ResolveManualMiss()
        {
            if (!manualCast || pelletsResolved || Main.myPlayer != Projectile.owner) return;
            Saria saria = FindSaria(Projectile.owner, SariaIdentity);
            PsychicPelletGroup group = saria?.GetOrCreatePsychicGroup(Projectile.Center);
            if (group == null) return;
            int produced = (int)Math.Max(0L, 3L - group.WaitingCount - saria.PsychicStoredPellets);
            group.AddBatch(Projectile, produced, targetSize);
            pelletsResolved = true;
            Projectile.netUpdate = true;
        }

        private static int FindTargetAtCastPosition(Vector2 center, float radius, bool preferHitbox)
        {
            int nearest = -1;
            float nearestDistance = float.MaxValue;
            float nearestCenterDistance = float.MaxValue;
            foreach (NPC npc in Main.npc)
            {
                if (npc == null || !npc.active || npc.life <= 0 || !npc.CanBeChasedBy()) continue;
                Vector2 closest = Vector2.Clamp(center, npc.position, npc.position + npc.Size);
                float edgeDistance = Vector2.DistanceSquared(center, closest);
                if (edgeDistance > radius * radius) continue;
                float centerDistance = Vector2.DistanceSquared(center, npc.Center);
                float distance = preferHitbox ? edgeDistance : centerDistance;
                if (distance < nearestDistance || distance == nearestDistance && centerDistance < nearestCenterDistance)
                { nearestDistance = distance; nearestCenterDistance = centerDistance; nearest = npc.whoAmI; }
            }
            return nearest;
        }

        private static readonly int[] liftCandidates = new int[Main.maxNPCs];

        private void LiftAffectedEnemies(NPC primary)
        {
            // Every machine requests the hold (PsychicEnemyMovement predicts it on
            // clients); only the owner spawns head echoes below.
            // Candidates come from the pellets' per-tick NPC grid (a superset of
            // the hitbox test below), in index order like the full scan; 999
            // Psychics each scanning all 200 NPCs every tick cost about 28 ms.
            Rectangle box = Projectile.Hitbox;
            int found = LocatorPelletFastPath.CollectTouchingNpcs(box.Left, box.Top, box.Right, box.Bottom, liftCandidates);
            int primaryIndex = primary.whoAmI;
            bool primaryListed = false;
            for (int i = 0; i < found; i++) if (liftCandidates[i] == primaryIndex) { primaryListed = true; break; }
            if (!primaryListed && found < liftCandidates.Length) liftCandidates[found++] = primaryIndex;
            Array.Sort(liftCandidates, 0, found);
            for (int c = 0; c < found; c++)
            {
                NPC npc = Main.npc[liftCandidates[c]];
                if (!npc.active || !npc.CanBeChasedBy(Projectile)) continue;
                if (npc != primary && !Projectile.Hitbox.Intersects(npc.Hitbox)) continue;
                PsychicEnemyMovement.Request(npc, Projectile.damage, Projectile.ArmorPenetration);
                if (Main.myPlayer != Projectile.owner) continue;
                NPC head = NpcFrozenController.FindLeader(npc);
                if (head == null || ReferenceEquals(head, npc)) continue;
                visualizedHeads ??= new bool[Main.maxNPCs];
                if (visualizedHeads[head.whoAmI]) continue;
                int index = Projectile.NewProjectile(Projectile.GetSource_FromThis(), head.Center, Vector2.Zero,
                    ModContent.ProjectileType<PsychicHeadEcho>(), 0, 0f, Projectile.owner,
                    head.whoAmI + 1, Projectile.identity + 1);
                if ((uint)index < Main.maxProjectiles && Main.projectile[index].ModProjectile is PsychicHeadEcho)
                    visualizedHeads[head.whoAmI] = true;
            }
        }

        internal static int GetPelletCount(bool upgraded, int enemiesHit)
            => Math.Clamp((upgraded ? 5 : 3) + Math.Max(0, enemiesHit - 1), 0, PsychicPelletGroup.MaximumPellets);

        public override void OnHitNPC(NPC target, int damage, float knockback, bool crit)
        {
            if (hitEnemies[target.whoAmI]) return;
            hitEnemies[target.whoAmI] = true;
            hitCount++;
            primaryHit |= target.whoAmI == (int)Projectile.ai[0] - 1;
            NPC head = NpcFrozenController.FindLeader(target) ?? target;
            float fraction = PsychicEnemyMovement.DamageFraction(target, Projectile.damage, Projectile.ArmorPenetration);
            ApplyStatus(head, fraction > (head.boss ? .5f : .25f));
            Main.player[Projectile.owner].Fairy().AwardSariaXp(1);
        }

        internal static void ApplyDebuffs(NPC target)
            => ApplyStatus(target, true);

        private static void ApplyStatus(NPC target, bool hover)
        {
            target.buffImmune[BuffID.Slow] = false;
            target.buffImmune[BuffID.Confused] = false;
            target.AddBuff(BuffID.Slow, 300);
            target.AddBuff(BuffID.Confused, 300);
            if (hover)
            {
                target.buffImmune[ModContent.BuffType<SariaCurse2>()] = false;
                target.AddBuff(ModContent.BuffType<SariaCurse2>(), 50);
            }
        }

        internal static bool IsCurrentProjectile(Projectile projectile, int owner, int identity)
            => projectile != null && projectile.active && projectile.owner == owner && projectile.identity == identity
                && Main.projectile.IndexInRange(projectile.whoAmI)
                && ReferenceEquals(Main.projectile[projectile.whoAmI], projectile);

        internal static Saria FindSaria(int owner, int identity, ref Saria cached)
        {
            if (cached != null && IsCurrentProjectile(cached.Projectile, owner, identity)
                && ReferenceEquals(cached.Projectile.ModProjectile, cached)) return cached;
            return cached = FindSaria(owner, identity);
        }

        internal static Saria FindSaria(int owner, int identity)
        {
            foreach (Projectile candidate in Main.projectile)
                if (candidate.active && candidate.owner == owner && candidate.identity == identity
                    && candidate.ModProjectile is Saria saria) return saria;
            return null;
        }

        internal static Rectangle GetMaximumAttackView()
        {
            Vector2 halfScreen = new Vector2(Main.screenWidth, Main.screenHeight) * 0.5f;
            Vector2 center = Main.screenPosition + halfScreen;
            // Native zoom is ForcedMinimumZoom * GameZoomTarget. Ignore the
            // adjustable factor so zooming in does not shorten activation range.
            Vector2 halfView = halfScreen / Math.Max(1f, Main.ForcedMinimumZoom);
            int left = (int)Math.Floor(center.X - halfView.X);
            int top = (int)Math.Floor(center.Y - halfView.Y);
            return new Rectangle(left, top, (int)Math.Ceiling(center.X + halfView.X) - left,
                (int)Math.Ceiling(center.Y + halfView.Y) - top);
        }

        internal static bool IsWithinAttackView(Player owner, Vector2 position)
            => owner.whoAmI != Main.myPlayer || Main.netMode == NetmodeID.Server
                || GetMaximumAttackView().Contains(position.ToPoint());

        internal static int FindCastTarget(Player owner, Vector2 origin)
        {
            int target = FindTarget(owner, origin);
            if (target < 0) return target;
            // Resolve only the selected enemy's family. Pellet aiming retains
            // FindTarget, and manual casts retain their chosen cast position.
            NPC head = NpcFrozenController.FindLeader(Main.npc[target]);
            if (head == null || head.whoAmI == target || !head.CanBeChasedBy()
                || Vector2.DistanceSquared(origin, head.Center) > TargetRange * TargetRange)
                return target;
            bool checkView = owner.whoAmI == Main.myPlayer && Main.netMode != NetmodeID.Server && !DefendsHerself(owner);
            return !checkView || GetMaximumAttackView().Intersects(head.Hitbox) ? head.whoAmI : target;
        }

        // On guard or left behind she fights where her owner may not be looking, and not where they point.
        private static bool DefendsHerself(Player owner) => owner.Fairy().TryGetOwnedSaria(out Saria saria, out _) && saria.AttacksOnHerOwn;

        internal static int FindTarget(Player owner, Vector2 origin)
        {
            bool defends = DefendsHerself(owner);
            bool checkView = owner.whoAmI == Main.myPlayer && Main.netMode != NetmodeID.Server && !defends;
            Rectangle view = GetMaximumAttackView();
            bool Eligible(NPC npc) => npc != null && npc.active && npc.life > 0 && npc.CanBeChasedBy()
                && Vector2.DistanceSquared(origin, npc.Center) <= TargetRange * TargetRange
                && (!checkView || view.Intersects(npc.Hitbox));
            bool automaticLinkCable = owner.Fairy().LinkCable && !owner.Fairy().LinkCableControlActive;
            if (!automaticLinkCable && owner.HasMinionAttackTargetNPC && Main.npc.IndexInRange(owner.MinionAttackTargetNPC)
                && Eligible(Main.npc[owner.MinionAttackTargetNPC])) return owner.MinionAttackTargetNPC;
            Vector2 cursor = !automaticLinkCable && !defends && SariaCursorNetworking.TryGetCursor(owner.whoAmI, out Vector2 position)
                ? position : origin;
            int result = -1;
            float closest = float.MaxValue;
            foreach (NPC npc in Main.npc)
            {
                if (!Eligible(npc)) continue;
                float distance = Vector2.DistanceSquared(cursor, npc.Center);
                if (distance < closest) { closest = distance; result = npc.whoAmI; }
            }
            return result;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(age); writer.Write(targetType); writer.Write(burstResolved);
            writer.Write(targetSize.X); writer.Write(targetSize.Y);
            writer.Write(emptyCast); writer.Write(fadeStart);
            writer.Write(sourceDamage);
            writer.Write(manualCast); writer.Write(pelletsResolved);
            writer.Write(targetLost);
        }
        public override void ReceiveExtraAI(BinaryReader reader)
        {
            age = reader.ReadInt32(); targetType = reader.ReadInt32(); burstResolved = reader.ReadBoolean();
            targetSize = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            emptyCast = reader.ReadBoolean(); fadeStart = reader.ReadInt32();
            sourceDamage = reader.ReadInt32();
            manualCast = reader.ReadBoolean(); pelletsResolved = reader.ReadBoolean();
            targetLost = reader.ReadBoolean();
            if (sourceDamage >= 0) Projectile.originalDamage = sourceDamage;
        }
        public override bool PreDraw(ref Color lightColor) { visuals.Draw(Projectile, age, targetSize); return false; }
        public override void Kill(int timeLeft)
        {
            visuals.Clear();
            if ((emptyCast || age < BurstTick) && !Main.dedServ
                && SoundEngine.TryGetActiveSound(soundSlot, out ActiveSound sound)) sound.Stop();
            soundSlot = SlotId.Invalid;
        }
    }
}
