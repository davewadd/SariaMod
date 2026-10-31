using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Utilities;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.TileGlow;
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Diagnostics;

namespace SariaMod.Gores
{
    public class FrozenGoreSystem : ModSystem
    {
        private sealed class FrozenGoreData
        {
            public readonly Gore GoreReference;
            public readonly int StartTick;
            public readonly int Duration;
            public readonly int OriginalType;
            public readonly long GoreGeneration;
            public Vector2 LastKnownPosition;
            public Vector2 LastKnownCenter;
            public float LastKnownRadius;
            public float LastKnownScale;
            public bool IceGore1BurstCompleted;

            public FrozenGoreData(
                Gore gore,
                int startTick,
                int duration,
                long goreGeneration)
            {
                GoreReference = gore;
                StartTick = startTick;
                Duration = duration;
                OriginalType = gore.type;
                GoreGeneration = goreGeneration;
                IceGore1BurstCompleted = false;
                RefreshSnapshot();
            }

            public void RefreshSnapshot()
            {
                LastKnownScale = GoreReference.scale;
                CaptureGoreSnapshot(
                    GoreReference,
                    out LastKnownPosition,
                    out LastKnownCenter,
                    out LastKnownRadius);
            }
        }

        private sealed class AppearanceOnlyGoreData
        {
            public readonly Gore GoreReference;
            public readonly int StartTick;
            public readonly int Duration;
            public readonly int OriginalType;

            public AppearanceOnlyGoreData(Gore gore, int startTick, int duration)
            {
                GoreReference = gore;
                StartTick = startTick;
                Duration = duration;
                OriginalType = gore.type;
            }
        }

        private sealed class IceGore3VisualState
        {
            public readonly long GoreGeneration;
            public bool DescentStarted;
            public int DescentFadeTicks;
            public float OriginalLight;
            public bool OriginalLightCaptured;
            public bool SetupLifetimeInitialized;
            public bool SetupLifetimeProtectionRevoked;
            public int SetupProtectionTicks;
            public Vector2 PreviousPosition;
            public bool PreviousPositionCaptured;
            public float LastPositionDeltaY;
            public bool UpdateDiagnosticLogged;
            public bool DescentDiagnosticLogged;
            public bool DrawDiagnosticLogged;
            public bool PostUpdateDiagnosticLogged;
            public bool VisibleDrawDiagnosticLogged;

            public IceGore3VisualState(long goreGeneration)
            {
                GoreGeneration = goreGeneration;
                DescentStarted = false;
                DescentFadeTicks = 0;
                OriginalLight = 0f;
                OriginalLightCaptured = false;
                SetupLifetimeInitialized = false;
                SetupLifetimeProtectionRevoked = false;
                SetupProtectionTicks = 0;
                PreviousPosition = Vector2.Zero;
                PreviousPositionCaptured = false;
                LastPositionDeltaY = 0f;
                UpdateDiagnosticLogged = false;
                DescentDiagnosticLogged = false;
                DrawDiagnosticLogged = false;
            }
        }

        private sealed class FrozenGoreCompletion
        {
            public readonly Gore SourceGore;
            public readonly long GoreGeneration;
            public readonly Vector2 Center;
            public readonly float Radius;
            public readonly bool HasSnowRing;
            public readonly ulong EnqueueTick;

            public FrozenGoreCompletion(
                Gore sourceGore,
                long goreGeneration,
                Vector2 center,
                float radius,
                bool hasSnowRing)
            {
                SourceGore = sourceGore;
                GoreGeneration = goreGeneration;
                Center = center;
                Radius = radius;
                HasSnowRing = hasSnowRing;
                EnqueueTick = Main.GameUpdateCount;
            }
        }

        private static List<FrozenGoreData> trackedGores = new List<FrozenGoreData>();
        private static HashSet<Gore> trackedGoreSet = new HashSet<Gore>();
        private static List<AppearanceOnlyGoreData> appearanceOnlyGores =
            new List<AppearanceOnlyGoreData>();
        private static HashSet<Gore> appearanceOnlyGoreSet = new HashSet<Gore>();
        private static Dictionary<Gore, long> goreGenerations =
            new Dictionary<Gore, long>();
        private static Dictionary<Gore, IceGore3VisualState> iceGore3VisualStates =
            new Dictionary<Gore, IceGore3VisualState>();
        private static Dictionary<Gore, long> committedGoreGenerations =
            new Dictionary<Gore, long>();
        private static List<Gore> modifiedGoreReferences = new List<Gore>();
        private static List<int> modifiedGoreAlphas = new List<int>();
        private static Queue<FrozenGoreCompletion> pendingCompletions =
            new Queue<FrozenGoreCompletion>(Main.maxGore * 2);

        // This cap is intentionally much larger than the old 256-entry frozen cap.
        // The child ceiling leaves another 64 tracked slots for newly frozen deaths.
        internal const int MaxTrackedGores = 512;
        internal const int IceGoreChildActiveCeiling = 448;
        private const int IceGorePhysicalCapacityHeadroom = 64;
        private const int MaxFrozenGoreDustsPerFrame = 24;
        private const int MaxCompletedEventsPerFrame = 3;
        private const int MaxPendingCompletions = 16;
        private const float ScreenCullPadding = 96f;

        private static readonly Vector3 FrozenLightColor = new Vector3(0.6f, 0.85f, 1f);
        // Update and custom draw can both emit. Each gets half the faint RGB
        // budget, keeping their combined contribution at most (0.015, 0.06, 0.10).
        private static readonly Vector3 IceGoreLightColor = new Vector3(0.0075f, 0.03f, 0.05f);
        private static readonly SoundStyle QueuedIceBreakSound =
            SoundID.Item27 with
            {
                Identifier = "SariaMod:QueuedIceGoreBreak",
                MaxInstances = MaxCompletedEventsPerFrame,
                SoundLimitBehavior = SoundLimitBehavior.IgnoreNew
            };
        private static readonly SoundStyle ChilledHitBreakSound =
            SoundID.Item27 with
            {
                Identifier = "SariaMod:ChilledHitBreak",
                Volume = 0.70f,
                Pitch = 0.35f,
                PitchVariance = 0.08f,
                MaxInstances = MaxCompletedEventsPerFrame,
                SoundLimitBehavior = SoundLimitBehavior.IgnoreNew
            };

        private static int soundsPlayedThisFrame;
        private static int frozenGoreDustsSpawnedThisFrame;
        private static int reservedIceGoreChildSlots;
        private static long nextGoreGeneration;
        private static ulong lastVisualBudgetResetTick = ulong.MaxValue;
        private static ulong lastTrackingCleanupTick = ulong.MaxValue;
        private static ulong activeGoreCountTick = ulong.MaxValue;
        private static int cachedActiveGoreCount;
        private const int MaxIceGore3VisibilityDiagnostics = 256;
        private static int iceGore3VisibilityDiagnosticEntries;

        internal static Color GetFrozenGoreDrawColor(Vector2 worldPosition)
        {
            Color lightColor = Lighting.GetColor(
                (int)(worldPosition.X / 16f),
                (int)(worldPosition.Y / 16f));
            return FrozenNPCVisualManager.ApplyFrozenPalette(lightColor);
        }

        internal static Color GetFrozenGoreGlowColor(float progress)
        {
            return TileGlowManager.GetGlowColor(MathHelper.Clamp(progress, 0f, 1f), 0f) * 0.8f;
        }

        internal static void AddFrozenGoreLight(Vector2 worldPosition, float intensity)
        {
            Lighting.AddLight(worldPosition, FrozenLightColor * Math.Max(0f, intensity));
        }

