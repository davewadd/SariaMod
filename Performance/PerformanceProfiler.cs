using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace SariaMod.Performance
{
    /// <summary>
    /// Main-thread profiler used by both broad tModLoader update phases and
    /// focused SariaMod hot paths. Measurement consists of two timestamp reads
    /// and fixed-array additions, with no hot-path heap allocation.
    /// </summary>
    public static partial class PerformanceProfiler
    {
        private const int HistoryLength = 600;
        private const int HitchPreFrames = 120;
        private const int HitchPostFrames = 60;
        private const double HitchThresholdMilliseconds = 33.333d;
        private const double SnapshotIntervalSeconds = 0.25d;
        private const double TelemetryIntervalSeconds = 1d;
        public const int MaximumCaptureSeconds = 600;

        private static readonly int CategoryCount = (int)PerformanceCategory.Count;
        private static readonly int CounterCount = (int)PerformanceCounter.Count;
        private static readonly double TimestampToMilliseconds = 1000d / Stopwatch.Frequency;
        private static readonly long SnapshotIntervalTicks = (long)(Stopwatch.Frequency * SnapshotIntervalSeconds);
        private static readonly long TelemetryIntervalTicks = (long)(Stopwatch.Frequency * TelemetryIntervalSeconds);

        private enum CategoryDomain : byte
        {
            Unassigned,
            Update,
            Render
        }

        private static readonly CategoryDomain[] CategoryDomains = CreateCategoryDomains();
        private static readonly long[] CurrentUpdateCategoryTicks = new long[CategoryCount];
        private static readonly int[] CurrentUpdateCategoryCalls = new int[CategoryCount];
        private static readonly long[] CurrentRenderCategoryTicks = new long[CategoryCount];
        private static readonly int[] CurrentRenderCategoryCalls = new int[CategoryCount];
        private static readonly int[] CurrentCategoryDepth = new int[CategoryCount];
        // Bytes the timing thread allocated inside each category's outermost scope
        // since the last telemetry line (performance-allocations-*.csv). Added
        // 2026-10-31: 140-520 KB per frame caused garbage-collection pauses that
        // landed in whatever timing was open (tail building showed 15 ms of them).
        private static readonly long[] CategoryAllocatedBytes = new long[CategoryCount];
        private static readonly long[] CategoryAllocationStart = new long[CategoryCount];
        private static long _allocationIntervalStart;
        private static readonly long[][] UpdateCategoryTickHistory = CreateLongHistory(CategoryCount);
        private static readonly int[][] UpdateCategoryCallHistory = CreateIntHistory(CategoryCount);
        private static readonly long[][] RenderCategoryTickHistory = CreateLongHistory(CategoryCount);
        private static readonly int[][] RenderCategoryCallHistory = CreateIntHistory(CategoryCount);
        private static readonly long[] LatestUpdateCategoryTicks = new long[CategoryCount];
        private static readonly long[] PendingUpdateCategoryTicks = new long[CategoryCount];
        private static readonly long[] PendingFrameUpdateCategoryTicks = new long[CategoryCount];
        private static readonly double[] UpdateHistory = new double[HistoryLength];
        private static readonly double[] FrameHistory = new double[HistoryLength];
        private static readonly PerformanceFrameSample[] FrameSamples = new PerformanceFrameSample[HistoryLength];
        private static readonly long[][] FrameCategoryTickHistory = CreateLongHistory(CategoryCount);
        private static readonly long[] FrameMaximumUpdateSequences = new long[HistoryLength];
        private static readonly DateTime[] FrameMaximumUpdateUtcTimes = new DateTime[HistoryLength];
        private static readonly double[] FrameMaximumUpdateMilliseconds = new double[HistoryLength];
        private static readonly long[][] FrameMaximumUpdateCategoryTickHistory =
            CreateLongHistory(CategoryCount);
        private static readonly double[] PercentileScratch = new double[HistoryLength];
        private static readonly long[] CounterGauges = new long[CounterCount];
        private static readonly long[] CounterIntervalTotals = new long[CounterCount];
        private static readonly long[] CounterRates = new long[CounterCount];
        private static readonly bool[] CounterIsGauge = new bool[CounterCount];

        private static readonly string[] CategoryNames =
        {
            "Full update",
            "All players",
            "All NPCs",
            "All projectiles",
            "All gore",
            "All items",
            "All dust",
            "World",
            "Spawn system",
            "Spawn refresh and biome scan",
            "NPC active checks",
            "NPC Saria anchor scans",
            "Global projectile AI",
            "Projectile reflection scans",
            "Burning buff updates",
            "Burning body flame draw",
            "Fire mask lookup",
            "Fire mask build",
            "Texture readback",
            "Rovabeam AI",
            "Rovabeam draw",
            "Rovabeam tile scans",
            "Rovabeam enemy hits",
            "Flame AI",
            "Flame draw",
            "Flame enemy hits",
            "Flame tile collision",
            "Tile heat apply",
            "Tile heat update",
            "Tile heat draw",
            "Tile heat collision",
            "Charred visuals update",
            "Burned gore update",
            "Burned gore draw",
            "Burned gore tracking",
            "Vanilla death effects",
            "Unattributed update",
            "Performance UI",
            "Profiler and logger",
            "Player burning flame draw",
            "Tile heat visible plan",
            "Tile heat spill build",
            "Tile heat dynamic details",
            "Tile heat alpha submit",
            "Tile heat alpha End",
            "Tile heat additive submit",
            "Tile heat additive End",
            "Tile heat overheat update",
            "Tile heat heated tiles update",
            "Tile heat visual states update",
            "Tile heat field update",
            "Tile heat effects update",
            "Tile heat screen update",
            "Heat visual cache (inclusive)",
            "Heat artwork field",
            "Heat artwork persistence",
            "Heat hazard band build",
            "Heat terrain draw (inclusive)",
            "Heat terrain foundation submit",
            "Heat native relief submit",
            "Heat terrain batch flush",
            "Heat hazard band draw (inclusive)",
            "Heat hazard band batch flush",
            "Heat vignette draw",
            "Frost apply (inclusive)",
            "Frost update (inclusive)",
            "Frost visual cache (inclusive)",
            "Frost wall cache",
            "Frost terrain material cache",
            "Frost mist cache",
            "Frost lighting",
            "Frost particle emission",
            "Frost breath proximity",
            "Frost terrain draw (inclusive)",
            "Frost terrain batch flush",
            "Frost native tile lighting",
            "Frost mist draw",
            "Frost screen update",
            "Frost vignette draw",
            "Thermal sprite coating CPU",
            "Thermal coated batch flush (includes native)",
            "NPC AI (inclusive, recording)",
            "NPC vanilla AI (recording)",
            "Projectile AI (inclusive, recording)",
            "Projectile vanilla AI (recording)",
            "NPC hit effects (inclusive, recording)",
            "NPC death check (inclusive, recording)",
            "Projectile kill (inclusive, recording)",
            "SariaMod global NPC AI (recording)",
            "SariaMod NPC hit effects (recording)",
            "SariaMod NPC on-kill (recording)",
            "Saria companion AI (inclusive)",
            "SariaMod NPC sound playback (recording)",
            "Saria follow trail (inclusive)",
            "Saria follow route (inclusive)",
            "Saria path search (inclusive)",
            "Saria follow steering",
            "Saria follow recovery",
            "Saria follow water movement",
            "Saria remote follow",
            "Saria follow route validation",
            "Locator visual update (inclusive)",
            "Locator original effect update",
            "Locator shimmer emission",
            "Locator shimmer particle update",
            "Locator visual draw (inclusive)",
            "Locator original triangle draw",
            "Locator diamond rings",
            "Locator core and light",
            "Locator tail draw (inclusive)",
            "Locator tail geometry",
            "Locator tail batch flush (shared)",
            "Locator tail GPU submission",
            "Locator tail batch restore",
            "Locator tail lighting",
            "Locator ring pattern update",
            "Psychic body update",
            "Psychic pellet group update",
            "Psychic pellet flight update",
            "Full drawing (inclusive)",
            "Frame presentation and waits",
            "Terrain drawing (inclusive)",
            "Background drawing (inclusive)",
            "Liquid drawing (inclusive)",
            "NPC drawing (inclusive)",
            "Projectile drawing (inclusive)",
            "Player drawing (inclusive)",
            "Dust and gore drawing",
            "Interface drawing (inclusive)",
            "Map preparation and drawing",
            "Lighting preparation",
            "Render target preparation",
            "Camera and destination lighting",
            "Asset transfer after drawing",
            "Pellet separation scans",
            "Pellet target searches",
            "Pellet field searches",
            "Lightning and triangle emission",
            "Lightning and triangle update (includes lights)",
            "Lightning and triangle sprite preparation",
            "Lightning and triangle camera checks",
            "Pellet batch assembly (flight and orbit)",
            "Pellet heads",
            "Pellet orbit visual update",
            "Pellet orbit drawing (inclusive)",
            "Pellet orbit GPU submission",
            "Psychic guided triangles",
            "Psychic sprite GPU submission",
            "Pellet tail curve sampling",
            "Pellet tail vertices and alpha hooks",
            "Psychic hit visual update",
            "Psychic hit visual drawing",
            "Pellet startup sound",
            "Pellet native damage checks",
            "Field hit pellet spawning",
            "Barrier reserve visual update",
            "Barrier reserve drawing",
            "Psychic field flare drawing",
            "Psychic tile surface sampling",
            "Psychic tile surface drawing",
            "Psychic enemy field marks",
            "Psychic enemy mark drawing",
            "Psychic field crossing detection",
            "Native tile drawing",
            "Native wall drawing",
            "Native foreground tile rebuild",
            "Native background tile rebuild",
            "Native wall rebuild",
            "Psychic tile material preparation",
            "Psychic tile foundation submission",
            "Psychic tile relief submission",
            "Psychic tile batch flush",
            "Hookshot dash hitbox damage (native)",
            "Swarm pellet move and hit test",
            "Swarm pellet history and lifetime",
            "Swarm pellet keep on screen",
            "Swarm pellet triangles and lightning",
            "Psychic lifting enemies",
            "Psychic burst damage pass",
            "Psychic attack pellet batch",
            "Saria biome effects and face bubbles",
            "Saria Z-targets",
            "Saria enemy targeting",
            "Saria combat (SariaAI extension)",
            "Saria nearby threat scan",
            "Saria psychic body visuals",
            "Fire tile effect update",
            "Fire tile effect draw",
            "Ice tile effect update",
            "Ice tile effect draw",
            "Psychic tile effect update",
            "Psychic tile effect draw",
            "Psychic sprite and wall coating",
        };

        private static readonly string[] CounterNames =
        {
            "NPCs",
            "NPC slots",
            "Hostile NPCs",
            "Burning NPCs",
            "Charred NPCs",
            "Projectiles",
            "Rovabeams",
            "Flames",
            "Dust",
            "Gore",
            "Lethal vanilla hit effects/s",
            "Death dust granted/s",
            "Death dust suppressed/s",
            "Death gore granted/s",
            "Death gore suppressed/s",
            "Heated tiles",
            "Mask cache entries",
            "Mask alpha bytes",
            "Mask hits/s",
            "Mask misses/s",
            "Mask builds/s",
            "Mask evictions/s",
            "Mask pixels read/s",
            "Projectile slots scanned/s",
            "Saria anchor slots scanned/s",
            "Saria form",
            "Saria attack",
            "Reaj active",
            "Corrupt Mind",
            "Link Cable",
            "Heated tile additions/s",
            "Heated tile reheats/s",
            "Heated tile expirations/s",
            "Visual heat removals/s",
            "Optimized heat index rebuilds/s",
            "Visible heated tiles",
            "Visible molten tiles",
            "Heat spill targets",
            "Heat contour runs",
            "Heat sprite submissions",
            "Heat terrain materials",
            "Heat buffer growths/s",
            "Heat atlas builds/s",
            "Heat atlas validation failures/s",
            "Heat distortion active",
            "Heat distortion permille",
            "NPC body anchor resolutions/s",
            "NPC body anchor candidates scanned/s",
            "Hookshot collision attempts/s",
            "Hookshot pixel snaps/s",
            "Hookshot contact fallbacks/s",
            "Hookshot platform latches/s",
            "Hookshot collision attachments/s",
            "Hookshot retracts/s",
            "Hookshot trail recovery attempts/s",
            "Hookshot trail recovery successes/s",
            "Hookshot trail recovery failures/s",
            "Hookshot trail recovery samples/s",
            "Hookshot last resolver",
            "Heat visual cells",
            "Heat artwork cells",
            "Heat lingering artwork cells",
            "Heat beam samples",
            "Heat band sources",
            "Heat band nodes",
            "Heat band quads/s",
            "Heat terrain quads/s",
            "Frost active tiles",
            "Frost active walls",
            "Frost visible tiles",
            "Frost visible walls",
            "Frost geometry checks/s",
            "Frost mist sources",
            "Frost terrain quads/s",
            "Frost mist sprites/s",
            "Frost native tile tints/s",
            "Frost edge light sources",
            "Frost emitted particles/s",
            "Thermal heat coats/s",
            "Thermal frost coats/s",
            "Thermal wall coats/s",
            "Thermal coated flushes/s",
            "Thermal coating cap skips/s",
            "Thermal heat coating rollovers/s",
            "Thermal frost coating rollovers/s",
            "Thermal tile lookups/s",
            "Terrain tiles drawn in 9 pieces/s",
            "Terrain tiles drawn in 4 pieces/s",
            "Psychic object coats/s",
            "Psychic wall coats/s",
            "Sarias following",
            "Follow trail dots",
            "Follow path nodes",
            "Follow teleport windups",
            "Saria path searches/s",
            "Saria failed paths/s",
            "Saria path nodes visited/s",
            "Saria path node limits/s",
            "Saria unchanged failed paths reused/s",
            "Manual locators",
            "Saria locators",
            "Loop locators",
            "Locator loose shimmers",
            "Locator draws/s",
            "Locator tail vertices/s",
            "Locator tail triangles/s",
            "Locator tail batch flushes/s",
            "Locator original triangles/s",
            "Locator shimmers spawned/s",
            "Locator shimmers rejected/s",
            "Locator original dust spawned/s",
            "Locator original dust rejected/s",
            "Locator ring shimmers",
            "Psychic pellets created/s",
            "Psychic pellets released/s",
            "Psychic regroup events/s",
            "Psychic pellets recovered/s",
            "Psychic bodies",
            "Psychic pellet groups",
            "Locator pellets",
            "Stored psychic pellets",
            "Shape dust slots",
            "Shape points",
            "Lightning bolts",
            "Triangle shapes",
            "Flight pellets",
            "Orbit pellets",
            "Psychic hit visuals",
            "Shape point updates/s",
            "Shape sprites submitted/s",
            "Shape lights/s",
            "Pellet heads/s",
            "Flight batches/s",
            "Orbit batches/s",
            "Tail alpha calls/s",
            "Separation scans/s",
            "Target searches/s",
            "Field searches/s",
            "Pellet lightning suppressed/s",
            "Pellet triangles suppressed/s",
            "Visible pellets (visual budget)",
            "Field pellet spawn attempts/s",
            "Field pellet attempts without a slot/s",
            "Barrier reserve visuals",
            "Visible reserve trails",
            "Visible reserve heads",
            "Reserve trail samples",
            "Reserve geometry submissions",
            "Offscreen reserve segments skipped",
            "Active psychic fields",
            "Moving psychic fields",
            "Opening psychic fields",
            "Closing psychic fields",
            "Field zoom (per thousand)",
            "Field animation clock (milliseconds)",
            "Field camera X",
            "Field camera Y",
            "Active Sarias",
            "Other projectiles (excluding Sarias and fields)",
            "Entity sample update tick",
            "Psychic tile candidates per update",
            "Psychic tile surface samples",
            "Psychic tile quads per draw",
            "Psychic impact carriers",
            "Admitted psychic impact animations",
            "Damaging psychic small projectiles",
            "Water summon cores",
            "Water summon fields",
            "Rova centers",
            "DEBUG mode (1 ON, 0 OFF)",
            "Hookshot dash hits",
            "Hookshot dash kills",
            "GPU 3D use, this game (%)",
            "GPU 3D use, all apps on this graphics card (%)",
            "GPU dedicated memory, this game (MB)",
            "Swarm pellets",
            "Swarm strikes",
            "Swarm strikes held to a later tick",
            "Camera zoom (1000 is 100%)",
            "Tiles in view across",
            "Tiles in view down",
            "Heated tiles drawn in the fire image",
        };

        private static bool _initialized;
        private static bool _enabled = true;
        private static bool _updateCategoriesDirty;
        private static int _updateHead;
        private static int _updateHistoryCount;
        private static int _renderHead;
        private static int _renderHistoryCount;
        private static int _frameHead;
        private static int _frameHistoryCount;
        private static long _updateStartTimestamp;
        private static long _lastUpdateCompletedTimestamp;
        private static long _lastFrameTimestamp;
        private static long _lastSnapshotTimestamp;
        private static long _lastTelemetryTimestamp;
        private static long _lastRateTimestamp;
        private static long _measurementEpochStartTimestamp;
        private static long _lastAllocatedBytes;
        private static int _lastGc0;
        private static int _lastGc1;
        private static int _lastGc2;
        private static int _framesSinceRate;
        private static int _updatesSinceRate;
        private static double _framesPerSecond;
        private static double _updatesPerSecond;
        private static long _allocatedBytesPerSecond;
        private static int _gc0PerSecond;
        private static int _gc1PerSecond;
        private static int _gc2PerSecond;
        private static double _lastUpdateMilliseconds;
        private static double _pendingUpdateHitchMilliseconds;
        private static double _pendingFrameUpdateMilliseconds;
        private static int _pendingFrameUpdateCount;
        private static long _pendingUpdateSequence;
        private static DateTime _pendingUpdateUtc;
        private static long _sequence;
        private static long _frameSequence;
        private static long _updateSequence;
        private static DateTime _latestUpdateUtc;
        private static long _hitchCount;
        private static double _lastHitchMilliseconds;
        private static double _lastProfilerOverheadMilliseconds;
        private static long _timedCaptureEndTimestamp;
        private static bool _stopRecordingAfterTimedCapture;
        private static string _lastCapturePath = string.Empty;
        private static ActiveHitchCapture _activeHitch;
        private static PerformanceSnapshot _latestSnapshot = PerformanceSnapshot.Empty;

        public static bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                if (_initialized) Reset();
                else PerformanceFrameDiagnostics.Reset();
            }
        }

        public static bool IsCaptureEnabled => PerformanceTelemetryWriter.IsRecording;
        public static string RecordingPath => PerformanceTelemetryWriter.LiveLogPath;
        public static string SessionRecordingPath => PerformanceTelemetryWriter.SessionLogPath;
        public static string SpikeRecordingPath => PerformanceTelemetryWriter.SpikeLogPath;

        internal static long CurrentUpdateSequence => _updateSequence + (_updateStartTimestamp != 0L ? 1L : 0L);

        internal static long GetUpdateCategoryTicks(PerformanceCategory category)
        {
            return CurrentUpdateCategoryTicks[(int)category];
        }

        internal static bool IsMeasurementCurrent(long timestamp)
        {
            return _initialized && _enabled && timestamp >= _measurementEpochStartTimestamp;
        }

        internal static void CopyUpdateCategoryTicks(long[] destination)
        {
            Array.Copy(CurrentUpdateCategoryTicks, destination, CategoryCount);
        }

        internal static void Initialize()
        {
            if (CategoryNames.Length != CategoryCount || CounterNames.Length != CounterCount)
                throw new InvalidOperationException("Performance names must match their enum slots.");
            if (CategoryDomains.Length != CategoryCount)
                throw new InvalidOperationException("Every performance category must have one timing domain.");

            Array.Clear(CounterGauges, 0, CounterGauges.Length);
            Array.Clear(CounterIsGauge, 0, CounterIsGauge.Length);
            PerformanceTelemetryWriter.Initialize();
            _initialized = true;
            _enabled = true;
            _timedCaptureEndTimestamp = 0L;
            _stopRecordingAfterTimedCapture = false;
            Reset();
        }

        internal static void Shutdown()
        {
            PerformanceSlowdownCapture.EndWorld();
            if (_activeHitch != null)
                FinishHitchCapture();
            _initialized = false;
            _activeHitch = null;
            _timedCaptureEndTimestamp = 0L;
            _stopRecordingAfterTimedCapture = false;
            PerformanceTelemetryWriter.Stop();
            _latestSnapshot = PerformanceSnapshot.Empty;
        }

        public static PerformanceScope Measure(PerformanceCategory category)
        {
            return new PerformanceScope(category, BeginTiming(category));
        }

        public static long BeginTiming(PerformanceCategory category)
        {
            if (!_initialized || !_enabled || (uint)category >= (uint)PerformanceCategory.Count)
                return 0L;

            int index = (int)category;
            if (CurrentCategoryDepth[index]++ > 0)
                return -1L;
            CategoryAllocationStart[index] = GC.GetAllocatedBytesForCurrentThread();
            return Stopwatch.GetTimestamp();
        }

        public static void EndTiming(PerformanceCategory category, long startTimestamp)
        {
            if (startTimestamp == 0L || !_initialized || (uint)category >= (uint)PerformanceCategory.Count)
                return;

            int index = (int)category;
            if (CurrentCategoryDepth[index] > 0)
                CurrentCategoryDepth[index]--;
            if (startTimestamp > 0L)
                CategoryAllocatedBytes[index] += GC.GetAllocatedBytesForCurrentThread() - CategoryAllocationStart[index];
            if (startTimestamp < 0L
                || startTimestamp < _measurementEpochStartTimestamp
                || !_enabled)
                return;

            long elapsed = Stopwatch.GetTimestamp() - startTimestamp;
            if (elapsed < 0L)
                return;

            if (CategoryDomains[index] == CategoryDomain.Render)
            {
                CurrentRenderCategoryTicks[index] += elapsed;
                CurrentRenderCategoryCalls[index]++;
            }
            else
            {
                CurrentUpdateCategoryTicks[index] += elapsed;
                CurrentUpdateCategoryCalls[index]++;
                _updateCategoriesDirty = true;
            }
        }

        public static void SetCounter(PerformanceCounter counter, long value)
        {
            if ((uint)counter >= (uint)PerformanceCounter.Count)
                return;

            int index = (int)counter;
            CounterGauges[index] = value;
            CounterIsGauge[index] = true;
        }

        public static void IncrementCounter(PerformanceCounter counter, long amount = 1L)
        {
            if ((uint)counter >= (uint)PerformanceCounter.Count || amount == 0L)
                return;

            CounterIntervalTotals[(int)counter] += amount;
        }

        internal static void ResetCounter(PerformanceCounter counter)
        {
            if ((uint)counter >= (uint)PerformanceCounter.Count)
                return;

            int index = (int)counter;
            CounterGauges[index] = 0L;
            CounterIntervalTotals[index] = 0L;
            CounterRates[index] = 0L;
            CounterIsGauge[index] = false;
        }

        public static PerformanceSnapshot GetSnapshot()
        {
            return _latestSnapshot;
        }

        public static int CopyRecentFrames(PerformanceFrameSample[] destination)
        {
            if (destination == null || destination.Length == 0)
                return 0;

            int count = Math.Min(destination.Length, _frameHistoryCount);
            int start = (_frameHead - count + HistoryLength) % HistoryLength;
            for (int index = 0; index < count; index++)
                destination[index] = FrameSamples[(start + index) % HistoryLength];
            return count;
        }

        public static void SetCaptureEnabled(bool enabled)
        {
            _timedCaptureEndTimestamp = 0L;
            _stopRecordingAfterTimedCapture = false;
            PerformanceTelemetryWriter.SetRecording(enabled);
            PublishSnapshot(true);
        }

        public static void CaptureForSeconds(int seconds)
        {
            int safeSeconds = Math.Max(1, Math.Min(seconds, MaximumCaptureSeconds));
            _stopRecordingAfterTimedCapture = !PerformanceTelemetryWriter.IsRecording;
            PerformanceTelemetryWriter.SetRecording(true);
            _timedCaptureEndTimestamp = Stopwatch.GetTimestamp() + (long)(safeSeconds * (double)Stopwatch.Frequency);
            _lastCapturePath = PerformanceTelemetryWriter.SessionLogPath;
            PublishSnapshot(true);
        }

        public static void Reset()
        {
            HookshotCollisionDiagnostics.Reset();
            ResetCounter(PerformanceCounter.HookshotLastCollisionResolver);
            bool updateInProgress = _updateStartTimestamp != 0L;
            long now = Stopwatch.GetTimestamp();
            _measurementEpochStartTimestamp = now;

            if (_activeHitch != null)
                FinishHitchCapture();

            PerformanceFrameDiagnostics.Reset();
            _lastSpikeSummary = string.Empty;
            _lastSpikeNextCheck = string.Empty;

            Array.Clear(CurrentUpdateCategoryTicks, 0, CurrentUpdateCategoryTicks.Length);
            Array.Clear(CurrentUpdateCategoryCalls, 0, CurrentUpdateCategoryCalls.Length);
            _updateCategoriesDirty = false;
            Array.Clear(CurrentRenderCategoryTicks, 0, CurrentRenderCategoryTicks.Length);
            Array.Clear(CurrentRenderCategoryCalls, 0, CurrentRenderCategoryCalls.Length);
            Array.Clear(CurrentCategoryDepth, 0, CurrentCategoryDepth.Length);
            Array.Clear(LatestUpdateCategoryTicks, 0, LatestUpdateCategoryTicks.Length);
            Array.Clear(PendingUpdateCategoryTicks, 0, PendingUpdateCategoryTicks.Length);
            Array.Clear(PendingFrameUpdateCategoryTicks, 0, PendingFrameUpdateCategoryTicks.Length);
            for (int index = 0; index < CategoryCount; index++)
            {
                Array.Clear(UpdateCategoryTickHistory[index], 0, HistoryLength);
                Array.Clear(UpdateCategoryCallHistory[index], 0, HistoryLength);
                Array.Clear(RenderCategoryTickHistory[index], 0, HistoryLength);
                Array.Clear(RenderCategoryCallHistory[index], 0, HistoryLength);
                Array.Clear(FrameCategoryTickHistory[index], 0, HistoryLength);
                Array.Clear(
                    FrameMaximumUpdateCategoryTickHistory[index],
                    0,
                    HistoryLength);
            }

            Array.Clear(UpdateHistory, 0, UpdateHistory.Length);
            Array.Clear(FrameHistory, 0, FrameHistory.Length);
            Array.Clear(FrameSamples, 0, FrameSamples.Length);
            Array.Clear(
                FrameMaximumUpdateSequences,
                0,
                FrameMaximumUpdateSequences.Length);
            Array.Clear(
                FrameMaximumUpdateUtcTimes,
                0,
                FrameMaximumUpdateUtcTimes.Length);
            Array.Clear(
                FrameMaximumUpdateMilliseconds,
                0,
                FrameMaximumUpdateMilliseconds.Length);
            Array.Clear(CounterIntervalTotals, 0, CounterIntervalTotals.Length);
            Array.Clear(CounterRates, 0, CounterRates.Length);
            _updateHead = 0;
            _updateHistoryCount = 0;
            _renderHead = 0;
            _renderHistoryCount = 0;
            _frameHead = 0;
            _frameHistoryCount = 0;
            _updateStartTimestamp = updateInProgress ? now : 0L;
            _lastUpdateCompletedTimestamp = 0L;
            _lastFrameTimestamp = 0L;
            _lastSnapshotTimestamp = now;
            _lastTelemetryTimestamp = now;
            _lastRateTimestamp = now;
            _lastAllocatedBytes = GC.GetAllocatedBytesForCurrentThread();
            _lastGc0 = GC.CollectionCount(0);
            _lastGc1 = GC.CollectionCount(1);
            _lastGc2 = GC.CollectionCount(2);
            _framesSinceRate = 0;
            _updatesSinceRate = 0;
            _framesPerSecond = 0d;
            _updatesPerSecond = 0d;
            _allocatedBytesPerSecond = 0L;
            _gc0PerSecond = 0;
            _gc1PerSecond = 0;
            _gc2PerSecond = 0;
            _lastUpdateMilliseconds = 0d;
            _pendingUpdateHitchMilliseconds = 0d;
            _pendingFrameUpdateMilliseconds = 0d;
            _pendingFrameUpdateCount = 0;
            _pendingUpdateSequence = 0L;
            _pendingUpdateUtc = DateTime.MinValue;
            _sequence = 0L;
            _frameSequence = 0L;
            _updateSequence = 0L;
            _latestUpdateUtc = DateTime.MinValue;
            _hitchCount = 0L;
            _lastHitchMilliseconds = 0d;
            _lastProfilerOverheadMilliseconds = 0d;
            _activeHitch = null;
            _lastCapturePath = string.Empty;
            _latestSnapshot = BuildSnapshot(now);
        }

        internal static void BeginUpdate()
        {
            if (!_initialized || !_enabled)
                return;
            _updateStartTimestamp = Stopwatch.GetTimestamp();
        }

        internal static void CompleteUpdate()
        {
            if (!_initialized || !_enabled || _updateStartTimestamp == 0L)
                return;

            long now = Stopwatch.GetTimestamp();
            long elapsedTicks = now - _updateStartTimestamp;
            _updateStartTimestamp = 0L;
            if (elapsedTicks < 0L)
                return;

            _lastUpdateMilliseconds = elapsedTicks * TimestampToMilliseconds;
            CurrentUpdateCategoryTicks[(int)PerformanceCategory.FullUpdate] = elapsedTicks;
            CurrentUpdateCategoryCalls[(int)PerformanceCategory.FullUpdate] = 1;

            long phaseTicks =
                CurrentUpdateCategoryTicks[(int)PerformanceCategory.PlayersPhase]
                + CurrentUpdateCategoryTicks[(int)PerformanceCategory.NpcsPhase]
                + CurrentUpdateCategoryTicks[(int)PerformanceCategory.ProjectilesPhase]
                + CurrentUpdateCategoryTicks[(int)PerformanceCategory.GorePhase]
                + CurrentUpdateCategoryTicks[(int)PerformanceCategory.ItemsPhase]
                + CurrentUpdateCategoryTicks[(int)PerformanceCategory.DustPhase]
                + CurrentUpdateCategoryTicks[(int)PerformanceCategory.WorldPhase];
            long unattributedTicks = Math.Max(0L, elapsedTicks - phaseTicks);
            CurrentUpdateCategoryTicks[(int)PerformanceCategory.Unattributed] = unattributedTicks;
            CurrentUpdateCategoryCalls[(int)PerformanceCategory.Unattributed] = 1;
            TileEffectRollups.FillUpdate(CurrentUpdateCategoryTicks, CurrentUpdateCategoryCalls);

            int updateIndex = _updateHead;
            UpdateHistory[_updateHead] = _lastUpdateMilliseconds;
            for (int category = 0; category < CategoryCount; category++)
            {
                if (CategoryDomains[category] != CategoryDomain.Update)
                    continue;

                long ticks = CurrentUpdateCategoryTicks[category];
                UpdateCategoryTickHistory[category][updateIndex] = ticks;
                UpdateCategoryCallHistory[category][updateIndex] = CurrentUpdateCategoryCalls[category];
                LatestUpdateCategoryTicks[category] = ticks;
                PendingFrameUpdateCategoryTicks[category] += ticks;
                CurrentUpdateCategoryTicks[category] = 0L;
                CurrentUpdateCategoryCalls[category] = 0;
            }
            _updateCategoriesDirty = false;

            _updateHead = (_updateHead + 1) % HistoryLength;
            if (_updateHistoryCount < HistoryLength)
                _updateHistoryCount++;
            _updatesSinceRate++;
            _updateSequence++;
            _lastUpdateCompletedTimestamp = now;
            _latestUpdateUtc = DateTime.UtcNow;
            _pendingFrameUpdateMilliseconds += _lastUpdateMilliseconds;
            _pendingFrameUpdateCount++;

            if (_activeHitch != null)
            {
                _activeHitch.ObserveUpdate(
                    _updateSequence,
                    _latestUpdateUtc,
                    _lastUpdateMilliseconds,
                    LatestUpdateCategoryTicks);
            }

            if (_pendingUpdateSequence == 0L
                || _lastUpdateMilliseconds > _pendingUpdateHitchMilliseconds)
            {
                _pendingUpdateHitchMilliseconds = _lastUpdateMilliseconds;
                _pendingUpdateSequence = _updateSequence;
                _pendingUpdateUtc = _latestUpdateUtc;
                Array.Copy(
                    LatestUpdateCategoryTicks,
                    PendingUpdateCategoryTicks,
                    CategoryCount);
            }

            UpdateRatesIfDue(now);
            PublishSnapshot(false);
        }

        internal static void DiscardUpdate()
        {
            _updateStartTimestamp = 0L;
            // The frame limiter usually returns without any instrumented work.
            // Do not walk category arrays, advance histories or publish snapshots
            // for those hundreds of thousands of polling calls per second.
            if (!_updateCategoriesDirty)
                return;

            for (int category = 0; category < CategoryCount; category++)
            {
                if (CategoryDomains[category] != CategoryDomain.Update)
                    continue;
                CurrentUpdateCategoryTicks[category] = 0L;
                CurrentUpdateCategoryCalls[category] = 0;
            }
            _updateCategoriesDirty = false;
        }

        internal static void RecordFrame()
        {
            if (!_initialized || !_enabled)
                return;

            long now = Stopwatch.GetTimestamp();
            int renderIndex = CommitRenderCategories();
            if (_lastFrameTimestamp == 0L)
            {
                _lastFrameTimestamp = now;
                PerformanceFrameDiagnostics.Take(0, 0, false);
                ClearPendingFrameUpdateLink();
                UpdateRatesIfDue(now);
                PublishSnapshot(false);
                return;
            }

            double frameMilliseconds = (now - _lastFrameTimestamp) * TimestampToMilliseconds;
            _lastFrameTimestamp = now;
            if (frameMilliseconds < 0d)
            {
                ClearPendingFrameUpdateLink();
                UpdateRatesIfDue(now);
                PublishSnapshot(false);
                return;
            }

            bool hasFreshUpdate = _pendingFrameUpdateCount > 0;
            double updateAgeMilliseconds = _lastUpdateCompletedTimestamp > 0L
                ? Math.Max(0d, (now - _lastUpdateCompletedTimestamp) * TimestampToMilliseconds)
                : 0d;
            RecordFrameSample(
                frameMilliseconds,
                hasFreshUpdate ? _pendingFrameUpdateMilliseconds : 0d,
                true,
                renderIndex,
                true,
                updateAgeMilliseconds,
                hasFreshUpdate,
                _updateSequence,
                _latestUpdateUtc,
                _pendingFrameUpdateCount,
                PendingFrameUpdateCategoryTicks);
            UpdateRatesIfDue(now);
            PublishSnapshot(false);
        }

        internal static void RecordHeadlessUpdate()
        {
            if (!_initialized || !_enabled)
                return;

            long now = Stopwatch.GetTimestamp();
            double frameMilliseconds = _lastFrameTimestamp == 0L ? _lastUpdateMilliseconds
                : (now - _lastFrameTimestamp) * TimestampToMilliseconds;
            _lastFrameTimestamp = now;
            bool hasFreshUpdate = _pendingFrameUpdateCount > 0;
            RecordFrameSample(
                frameMilliseconds,
                hasFreshUpdate ? _pendingFrameUpdateMilliseconds : 0d,
                false,
                -1,
                false,
                0d,
                hasFreshUpdate,
                _updateSequence,
                _latestUpdateUtc,
                _pendingFrameUpdateCount,
                PendingFrameUpdateCategoryTicks);
        }

        private static int CommitRenderCategories()
        {
            int renderIndex = _renderHead;
            TileEffectRollups.FillRender(CurrentRenderCategoryTicks, CurrentRenderCategoryCalls);
            for (int category = 0; category < CategoryCount; category++)
            {
                if (CategoryDomains[category] != CategoryDomain.Render)
                    continue;

                RenderCategoryTickHistory[category][renderIndex] =
                    CurrentRenderCategoryTicks[category];
                RenderCategoryCallHistory[category][renderIndex] =
                    CurrentRenderCategoryCalls[category];
                CurrentRenderCategoryTicks[category] = 0L;
                CurrentRenderCategoryCalls[category] = 0;
            }

            _renderHead = (_renderHead + 1) % HistoryLength;
            if (_renderHistoryCount < HistoryLength)
                _renderHistoryCount++;
            return renderIndex;
        }

        private static void RecordFrameSample(
            double frameMilliseconds,
            double updateMilliseconds,
            bool countFrameRate,
            int renderIndex,
            bool includeRenderCategories,
            double updateAgeMilliseconds,
            bool hasFreshUpdate,
            long linkedUpdateSequence,
            DateTime linkedUpdateUtc,
            int linkedUpdateCount,
            long[] linkedUpdateCategoryTicks)
        {
            _frameSequence++;
            PerformanceFrameSample sample = new PerformanceFrameSample(
                _frameSequence,
                DateTime.UtcNow,
                frameMilliseconds,
                updateMilliseconds,
                linkedUpdateSequence,
                linkedUpdateUtc,
                updateAgeMilliseconds,
                hasFreshUpdate,
                linkedUpdateCount)
            {
                Diagnostics = PerformanceFrameDiagnostics.Take(frameMilliseconds, updateMilliseconds, !countFrameRate),
                PsychicDebug = global::SariaMod.Diagnostics.PsychicPelletFastMode.Enabled
            };
            SetCounter(PerformanceCounter.PsychicDebugMode, sample.PsychicDebug ? 1L : 0L);
            PerformanceCameraDiagnostics.Record();
            int frameIndex = _frameHead;
            FrameHistory[frameIndex] = frameMilliseconds;
            FrameSamples[frameIndex] = sample;
            bool hasExactUpdateMaximum =
                hasFreshUpdate && _pendingUpdateSequence > 0L;
            FrameMaximumUpdateSequences[frameIndex] =
                hasExactUpdateMaximum ? _pendingUpdateSequence : 0L;
            FrameMaximumUpdateUtcTimes[frameIndex] =
                hasExactUpdateMaximum ? _pendingUpdateUtc : DateTime.MinValue;
            FrameMaximumUpdateMilliseconds[frameIndex] =
                hasExactUpdateMaximum ? _pendingUpdateHitchMilliseconds : 0d;
            for (int category = 0; category < CategoryCount; category++)
            {
                FrameCategoryTickHistory[category][frameIndex] =
                    CategoryDomains[category] == CategoryDomain.Render
                        ? includeRenderCategories
                            ? RenderCategoryTickHistory[category][renderIndex]
                            : 0L
                        : hasFreshUpdate
                            ? linkedUpdateCategoryTicks[category]
                            : 0L;
                FrameMaximumUpdateCategoryTickHistory[category][frameIndex] =
                    hasExactUpdateMaximum
                        ? PendingUpdateCategoryTicks[category]
                        : 0L;
            }

            _frameHead = (_frameHead + 1) % HistoryLength;
            if (_frameHistoryCount < HistoryLength)
                _frameHistoryCount++;
            if (countFrameRate)
                _framesSinceRate++;

            PerformanceSlowdownReason automaticReason = PerformanceSlowdownCapture.Evaluate(
                Stopwatch.GetTimestamp(), frameMilliseconds, _pendingUpdateHitchMilliseconds,
                linkedUpdateCount, Terraria.Main.gameMenu && !Terraria.Main.dedServ,
                Terraria.Main.gamePaused, Terraria.Main.dedServ);
            bool hitch = automaticReason != PerformanceSlowdownReason.None
                || (PerformanceTelemetryWriter.IsRecording
                    && (frameMilliseconds >= HitchThresholdMilliseconds
                        || _pendingUpdateHitchMilliseconds >= HitchThresholdMilliseconds));
            if (_activeHitch == null && hitch)
                StartHitchCapture(automaticReason);
            else if (_activeHitch != null)
                _activeHitch.AddPostFrame(
                    sample,
                    FrameCategoryTickHistory,
                    frameIndex,
                    hitch);

            ClearPendingFrameUpdateLink();
            if (_activeHitch != null && _activeHitch.RemainingPostFrames <= 0)
                FinishHitchCapture();
        }

        private static void ClearPendingFrameUpdateLink()
        {
            _pendingFrameUpdateMilliseconds = 0d;
            _pendingFrameUpdateCount = 0;
            _pendingUpdateHitchMilliseconds = 0d;
            _pendingUpdateSequence = 0L;
            _pendingUpdateUtc = DateTime.MinValue;
            Array.Clear(
                PendingFrameUpdateCategoryTicks,
                0,
                PendingFrameUpdateCategoryTicks.Length);
            Array.Clear(
                PendingUpdateCategoryTicks,
                0,
                PendingUpdateCategoryTicks.Length);
        }

        private static void StartHitchCapture(PerformanceSlowdownReason automaticReason)
        {
            ActiveHitchCapture capture = new ActiveHitchCapture(
                HitchPreFrames + HitchPostFrames,
                PerformanceTelemetryWriter.IsRecording || automaticReason != PerformanceSlowdownReason.None,
                automaticReason);
            int available = Math.Min(HitchPreFrames, _frameHistoryCount);
            int start = (_frameHead - available + HistoryLength) % HistoryLength;
            for (int index = 0; index < available; index++)
            {
                int sourceIndex = (start + index) % HistoryLength;
                PerformanceFrameSample sample = FrameSamples[sourceIndex];
                bool slow = automaticReason == PerformanceSlowdownReason.None
                    ? sample.FrameMilliseconds >= HitchThresholdMilliseconds
                        || FrameMaximumUpdateMilliseconds[sourceIndex] >= HitchThresholdMilliseconds
                    : sample.FrameMilliseconds >= PerformanceSlowdownCapture.LongFrameMilliseconds
                        || FrameMaximumUpdateMilliseconds[sourceIndex] > 1000d / PerformanceSlowdownCapture.MinimumRate;
                capture.AddPreFrame(
                    sample,
                    FrameCategoryTickHistory,
                    sourceIndex,
                    slow);
                long maximumUpdateSequence =
                    FrameMaximumUpdateSequences[sourceIndex];
                if (maximumUpdateSequence > 0L)
                {
                    capture.ObserveUpdate(
                        maximumUpdateSequence,
                        FrameMaximumUpdateUtcTimes[sourceIndex],
                        FrameMaximumUpdateMilliseconds[sourceIndex],
                        FrameMaximumUpdateCategoryTickHistory,
                        sourceIndex);
                }
            }

            _activeHitch = capture;
            _hitchCount++;
            _lastHitchMilliseconds = Math.Max(
                capture.MaximumFrameMilliseconds,
                capture.MaximumUpdateMilliseconds);
        }

        private static void FinishHitchCapture()
        {
            ActiveHitchCapture capture = _activeHitch;
            _activeHitch = null;
            if (capture == null)
                return;

            _lastHitchMilliseconds = Math.Max(capture.MaximumFrameMilliseconds, capture.MaximumUpdateMilliseconds);
            capture.Assessment = AssessHitch(capture);
            _lastSpikeSummary = capture.Assessment.Summary;
            _lastSpikeNextCheck = capture.Assessment.NextCheck;
            if (capture.WriteEnabledAtTrigger
                && PerformanceTelemetryWriter.EnqueueSpike(() => BuildHitchJson(capture)))
            {
                _lastCapturePath = PerformanceTelemetryWriter.SpikeLogPath;
            }
        }

        private static void UpdateRatesIfDue(long now)
        {
            long elapsedTicks = now - _lastRateTimestamp;
            if (elapsedTicks < TelemetryIntervalTicks)
                return;

            double seconds = elapsedTicks / (double)Stopwatch.Frequency;
            _framesPerSecond = _framesSinceRate / seconds;
            _updatesPerSecond = _updatesSinceRate / seconds;
            _framesSinceRate = 0;
            _updatesSinceRate = 0;
            _lastRateTimestamp = now;

            long allocated = GC.GetAllocatedBytesForCurrentThread();
            _allocatedBytesPerSecond = Math.Max(0L, (long)((allocated - _lastAllocatedBytes) / seconds));
            _lastAllocatedBytes = allocated;

            int gc0 = GC.CollectionCount(0);
            int gc1 = GC.CollectionCount(1);
            int gc2 = GC.CollectionCount(2);
            _gc0PerSecond = Math.Max(0, (int)Math.Round((gc0 - _lastGc0) / seconds));
            _gc1PerSecond = Math.Max(0, (int)Math.Round((gc1 - _lastGc1) / seconds));
            _gc2PerSecond = Math.Max(0, (int)Math.Round((gc2 - _lastGc2) / seconds));
            _lastGc0 = gc0;
            _lastGc1 = gc1;
            _lastGc2 = gc2;

            for (int index = 0; index < CounterCount; index++)
            {
                CounterRates[index] = Math.Max(0L, (long)Math.Round(CounterIntervalTotals[index] / seconds));
                CounterIntervalTotals[index] = 0L;
            }
        }

        private static void PublishSnapshot(bool force)
        {
            if (!_initialized)
                return;

            long now = Stopwatch.GetTimestamp();
            if (!force && now - _lastSnapshotTimestamp < SnapshotIntervalTicks)
                return;

            long overheadStart = Stopwatch.GetTimestamp();
            PerformanceSnapshot snapshot = BuildSnapshot(now);
            _latestSnapshot = snapshot;
            _lastSnapshotTimestamp = now;
            _lastProfilerOverheadMilliseconds = (Stopwatch.GetTimestamp() - overheadStart) * TimestampToMilliseconds;

            if (_timedCaptureEndTimestamp > 0L && now >= _timedCaptureEndTimestamp)
            {
                _timedCaptureEndTimestamp = 0L;
                if (_stopRecordingAfterTimedCapture)
                    PerformanceTelemetryWriter.SetRecording(false);
                _stopRecordingAfterTimedCapture = false;
                _lastCapturePath = PerformanceTelemetryWriter.SessionLogPath;
            }

            if (PerformanceTelemetryWriter.IsRecording && now - _lastTelemetryTimestamp >= TelemetryIntervalTicks)
            {
                _lastTelemetryTimestamp = now;
                PerformanceTelemetryWriter.EnqueueSample(snapshot);
                PerformanceTelemetryWriter.EnqueueAllocations(BuildAllocationLine());
                PerformanceTelemetryWriter.EnqueueProjectiles(PerformanceProjectileCosts.TakeSecondLine());
            }
            else if (!PerformanceTelemetryWriter.IsRecording)
                PerformanceProjectileCosts.ClearSecond();
        }

        // utc, all bytes this thread allocated since the last line, then the 15
        // categories that allocated most, as Name:bytes. Categories nest (a
        // phase includes the systems inside it), so the values overlap.
        private static string BuildAllocationLine()
        {
            long total = GC.GetAllocatedBytesForCurrentThread();
            long interval = _allocationIntervalStart == 0L ? 0L : total - _allocationIntervalStart;
            _allocationIntervalStart = total;
            var line = new StringBuilder(512);
            line.Append(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)).Append(',')
                .Append(interval.ToString(CultureInfo.InvariantCulture)).Append(',');
            for (int rank = 0; rank < 15; rank++)
            {
                int best = -1;
                for (int category = 0; category < CategoryCount; category++)
                    if (CategoryAllocatedBytes[category] > 0L && (best < 0 || CategoryAllocatedBytes[category] > CategoryAllocatedBytes[best]))
                        best = category;
                if (best < 0) break;
                if (rank > 0) line.Append(';');
                line.Append(((PerformanceCategory)best).ToString()).Append(':')
                    .Append(CategoryAllocatedBytes[best].ToString(CultureInfo.InvariantCulture));
                CategoryAllocatedBytes[best] = -CategoryAllocatedBytes[best];
            }
            Array.Clear(CategoryAllocatedBytes, 0, CategoryAllocatedBytes.Length);
            return line.ToString();
        }

        private static PerformanceSnapshot BuildSnapshot(long now)
        {
            _sequence++;
            PerformanceTimingSnapshot frameTiming = BuildDoubleTiming(FrameHistory, _frameHistoryCount, _frameHead);
            PerformanceTimingSnapshot updateTiming = BuildDoubleTiming(UpdateHistory, _updateHistoryCount, _updateHead);

            PerformanceCategorySnapshot[] categories = new PerformanceCategorySnapshot[CategoryCount];
            for (int category = 0; category < CategoryCount; category++)
            {
                PerformanceTimingSnapshot timing = BuildCategoryTiming(category);
                string displayName = category < CategoryNames.Length ? CategoryNames[category] : ((PerformanceCategory)category).ToString();
                categories[category] = new PerformanceCategorySnapshot((PerformanceCategory)category, displayName, timing);
            }

            PerformanceCounterSnapshot[] counters = new PerformanceCounterSnapshot[CounterCount];
            for (int counter = 0; counter < CounterCount; counter++)
            {
                bool isRate = !CounterIsGauge[counter] && IsEventCounter((PerformanceCounter)counter);
                long value = isRate ? CounterRates[counter] : CounterGauges[counter];
                string displayName = counter < CounterNames.Length ? CounterNames[counter] : ((PerformanceCounter)counter).ToString();
                counters[counter] = new PerformanceCounterSnapshot((PerformanceCounter)counter, displayName, value, isRate);
            }

            return new PerformanceSnapshot(
                _sequence,
                DateTime.UtcNow,
                _updateHistoryCount > 0 || _frameHistoryCount > 0,
                frameTiming,
                updateTiming,
                _framesPerSecond,
                _updatesPerSecond,
                _allocatedBytesPerSecond,
                GC.GetTotalMemory(false),
                _gc0PerSecond,
                _gc1PerSecond,
                _gc2PerSecond,
                counters,
                categories,
                PerformanceTelemetryWriter.IsRecording,
                PerformanceTelemetryWriter.LiveLogPath,
                PerformanceTelemetryWriter.SessionLogPath,
                PerformanceTelemetryWriter.SpikeLogPath,
                PerformanceTelemetryWriter.LastError,
                _lastCapturePath,
                _hitchCount,
                _lastHitchMilliseconds,
                _lastProfilerOverheadMilliseconds);
        }

        private static PerformanceTimingSnapshot BuildDoubleTiming(double[] history, int count, int head)
        {
            if (count <= 0)
                return default;

            double sum = 0d;
            double maximum = 0d;
            for (int index = 0; index < count; index++)
            {
                double value = history[index];
                PercentileScratch[index] = value;
                sum += value;
                if (value > maximum)
                    maximum = value;
            }

            Array.Sort(PercentileScratch, 0, count);
            int percentileIndex = Math.Min(count - 1, Math.Max(0, (int)Math.Ceiling(count * 0.95d) - 1));
            int currentIndex = (head - 1 + HistoryLength) % HistoryLength;
            return new PerformanceTimingSnapshot(
                history[currentIndex],
                sum / count,
                PercentileScratch[percentileIndex],
                maximum,
                0d);
        }

        private static PerformanceTimingSnapshot BuildCategoryTiming(int category)
        {
            bool renderCategory = CategoryDomains[category] == CategoryDomain.Render;
            int count = renderCategory ? _renderHistoryCount : _updateHistoryCount;
            if (count <= 0)
                return default;

            long[] ticks = renderCategory
                ? RenderCategoryTickHistory[category]
                : UpdateCategoryTickHistory[category];
            int[] calls = renderCategory
                ? RenderCategoryCallHistory[category]
                : UpdateCategoryCallHistory[category];
            double sum = 0d;
            double maximum = 0d;
            long callSum = 0L;
            for (int index = 0; index < count; index++)
            {
                double value = ticks[index] * TimestampToMilliseconds;
                PercentileScratch[index] = value;
                sum += value;
                callSum += calls[index];
                if (value > maximum)
                    maximum = value;
            }

            Array.Sort(PercentileScratch, 0, count);
            int percentileIndex = Math.Min(count - 1, Math.Max(0, (int)Math.Ceiling(count * 0.95d) - 1));
            int head = renderCategory ? _renderHead : _updateHead;
            int currentIndex = (head - 1 + HistoryLength) % HistoryLength;
            double samplesPerSecond = renderCategory ? _framesPerSecond : _updatesPerSecond;
            double callsPerSecond = count > 0 ? callSum / (double)count * samplesPerSecond : 0d;
            return new PerformanceTimingSnapshot(
                ticks[currentIndex] * TimestampToMilliseconds,
                sum / count,
                PercentileScratch[percentileIndex],
                maximum,
                callsPerSecond);
        }

        private static bool IsEventCounter(PerformanceCounter counter)
        {
            return counter == PerformanceCounter.MaskHits
                || counter == PerformanceCounter.MaskMisses
                || counter == PerformanceCounter.MaskBuilds
                || counter == PerformanceCounter.MaskEvictions
                || counter == PerformanceCounter.MaskPixelsRead
                || counter == PerformanceCounter.ProjectileSlotsScanned
                || counter == PerformanceCounter.NpcAnchorSlotsScanned
                || counter == PerformanceCounter.LethalVanillaHitEffects
                || counter == PerformanceCounter.DeathDustGranted
                || counter == PerformanceCounter.DeathDustSuppressed
                || counter == PerformanceCounter.DeathGoreGranted
                || counter == PerformanceCounter.DeathGoreSuppressed
                || counter == PerformanceCounter.HeatedTileAdditions
                || counter == PerformanceCounter.HeatedTileReheats
                || counter == PerformanceCounter.HeatedTileExpirations
                || counter == PerformanceCounter.VisualHeatRemovals
                || counter == PerformanceCounter.OptimizedHeatIndexRebuilds
                || counter == PerformanceCounter.HeatBufferGrowths
                || counter == PerformanceCounter.HeatAtlasBuilds
                || counter == PerformanceCounter.HeatAtlasValidationFailures
                || counter == PerformanceCounter.NpcBodyAnchorResolutions
                || counter == PerformanceCounter.NpcBodyAnchorCandidatesScanned
                || counter == PerformanceCounter.HookshotCollisionAttempts
                || counter == PerformanceCounter.HookshotCollisionPixelSnaps
                || counter == PerformanceCounter.HookshotCollisionContactFallbacks
                || counter == PerformanceCounter.HookshotPlatformLatches
                || counter == PerformanceCounter.HookshotCollisionAttachments
                || counter == PerformanceCounter.HookshotRetracts
                || counter == PerformanceCounter.HookshotTrailRecoveryAttempts
                || counter == PerformanceCounter.HookshotTrailRecoverySuccesses
                || counter == PerformanceCounter.HookshotTrailRecoveryFailures
                || counter == PerformanceCounter.HookshotTrailRecoverySamples
                || counter == PerformanceCounter.HeatBandDraws
                || counter == PerformanceCounter.HeatTerrainDraws
                || counter == PerformanceCounter.FrostGeometryChecks
                || counter == PerformanceCounter.FrostMaterialDraws
                || counter == PerformanceCounter.FrostMistDraws
                || counter == PerformanceCounter.FrostNativeTints
                || counter == PerformanceCounter.FrostParticleSpawns
                || counter == PerformanceCounter.ThermalHeatCoats
                || counter == PerformanceCounter.ThermalFrostCoats
                || counter == PerformanceCounter.ThermalWallCoats
                || counter == PerformanceCounter.ThermalCoatingFlushes
                || counter == PerformanceCounter.ThermalCoatingCapSkips
                || counter == PerformanceCounter.ThermalHeatCoatingRollovers
                || counter == PerformanceCounter.ThermalFrostCoatingRollovers
                || counter == PerformanceCounter.ThermalTileLookups
                || counter == PerformanceCounter.TerrainTiles9Slice
                || counter == PerformanceCounter.TerrainTiles4Slice
                || counter == PerformanceCounter.PsychicObjectCoats
                || counter == PerformanceCounter.PsychicWallCoats
                || counter == PerformanceCounter.SariaPathSearches
                || counter == PerformanceCounter.SariaPathFailures
                || counter == PerformanceCounter.SariaPathExpandedNodes
                || counter == PerformanceCounter.SariaPathNodeLimits
                || counter == PerformanceCounter.SariaPathCacheHits
                || counter == PerformanceCounter.LocatorDraws
                || counter == PerformanceCounter.LocatorTrailVertices
                || counter == PerformanceCounter.LocatorTrailPrimitives
                || counter == PerformanceCounter.LocatorTrailFlushes
                || counter == PerformanceCounter.LocatorTrianglesDrawn
                || counter == PerformanceCounter.LocatorShimmersSpawned
                || counter == PerformanceCounter.LocatorShimmersRejected
                || counter == PerformanceCounter.LocatorOriginalDustSpawned
                || counter == PerformanceCounter.LocatorOriginalDustRejected
                || counter == PerformanceCounter.PsychicPelletsCreated
                || counter == PerformanceCounter.PsychicPelletsReleased
                || counter == PerformanceCounter.PsychicRegroups
                || counter == PerformanceCounter.PsychicPelletsRecovered
                || counter == PerformanceCounter.FieldPelletSpawnAttempts
                || counter == PerformanceCounter.FieldPelletSentinelSpawns
                || counter == PerformanceCounter.HookshotDashHits
                || counter == PerformanceCounter.HookshotDashKills
                || counter == PerformanceCounter.SwarmStrikes
                || counter == PerformanceCounter.SwarmStrikesHeld
                || (counter >= PerformanceCounter.LocatorShapePointsUpdated
                    && counter <= PerformanceCounter.LocatorPelletTrianglesSuppressed);
        }

        private static string BuildHitchJson(ActiveHitchCapture capture)
        {
            StringBuilder builder = new StringBuilder(65536);
            builder.Append('{');
            builder.Append("\"utc\":\"").Append(capture.TriggerUtc.ToString("O", CultureInfo.InvariantCulture)).Append('\"');
            builder.Append(",\"loadedModuleId\":\"").Append(typeof(PerformanceProfiler).Assembly.ManifestModule.ModuleVersionId).Append('\"');
            builder.Append(",\"alphaCompatibility\":").Append(System.Text.Json.JsonSerializer.Serialize(
                Diagnostics.LocatorAlphaCompatibilityDiagnostics.CaptureState()));
            builder.Append(",\"pelletSoundPlayback\":").Append(System.Text.Json.JsonSerializer.Serialize(
                Diagnostics.LocatorPelletSoundDiagnostics.CaptureState()));
            builder.Append(",\"pelletVanillaAI\":").Append(System.Text.Json.JsonSerializer.Serialize(
                Diagnostics.LocatorPelletVanillaAIDiagnostics.CaptureState()));
            builder.Append(",\"pelletCollision\":").Append(System.Text.Json.JsonSerializer.Serialize(
                Diagnostics.LocatorPelletCombatDiagnostics.CaptureState()));
            builder.Append(",\"pelletDefaults\":").Append(System.Text.Json.JsonSerializer.Serialize(
                Diagnostics.LocatorPelletCombatDiagnostics.CaptureDefaults()));
            // DEBUG left-click switch when the capture was written; each frame
            // below also carries its own "debug" value, since it can change mid-window.
            builder.Append(",\"debugAtWrite\":\"").Append(global::SariaMod.Diagnostics.PsychicPelletFastMode.Enabled ? "ON" : "OFF").Append('\"');
            builder.Append(",\"schemaVersion\":2,\"assessment\":")
                .Append(System.Text.Json.JsonSerializer.Serialize(capture.Assessment ?? AssessHitch(capture), FrameJsonOptions));
            builder.Append(",\"automatic\":").Append(capture.AutomaticReason != PerformanceSlowdownReason.None ? "true" : "false");
            builder.Append(",\"trigger\":\"").Append(capture.AutomaticReason).Append('\"');
            builder.Append(",\"startupGraceSeconds\":15,\"longFrameThresholdMs\":20,\"minimumRate\":58");
            PerformanceSnapshot context = capture.Context;
            builder.Append(",\"followAtTrigger\":").Append(System.Text.Json.JsonSerializer.Serialize(capture.FollowStates));
            builder.Append(",\"locatorAtTrigger\":").Append(System.Text.Json.JsonSerializer.Serialize(capture.LocatorState));
            builder.Append(",\"context\":").Append(System.Text.Json.JsonSerializer.Serialize(new
            {
                utc = context.UtcTime,
                fps = context.FramesPerSecond,
                ups = context.UpdatesPerSecond,
                allocatedBytesPerSecond = context.AllocatedBytesPerSecond,
                managedMemoryBytes = context.ManagedMemoryBytes,
                gc0 = context.GenerationZeroCollections,
                gc1 = context.GenerationOneCollections,
                gc2 = context.GenerationTwoCollections,
                counters = context.Counters
            }));
            builder.Append(",\"maximumFrameMs\":").Append(capture.MaximumFrameMilliseconds.ToString("0.###", CultureInfo.InvariantCulture));
            builder.Append(",\"maximumUpdateMs\":").Append(capture.MaximumUpdateMilliseconds.ToString("0.###", CultureInfo.InvariantCulture));
            builder.Append(",\"slowSamples\":").Append(capture.SlowSamples.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"categoryOrder\":[");
            for (int category = 0; category < CategoryCount; category++)
            {
                if (category > 0)
                    builder.Append(',');
                builder.Append('\"').Append(((PerformanceCategory)category).ToString()).Append('\"');
            }
            builder.Append(']');

            builder.Append(",\"frames\":[");
            for (int index = 0; index < capture.SampleCount; index++)
            {
                if (index > 0)
                    builder.Append(',');
                PerformanceFrameSample sample = capture.Samples[index];
                builder.Append('{');
                builder.Append("\"sequence\":").Append(sample.Sequence.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"utc\":\"").Append(sample.UtcTime.ToString("O", CultureInfo.InvariantCulture)).Append('\"');
                builder.Append(",\"frameMs\":").Append(sample.FrameMilliseconds.ToString("0.###", CultureInfo.InvariantCulture));
                builder.Append(",\"updateMs\":").Append(sample.UpdateMilliseconds.ToString("0.###", CultureInfo.InvariantCulture));
                builder.Append(",\"updateSequence\":").Append(sample.UpdateSequence.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"updateUtc\":");
                AppendUtcOrNull(builder, sample.UpdateUtcTime);
                builder.Append(",\"updateAgeMs\":").Append(sample.UpdateAgeMilliseconds.ToString("0.###", CultureInfo.InvariantCulture));
                builder.Append(",\"updateFresh\":").Append(sample.HasFreshUpdate ? "true" : "false");
                builder.Append(",\"linkedUpdateCount\":").Append(sample.LinkedUpdateCount.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"debug\":\"").Append(sample.PsychicDebug ? "ON" : "OFF").Append('\"');
                builder.Append(",\"frameContext\":").Append(System.Text.Json.JsonSerializer.Serialize(sample.Diagnostics, FrameContextJsonOptions));
                builder.Append(",\"categoryMs\":");
                AppendCategoryArray(
                    builder,
                    capture.SampleCategoryTicks,
                    index * CategoryCount);
                builder.Append('}');
            }
            builder.Append(']');

            builder.Append(",\"maximumFrame\":");
            if (capture.HasMaximumFrame)
            {
                PerformanceFrameSample maximumFrame = capture.MaximumFrameSample;
                builder.Append('{');
                builder.Append("\"sequence\":").Append(maximumFrame.Sequence.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"utc\":\"").Append(maximumFrame.UtcTime.ToString("O", CultureInfo.InvariantCulture)).Append('\"');
                builder.Append(",\"frameMs\":").Append(maximumFrame.FrameMilliseconds.ToString("0.###", CultureInfo.InvariantCulture));
                builder.Append(",\"updateMs\":").Append(maximumFrame.UpdateMilliseconds.ToString("0.###", CultureInfo.InvariantCulture));
                builder.Append(",\"updateSequence\":").Append(maximumFrame.UpdateSequence.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"updateUtc\":");
                AppendUtcOrNull(builder, maximumFrame.UpdateUtcTime);
                builder.Append(",\"updateAgeMs\":").Append(maximumFrame.UpdateAgeMilliseconds.ToString("0.###", CultureInfo.InvariantCulture));
                builder.Append(",\"updateFresh\":").Append(maximumFrame.HasFreshUpdate ? "true" : "false");
                builder.Append(",\"linkedUpdateCount\":").Append(maximumFrame.LinkedUpdateCount.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"debug\":\"").Append(maximumFrame.PsychicDebug ? "ON" : "OFF").Append('\"');
                builder.Append(",\"frameContext\":").Append(System.Text.Json.JsonSerializer.Serialize(maximumFrame.Diagnostics, FrameContextJsonOptions));
                builder.Append(",\"categories\":");
                AppendCategoryObject(builder, capture.MaximumFrameCategoryTicks);
                builder.Append('}');
            }
            else
            {
                builder.Append("null");
            }

            builder.Append(",\"maximumUpdate\":");
            if (capture.HasMaximumUpdate)
            {
                builder.Append('{');
                builder.Append("\"sequence\":").Append(capture.MaximumUpdateSequence.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"utc\":\"").Append(capture.MaximumUpdateUtc.ToString("O", CultureInfo.InvariantCulture)).Append('\"');
                builder.Append(",\"updateMs\":").Append(capture.MaximumUpdateMilliseconds.ToString("0.###", CultureInfo.InvariantCulture));
                builder.Append(",\"categories\":");
                AppendCategoryObject(builder, capture.MaximumUpdateCategoryTicks);
                builder.Append('}');
            }
            else
            {
                builder.Append("null");
            }

            // Keep the original root categories object for older readers. It now
            // always belongs to the exact maximum-frame record above.
            builder.Append(",\"categories\":");
            AppendCategoryObject(builder, capture.MaximumFrameCategoryTicks);
            builder.Append('}');
            return builder.ToString();
        }

        private static void AppendUtcOrNull(StringBuilder builder, DateTime value)
        {
            if (value == DateTime.MinValue)
            {
                builder.Append("null");
                return;
            }

            builder.Append('\"').Append(value.ToString("O", CultureInfo.InvariantCulture)).Append('\"');
        }

        private static void AppendCategoryArray(
            StringBuilder builder,
            long[] categoryTicks,
            int offset)
        {
            builder.Append('[');
            for (int category = 0; category < CategoryCount; category++)
            {
                if (category > 0)
                    builder.Append(',');
                double milliseconds = categoryTicks[offset + category] * TimestampToMilliseconds;
                builder.Append(milliseconds.ToString("0.###", CultureInfo.InvariantCulture));
            }
            builder.Append(']');
        }

        private static void AppendCategoryObject(
            StringBuilder builder,
            long[] categoryTicks)
        {
            builder.Append('{');
            for (int category = 0; category < CategoryCount; category++)
            {
                if (category > 0)
                    builder.Append(',');
                builder.Append('\"').Append(((PerformanceCategory)category).ToString()).Append("\":");
                double milliseconds = categoryTicks[category] * TimestampToMilliseconds;
                builder.Append(milliseconds.ToString("0.###", CultureInfo.InvariantCulture));
            }
            builder.Append('}');
        }

        private static CategoryDomain[] CreateCategoryDomains()
        {
            CategoryDomain[] domains = new CategoryDomain[CategoryCount];
            AssignCategoryDomain(
                domains,
                CategoryDomain.Update,
                PerformanceCategory.FullUpdate,
                PerformanceCategory.PlayersPhase,
                PerformanceCategory.NpcsPhase,
                PerformanceCategory.ProjectilesPhase,
                PerformanceCategory.GorePhase,
                PerformanceCategory.ItemsPhase,
                PerformanceCategory.DustPhase,
                PerformanceCategory.WorldPhase,
                PerformanceCategory.SpawnSystem,
                PerformanceCategory.SpawnRefresh,
                PerformanceCategory.NpcCheckActive,
                PerformanceCategory.NpcAggroScan,
                PerformanceCategory.GlobalProjectileAI,
                PerformanceCategory.ProjectileReflectionScan,
                PerformanceCategory.BurningUpdate,
                PerformanceCategory.RovaBeamAI,
                PerformanceCategory.RovaBeamTileScan,
                PerformanceCategory.RovaBeamHits,
                PerformanceCategory.FlameAI,
                PerformanceCategory.FlameHits,
                PerformanceCategory.FlameTileCollision,
                PerformanceCategory.TileHeatApply,
                PerformanceCategory.TileHeatUpdate,
                PerformanceCategory.TileHeatCollision,
                PerformanceCategory.CharredUpdate,
                PerformanceCategory.BurnedGoreUpdate,
                PerformanceCategory.BurnedGoreTracking,
                PerformanceCategory.VanillaDeathEffects,
                PerformanceCategory.Unattributed,
                PerformanceCategory.PerformanceLogger,
                PerformanceCategory.TileHeatOverheatUpdate,
                PerformanceCategory.TileHeatHeatedTilesUpdate,
                PerformanceCategory.TileHeatVisualStatesUpdate,
                PerformanceCategory.TileHeatFieldUpdate,
                PerformanceCategory.TileHeatEffectsUpdate,
                PerformanceCategory.TileHeatScreenUpdate,
                PerformanceCategory.HeatVisualCache,
                PerformanceCategory.HeatArtworkBuild,
                PerformanceCategory.HeatArtworkPersistence,
                PerformanceCategory.HeatHazardBandBuild,
                PerformanceCategory.FrostApply,
                PerformanceCategory.FrostUpdate,
                PerformanceCategory.FrostVisualCache,
                PerformanceCategory.FrostWallCache,
                PerformanceCategory.FrostMaterialCache,
                PerformanceCategory.FrostMistCache,
                PerformanceCategory.FrostLighting,
                PerformanceCategory.FrostParticles,
                PerformanceCategory.FrostBreath,
                PerformanceCategory.FrostScreenUpdate,
                PerformanceCategory.NpcAI,
                PerformanceCategory.NpcVanillaAI,
                PerformanceCategory.ProjectileAI,
                PerformanceCategory.ProjectileVanillaAI,
                PerformanceCategory.NpcHitEffect,
                PerformanceCategory.NpcDeathCheck,
                PerformanceCategory.ProjectileKill,
                PerformanceCategory.SariaNpcAI,
                PerformanceCategory.SariaNpcHitEffect,
                PerformanceCategory.SariaNpcKill,
                PerformanceCategory.SariaAI,
                PerformanceCategory.SariaSound,
                PerformanceCategory.SariaFollowTrail,
                PerformanceCategory.SariaFollowRoute,
                PerformanceCategory.SariaPathfinding,
                PerformanceCategory.SariaFollowSteering,
                PerformanceCategory.SariaFollowRecovery,
                PerformanceCategory.SariaFollowSurfaces,
                PerformanceCategory.SariaFollowRemote,
                PerformanceCategory.SariaFollowValidation,
                PerformanceCategory.LocatorVisualUpdate,
                PerformanceCategory.LocatorOriginalEffects,
                PerformanceCategory.LocatorShimmerEmission,
                PerformanceCategory.LocatorShimmerUpdate,
                PerformanceCategory.LocatorRingUpdate,
                PerformanceCategory.PsychicBodyUpdate,
                PerformanceCategory.PsychicGroupUpdate,
                PerformanceCategory.PsychicPelletUpdate,
                PerformanceCategory.LocatorPelletSeparation,
                PerformanceCategory.LocatorPelletTargeting,
                PerformanceCategory.LocatorPelletFieldSearch,
                PerformanceCategory.LocatorShapeSpawn,
                PerformanceCategory.LocatorShapeUpdate,
                PerformanceCategory.LocatorOrbitUpdate,
                PerformanceCategory.PsychicGuidedDustUpdate,
                PerformanceCategory.PsychicHitVisualUpdate,
                PerformanceCategory.LocatorPelletStartupSound,
                PerformanceCategory.LocatorPelletDamage,
                PerformanceCategory.FieldPelletSpawn,
                PerformanceCategory.HookshotDashDamage,
                PerformanceCategory.SwarmMoveHit,
                PerformanceCategory.SwarmHistory,
                PerformanceCategory.SwarmKeepOnScreen,
                PerformanceCategory.SwarmShapes,
                PerformanceCategory.PsychicLift,
                PerformanceCategory.PsychicBurstDamage,
                PerformanceCategory.PsychicPelletBatch,
                PerformanceCategory.SariaBiomeEffects,
                PerformanceCategory.SariaZtargets,
                PerformanceCategory.SariaTargeting,
                PerformanceCategory.SariaCombat,
                PerformanceCategory.SariaThreatScan,
                PerformanceCategory.SariaPsychicBodyVisuals,
                PerformanceCategory.PsychicReserveUpdate,
                PerformanceCategory.PsychicTileUpdate,
                PerformanceCategory.PsychicFieldEnemyMarks,
                PerformanceCategory.PsychicFieldCrossings,
                PerformanceCategory.FireTileUpdate,
                PerformanceCategory.IceTileUpdate,
                PerformanceCategory.PsychicTileUpdateTotal);
            AssignCategoryDomain(
                domains,
                CategoryDomain.Render,
                PerformanceCategory.BurningFlameDraw,
                PerformanceCategory.FireMaskLookup,
                PerformanceCategory.FireMaskBuild,
                PerformanceCategory.TextureReadback,
                PerformanceCategory.RovaBeamDraw,
                PerformanceCategory.FlameDraw,
                PerformanceCategory.TileHeatDraw,
                PerformanceCategory.BurnedGoreDraw,
                PerformanceCategory.PerformanceUI,
                PerformanceCategory.PlayerBurningFlameDraw,
                PerformanceCategory.TileHeatVisiblePlan,
                PerformanceCategory.TileHeatSpillBuild,
                PerformanceCategory.TileHeatDynamicDetails,
                PerformanceCategory.TileHeatAlphaSubmit,
                PerformanceCategory.TileHeatAlphaEnd,
                PerformanceCategory.TileHeatAdditiveSubmit,
                PerformanceCategory.TileHeatAdditiveEnd,
                PerformanceCategory.HeatTerrainDraw,
                PerformanceCategory.HeatTerrainFoundation,
                PerformanceCategory.HeatTerrainRelief,
                PerformanceCategory.HeatTerrainFlush,
                PerformanceCategory.HeatHazardBandDraw,
                PerformanceCategory.HeatHazardBandFlush,
                PerformanceCategory.HeatVignetteDraw,
                PerformanceCategory.FrostMaterialDraw,
                PerformanceCategory.FrostMaterialFlush,
                PerformanceCategory.FrostNativeLighting,
                PerformanceCategory.TerrainTileDraw,
                PerformanceCategory.TerrainWallDraw,
                PerformanceCategory.TerrainTileRebuild,
                PerformanceCategory.TerrainBackTileRebuild,
                PerformanceCategory.TerrainWallRebuild,
                PerformanceCategory.PsychicTilePrepare,
                PerformanceCategory.PsychicTileFoundation,
                PerformanceCategory.PsychicTileRelief,
                PerformanceCategory.PsychicTileFlush,
                PerformanceCategory.FrostMistDraw,
                PerformanceCategory.FrostVignetteDraw,
                PerformanceCategory.ThermalSpriteCoating,
                PerformanceCategory.ThermalSpriteFlush,
                PerformanceCategory.LocatorVisualDraw,
                PerformanceCategory.LocatorTriangleDraw,
                PerformanceCategory.LocatorRingDraw,
                PerformanceCategory.LocatorCoreDraw,
                PerformanceCategory.LocatorTrailDraw,
                PerformanceCategory.LocatorTrailBuild,
                PerformanceCategory.LocatorTrailFlush,
                PerformanceCategory.LocatorTrailSubmit,
                PerformanceCategory.LocatorTrailRestore,
                PerformanceCategory.LocatorTrailLighting,
                PerformanceCategory.FullDraw,
                PerformanceCategory.FramePresentation,
                PerformanceCategory.DrawTerrain,
                PerformanceCategory.DrawBackground,
                PerformanceCategory.DrawLiquids,
                PerformanceCategory.DrawNpcs,
                PerformanceCategory.DrawProjectiles,
                PerformanceCategory.DrawPlayers,
                PerformanceCategory.DrawParticles,
                PerformanceCategory.DrawInterface,
                PerformanceCategory.DrawMap,
                PerformanceCategory.DrawLighting,
                PerformanceCategory.DrawRenderTargets,
                PerformanceCategory.DrawCamera,
                PerformanceCategory.DrawAssetTransfer,
                PerformanceCategory.LocatorShapeDraw,
                PerformanceCategory.LocatorShapeVisibility,
                PerformanceCategory.LocatorFlightGeometry,
                PerformanceCategory.LocatorHeadDraw,
                PerformanceCategory.LocatorOrbitDraw,
                PerformanceCategory.LocatorOrbitSubmit,
                PerformanceCategory.PsychicSpriteSubmit,
                PerformanceCategory.LocatorTrailSampling,
                PerformanceCategory.LocatorTrailVertices,
                PerformanceCategory.PsychicHitVisualDraw,
                PerformanceCategory.PsychicReserveDraw,
                PerformanceCategory.PsychicFieldDraw,
                PerformanceCategory.PsychicTileDraw,
                PerformanceCategory.PsychicFieldEnemyDraw,
                PerformanceCategory.FireTileDraw,
                PerformanceCategory.IceTileDraw,
                PerformanceCategory.PsychicTileDrawTotal,
                PerformanceCategory.PsychicSpriteCoating);

            for (int category = 0; category < domains.Length; category++)
            {
                if (domains[category] == CategoryDomain.Unassigned)
                {
                    throw new InvalidOperationException(
                        "Performance category has no timing domain: "
                        + ((PerformanceCategory)category));
                }
            }

            return domains;
        }

        private static void AssignCategoryDomain(
            CategoryDomain[] domains,
            CategoryDomain domain,
            params PerformanceCategory[] categories)
        {
            for (int index = 0; index < categories.Length; index++)
            {
                int category = (int)categories[index];
                if ((uint)category >= (uint)domains.Length
                    || domains[category] != CategoryDomain.Unassigned)
                {
                    throw new InvalidOperationException(
                        "Performance category domain is missing or duplicated: "
                        + categories[index]);
                }

                domains[category] = domain;
            }
        }

        private static long[][] CreateLongHistory(int count)
        {
            long[][] result = new long[count][];
            for (int index = 0; index < count; index++)
                result[index] = new long[HistoryLength];
            return result;
        }

        private static int[][] CreateIntHistory(int count)
        {
            int[][] result = new int[count][];
            for (int index = 0; index < count; index++)
                result[index] = new int[HistoryLength];
            return result;
        }

        private sealed class ActiveHitchCapture
        {
            public ActiveHitchCapture(int capacity, bool writeEnabledAtTrigger, PerformanceSlowdownReason automaticReason)
            {
                Samples = new PerformanceFrameSample[capacity];
                SampleCategoryTicks = new long[capacity * CategoryCount];
                MaximumFrameCategoryTicks = new long[CategoryCount];
                MaximumUpdateCategoryTicks = new long[CategoryCount];
                TriggerUtc = DateTime.UtcNow;
                WriteEnabledAtTrigger = writeEnabledAtTrigger;
                AutomaticReason = automaticReason;
                Context = _latestSnapshot;
                FollowStates = SariaFollowPerformanceDiagnostics.CaptureStates();
                LocatorState = Diagnostics.LocatorVisualDiagnostics.CaptureState();
                CoverageNote = PerformanceFrameHooks.CoverageNote;
                Headless = Terraria.Main.dedServ;
                RemainingPostFrames = HitchPostFrames;
            }

            public DateTime TriggerUtc { get; }
            public bool WriteEnabledAtTrigger { get; }
            public PerformanceSlowdownReason AutomaticReason { get; }
            public PerformanceSnapshot Context { get; }
            public string CoverageNote { get; }
            public bool Headless { get; }
            public PerformanceSpikeAssessment Assessment { get; set; }
            public SariaFollowPerformanceEntry[] FollowStates { get; }
            public Diagnostics.LocatorPerformanceState LocatorState { get; }
            public PerformanceFrameSample[] Samples { get; }
            public long[] SampleCategoryTicks { get; }
            public long[] MaximumFrameCategoryTicks { get; }
            public long[] MaximumUpdateCategoryTicks { get; }
            public int SampleCount { get; private set; }
            public int RemainingPostFrames { get; private set; }
            public int SlowSamples { get; private set; }
            public bool HasMaximumFrame { get; private set; }
            public PerformanceFrameSample MaximumFrameSample { get; private set; }
            public double MaximumFrameMilliseconds =>
                HasMaximumFrame ? MaximumFrameSample.FrameMilliseconds : 0d;
            public bool HasMaximumUpdate { get; private set; }
            public long MaximumUpdateSequence { get; private set; }
            public DateTime MaximumUpdateUtc { get; private set; }
            public double MaximumUpdateMilliseconds { get; private set; }

            public void AddPreFrame(
                PerformanceFrameSample sample,
                long[][] categoryTicks,
                int sourceIndex,
                bool slow)
            {
                AddSample(sample, categoryTicks, sourceIndex);
                ObserveFrame(sample, categoryTicks, sourceIndex, slow);
            }

            public void AddPostFrame(
                PerformanceFrameSample sample,
                long[][] categoryTicks,
                int sourceIndex,
                bool slow)
            {
                AddSample(sample, categoryTicks, sourceIndex);
                ObserveFrame(sample, categoryTicks, sourceIndex, slow);
                RemainingPostFrames--;
            }

            public void ObserveFrame(
                PerformanceFrameSample sample,
                long[][] categoryTicks,
                int sourceIndex,
                bool slow)
            {
                if (!HasMaximumFrame
                    || sample.FrameMilliseconds > MaximumFrameSample.FrameMilliseconds)
                {
                    HasMaximumFrame = true;
                    MaximumFrameSample = sample;
                    CopyCategoryVector(
                        categoryTicks,
                        sourceIndex,
                        MaximumFrameCategoryTicks);
                }

                if (slow)
                    SlowSamples++;
            }

            public void ObserveUpdate(
                long sequence,
                DateTime utcTime,
                double updateMilliseconds,
                long[] categoryTicks)
            {
                if (HasMaximumUpdate
                    && updateMilliseconds <= MaximumUpdateMilliseconds)
                {
                    return;
                }

                HasMaximumUpdate = true;
                MaximumUpdateSequence = sequence;
                MaximumUpdateUtc = utcTime;
                MaximumUpdateMilliseconds = updateMilliseconds;
                Array.Copy(
                    categoryTicks,
                    MaximumUpdateCategoryTicks,
                    CategoryCount);
            }

            public void ObserveUpdate(
                long sequence,
                DateTime utcTime,
                double updateMilliseconds,
                long[][] categoryTicks,
                int sourceIndex)
            {
                if (HasMaximumUpdate
                    && updateMilliseconds <= MaximumUpdateMilliseconds)
                {
                    return;
                }

                HasMaximumUpdate = true;
                MaximumUpdateSequence = sequence;
                MaximumUpdateUtc = utcTime;
                MaximumUpdateMilliseconds = updateMilliseconds;
                CopyCategoryVector(
                    categoryTicks,
                    sourceIndex,
                    MaximumUpdateCategoryTicks);
            }

            private void AddSample(
                PerformanceFrameSample sample,
                long[][] categoryTicks,
                int sourceIndex)
            {
                if (SampleCount >= Samples.Length)
                    return;

                int destinationIndex = SampleCount;
                Samples[destinationIndex] = sample;
                int destinationOffset = destinationIndex * CategoryCount;
                for (int category = 0; category < CategoryCount; category++)
                {
                    SampleCategoryTicks[destinationOffset + category] =
                        categoryTicks[category][sourceIndex];
                }
                SampleCount++;
            }

            private static void CopyCategoryVector(
                long[][] source,
                int sourceIndex,
                long[] destination)
            {
                for (int category = 0; category < CategoryCount; category++)
                    destination[category] = source[category][sourceIndex];
            }
        }
    }

    public readonly struct PerformanceScope : IDisposable
    {
        private readonly PerformanceCategory _category;
        private readonly long _startTimestamp;

        internal PerformanceScope(PerformanceCategory category, long startTimestamp)
        {
            _category = category;
            _startTimestamp = startTimestamp;
        }

        public void Dispose()
        {
            PerformanceProfiler.EndTiming(_category, _startTimestamp);
        }
    }
}
