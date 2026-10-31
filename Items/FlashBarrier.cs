using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Items.Amber;
using SariaMod.Items.Amethyst;
using SariaMod.Items.Bands;
using SariaMod.Items.Emerald;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Topaz;
using SariaMod.Items.zPearls;
using SariaMod.Items.zTalking;
using Terraria.Localization;
using System;
using Terraria.Map;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod;
using ReLogic.Utilities;
namespace SariaMod.Items
{
    public partial class FlashBarrier : CircularHitboxProjectile
    {
        internal const float BarrierDiameter = 260f;
        internal const int CoreDiameter = 88;
        internal const int ExpandedTicks = 250;
        internal const int ReflectionTrailTicks = 240;
        private const int SetupShimmerTicks = 36;
        private const int SetupVisualTicks = SetupShimmerTicks + PsychicShimmerDust.Lifetime * 2;
        private const int SetupFinishTick = SetupVisualTicks - PsychicShimmerDust.FrameTicks * 3;
        private int setupShimmerTick;
        private int visualPhase = -2;
        private uint visualRevision;
        private int visualRemainingTicks;
        private PsychicShimmerDust.PatternHandle shimmerPattern = PsychicShimmerDust.CreatePatternHandle();
        private PsychicShimmerDust.PatternHandle finishPattern;
        private int finishShimmerTick;
        private bool finishShimmerStarted;
        private float finishShimmerRadius;
        private SlotId sweepSoundSlot = SlotId.Invalid;
        private int sweepSoundPhase;
        private float sweepSoundGain;
        private static bool lastSoundFocus = true;
        private const int ImpactSideCount = 8;
        private readonly ushort[] impactSequences = new ushort[ImpactSideCount];
        private readonly ushort[] displayedImpactSequences = new ushort[ImpactSideCount];
        private readonly bool[] knownImpactSequences = new bool[ImpactSideCount];
        private readonly float[] impactAngles = new float[ImpactSideCount];
        private readonly float[] impactRadii = new float[ImpactSideCount];
        // ai[0]: zero = ready core, positive = expanded ticks, negative = recharge.
        private bool IsFinishing => Projectile.ai[0] < 0f
            && (Projectile.ai[1] < 0f
                ? Projectile.ai[0] >= -PsychicShimmerDust.FinishDuration - 1
                : networkPhase == -1 && networkPhaseAge < PsychicShimmerDust.FinishDuration);
        internal bool IsProtecting => Projectile.ai[0] >= 0f || IsFinishing;

        public override void Load() => Main.OnPostDraw += RefreshSoundFocus;

        public override void Unload() => Main.OnPostDraw -= RefreshSoundFocus;

        private static void RefreshSoundFocus(GameTime gameTime)
        {
            if (Main.dedServ || lastSoundFocus == Main.hasFocus) return;
            lastSoundFocus = Main.hasFocus;
            // Draw continues during auto-pause, so an existing loop also stops
            // and resumes when gameplay updates are suspended by focus loss.
            foreach (Projectile projectile in Main.projectile)
                if (projectile.active && projectile.ModProjectile is FlashBarrier barrier)
                    barrier.RefreshSweepSound();
        }

        protected override float GetCircularHitboxDiameter()
        {
            return Math.Min(Projectile.width, Projectile.height);
        }

        internal static bool Intersects(Projectile barrier, Rectangle targetHitbox)
        {
            if (barrier.ai[0] < 0f
                && (barrier.ModProjectile is not FlashBarrier flashBarrier || !flashBarrier.IsProtecting))
                return false;
            float diameter = Math.Min(barrier.width, barrier.height);
            float radius = CircularHitboxUtility.GetRadius(diameter, barrier.scale);
            return CircularHitboxUtility.Intersects(barrier.Center, targetHitbox, radius);
        }

        private void UpdateSetupShimmer()
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server)
                return;

            if (setupShimmerTick < SetupVisualTicks)
            {
                bool coreSetup = Projectile.ai[0] == 0f && Projectile.ai[1] >= 0f;
                if ((Projectile.ai[0] == 0f || Projectile.ai[1] < 0f)
                    && (!coreSetup || setupShimmerTick < SetupFinishTick))
                    UpdateSweepSound(1, setupShimmerTick, SetupVisualTicks);
                if (coreSetup && setupShimmerTick == SetupFinishTick)
                {
                    PsychicShimmerDust.SpawnSetupFlash(Projectile.Center, GetCircularHitboxRadius());
                    FinishSweepSound(0.15f);
                }
                setupShimmerTick++;
            }
            else if (sweepSoundPhase == 1)
                StopSweepSound();