        internal static void AddIceGoreLight(Gore gore, Vector2 worldPosition, float intensity)
        {
            float opacity = MathHelper.Clamp(1f - gore.alpha / 255f, 0f, 1f);
            float strength = MathHelper.Clamp(intensity, 0f, 1f) * opacity;
            if (strength > 0f)
                Lighting.AddLight(worldPosition, IceGoreLightColor * strength);
        }

        internal static void ApplyIceGore3SetupLifetime(Gore gore)
        {
            if (Main.dedServ
                || gore == null
                || gore.type != ModContent.GoreType<IceGore3>()
                || !gore.active
                || iceGore3VisualStates == null)
            {
                return;
            }

            IceGore3VisualState state = GetOrCreateIceGore3VisualState(gore);
            if (!state.SetupLifetimeInitialized)
            {
                state.SetupLifetimeInitialized = true;
                if (gore.timeLeft > 1)
                    gore.timeLeft = IceGore3.SetupLifetimeTicks;
            }

            if (gore.velocity.Y > 0f)
            {
                StartIceGore3Descent(
                    gore,
                    state,
                    "downward-vertical-velocity");
                return;
            }

            if (state.DescentStarted || state.SetupLifetimeProtectionRevoked)
                return;

            if (gore.timeLeft <= 1
                || state.SetupProtectionTicks >= IceGore3.MaxSetupProtectionTicks)
            {
                state.SetupLifetimeProtectionRevoked = true;
                gore.timeLeft = Math.Min(gore.timeLeft, 1);
                return;
            }

            int safeCeiling = GetSafeIceGoreActiveCeiling();
            if (GetCachedActiveGoreCount() + reservedIceGoreChildSlots >= safeCeiling)
            {
                // Release the setup immunity under slot pressure. The normal gore
                // update will retire this piece on the next lifetime check.
                state.SetupLifetimeProtectionRevoked = true;
                gore.timeLeft = Math.Min(gore.timeLeft, 1);
                return;
            }

            // IceGore3 is invisible during this phase, so do not let its hidden
            // setup consume the entire vanilla lifetime before the descent begins.
            state.SetupProtectionTicks++;
            gore.timeLeft = Math.Max(gore.timeLeft, IceGore3.SetupLifetimeTicks);
        }

        internal static float UpdateIceGore3VisualOpacity(Gore gore)
        {
            if (Main.dedServ
                || gore == null
                || gore.type != ModContent.GoreType<IceGore3>())
            {
                return 1f;
            }

            if (iceGore3VisualStates == null)
            {
                return 0f;
            }

            IceGore3VisualState state = GetOrCreateIceGore3VisualState(gore);

            if (!state.PreviousPositionCaptured)
            {
                state.PreviousPosition = gore.position;
                state.PreviousPositionCaptured = true;
                state.LastPositionDeltaY = 0f;
            }
            else
            {
                state.LastPositionDeltaY = gore.position.Y - state.PreviousPosition.Y;
                state.PreviousPosition = gore.position;
            }

            if (!state.OriginalLightCaptured)
            {
                state.OriginalLight = gore.light;
                state.OriginalLightCaptured = true;
            }

            bool hasMovedDownward = state.LastPositionDeltaY > 0.01f;
            if (!state.DescentStarted
                && (gore.velocity.Y > 0f || hasMovedDownward))
            {
                string descentReason = gore.velocity.Y > 0f
                    ? "downward-vertical-velocity"
                    : "post-physics-position-movement";
                StartIceGore3Descent(gore, state, descentReason);
            }

            if (!state.DescentStarted)
            {
                gore.light = 0f;
                return 0f;
            }

            state.DescentFadeTicks = Math.Min(
                IceGore3.DescentFadeInTicks,
                state.DescentFadeTicks + 1);
            float opacity = state.DescentFadeTicks
                / (float)IceGore3.DescentFadeInTicks;
            gore.light = state.OriginalLight * opacity;
            return opacity;
        }

        private static void StartIceGore3Descent(
            Gore gore,
            IceGore3VisualState state,
            string reason)
        {
            if (state.DescentStarted)
                return;

            state.DescentStarted = true;
            state.SetupLifetimeProtectionRevoked = true;

            if (state.DescentDiagnosticLogged
                || !TryConsumeIceGore3VisibilityDiagnostic())
            {
                state.DescentDiagnosticLogged = true;
                return;
            }

            state.DescentDiagnosticLogged = true;
            SariaDebug.LogSilent(
                "IceGore3Visibility",
                $"DESCENT tick={Main.GameUpdateCount} "
                    + $"generation={state.GoreGeneration} reason={reason} "
                    + $"active={gore?.active ?? false} timeLeft={gore?.timeLeft ?? -1} "
                    + $"position={gore?.position ?? Vector2.Zero} "
                    + $"velocity={gore?.velocity ?? Vector2.Zero} "
                    + $"positionDeltaY={state.LastPositionDeltaY:F3} "
                    + $"setupTicks={state.SetupProtectionTicks} "
                    + $"protectionRevoked={state.SetupLifetimeProtectionRevoked}");
        }

        internal static void RecordIceGore3Update(Gore gore, float visualOpacity)
        {
            if (Main.dedServ
                || gore == null
                || gore.type != ModContent.GoreType<IceGore3>()
                || iceGore3VisualStates == null)
            {
                return;
            }

            IceGore3VisualState state = GetOrCreateIceGore3VisualState(gore);
            if (state.UpdateDiagnosticLogged)
                return;

            state.UpdateDiagnosticLogged = true;
            if (!TryConsumeIceGore3VisibilityDiagnostic())
                return;

            int activeGoreCount = GetCachedActiveGoreCount();
            SariaDebug.LogSilent(
                "IceGore3Visibility",
                $"UPDATE tick={Main.GameUpdateCount} "
                    + $"generation={state.GoreGeneration} active={gore.active} "
                    + $"timeLeft={gore.timeLeft} position={gore.position} "
                    + $"velocity={gore.velocity} positionDeltaY={state.LastPositionDeltaY:F3} "
                    + $"setupTicks={state.SetupProtectionTicks} "
                    + $"protectionRevoked={state.SetupLifetimeProtectionRevoked} "
                    + $"descentStarted={state.DescentStarted} opacity={visualOpacity:F3} "
                    + $"alpha={gore.alpha} scale={gore.scale:F3} "
                    + $"activeGores={activeGoreCount} "
                    + $"reservedChildren={reservedIceGoreChildSlots} "
                    + $"safeCeiling={GetSafeIceGoreActiveCeiling()} "
                    + $"appearanceRegistered={appearanceOnlyGoreSet.Contains(gore)}");
        }

        internal static void RecordIceGore3DrawDiagnostic(
            Gore gore,
            bool vanillaDrawSuppressed)
        {
            if (Main.dedServ
                || gore == null
                || gore.type != ModContent.GoreType<IceGore3>()
                || iceGore3VisualStates == null)
            {
                return;
            }

            IceGore3VisualState state = GetOrCreateIceGore3VisualState(gore);
            if (state.DrawDiagnosticLogged)
                return;

            state.DrawDiagnosticLogged = true;
            if (!TryConsumeIceGore3VisibilityDiagnostic())
                return;

            bool textureInRange =
                gore.type >= 0 && gore.type < TextureAssets.Gore.Length;
            bool textureLoaded = textureInRange
                && TextureAssets.Gore[gore.type]?.IsLoaded == true;
            SariaDebug.LogSilent(
                "IceGore3Visibility",
                $"DRAW tick={Main.GameUpdateCount} "
                    + $"generation={state.GoreGeneration} active={gore.active} "
                    + $"position={gore.position} velocity={gore.velocity} "
                    + $"descentStarted={state.DescentStarted} "
                    + $"fadeTicks={state.DescentFadeTicks} "
                    + $"opacity={GetIceGore3VisualOpacity(gore):F3} "
                    + $"alpha={gore.alpha} "
                    + $"vanillaDrawSuppressed={vanillaDrawSuppressed} "
                    + $"appearanceRegistered={appearanceOnlyGoreSet.Contains(gore)} "
                    + $"onScreen={IsRoughlyOnScreen(gore)} "
                    + $"textureInRange={textureInRange} textureLoaded={textureLoaded}");
        }

