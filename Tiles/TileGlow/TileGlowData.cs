using Microsoft.Xna.Framework;

namespace SariaMod.TileGlow
{
    public struct TileGlowData
    {
        /// <summary>
        /// The game tick when this glow started
        /// </summary>
        public int StartTick;

        // Server-domain attack identity, not a rebased lifetime or draw clock.
        internal int ArtworkStamp;

        // Keep the first brightening animation independent of later lifetime refreshes.
        internal int RampUpStartTick;
        internal float RampUpDuration;

        // Capacity pressure has its own clock. Do not change the last-hit age,
        // normal lifetime or displayed history when retiring an old entry.
        internal const int PressureFadeTicks = 120;
        internal const int PressureFadeTailTicks = 36;
        internal bool PressureFading;
        internal int PressureFadeStartTick;

        internal void BeginPressureFade(int currentTick)
        {
            if (PressureFading) return;
            PressureFading = true;
            PressureFadeStartTick = currentTick;
        }

        private const float VisualSmoothingTicks = 12f;
        private const int MaxVisualElapsedTicks = 60;
        private static readonly Vector4 FrostWhite = new Color(245, 252, 255).ToVector4();
        private static readonly Vector4 LateFrostCyan = new Color(216, 242, 255).ToVector4();

        // RGB is the glow contribution; W is its opacity after intensity scaling.
        private Vector4 visualState;
        private int lastVisualTick;
        internal Vector4 VisualState => visualState;
        internal int CachedDepth;
        internal int NextDepthTick;
        internal Vector4 DrawState;
        internal int DrawTick;
        internal IceFrostMaterial.Grid MaterialDrawState;
        internal int MaterialDrawTick;

        internal void SeedVisual(Vector4 value, int tick)
        {
            visualState = value;
            lastVisualTick = tick;
        }
        
        /// <summary>
        /// How long the glow should last in ticks (600 = 10 seconds)
        /// </summary>
        public int Duration;
        
        /// <summary>
        /// Distance from the center of the cold wave (0 = center, higher = edge)
        /// Tiles closer to center glow brighter and longer
        /// </summary>
        public float DistanceFromCenter;
        
        /// <summary>
        /// Maximum distance from center when this tile was affected
        /// Used to normalize distance calculations
        /// </summary>
        public float MaxRadius;
        
        /// <summary>
        /// Retained chill after opposing heat (0-1), separate from natural fading.
        /// </summary>
        public float Intensity;

        // Presentation ownership only. Never enters chill strength, expiration,
        // collision, network thermal opposition, or the damage system. A fresh
        // frost application constructs a new value and can frost this art again.
        internal float VisualHeatSuppression;
        
        public TileGlowData(int startTick, int duration, float distanceFromCenter, float maxRadius)
        {
            StartTick = startTick;
            ArtworkStamp = ThermalArtworkClock.ApplicationTick(startTick);
            Duration = duration;
            DistanceFromCenter = distanceFromCenter;
            MaxRadius = maxRadius;
            Intensity = 1f;
            VisualHeatSuppression = 0f;
            RampUpStartTick = startTick;
            PressureFading = false;
            PressureFadeStartTick = 0;
            float normalizedDistance = maxRadius > 0f ? distanceFromCenter / maxRadius : 0f;
            RampUpDuration = duration * MathHelper.Lerp(0.5f, 0.1f, normalizedDistance) * 0.15f;
            visualState = Vector4.Zero;
            lastVisualTick = startTick;
            CachedDepth = 0;
            NextDepthTick = 0;
            DrawState = Vector4.Zero;
            DrawTick = 0;
            MaterialDrawState = default;
            MaterialDrawTick = 0;
        }
        
        /// <summary>
        /// Calculate the normalized distance (0 = center, 1 = edge)
        /// </summary>
        public float NormalizedDistance => MaxRadius > 0 ? DistanceFromCenter / MaxRadius : 0f;

        internal static float BoundaryWeight(float normalizedDistance)
        {
            float edge = MathHelper.Clamp((normalizedDistance - 0.75f) * 4f, 0f, 1f);
            return 1f - edge * edge * (3f - 2f * edge);
        }

        private float GetSmoothFade(int currentTick, float normalizedDistance)
        {
            float progress = MathHelper.Clamp(GetProgress(currentTick), 0f, 1f);
            float fadeStart = MathHelper.Lerp(0.75f, 0.35f, normalizedDistance);
            float fade = MathHelper.Clamp((progress - fadeStart) / (1f - fadeStart), 0f, 1f);
            float naturalFade = fade * fade * (3f - 2f * fade);
            if (!PressureFading) return naturalFade;
            float pressure = MathHelper.Clamp((currentTick - PressureFadeStartTick) / (float)PressureFadeTicks, 0f, 1f);
            pressure = pressure * pressure * (3f - 2f * pressure);
            return 1f - (1f - naturalFade) * (1f - pressure);
        }