            float setupProgress = setupShimmerTick / (float)SetupShimmerTicks;
            PsychicShimmerDust.UpdatePattern(
                shimmerPattern,
                Projectile.Center,
                GetCircularHitboxRadius(),
                setupProgress,
                (Projectile.ai[0] == 0f && setupShimmerTick < SetupVisualTicks) || Projectile.ai[1] < 0f);
        }

        private void UpdateImpactShimmer()
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server) return;
            PsychicShimmerDust.InitializePattern(shimmerPattern, GetCircularHitboxRadius());
            for (int side = 0; side < ImpactSideCount; side++)
            {
                if (impactSequences[side] == displayedImpactSequences[side]) continue;
                displayedImpactSequences[side] = impactSequences[side];
                Vector2 direction = impactAngles[side].ToRotationVector2();
                PsychicShimmerDust.ReactivateSide(shimmerPattern, impactRadii[side], direction);
                PsychicShimmerDust.SpawnImpactScatter(Projectile.Center + direction * impactRadii[side], direction);
                SoundEngine.PlaySound(SoundID.Item4 with { Volume = 0.4f, Pitch = 0.25f },
                    Projectile.Center + direction * impactRadii[side]);
            }
        }

        private void PlayStartupMagic()
        {
            if (!Main.dedServ && Main.netMode != NetmodeID.Server)
                SoundEngine.PlaySound(SoundID.Item4 with { Volume = 0.35f, Pitch = 0.15f }, Projectile.Center);
        }

        private void FinishSweepSound(float pitch)
        {
            StopSweepSound();
            if (!Main.dedServ && Main.netMode != NetmodeID.Server)
                SoundEngine.PlaySound(SoundID.Item4 with { Volume = 0.35f, Pitch = pitch }, Projectile.Center);
        }

        private void UpdateSweepSound(int phase, int tick, int duration)
        {
            if (sweepSoundPhase != phase)
            {
                StopSweepSound();
                sweepSoundPhase = phase;
            }
            // Opening/closing hold their level until the final cue, matching
            // transformation's immediate stop. Guarding keeps its soft edges.
            sweepSoundGain = MathHelper.Clamp((phase == 2 ? Math.Min(tick + 1, duration - tick) : tick + 1) / 6f, 0f, 1f);
            RefreshSweepSound();
        }

        private void RefreshSweepSound()
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu || !Main.hasFocus)
            {
                StopSweepPlayback();
                return;
            }
            if (sweepSoundPhase == 0) return;
            // A loop can be stopped or discarded without a phase transition
            // (focus changes, sound limits, or a device reset). Recover it.
            if (!SoundEngine.TryGetActiveSound(sweepSoundSlot, out ActiveSound active) || !active.IsPlaying)
            {
                StopSweepPlayback();
                sweepSoundSlot = SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/FlashBarrierLoop")
                {
                    // The separate asset path isolates transformation/teleport;
                    // this identifier also separates individual barriers.
                    Identifier = $"SariaMod:FlashBarrierSweep:{Projectile.owner}:{Projectile.identity}",
                    IsLooped = true,
                    PlayOnlyIfFocused = true,
                    MaxInstances = 1,
                    Volume = sweepSoundPhase == 2 ? 0.22f : 0.3f,
                    Pitch = sweepSoundPhase == 1 ? 0.15f : sweepSoundPhase == 2 ? 0f : -0.15f
                }, Projectile.Center);
            }
            if (SoundEngine.TryGetActiveSound(sweepSoundSlot, out active))
            {
                active.Position = Projectile.Center;
                active.Volume = sweepSoundGain;
            }
        }

        private void StopSweepPlayback()
        {
            if (SoundEngine.TryGetActiveSound(sweepSoundSlot, out ActiveSound active)) active.Stop();
            sweepSoundSlot = SlotId.Invalid;
        }

        private void StopSweepSound()
        {
            StopSweepPlayback();
            sweepSoundPhase = 0;
        }

        private void BeginFinishShimmer()
        {
            if (finishShimmerStarted || Main.dedServ || Main.netMode == NetmodeID.Server) return;
            finishShimmerStarted = true;
            finishShimmerTick = 0;
            finishShimmerRadius = CircularHitboxUtility.GetRadius(BarrierDiameter, Projectile.scale);
            // Carry the actual hit particles into the closing fill. Replacing
            // the pattern here made them disappear before the rest appeared.
            finishPattern = shimmerPattern;
            shimmerPattern = PsychicShimmerDust.CreatePatternHandle();
            // The staff preview may have spent both setup emissions already.
            // Closing gets its own fill budget while retaining live hit cells.
            if (finishPattern.Emissions != null)
                Array.Clear(finishPattern.Emissions, 0, finishPattern.Emissions.Length);
        }

        private void UpdateFinishShimmer()
        {
            if (finishPattern == null) return;
            if (finishShimmerTick < PsychicShimmerDust.FinishFillTicks)
                UpdateSweepSound(-1, finishShimmerTick, PsychicShimmerDust.FinishFillTicks);
            else if (sweepSoundPhase == -1)
                StopSweepSound();
            if (finishShimmerTick == PsychicShimmerDust.FinishFillTicks)
            {
                FinishSweepSound(-0.15f);
            }
            PsychicShimmerDust.UpdateFinishPattern(finishPattern, Projectile.Center, finishShimmerRadius, finishShimmerTick++);
            if (finishShimmerTick > PsychicShimmerDust.FinishDuration) finishPattern = null;
        }

        internal static int GetImpactSide(Vector2 offset, Vector2 incomingVelocity)
        {
            Vector2 direction = offset.LengthSquared() > 0.001f ? offset : -incomingVelocity;
            if (direction.LengthSquared() <= 0.001f) direction = Vector2.UnitX;
            int side = (int)MathF.Round(direction.ToRotation() * ImpactSideCount / MathHelper.TwoPi);
            return (side + ImpactSideCount) % ImpactSideCount;
        }

        internal void OnProjectileReflection(Vector2 hitCenter, Vector2 incomingVelocity)
        {
            if (Projectile.ai[0] < 0f || Main.netMode == NetmodeID.MultiplayerClient) return;
            // Capture the contacted surface before the core expands. The first
            // effect starts at that contact, not at the barrier's center.
            Vector2 offset = hitCenter - Projectile.Center;
            Vector2 direction = (offset.LengthSquared() > 0.001f ? offset : -incomingVelocity).SafeNormalize(Vector2.UnitX);
            float hitRadius = GetCircularHitboxRadius();
            if (Projectile.ai[0] == 0f)
                OnReflection();
            int side = GetImpactSide(offset, incomingVelocity);
            impactSequences[side] = unchecked((ushort)(impactSequences[side] + 1));
            impactAngles[side] = direction.ToRotation();
            impactRadii[side] = hitRadius;
            knownImpactSequences[side] = true;
            Projectile.netUpdate = true;
            networkDirty = true;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            SendLifecycle(writer);
            for (int side = 0; side < ImpactSideCount; side++)
            {
                writer.Write(impactSequences[side]);
                writer.Write(impactAngles[side]);
                writer.Write(impactRadii[side]);
            }
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            bool accept = ReceiveLifecycle(reader);
            for (int side = 0; side < ImpactSideCount; side++)
            {
                ushort received = reader.ReadUInt16();
                float angle = reader.ReadSingle();
                float radius = reader.ReadSingle();
                ushort delta = unchecked((ushort)(received - impactSequences[side]));
                // Do not replay an owner's event when it is echoed by the
                // server, and ignore older counters arriving out of order.
                if (accept && (!knownImpactSequences[side] || (delta > 0 && delta < 32768)))
                {
                    impactSequences[side] = received;
                    impactAngles[side] = float.IsFinite(angle) ? angle : 0f;
                    impactRadii[side] = float.IsFinite(radius) ? MathHelper.Clamp(radius, 0f, BarrierDiameter) : 0f;
                }
                if (accept) knownImpactSequences[side] = true;
            }
        }

        internal static bool IsSettingUpFor(Projectile saria)
        {
            if (saria == null || !saria.active || Main.gameMenu)
                return false;

            int barrierType = ModContent.ProjectileType<FlashBarrier>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile barrier = Main.projectile[i];
                if (!barrier.active || barrier.type != barrierType || barrier.ai[0] < 0f
                    || barrier.owner != saria.owner || (int)barrier.ai[1] != saria.identity)
                {
                    continue;
                }

                if (barrier.ModProjectile is FlashBarrier flashBarrier
                    && flashBarrier.setupShimmerTick < SetupShimmerTicks)
                {
                    return true;
                }
            }

            return false;
        }

        internal static void PlayReflectionFeedback(Projectile projectile, FairyProjectile effects)
        {
            effects.FlashBarrierTrailTicks = ReflectionTrailTicks;
            if (Main.dedServ || Main.netMode == NetmodeID.Server)
                return;
            SpawnReflectionTrail(projectile, effects);
        }

        internal static void SpawnReflectionTrail(Projectile projectile, FairyProjectile effects)
        {
            effects.FlashBarrierTrail = PsychicShimmerDust.UpdateTrail(effects.FlashBarrierTrail, projectile);
        }

        internal static bool IsThreat(Projectile projectile)
        {
            // Native traps can damage enemies and players, so both flags are
            // true. Reflection clears hostile, which also ends threat effects.
            return projectile.active && projectile.hostile
                && (!projectile.friendly || projectile.trap);
        }

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Flash Barrier");
            ProjectileID.Sets.TrailCacheLength[base.Projectile.type] = 8;
            ProjectileID.Sets.TrailingMode[base.Projectile.type] = 0;
            Main.projFrames[base.Projectile.type] = 1;
        }
        public override bool? CanCutTiles()
        {
            return false;
        }
        public override bool? CanHitNPC(NPC target)
        {
            {
                return false;
            }
        }
        public override void SetDefaults()
        {
            base.Projectile.width = CoreDiameter;
            base.Projectile.height = CoreDiameter;
            base.Projectile.netImportant = true;
            base.Projectile.alpha = 0;
            base.Projectile.friendly = true;
            base.Projectile.tileCollide = false;
            base.Projectile.penetrate = -1;
            base.Projectile.timeLeft = 250;
            base.Projectile.ignoreWater = true;
            base.Projectile.usesLocalNPCImmunity = true;
            base.Projectile.localNPCHitCooldown = 20;
        }
        public override void AI()
        {
            // TestingStaff explicitly requests the original stationary preview.
            if (Projectile.ai[1] < 0f)
            {
                Vector2 center = Projectile.Center;
                Projectile.width = Projectile.height = (int)BarrierDiameter;
                Projectile.Center = center;
                if (visualPhase == -2)
                {
                    visualPhase = 1;
                    PlayStartupMagic();
                }
                Projectile.timeLeft = 2;
                if (Projectile.ai[0] > 0f)
                {
                    Projectile.ai[0]--;
                    UpdateImpactShimmer();
                    UpdateSetupShimmer();
                    if (setupShimmerTick > SetupVisualTicks - 1)
                        UpdateSweepSound(2, ExpandedTicks - (int)Projectile.ai[0], (int)ExpandedTicks);
                    PsychicShimmerDust.UpdateOrbitPattern(shimmerPattern, Projectile.Center,
                        GetCircularHitboxRadius(), ExpandedTicks - (int)Projectile.ai[0]);
                }
                if (Projectile.ai[0] == 0f)
                {
                    Projectile.ai[0] = -1f;
                    StopSweepSound();
                    BeginFinishShimmer();
                }
                UpdateFinishShimmer();
                // The preview also expires on servers, which do not allocate
                // a visual pattern or advance its presentation clock.
                if (Projectile.ai[0] < 0f && --Projectile.ai[0] < -PsychicShimmerDust.FinishDuration - 1)
                    Projectile.Kill();
                return;
            }
            Player owner = Main.player[Projectile.owner];
            FairyPlayer controls = owner.Fairy();
            bool authority = Main.netMode != NetmodeID.MultiplayerClient;
            AdvanceNetworkClock();
            if (!controls.TryGetOwnedSaria(out Strange.Saria saria, out Projectile parent)
                || parent.identity != (int)Projectile.ai[1])
            {
                StopSweepSound();
                if (Main.netMode != NetmodeID.Server && Main.myPlayer == Projectile.owner) Projectile.Kill();
                else Projectile.timeLeft = 2; // Parent's spawn packet can arrive later.
                return;
            }
            Projectile.timeLeft = 2;
            if (authority)
            {
                if (Main.netMode == NetmodeID.Server && rechargeTicks > 0) rechargeTicks--;
                if (Projectile.ai[0] > 0f && --Projectile.ai[0] == 0f)
                {
                    Projectile.ai[0] = -1f;
                    Projectile.netUpdate = true;
                }
                if (Projectile.ai[0] < 0f && (Main.netMode == NetmodeID.Server ? rechargeTicks <= 0 : saria.FlashCooldownTimer <= 0))
                {
                    Projectile.ai[0] = 0f;
                    Projectile.netUpdate = true;
                }
            }
            if (Main.netMode != NetmodeID.SinglePlayer)
                saria.FlashCooldownTimer = rechargeTicks;
            TrackNetworkPhase();
            int phase = Projectile.ai[0] > 0f ? 1 : Projectile.ai[0] < 0f ? -1 : 0;
            // The closing shimmer still occupies the expanded circle. Its
            // synchronized age also ends protection on dedicated servers.
            int diameter = phase == 1 || IsFinishing ? (int)BarrierDiameter : CoreDiameter;
            Projectile.width = Projectile.height = diameter;
            Projectile.Center = controls.LinkCable && owner.HeldItem.type == ModContent.ItemType<Strange.HealBall>()
                ? parent.Center : owner.Center;
            if (phase != visualPhase || visualRevision != phaseRevision)
            {
                // A predicted observer finish can precede the owner's phase
                // packet. Keep its in-progress closing sweep uninterrupted.
                if (!(phase == -1 && finishShimmerStarted)) StopSweepSound();
                if (phase == -1 && networkPhaseAge < PsychicShimmerDust.FinishDuration)
                {
                    BeginFinishShimmer();
                    finishShimmerTick = Math.Max(finishShimmerTick, networkPhaseAge);
                }
                if (phase >= 0)
                {
                    PsychicShimmerDust.RetirePattern(finishPattern);
                    finishPattern = null;
                    finishShimmerStarted = false;
                }
                visualPhase = phase;
                visualRevision = phaseRevision;
                visualRemainingTicks = (int)Projectile.ai[0];
                setupShimmerTick = Math.Min(SetupVisualTicks, networkPhaseAge);
                PsychicShimmerDust.RetirePattern(shimmerPattern);
                shimmerPattern = PsychicShimmerDust.CreatePatternHandle();
                // Keep the activating hit pending on entry to expansion. Core
                // return discards old events and gets its own two setup passes.
                if (phase != 1) Array.Copy(impactSequences, displayedImpactSequences, ImpactSideCount);
                if (phase == 0)
                {
                    if (setupShimmerTick <= 1) PlayStartupMagic();
                    else PsychicShimmerDust.ResumeSetupPattern(shimmerPattern, Projectile.Center,
                        GetCircularHitboxRadius(), setupShimmerTick, SetupShimmerTicks);
                }
            }
            if (phase >= 0 && !finishShimmerStarted
                && (phase == 1 || setupShimmerTick < SetupVisualTicks))
            {
                UpdateImpactShimmer();
                setupShimmerTick = Math.Max(setupShimmerTick, Math.Min(SetupVisualTicks, networkPhaseAge));
                UpdateSetupShimmer();
                if (phase == 0)
                {
                    if (setupShimmerTick >= SetupShimmerTicks && setupShimmerTick < SetupFinishTick)
                        PsychicShimmerDust.UpdateOrbitPattern(shimmerPattern, Projectile.Center,
                            GetCircularHitboxRadius(), setupShimmerTick);
                    else if (setupShimmerTick >= SetupFinishTick)
                        PsychicShimmerDust.ReleaseOrbitPattern(shimmerPattern);
                }
                if (phase == 1)
                {
                    // Observers count down presentation between owner packets;
                    // protection and phase changes retain their existing authority.
                    visualRemainingTicks = authority ? (int)Projectile.ai[0]
                        : Math.Max(0, Math.Min(visualRemainingTicks - 1,
                            Math.Min(ExpandedTicks - networkPhaseAge, (int)Projectile.ai[0])));
                    UpdateSweepSound(2, ExpandedTicks - visualRemainingTicks, ExpandedTicks);
                    PsychicShimmerDust.UpdateOrbitPattern(shimmerPattern, Projectile.Center,
                        GetCircularHitboxRadius(), ExpandedTicks - visualRemainingTicks);
                    if (visualRemainingTicks == 0) BeginFinishShimmer();
                }
            }
            UpdateFinishShimmer();
        }

        internal void OnReflection()
        {
            if (Projectile.ai[1] < 0f) return;
            if (Projectile.ai[0] != 0f || Main.netMode == NetmodeID.MultiplayerClient)
                return;
            if (!Main.player[Projectile.owner].Fairy().TryGetOwnedSaria(out Strange.Saria saria, out _))
                return;
            Projectile.ai[0] = ExpandedTicks;
            Vector2 center = Projectile.Center;
            Projectile.width = Projectile.height = (int)BarrierDiameter;
            Projectile.Center = center;
            saria.FlashCooldownTimer = 1800;
            rechargeTicks = 1800;
            TrackNetworkPhase();
            saria.Projectile.netUpdate = true;
            Projectile.netUpdate = true;
        }

        public override bool PreDraw(ref Color lightColor) => false;

        public override void Kill(int timeLeft)
        {
            StopSweepSound();
            PsychicShimmerDust.RetirePattern(shimmerPattern);
            PsychicShimmerDust.RetirePattern(finishPattern);
        }
    }
}