        private static void RecordIceGore3PostUpdate(Gore gore)
        {
            if (gore == null
                || gore.type != ModContent.GoreType<IceGore3>()
                || !iceGore3VisualStates.TryGetValue(gore, out IceGore3VisualState state)
                || !state.UpdateDiagnosticLogged
                || (state.PostUpdateDiagnosticLogged && gore.active))
            {
                return;
            }

            state.PostUpdateDiagnosticLogged = true;
            if (!TryConsumeIceGore3VisibilityDiagnostic())
                return;

            SariaDebug.LogSilent(
                "IceGore3Visibility",
                $"POST_UPDATE tick={Main.GameUpdateCount} generation={state.GoreGeneration} "
                    + $"active={gore.active} timeLeft={gore.timeLeft} alpha={gore.alpha} "
                    + $"position={gore.position} velocity={gore.velocity} "
                    + $"setupTicks={state.SetupProtectionTicks} "
                    + $"descentStarted={state.DescentStarted} fadeTicks={state.DescentFadeTicks} "
                    + $"protectionRevoked={state.SetupLifetimeProtectionRevoked}");
        }

        private static bool TryConsumeIceGore3VisibilityDiagnostic()
        {
            if (iceGore3VisibilityDiagnosticEntries
                >= MaxIceGore3VisibilityDiagnostics)
            {
                return false;
            }

            iceGore3VisibilityDiagnosticEntries++;
            return true;
        }

        private static IceGore3VisualState GetOrCreateIceGore3VisualState(Gore gore)
        {
            long goreGeneration = EnsureCurrentGoreGeneration(gore);
            if (!iceGore3VisualStates.TryGetValue(gore, out IceGore3VisualState state)
                || state.GoreGeneration != goreGeneration)
            {
                state = new IceGore3VisualState(goreGeneration);
                iceGore3VisualStates[gore] = state;
            }

            return state;
        }

        internal static float GetIceGore3VisualOpacity(Gore gore)
        {
            if (Main.dedServ
                || gore == null
                || gore.type != ModContent.GoreType<IceGore3>())
            {
                return 1f;
            }

            if (iceGore3VisualStates == null
                || !goreGenerations.TryGetValue(gore, out long goreGeneration)
                || !iceGore3VisualStates.TryGetValue(
                    gore,
                    out IceGore3VisualState state)
                || state.GoreGeneration != goreGeneration
                || !state.DescentStarted)
            {
                return 0f;
            }

            return MathHelper.Clamp(
                state.DescentFadeTicks
                    / (float)IceGore3.DescentFadeInTicks,
                0f,
                1f);
        }

        internal static bool TryPlayChilledHitSound(Vector2 position)
        {
            if (Main.netMode == NetmodeID.Server)
                return false;

            ResetVisualBudgetsIfNeeded();
            if (soundsPlayedThisFrame >= MaxCompletedEventsPerFrame
                || !SariaMod.TryReserveFrozenShatterSound())
            {
                return false;
            }

            SlotId soundSlot = SoundEngine.PlaySound(ChilledHitBreakSound, position);
            if (soundSlot.Equals(SlotId.Invalid))
                return false;

            soundsPlayedThisFrame++;
            return true;
        }

        public override void Load()
        {
            trackedGores ??= new List<FrozenGoreData>();
            trackedGoreSet ??= new HashSet<Gore>();
            appearanceOnlyGores ??= new List<AppearanceOnlyGoreData>();
            appearanceOnlyGoreSet ??= new HashSet<Gore>();
            goreGenerations ??= new Dictionary<Gore, long>();
            iceGore3VisualStates ??= new Dictionary<Gore, IceGore3VisualState>();
            committedGoreGenerations ??= new Dictionary<Gore, long>();
            modifiedGoreReferences ??= new List<Gore>();
            modifiedGoreAlphas ??= new List<int>();
            pendingCompletions ??= new Queue<FrozenGoreCompletion>(Main.maxGore * 2);

            On.Terraria.Main.DrawGore += Hook_Main_DrawGore;
            On.Terraria.Gore.NewGore_IEntitySource_Vector2_Vector2_int_float += StampGoreCreationTick;
            On.Terraria.Gore.NewGorePerfect_IEntitySource_Vector2_Vector2_int_float += StampGoreCreationTickPerfect;
        }

        public override void Unload()
        {
            On.Terraria.Main.DrawGore -= Hook_Main_DrawGore;
            On.Terraria.Gore.NewGore_IEntitySource_Vector2_Vector2_int_float -= StampGoreCreationTick;
            On.Terraria.Gore.NewGorePerfect_IEntitySource_Vector2_Vector2_int_float -= StampGoreCreationTickPerfect;

            trackedGores?.Clear();
            trackedGores = null;
            trackedGoreSet?.Clear();
            trackedGoreSet = null;
            appearanceOnlyGores?.Clear();
            appearanceOnlyGores = null;
            appearanceOnlyGoreSet?.Clear();
            appearanceOnlyGoreSet = null;
            goreGenerations?.Clear();
            goreGenerations = null;
            iceGore3VisualStates?.Clear();
            iceGore3VisualStates = null;
            committedGoreGenerations?.Clear();
            committedGoreGenerations = null;
            modifiedGoreReferences?.Clear();
            modifiedGoreReferences = null;
            modifiedGoreAlphas?.Clear();
            modifiedGoreAlphas = null;
            pendingCompletions?.Clear();
            pendingCompletions = null;
        }

        public override void OnWorldLoad()
        {
            ClearAllTrackedGores();
        }

        public override void OnWorldUnload()
        {
            ClearAllTrackedGores();
        }

        public override void PreSaveAndQuit()
        {
            ClearAllTrackedGores();
        }

        public static void ClearAllTrackedGores()
        {
            trackedGores?.Clear();
            trackedGoreSet?.Clear();
            appearanceOnlyGores?.Clear();
            appearanceOnlyGoreSet?.Clear();
            goreGenerations?.Clear();
            iceGore3VisualStates?.Clear();
            committedGoreGenerations?.Clear();
            modifiedGoreReferences?.Clear();
            modifiedGoreAlphas?.Clear();
            pendingCompletions?.Clear();
            soundsPlayedThisFrame = 0;
            frozenGoreDustsSpawnedThisFrame = 0;
            reservedIceGoreChildSlots = 0;
            nextGoreGeneration = 0;
            lastVisualBudgetResetTick = ulong.MaxValue;
            lastTrackingCleanupTick = ulong.MaxValue;
            activeGoreCountTick = ulong.MaxValue;
            cachedActiveGoreCount = 0;
            iceGore3VisibilityDiagnosticEntries = 0;
        }