        private static float ChillStrength(float normalizedDistance, float smoothFade) =>
            MathHelper.Lerp(1f, 0.7f, normalizedDistance) * (1f - smoothFade) * BoundaryWeight(normalizedDistance);

        internal float GetChillStrength(int currentTick)
        {
            if (Duration <= 0 || IsExpired(currentTick)) return 0f;
            float distance = MathHelper.Clamp(NormalizedDistance, 0f, 1f);
            return ChillStrength(distance, GetSmoothFade(currentTick, distance)) * Intensity;
        }

        internal void ReduceChillByHeat(float heat, int currentTick)
        {
            Intensity = System.Math.Min(Intensity, 1f - MathHelper.Clamp(heat, 0f, 1f));
            // Retain the display history for a smooth melt, then release the
            // empty entry using the already synchronized retirement clock.
            if (Intensity <= 0f) BeginPressureFade(currentTick);
        }

        // A soft rim can renew stronger chill, but must not replace it with its
        // weaker profile. Compare current chill, not the historical peak or a
        // camera/depth-dependent display sample. The new lifetime stays intact.
        internal void PreserveStrongerChillFrom(TileGlowData previous, int currentTick)
        {
            float distance = MathHelper.Clamp(NormalizedDistance, 0f, 1f);
            if (distance > 0.75f && ChillStrength(distance, 0f) <= previous.GetChillStrength(currentTick))
            {
                DistanceFromCenter = previous.DistanceFromCenter;
                MaxRadius = previous.MaxRadius;
            }
        }
        
        /// <summary>
        /// Check if this glow has expired
        /// </summary>
        public bool IsExpired(int currentTick)
        {
            return currentTick - StartTick > Duration
                || (PressureFading && currentTick - PressureFadeStartTick > PressureFadeTicks + PressureFadeTailTicks);
        }
        
        /// <summary>
        /// Get the current progress of the glow (0 = just started, 1 = finished)
        /// </summary>
        public float GetProgress(int currentTick)
        {
            int elapsed = currentTick - StartTick;
            return elapsed / (float)Duration;
        }

        /// <summary>
        /// Recharging restarts fading, not the initial blue-to-bright animation.
        /// Preserve that animation's original length even if the new radius changes.
        /// </summary>
        public float GetColorProgress(int currentTick)
        {
            float progress = GetProgress(currentTick);
            if (StartTick == RampUpStartTick)
                return progress;

            float rampEnd = MathHelper.Lerp(0.5f, 0.1f, NormalizedDistance) * 0.15f;
            float rampAmount = RampUpDuration > 0f
                ? MathHelper.Clamp((currentTick - RampUpStartTick) / RampUpDuration, 0f, 1f)
                : 1f;
            return System.Math.Max(progress, rampAmount * rampEnd);
        }

        /// <summary>
        /// Advance the stored glow contribution and opacity toward the current
        /// tick's palette and strength. Repeated or older ticks leave it unchanged.
        /// Callers must retain this mutated struct so updates and drawing share it.
        /// </summary>
        public Vector4 AdvanceVisual(int currentTick, int buriedDepth)
        {
            long elapsed = (long)currentTick - lastVisualTick;
            if (elapsed <= 0)
                return visualState;

            Vector4 target = Vector4.Zero;
            if (Duration > 0 && !IsExpired(currentTick) && buriedDepth < 3)
            {
                float normalizedDist = MathHelper.Clamp(NormalizedDistance, 0f, 1f);
                float smoothFade = GetSmoothFade(currentTick, normalizedDist);

                // Keep all three visible layers pale as they lose strength.
                float depthWeight = buriedDepth == 2 ? 0.18f : buriedDepth == 1 ? 0.55f : 1f;
                Vector4 glowColor = Vector4.Lerp(FrostWhite, LateFrostCyan, smoothFade);
                target = glowColor * (ChillStrength(normalizedDist, smoothFade) * depthWeight * Intensity
                    * (1f - VisualHeatSuppression));
            }

            // One bounded step also handles tiles that were not updated for a while.
            float elapsedTicks = System.Math.Min(elapsed, MaxVisualElapsedTicks);
            float blend = 1f - (float)System.Math.Exp(-elapsedTicks / VisualSmoothingTicks);
            visualState = Vector4.Lerp(visualState, target, blend);
            lastVisualTick = currentTick;
            return visualState;
        }

        /// <summary>
        /// Continue an unexpired entry's current visual state after a recharge.
        /// Advances a copy of the previous entry to this tick and transfers only
        /// its visual state and timestamp. Lifetime, footprint and ramp timing
        /// remain the caller's responsibility.
        /// </summary>
        public void ContinueVisualFrom(TileGlowData previous, int currentTick, int buriedDepth)
        {
            previous.AdvanceVisual(currentTick, buriedDepth);
            visualState = previous.visualState;
            lastVisualTick = previous.lastVisualTick;
        }
    }
}