        /// <summary>
        /// Performs a fresh physical-capacity check immediately before an IceGore1
        /// burst. Callers retire the parent first, so the scan already represents the
        /// post-parent active count. Outstanding synchronous child allocations are
        /// reserved until each NewGore call makes that child visible to the next scan.
        /// </summary>
        internal static bool TryReserveIceGoreChildren(int childCount)
        {
            if (Main.dedServ || childCount <= 0)
                return false;

            int activeGoreCount = 0;
            for (int index = 0; index < Main.maxGore; index++)
            {
                Gore gore = Main.gore[index];
                if (gore != null && gore.active)
                    activeGoreCount++;
            }

            int safeCeiling = GetSafeIceGoreActiveCeiling();
            int projectedActiveCount = activeGoreCount
                + reservedIceGoreChildSlots
                + childCount;
            if (projectedActiveCount > safeCeiling)
                return false;

            // Gore.NewGore can synchronously reuse an inactive tracked slot. That
            // reuse may complete an older IceGore1 and enter this method again before
            // the outer burst has created all three children. Reserve the outstanding
            // children so every nested scan includes those in-flight allocations.
            reservedIceGoreChildSlots += childCount;
            return true;
        }

        private static int GetSafeIceGoreActiveCeiling()
        {
            int physicalCeiling = Math.Max(0, Main.maxGore - IceGorePhysicalCapacityHeadroom);
            return Math.Min(IceGoreChildActiveCeiling, physicalCeiling);
        }

        private static int GetCachedActiveGoreCount()
        {
            ulong currentTick = Main.GameUpdateCount;
            if (activeGoreCountTick == currentTick)
                return cachedActiveGoreCount;

            cachedActiveGoreCount = 0;
            if (Main.gore != null)
            {
                for (int index = 0; index < Main.maxGore; index++)
                {
                    Gore gore = Main.gore[index];
                    if (gore != null && gore.active)
                        cachedActiveGoreCount++;
                }
            }

            activeGoreCountTick = currentTick;
            return cachedActiveGoreCount;
        }

        internal static void ConsumeReservedIceGoreChildSlot()
        {
            if (reservedIceGoreChildSlots > 0)
                reservedIceGoreChildSlots--;
        }

        internal static void ReleaseReservedIceGoreChildren(int childCount)
        {
            if (childCount > 0)
            {
                reservedIceGoreChildSlots = Math.Max(
                    0,
                    reservedIceGoreChildSlots - childCount);
            }
        }

        /// <summary>
        /// Registers a gore for the current frozen palette and glow only. Appearance
        /// markers never enter lifecycle tracking, the 512 cap, forced cleanup,
        /// completion particles, completion sounds, or ambient tracked-gore dust.
        /// </summary>
        internal static void RegisterAppearanceOnlyGore(Gore gore)
        {
            if (Main.dedServ
                || gore == null
                || !gore.active
                || trackedGoreSet.Contains(gore)
                || appearanceOnlyGoreSet.Contains(gore))
            {
                return;
            }

            EnsureCurrentGoreGeneration(gore);

            int currentTick = (int)Main.GameUpdateCount;
            appearanceOnlyGores.Add(
                new AppearanceOnlyGoreData(
                    gore,
                    currentTick,
                    TileGlowManager.DefaultGlowDuration));
            appearanceOnlyGoreSet.Add(gore);
        }

        private static long EnsureCurrentGoreGeneration(Gore gore)
        {
            if (gore == null)
                return 0;

            if (goreGenerations.TryGetValue(gore, out long generation)
                && generation > 0)
            {
                return generation;
            }

            generation = ++nextGoreGeneration;
            goreGenerations[gore] = generation;
            return generation;
        }

        private static long BeginNewGoreGeneration(Gore gore)
        {
            if (gore == null)
                return 0;

            long generation = ++nextGoreGeneration;
            goreGenerations[gore] = generation;
            return generation;
        }

        private static bool TryCommitGoreGeneration(Gore gore, long generation)
        {
            if (gore == null || generation <= 0)
                return false;

            if (committedGoreGenerations.TryGetValue(
                    gore,
                    out long committedGeneration)
                && committedGeneration == generation)
            {
                return false;
            }

            committedGoreGenerations[gore] = generation;
            return true;
        }

        private static bool IsCurrentGoreGeneration(
            Gore gore,
            long expectedGeneration,
            int expectedType)
        {
            return gore != null
                && expectedGeneration > 0
                && gore.type == expectedType
                && goreGenerations.TryGetValue(gore, out long currentGeneration)
                && currentGeneration == expectedGeneration;
        }

        internal static bool TryCommitIceGore1NaturalCompletion(Gore gore)
        {
            if (Main.dedServ
                || gore == null
                || !gore.active
                || gore.type != ModContent.GoreType<IceGore1>())
            {
                return false;
            }

            long goreGeneration = EnsureCurrentGoreGeneration(gore);
            if (!TryCommitGoreGeneration(gore, goreGeneration))
                return false;

            FrozenGoreData trackedData = null;
            int trackedIndex = -1;
            for (int index = trackedGores.Count - 1; index >= 0; index--)
            {
                FrozenGoreData data = trackedGores[index];
                if (!ReferenceEquals(data.GoreReference, gore)
                    || data.GoreGeneration != goreGeneration)
                {
                    continue;
                }

                data.RefreshSnapshot();
                trackedData = data;
                trackedIndex = index;
                break;
            }

            Vector2 center;
            float radius;
            if (trackedData != null)
            {
                center = trackedData.LastKnownCenter;
                radius = trackedData.LastKnownRadius;
                trackedGores.RemoveAt(trackedIndex);
                trackedGoreSet.Remove(gore);
            }
            else
            {
                CaptureGoreSnapshot(gore, out _, out center, out radius);
                RemoveAppearanceOnlyReference(gore);
            }

            QueueFrozenGoreCompletion(
                gore,
                goreGeneration,
                center,
                radius,
                hasSnowRing: true);
            return true;
        }

        public static void TrackFrozenGore(Gore gore)
        {
            if (Main.dedServ || gore == null || !gore.active || trackedGoreSet.Contains(gore))
                return;

            long goreGeneration = EnsureCurrentGoreGeneration(gore);

            int currentTick = (int)Main.GameUpdateCount;
            EnsureTrackedCleanupForCurrentTick(currentTick);
            RemoveAppearanceOnlyReference(gore);

            if (trackedGores.Count >= MaxTrackedGores)
            {
                FrozenGoreData oldest = trackedGores[0];
                trackedGores.RemoveAt(0);
                trackedGoreSet.Remove(oldest.GoreReference);
                CompleteTrackedGore(
                    oldest,
                    emitCompletionEffects: true,
                    isEmergencyCleanup: true);
            }

            FrozenGoreData data =
                new FrozenGoreData(
                    gore,
                    currentTick,
                    TileGlowManager.DefaultGlowDuration,
                    goreGeneration);
            trackedGores.Add(data);
            trackedGoreSet.Add(gore);
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            int currentTick = (int)Main.GameUpdateCount;
            ResetVisualBudgetsIfNeeded();
            RemoveFinishedTrackedGores(currentTick, emitCompletionEffects: true);
            RemoveFinishedAppearanceOnlyGores();
            DrainPendingCompletions();
            lastTrackingCleanupTick = Main.GameUpdateCount;

        }

        private static void EnsureTrackedCleanupForCurrentTick(int currentTick)
        {
            ulong updateTick = Main.GameUpdateCount;
            if (lastTrackingCleanupTick == updateTick)
                return;

            lastTrackingCleanupTick = updateTick;
            ResetVisualBudgetsIfNeeded();
            RemoveFinishedTrackedGores(currentTick, emitCompletionEffects: true);
            RemoveFinishedAppearanceOnlyGores();
            DrainPendingCompletions();
        }

        private static void ResetVisualBudgetsIfNeeded()
        {
            ulong currentTick = Main.GameUpdateCount;
            if (lastVisualBudgetResetTick == currentTick)
                return;

            lastVisualBudgetResetTick = currentTick;
            soundsPlayedThisFrame = 0;
            frozenGoreDustsSpawnedThisFrame = 0;
        }

        private static void RemoveFinishedTrackedGores(
            int currentTick,
            bool emitCompletionEffects)
        {
            int index = trackedGores.Count - 1;
            while (index >= 0)
            {
                if (index >= trackedGores.Count)
                {
                    index = trackedGores.Count - 1;
                    continue;
                }

                FrozenGoreData data = trackedGores[index];
                Gore gore = data.GoreReference;
                bool sameGeneration = IsCurrentGoreGeneration(
                    gore,
                    data.GoreGeneration,
                    data.OriginalType);
                if (sameGeneration)
                    data.RefreshSnapshot();

                if (!sameGeneration)
                {
                    // The mutable slot now belongs to another gore generation.
                    // The old generation is no longer visible and must not emit a
                    // completion from its saved position.
                    trackedGores.RemoveAt(index);
                    trackedGoreSet.Remove(gore);
                    index = Math.Min(index - 1, trackedGores.Count - 1);
                    continue;
                }

                int elapsedTicks = currentTick - data.StartTick;
                bool reachedTrackedDuration = elapsedTicks >= data.Duration;
                bool reachedVanillaLifetime = gore.timeLeft <= 0;
                if (gore.active
                    && !reachedTrackedDuration
                    && !reachedVanillaLifetime)
                {
                    index--;
                    continue;
                }

                if (!gore.active
                    && !reachedTrackedDuration
                    && !reachedVanillaLifetime)
                {
                    // External deactivation is not a natural gore expiration, but
                    // it still gets the one permitted break sound. It is committed
                    // and drained in this update, so it cannot become a delayed
                    // dust or sound event later.
                    if (emitCompletionEffects
                        && TryCommitGoreGeneration(gore, data.GoreGeneration))
                    {
                        QueueFrozenGoreCompletion(
                            gore,
                            data.GoreGeneration,
                            data.LastKnownCenter,
                            data.LastKnownRadius,
                            hasSnowRing: false);
                    }

                    trackedGores.RemoveAt(index);
                    trackedGoreSet.Remove(gore);
                    index = Math.Min(index - 1, trackedGores.Count - 1);
                    continue;
                }

                // Detach before completion. IceGore1 completion can synchronously
                // allocate children and reuse any inactive Gore slot, including this
                // one or another entry that this cleanup loop has not visited yet.
                trackedGores.RemoveAt(index);
                trackedGoreSet.Remove(gore);
                CompleteTrackedGore(
                    data,
                    emitCompletionEffects,
                    isEmergencyCleanup: false);
                index = Math.Min(index - 1, trackedGores.Count - 1);
            }
        }

        private static void CompleteTrackedGore(
            FrozenGoreData data,
            bool emitCompletionEffects,
            bool isEmergencyCleanup)
        {
            Gore gore = data.GoreReference;
            bool sameGeneration = IsCurrentGoreGeneration(
                gore,
                data.GoreGeneration,
                data.OriginalType);
            if (!sameGeneration
                || !TryCommitGoreGeneration(gore, data.GoreGeneration))
            {
                return;
            }

            data.RefreshSnapshot();

            if (emitCompletionEffects)
            {
                QueueFrozenGoreCompletion(
                    gore,
                    data.GoreGeneration,
                    data.LastKnownCenter,
                    data.LastKnownRadius,
                    hasSnowRing: true);
            }

            if (data.OriginalType == ModContent.GoreType<IceGore1>()
                && !data.IceGore1BurstCompleted)
            {
                // Mark and retire the old generation before NewGore can reuse its
                // mutable slot. Completion below uses only the saved position.
                data.IceGore1BurstCompleted = true;
                gore.active = false;

                IceGore1.CompleteBurstAt(
                    data.LastKnownPosition,
                    allowChildGores: !isEmergencyCleanup,
                    childScale: data.LastKnownScale);
            }
            else if (gore.active)
            {
                // Match the current charred performance lifecycle: completed custom
                // gores do not fall back into Terraria's vanilla-colored draw path.
                gore.active = false;
            }
        }

        private static void CompleteReusedTrackedGeneration(FrozenGoreData data)
        {
            // Gore.NewGore has already initialized the mutable Gore object for a new
            // generation. Never read or deactivate that new generation here, even if
            // it happens to have the same type as the retired one. The saved snapshot
            // is the sole authority for the old generation's fallback and completion.
            if (data.OriginalType == ModContent.GoreType<IceGore1>()
                && !data.IceGore1BurstCompleted)
            {
                data.IceGore1BurstCompleted = true;
                // The slot already belongs to a new generation. The old gore is
                // therefore retired silently instead of spawning a delayed parent
                // burst from a position that is no longer visible.
            }
        }

        private static void QueueFrozenGoreCompletion(
            Gore sourceGore,
            long goreGeneration,
            Vector2 center,
            float radius,
            bool hasSnowRing)
        {
            if (Main.dedServ || pendingCompletions == null)
                return;

            // Off-screen retirement is an explicit terminal performance disposition.
            if (!IsCompletionRoughlyOnScreen(center, radius))
                return;

            if (pendingCompletions.Count >= MaxPendingCompletions)
                return;

            pendingCompletions.Enqueue(
                new FrozenGoreCompletion(
                    sourceGore,
                    goreGeneration,
                    center,
                    radius,
                    hasSnowRing));

            // A completion is allowed to resolve only during the update in which
            // it was committed. This prevents a queue backlog from recreating dust
            // and sounds long after the source gore has disappeared.
            DrainPendingCompletions();
        }

        private static void DrainPendingCompletions()
        {
            if (pendingCompletions == null || pendingCompletions.Count == 0)
                return;

            int completedEvents = 0;
            int entriesToInspect = pendingCompletions.Count;
            while (entriesToInspect-- > 0 && pendingCompletions.Count > 0)
            {
                FrozenGoreCompletion completion = pendingCompletions.Dequeue();

                // Completion visuals are terminal and must never survive into a
                // later update. In particular, do not resume a partially spawned
                // snow ring after the source gore and its children are gone.
                if (completion.EnqueueTick != Main.GameUpdateCount)
                    continue;

                if (!IsCurrentGoreGeneration(
                        completion.SourceGore,
                        completion.GoreGeneration,
                        completion.SourceGore?.type ?? -1))
                {
                    continue;
                }

                if (!IsCompletionRoughlyOnScreen(completion.Center, completion.Radius))
                {
                    // Explicit terminal discard for a completion that moved off-screen
                    // while waiting behind earlier bounded events.
                    continue;
                }

                if (completedEvents >= MaxCompletedEventsPerFrame)
                    continue;

                if (completion.HasSnowRing)
                {
                    if (!SpawnSnowRingForCompletion(completion))
                        continue;
                }

                if (soundsPlayedThisFrame >= MaxCompletedEventsPerFrame)
                    continue;

                if (!SariaMod.TryReserveFrozenShatterSound())
                    continue;

                SlotId soundSlot = SoundEngine.PlaySound(
                    QueuedIceBreakSound,
                    completion.Center);
                if (soundSlot.Equals(SlotId.Invalid))
                    continue;

                soundsPlayedThisFrame++;
                completedEvents++;
            }
        }

        private static bool SpawnSnowRingForCompletion(FrozenGoreCompletion completion)
        {
            int particleCount = (int)(completion.Radius * 0.5f);
            particleCount = Math.Clamp(particleCount, 6, 30);
            bool spawnedAnyDust = false;

            for (int index = 0; index < particleCount; index++)
            {
                if (!TryReserveFrozenGoreCompletionDustSlot())
                    break;

                double angle = index / (double)particleCount * MathHelper.TwoPi;
                double randomAngle = angle + Main.rand.NextFloat(-0.2f, 0.2f);
                float randomRadius = completion.Radius * Main.rand.NextFloat(0.85f, 1.15f);
                Vector2 dustPosition = completion.Center + new Vector2(
                    (float)(Math.Cos(randomAngle) * randomRadius),
                    (float)(Math.Sin(randomAngle) * randomRadius));
                Vector2 velocity = new Vector2(
                    (float)(Math.Cos(randomAngle) * Main.rand.NextFloat(1f, 2.5f)),
                    (float)(Math.Sin(randomAngle) * Main.rand.NextFloat(1f, 2.5f)));
                Dust dust = Dust.NewDustPerfect(
                    dustPosition,
                    ModContent.DustType<Snow2>(),
                    velocity,
                    0,
                    default,
                    Main.rand.NextFloat(1f, 1.5f));
                if (dust != null && dust.active)
                {
                    dust.noGravity = true;
                    spawnedAnyDust = true;
                }
            }

            return spawnedAnyDust;
        }

        private static bool TryReserveFrozenGoreDustSlot()
        {
            ResetVisualBudgetsIfNeeded();
            if (frozenGoreDustsSpawnedThisFrame >= MaxFrozenGoreDustsPerFrame
                || !VisualDustLimiter.TryReserveColdDustSlot())
            {
                return false;
            }

            frozenGoreDustsSpawnedThisFrame++;
            return true;
        }

        private static bool TryReserveFrozenGoreCompletionDustSlot()
        {
            ResetVisualBudgetsIfNeeded();
            if (frozenGoreDustsSpawnedThisFrame >= MaxFrozenGoreDustsPerFrame)
                return false;

            frozenGoreDustsSpawnedThisFrame++;
            return true;
        }

        private static void RemoveFinishedAppearanceOnlyGores()
        {
            for (int index = appearanceOnlyGores.Count - 1; index >= 0; index--)
            {
                AppearanceOnlyGoreData data = appearanceOnlyGores[index];
                Gore gore = data.GoreReference;
                RecordIceGore3PostUpdate(gore);
                if (gore != null && gore.active && gore.type == data.OriginalType)
                    continue;

                appearanceOnlyGoreSet.Remove(gore);
                appearanceOnlyGores.RemoveAt(index);
                iceGore3VisualStates?.Remove(gore);
            }
        }

        private static void RemoveAppearanceOnlyReference(Gore gore)
        {
            if (gore == null || appearanceOnlyGores == null)
                return;

            if (!appearanceOnlyGoreSet.Remove(gore))
                return;

            for (int index = appearanceOnlyGores.Count - 1; index >= 0; index--)
            {
                if (ReferenceEquals(appearanceOnlyGores[index].GoreReference, gore))
                    appearanceOnlyGores.RemoveAt(index);
            }
        }

        private static void RecordGoreCreation(Gore gore, IEntitySource source)
        {
            if (gore == null || !gore.active)
                return;

            activeGoreCountTick = ulong.MaxValue;
            iceGore3VisualStates?.Remove(gore);

            if (IsDedicatedIceGoreType(gore.type)
                || gore.type == ModContent.GoreType<ChilledHitGore>())
            {
                IceGoreTrace.RecordGoreCreation(
                    "FrozenGoreSystem.RecordGoreCreation",
                    gore.type,
                    gore,
                    source);
            }

            // Main.gore[] reuses mutable Gore instances. Complete the previous frozen
            // generation from its saved snapshot before assigning this object to the
            // new generation's birth registry.
            if (trackedGoreSet.Contains(gore))
            {
                FrozenGoreData reusedGeneration = null;
                for (int index = trackedGores.Count - 1; index >= 0; index--)
                {
                    FrozenGoreData data = trackedGores[index];
                    if (!ReferenceEquals(data.GoreReference, gore))
                        continue;

                    reusedGeneration = data;
                    trackedGores.RemoveAt(index);
                    break;
                }

                trackedGoreSet.Remove(gore);
                if (reusedGeneration != null)
                    CompleteReusedTrackedGeneration(reusedGeneration);
            }

            RemoveAppearanceOnlyReference(gore);
            BeginNewGoreGeneration(gore);

            if (gore.type == ModContent.GoreType<IceGore3>()
                && iceGore3VisualStates != null
                && goreGenerations.TryGetValue(gore, out long goreGeneration))
            {
                iceGore3VisualStates[gore] =
                    new IceGore3VisualState(goreGeneration);
            }

            // Vanilla death gores are registered at creation time. This gives each
            // gore an exact NPC owner and eliminates any need for a later proximity
            // scan. Dedicated ice gore types are explicitly tracked after their
            // caller applies the final scale.
            if (!IsDedicatedIceGoreType(gore.type)
                && TryGetNPCGoreOwner(source, out NPC owner)
                && ShouldTrackFrozenDeathGore(owner))
            {
                TrackFrozenGore(gore);
            }
        }

        private int StampGoreCreationTick(
            On.Terraria.Gore.orig_NewGore_IEntitySource_Vector2_Vector2_int_float orig,
            IEntitySource source,
            Vector2 position,
            Vector2 velocity,
            int type,
            float scale)
        {
            int index = orig(source, position, velocity, type, scale);
            if (index >= 0 && index < Main.maxGore)
                RecordGoreCreation(Main.gore[index], source);
            return index;
        }

        private Gore StampGoreCreationTickPerfect(
            On.Terraria.Gore.orig_NewGorePerfect_IEntitySource_Vector2_Vector2_int_float orig,
            IEntitySource source,
            Vector2 position,
            Vector2 velocity,
            int type,
            float scale)
        {
            Gore gore = orig(source, position, velocity, type, scale);
            RecordGoreCreation(gore, source);
            return gore;
        }

        private static bool TryGetNPCGoreOwner(
            IEntitySource source,
            out NPC owner)
        {
            owner = null;

            switch (source)
            {
                case EntitySource_Death deathSource when deathSource.Entity is NPC deathNPC:
                    owner = deathNPC;
                    break;

                case EntitySource_Parent parentSource when parentSource.Entity is NPC parentNPC:
                    owner = parentNPC;
                    break;

                case EntitySource_HitEffect hitEffectSource when hitEffectSource.Entity is NPC hitEffectNPC:
                    owner = hitEffectNPC;
                    break;
            }

            return owner != null;
        }

        private static bool IsDedicatedIceGoreType(int goreType)
        {
            return goreType == ModContent.GoreType<IceGore1>()
                || goreType == ModContent.GoreType<IceGore2>()
                || goreType == ModContent.GoreType<IceGore3>();
        }

        private static bool ShouldTrackFrozenDeathGore(NPC owner)
        {
            return owner != null
                && owner.life <= 0
                && !CharredNPCVisualManager.HasCharredGoreEffect(owner.whoAmI)
                && (owner.HasBuff(ModContent.BuffType<EnemyFrozen>())
                    || FrozenNPCVisualManager.HasChilledGoreEffect(owner.whoAmI));
        }

        private void Hook_Main_DrawGore(On.Terraria.Main.orig_DrawGore orig, Main self)
        {
            modifiedGoreReferences.Clear();
            modifiedGoreAlphas.Clear();
            int chilledHitGoreType = ModContent.GoreType<ChilledHitGore>();
            int iceGore3Type = ModContent.GoreType<IceGore3>();
            bool hasChilledHitGores = false;

            for (int index = 0; index < Main.maxGore; index++)
            {
                Gore gore = Main.gore[index];
                if (gore == null || !gore.active)
                    continue;

                bool isChilledHitGore = gore.type == chilledHitGoreType;
                bool usesFrozenAppearance = trackedGoreSet.Contains(gore)
                    || appearanceOnlyGoreSet.Contains(gore);
                if (gore.type == iceGore3Type)
                {
                    RecordIceGore3DrawDiagnostic(gore, usesFrozenAppearance);
                }

                if (!isChilledHitGore && !usesFrozenAppearance)
                    continue;

                hasChilledHitGores |= isChilledHitGore;
                modifiedGoreReferences.Add(gore);
                modifiedGoreAlphas.Add(gore.alpha);
                gore.alpha = 255;
            }

            try
            {
                orig(self);
            }
            finally
            {
                for (int index = 0; index < modifiedGoreReferences.Count; index++)
                {
                    modifiedGoreReferences[index].alpha = modifiedGoreAlphas[index];
                }
            }

            DrawFrozenGores();
            if (hasChilledHitGores)
                DrawChilledHitGores(chilledHitGoreType);
        }

        private static void DrawChilledHitGores(int chilledHitGoreType)
        {
            SpriteBatch spriteBatch = Main.spriteBatch;
            spriteBatch.End();
            spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                SamplerState.PointClamp,
                DepthStencilState.None,
                RasterizerState.CullNone,
                null,
                Main.GameViewMatrix.ZoomMatrix);

            for (int index = 0; index < Main.maxGore; index++)
            {
                Gore gore = Main.gore[index];
                if (gore == null || !gore.active || gore.type != chilledHitGoreType)
                    continue;

                Texture2D texture = GetGoreTexture(gore);
                if (texture == null)
                    continue;

                Rectangle sourceRectangle = gore.Frame.GetSourceRectangle(texture);
                Vector2 origin = sourceRectangle.Size() * 0.5f;
                Vector2 drawPosition = gore.position + origin - Main.screenPosition;
                float effectStrength = ChilledHitGore.GetVisualStrength(gore);
                spriteBatch.Draw(
                    texture,
                    drawPosition,
                    sourceRectangle,
                    GetFrozenGoreDrawColor(gore.position) * effectStrength,
                    gore.rotation,
                    origin,
                    gore.scale,
                    SpriteEffects.None,
                    0f);

                Vector2 goreCenter = gore.position
                    + new Vector2(sourceRectangle.Width * 0.5f, sourceRectangle.Height * 0.5f);
                AddIceGoreLight(gore, goreCenter, effectStrength * 0.8f);
            }

            spriteBatch.End();
            spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.Additive,
                SamplerState.PointClamp,
                DepthStencilState.None,
                RasterizerState.CullNone,
                null,
                Main.GameViewMatrix.ZoomMatrix);

            for (int index = 0; index < Main.maxGore; index++)
            {
                Gore gore = Main.gore[index];
                if (gore == null || !gore.active || gore.type != chilledHitGoreType)
                    continue;

                Texture2D texture = GetGoreTexture(gore);
                if (texture == null)
                    continue;

                Rectangle sourceRectangle = gore.Frame.GetSourceRectangle(texture);
                Vector2 origin = sourceRectangle.Size() * 0.5f;
                Vector2 drawPosition = gore.position + origin - Main.screenPosition;
                float effectStrength = ChilledHitGore.GetVisualStrength(gore);
                spriteBatch.Draw(
                    texture,
                    drawPosition,
                    sourceRectangle,
                    GetFrozenGoreGlowColor(1f - effectStrength),
                    gore.rotation,
                    origin,
                    gore.scale,
                    SpriteEffects.None,
                    0f);
            }

            spriteBatch.End();
            spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                Main.DefaultSamplerState,
                DepthStencilState.None,
                Main.Rasterizer,
                null,
                Main.Transform);
        }

        private static void DrawFrozenGores()
        {
            if (Main.dedServ
                || (trackedGores.Count == 0 && appearanceOnlyGores.Count == 0))
            {
                return;
            }

            SpriteBatch spriteBatch = Main.spriteBatch;
            int currentTick = (int)Main.GameUpdateCount;
            if (!HasVisibleFrozenGore(currentTick))
                return;

            spriteBatch.End();
            spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                SamplerState.PointClamp,
                DepthStencilState.None,
                RasterizerState.CullNone,
                null,
                Main.GameViewMatrix.ZoomMatrix);

            for (int index = trackedGores.Count - 1; index >= 0; index--)
            {
                FrozenGoreData data = trackedGores[index];
                float progress = (currentTick - data.StartTick) / (float)data.Duration;
                DrawFrozenGoreBase(data.GoreReference, progress, emitAmbientDust: true);
            }

            for (int index = appearanceOnlyGores.Count - 1; index >= 0; index--)
            {
                AppearanceOnlyGoreData data = appearanceOnlyGores[index];
                float progress = (currentTick - data.StartTick) / (float)data.Duration;
                DrawFrozenGoreBase(data.GoreReference, progress, emitAmbientDust: false);
            }

            spriteBatch.End();
            spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.Additive,
                SamplerState.PointClamp,
                DepthStencilState.None,
                RasterizerState.CullNone,
                null,
                Main.GameViewMatrix.ZoomMatrix);

            for (int index = trackedGores.Count - 1; index >= 0; index--)
            {
                FrozenGoreData data = trackedGores[index];
                float progress = (currentTick - data.StartTick) / (float)data.Duration;
                DrawFrozenGoreGlow(data.GoreReference, progress);
            }

            for (int index = appearanceOnlyGores.Count - 1; index >= 0; index--)
            {
                AppearanceOnlyGoreData data = appearanceOnlyGores[index];
                float progress = (currentTick - data.StartTick) / (float)data.Duration;
                DrawFrozenGoreGlow(data.GoreReference, progress);
            }

            spriteBatch.End();
            spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                Main.DefaultSamplerState,
                DepthStencilState.None,
                Main.Rasterizer,
                null,
                Main.Transform);
        }

        private static void DrawFrozenGoreBase(
            Gore gore,
            float progress,
            bool emitAmbientDust)
        {
            if (!IsRoughlyOnScreen(gore) || progress >= 1f)
                return;

            float visualOpacity = GetFrozenGoreVisualOpacity(gore);
            if (visualOpacity <= 0f)
                return;

            Texture2D texture = GetGoreTexture(gore);
            if (texture == null)
                return;

            Rectangle sourceRectangle = gore.Frame.GetSourceRectangle(texture);
            int frameWidth = sourceRectangle.Width;
            int frameHeight = sourceRectangle.Height;
            Vector2 origin = sourceRectangle.Size() * 0.5f;
            Vector2 drawPosition = gore.position + origin - Main.screenPosition;
            float effectStrength = MathHelper.Clamp(1f - progress, 0f, 1f);
            bool isIceGore1 = gore.type == ModContent.GoreType<IceGore1>();
            float lightIntensity = effectStrength * 0.8f;
            if (isIceGore1)
                lightIntensity *= gore.scale;

            Main.spriteBatch.Draw(
                texture,
                drawPosition,
                sourceRectangle,
                GetFrozenGoreDrawColor(gore.position) * visualOpacity,
                gore.rotation,
                origin,
                gore.scale,
                SpriteEffects.None,
                0f);

            if (gore.type == ModContent.GoreType<IceGore3>()
                && visualOpacity >= 1f
                && iceGore3VisualStates.TryGetValue(gore, out IceGore3VisualState state)
                && !state.VisibleDrawDiagnosticLogged)
            {
                state.VisibleDrawDiagnosticLogged = true;
                if (TryConsumeIceGore3VisibilityDiagnostic())
                {
                    SariaDebug.LogSilent(
                        "IceGore3Visibility",
                        $"VISIBLE_DRAW tick={Main.GameUpdateCount} generation={state.GoreGeneration} "
                            + $"position={gore.position} velocity={gore.velocity} "
                            + $"frame={sourceRectangle} scale={gore.scale:F3} "
                            + $"alpha={gore.alpha} opacity={visualOpacity:F3}");
                }
            }

            Vector2 goreCenter = gore.position
                + new Vector2(frameWidth * 0.5f, frameHeight * 0.5f);
            AddIceGoreLight(gore, goreCenter, lightIntensity * visualOpacity);

            if (!emitAmbientDust)
                return;

            if (Main.rand.NextBool(20) && TryReserveFrozenGoreDustSlot())
            {
                Vector2 dustPosition = gore.position
                    + new Vector2(Main.rand.NextFloat(frameWidth), Main.rand.NextFloat(frameHeight));
                Vector2 dustVelocity = new Vector2(
                    Main.rand.NextFloat(-1f, 1f),
                    Main.rand.NextFloat(-1.5f, 0.5f));
                Dust fog = Dust.NewDustPerfect(
                    dustPosition,
                    ModContent.DustType<Fog>(),
                    dustVelocity,
                    0,
                    default,
                    1.2f);
                fog.noGravity = true;
            }

            if (Main.rand.NextBool(350) && TryReserveFrozenGoreDustSlot())
            {
                Vector2 dustPosition = gore.position
                    + new Vector2(Main.rand.NextFloat(frameWidth), Main.rand.NextFloat(frameHeight));
                Dust ringFog = Dust.NewDustPerfect(
                    dustPosition,
                    ModContent.DustType<SnowRingFog>(),
                    Vector2.Zero,
                    0,
                    default,
                    1f);
                ringFog.noGravity = true;
            }

            if (Main.rand.NextBool(60) && TryReserveFrozenGoreDustSlot())
            {
                Vector2 dustPosition = gore.position
                    + new Vector2(Main.rand.NextFloat(frameWidth), Main.rand.NextFloat(frameHeight));
                Dust snow = Dust.NewDustPerfect(
                    dustPosition,
                    ModContent.DustType<Snow2>(),
                    Vector2.Zero,
                    0,
                    default,
                    Main.rand.NextFloat(0.5f, 1f));
                snow.noGravity = true;
                snow.velocity *= 0.1f;
            }
        }

        private static void DrawFrozenGoreGlow(Gore gore, float progress)
        {
            if (!IsRoughlyOnScreen(gore) || progress >= 1f)
                return;

            float visualOpacity = GetFrozenGoreVisualOpacity(gore);
            if (visualOpacity <= 0f)
                return;

            Texture2D texture = GetGoreTexture(gore);
            if (texture == null)
                return;

            Rectangle sourceRectangle = gore.Frame.GetSourceRectangle(texture);
            Vector2 origin = sourceRectangle.Size() * 0.5f;
            Vector2 drawPosition = gore.position + origin - Main.screenPosition;
            Main.spriteBatch.Draw(
                texture,
                drawPosition,
                sourceRectangle,
                GetFrozenGoreGlowColor(progress) * visualOpacity,
                gore.rotation,
                origin,
                gore.scale,
                SpriteEffects.None,
                0f);
        }

        private static bool HasVisibleFrozenGore(int currentTick)
        {
            for (int index = 0; index < trackedGores.Count; index++)
            {
                FrozenGoreData data = trackedGores[index];
                float progress = (currentTick - data.StartTick) / (float)data.Duration;
                if (progress < 1f
                    && GetFrozenGoreVisualOpacity(data.GoreReference) > 0f
                    && IsRoughlyOnScreen(data.GoreReference))
                    return true;
            }

            for (int index = 0; index < appearanceOnlyGores.Count; index++)
            {
                AppearanceOnlyGoreData data = appearanceOnlyGores[index];
                float progress = (currentTick - data.StartTick) / (float)data.Duration;
                if (progress < 1f
                    && GetFrozenGoreVisualOpacity(data.GoreReference) > 0f
                    && IsRoughlyOnScreen(data.GoreReference))
                    return true;
            }

            return false;
        }

        private static float GetFrozenGoreVisualOpacity(Gore gore)
        {
            if (gore == null)
                return 0f;

            if (gore.type == ModContent.GoreType<IceGore3>())
                return GetIceGore3VisualOpacity(gore);

            return 1f;
        }

        private static bool IsRoughlyOnScreen(Gore gore)
        {
            if (gore == null || !gore.active)
                return false;

            float scale = Math.Max(0.1f, gore.scale);
            float width = Math.Max(16f, gore.Width * scale);
            float height = Math.Max(16f, gore.Height * scale);
            float left = Main.screenPosition.X - ScreenCullPadding;
            float top = Main.screenPosition.Y - ScreenCullPadding;
            float right = Main.screenPosition.X + Main.screenWidth + ScreenCullPadding;
            float bottom = Main.screenPosition.Y + Main.screenHeight + ScreenCullPadding;
            return gore.position.X + width >= left
                && gore.position.X <= right
                && gore.position.Y + height >= top
                && gore.position.Y <= bottom;
        }

        private static bool IsCompletionRoughlyOnScreen(Vector2 center, float radius)
        {
            float padding = ScreenCullPadding + Math.Max(1f, radius);
            return center.X >= Main.screenPosition.X - padding
                && center.X <= Main.screenPosition.X + Main.screenWidth + padding
                && center.Y >= Main.screenPosition.Y - padding
                && center.Y <= Main.screenPosition.Y + Main.screenHeight + padding;
        }

        private static Texture2D GetGoreTexture(Gore gore)
        {
            if (gore == null || gore.type < 0 || gore.type >= TextureAssets.Gore.Length)
                return null;

            return TextureAssets.Gore[gore.type].Value;
        }

        private static void CaptureGoreSnapshot(
            Gore gore,
            out Vector2 position,
            out Vector2 center,
            out float radius)
        {
            position = gore?.position ?? Vector2.Zero;
            float scale = Math.Max(0.1f, gore?.scale ?? 1f);
            float frameWidth = Math.Max(1f, gore?.Width ?? 16);
            float frameHeight = Math.Max(1f, gore?.Height ?? 16);

            if (gore != null && gore.type >= 0 && gore.type < TextureAssets.Gore.Length)
            {
                var textureAsset = TextureAssets.Gore[gore.type];
                if (textureAsset?.IsLoaded == true && textureAsset.Value != null)
                {
                    Rectangle frame = gore.Frame.GetSourceRectangle(textureAsset.Value);
                    frameWidth = Math.Max(1f, frame.Width);
                    frameHeight = Math.Max(1f, frame.Height);
                }
            }

            center = position + new Vector2(frameWidth * 0.5f, frameHeight * 0.5f);
            radius = Math.Max(frameWidth, frameHeight) * 0.5f * scale;
        }

        public static void MarkNPCFrozen(NPC npc)
        {
            if (npc != null && npc.active)
                FrozenNPCVisualManager.MarkNPCAsFrozen(npc.whoAmI);
        }
    }
}
