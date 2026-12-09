using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Dusts;
using SariaMod.Items;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using ReLogic.Utilities;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private delegate bool FindSweepSound(SlotId slot, out ActiveSound active);
    private delegate SoundEffect FinishSoundEffect(ref SoundStyle style);
    private static void CheckRefinedShimmer(PsychicShimmerDust shimmer, List<Dust> spawned, List<Vector2> positions)
    {
        BeginBarrierTrace();
        object DustCall(string name, params object[] args) => typeof(PsychicShimmerDust).GetMethod(name, All).Invoke(null, args);
        void Reset()
        {
            foreach (Dust dust in spawned) dust.active = false;
            spawned.Clear(); positions.Clear();
            DustCall("ClearPattern");
            Tick((uint)(GameMain.GameUpdateCount + 1));
        }
        void AdvanceDust()
        {
            Tick((uint)(GameMain.GameUpdateCount + 1));
            foreach (Dust dust in spawned.ToArray()) if (dust.active) shimmer.Update(dust);
            RecordBarrierFrame(shimmer, spawned);
        }
        Vector2 VisibleCenter(Dust dust) => dust.position + new Vector2(7).RotatedBy(dust.rotation) * dust.scale;
        Reset();
        Vector2 center = new Vector2(900.5f, 800.25f);
        Check(PsychicShimmerDust.TrySpawn(center), "ordinary world shimmer is placed before the barrier");
        int baseline = spawned.Count;
        object pattern = DustCall("CreatePatternHandle");
        DustCall("UpdatePattern", pattern, center, 44f, 1f, true);
        int cells = spawned.Count - baseline;
        Check(cells > 10 && positions.Skip(baseline).Contains(center), "barrier center is not blocked by world-grid occupancy");
        object other = DustCall("CreatePatternHandle");
        DustCall("UpdatePattern", other, center, 44f, 1f, true);
        Check(spawned.Count == baseline + cells * 2, "two barriers at the same position each own their full layout");
        foreach (Dust dust in spawned.Skip(baseline)) Near(dust.scale, 1.14f, "barrier dust is exactly five percent smaller");
        Vector2 moved = center + new Vector2(101.25f, -31.4f);
        DustCall("UpdatePattern", pattern, moved, 44f, 1f, true);
        Near(Vector2.Distance(VisibleCenter(spawned[baseline]), moved), 0f, "barrier pattern follows its own center without snapping to world cells");
        foreach (float radius in new[] { 44f, 130f })
        {
            var offsets = (List<Vector2>)DustCall("GetBarrierPatternOffsets", radius);
            foreach (Vector2 offset in offsets)
            {
                Check(offsets.Exists(p => Vector2.Distance(p, -offset) < 0.001f), "round startup has central symmetry");
                Check(offsets.Exists(p => Vector2.Distance(p, new Vector2(-offset.Y, offset.X)) < 0.001f), "round startup has quarter-turn symmetry");
            }
            float edge = (float)DustCall("GetBarrierOpacity", new Vector2(radius, 0f), radius);
            Check(edge > 0.1f && edge < 0.5f, "circle boundary is softly feathered rather than a solid block edge");
            float previous = 1f;
            for (float depth = 0f; depth <= 40f; depth += 1f)
            {
                float alpha = (float)DustCall("GetImpactOpacity", new Vector2(radius - depth, 0), radius, Vector2.UnitX);
                if (alpha > previous + 0.001f) Console.WriteLine($"Impact opacity probe: radius={radius}, depth={depth}, previous={previous}, alpha={alpha}");
                Check(alpha <= previous + 0.001f, "impact rows grow more transparent toward the center");
                previous = alpha;
                if (depth >= 38f) Check(alpha == 0f, "impact ends within three diamond rows of the edge");
            }
        }

        Reset();
        object protectedPattern = DustCall("CreatePatternHandle");
        DustCall("UpdatePattern", protectedPattern, center, 130f, 1f, true);
        DustCall("ReactivateSide", protectedPattern, 130f, Vector2.UnitX);
        for (int tick = 0; tick < 24; tick++)
        {
            DustCall("UpdatePattern", protectedPattern, center, 130f, 1f, true);
            DustCall("UpdateOrbitPattern", protectedPattern, center, 130f, tick);
            AdvanceDust();
        }
        var protectedOpacity = Get<float[]>(protectedPattern, "ImpactOpacity");
        var protectedDust = Get<Dust[]>(protectedPattern, "Particles");
        int claimed = 0;
        for (int i = 0; i < protectedOpacity.Length; i++)
        {
            if (protectedOpacity[i] <= 0f) continue;
            claimed++;
            Check(protectedDust[i] != null && protectedDust[i].active, "every claimed impact cell survives overlapping startup and orbit effects");
            Near(Get<float>(protectedDust[i].customData, "Brightness"), protectedOpacity[i], "setup brightness cannot flatten the impact gradient");
            Near(Get<float>(protectedDust[i].customData, "SweepBrightness"), 0f, "sweep cannot overlap the impact gradient");
            protectedDust[i].active = false;
        }
        DustCall("UpdatePattern", protectedPattern, center, 130f, 1f, false);
        Check(claimed > 5 && protectedDust.Where((d, i) => protectedOpacity[i] > 0f).All(d => d != null && d.active),
            "reclaimed dust slots are replenished without permanent gaps or setup emission limits");
        Console.WriteLine($"Reserved impact recovery: {claimed} cells restored with original gradient.");

        // Regression: the closing wave must absorb the old impact gradient.
        // Equal-radius cells should no longer expose the history of a hit.
        for (int tick = 0; tick < 24; tick++)
            DustCall("UpdateFinishPattern", protectedPattern, center, 130f, tick);
        var closingOffsets = Get<List<Vector2>>(protectedPattern, "Offsets");
        float maxClosingDifference = 0f;
        for (int i = 0; i < closingOffsets.Count; i++)
        {
            int opposite = closingOffsets.FindIndex(p => Vector2.DistanceSquared(p, -closingOffsets[i]) < 0.01f);
            maxClosingDifference = Math.Max(maxClosingDifference, Math.Abs(
                Get<float>(protectedDust[i].customData, "Brightness") - Get<float>(protectedDust[opposite].customData, "Brightness")));
        }
        Console.WriteLine($"Closing radial uniformity: cells={closingOffsets.Count}, maxOppositeDifference={maxClosingDifference}");
        Near(maxClosingDifference, 0f, "closing wave brings retained impact dust to the same radial brightness as all other cells");
        float previousFinishOpacity = 0f;
        for (float distance = 0; distance <= 130f; distance += 1f)
        {
            float opacity = (float)DustCall("GetFinishOpacity", new Vector2(distance, 0), 130f);
            Check(opacity >= previousFinishOpacity, "finishing circle grows brighter from center to outline");
            previousFinishOpacity = opacity;
        }
        Check(previousFinishOpacity > 0.8f, "finishing outline is brighter than the translucent center");

        // Two opposite highlights, moving counterclockwise in screen space.
        foreach (int tick in new[] { 0, 15, 30, 60, 120, 179 })
        {
            Vector2 axis = new Vector2(130, 0).RotatedBy(-MathHelper.TwoPi * tick / 180f);
            Near((float)DustCall("GetOrbitBrightness", axis, tick), 1f, "first orbit head follows the counterclockwise angle");
            Near((float)DustCall("GetOrbitBrightness", -axis, tick), 1f, "second orbit head stays exactly opposite");
            Near((float)DustCall("GetOrbitBrightness", axis.RotatedBy(MathHelper.PiOver2), tick), 0f, "other quadrants remain unlit");
        }
        Check((float)DustCall("GetOrbitBrightness", new Vector2(65, -112.5833f), 30) > 0.99f
            && (float)DustCall("GetOrbitBrightness", new Vector2(65, 112.5833f), 30) == 0f,
            "orbit travels up from the right, rather than clockwise");

        Reset();
        var shot = new Projectile { active = true, identity = 42, type = 1, width = 12, height = 12,
            position = center, velocity = new Vector2(10, 0) };
        object trail = DustCall("UpdateTrail", null, shot);
        Dust[] initialTrail = spawned.ToArray();
        Vector2[] initialCenters = initialTrail.Select(VisibleCenter).ToArray();
        float[] initialRotations = initialTrail.Select(d => d.rotation).ToArray();
        Check(initialTrail.Length >= 4 && initialTrail.All(d => Get<bool>(d.customData, "Loose")
            && shimmer.GetAlpha(d, Color.Black).Value.A > 200), "reflection opens with bright loose shimmer around the shot");
        DustCall("UpdateTrail", trail, shot);
        Check(spawned.Count == initialTrail.Length, "feedback and extra AI updates cannot duplicate same-tick emissions");
        shot.position += new Vector2(500, 300);
        shot.velocity = new Vector2(0, -20);
        shot.identity++;
        shot.active = false;
        for (int tick = 1; tick <= 216; tick++)
        {
            AdvanceDust();
            if (tick == 1)
            {
                for (int i = 0; i < initialTrail.Length; i++)
                {
                    Check(Vector2.Distance(VisibleCenter(initialTrail[i]), initialCenters[i]) < 6f,
                        "loose shimmer moves independently when its projectile turns, teleports or is recycled");
                    Check(initialTrail[i].rotation != initialRotations[i], "thrown shimmer keeps spinning during its extended fade");
                }
                DustCall("UpdateTrail", trail, shot);
                Check(spawned.Count == initialTrail.Length, "inactive projectiles stop emitting without deleting their existing dust");
            }
            if (tick < 216) Check(initialTrail.All(d => d.active), "reflection particles survive three normal shimmer lifetimes");
            if (tick == 72) Check(initialTrail.All(d => shimmer.GetAlpha(d, Color.Black).Value.A > 130),
                "extended shimmer is still clearly visible after normal dust would expire");
        }
        Check(initialTrail.All(d => !d.active), "long-lived reflection dust eventually retires without its projectile");

        float smallScale = 0f;
        foreach (var size in new (int Width, int Height, float Scale)[] { (12, 12, 1f), (96, 72, 1f), (12, 12, 2f), (16, 100, 1f) })
        {
            Reset();
            shot = new Projectile { active = true, identity = 42, type = 1, width = size.Width,
                height = size.Height, scale = size.Scale, position = center, velocity = new Vector2(10, 0) };
            trail = null;
            var offsets = new List<Vector2>();
            for (int tick = 0; tick < 60; tick++)
            {
                int before = spawned.Count;
                trail = DustCall("UpdateTrail", trail, shot);
                for (int i = before; i < spawned.Count; i++) offsets.Add(positions[i] - shot.Center);
                DustCall("UpdateTrail", trail, shot);
                shot.position += shot.velocity;
                AdvanceDust();
            }
            float halfWidth = size.Width * size.Scale * 0.5f;
            float halfHeight = size.Height * size.Scale * 0.5f;
            Check(offsets.Count >= 20 && offsets.Count <= 100, "continuous reflected effects have a bounded, sparse emission rate");
            Check(offsets.Any(p => p.X > halfWidth * 0.25f) && offsets.Any(p => p.X < -halfWidth)
                && offsets.Any(p => p.Y > halfHeight * 0.4f) && offsets.Any(p => p.Y < -halfHeight * 0.4f),
                "loose trail envelops both sides of the moving projectile and scatters into its wake");
            Check(offsets.Max(p => p.Y) - offsets.Min(p => p.Y) > halfHeight,
                "tall and scaled shots get an envelope matching their dimensions instead of a one-particle line");
            Check(spawned.All(d => d.scale > 0.6f && d.scale < 1.9f), "shimmer remains readable with bounded sizes even around large shots");
            float averageScale = spawned.Average(d => d.scale);
            if (smallScale == 0f) smallScale = averageScale;
            else Check(averageScale > smallScale * 1.2f, "larger projectile silhouettes also receive larger shimmer particles");
            Console.WriteLine($"Reflected shimmer: size={size}, emitted={spawned.Count}, averageScale={averageScale:F2}, verticalSpread={offsets.Max(p => p.Y) - offsets.Min(p => p.Y):F1}");
        }

        Reset();
        shot.velocity = Vector2.Zero;
        trail = DustCall("UpdateTrail", null, shot);
        Check(spawned.Count > 0 && spawned.All(d => float.IsFinite(d.position.X) && float.IsFinite(d.position.Y)),
            "stationary reflected previews still have a finite surrounding shimmer");
        int oldCount = spawned.Count;
        shot.identity++;
        object reusedTrail = DustCall("UpdateTrail", trail, shot);
        Check(!ReferenceEquals(reusedTrail, trail) && spawned.Count > oldCount,
            "a recycled projectile slot receives its own emitter without reclaiming the previous loose particles");

        // The extra impact splash must use this client's real dust pool, even
        // when a different emitter filled it after our first reservation.
        var limiter = typeof(FlashBarrier).Assembly.GetType("SariaMod.VisualDustLimiter");
        var refreshCapacity = limiter.GetMethod("RefreshCapacityCount", All);
        bool[] savedDustActive = GameMain.dust.Select(d => d?.active ?? false).ToArray();
        int savedDustLimit = GameMain.maxDustToDraw;
        try
        {
            foreach (int free in new[] { 0, 2 })
            {
                Reset();
                for (int i = 0; i < GameMain.maxDust; i++) GameMain.dust[i].active = i < GameMain.maxDust / 2 - free;
                refreshCapacity.Invoke(null, null);
                DustCall("UpdateTrail", null, shot);
                Console.WriteLine($"Reflected shimmer budget: available={free}, emitted={spawned.Count}");
                Check(spawned.Count == free, "reflection cannot exceed the shared half-pool dust budget");
            }
            Reset();
            foreach (Dust dust in GameMain.dust) if (dust != null) dust.active = false;
            refreshCapacity.Invoke(null, null);
            GameMain.dedServ = true;
            DustCall("UpdateTrail", null, shot);
            GameMain.dedServ = false;
            Check(spawned.Count == 0, "dedicated servers never allocate reflection visuals");
            foreach (int configuredLimit in new[] { GameMain.maxDust, 100, 0 })
            foreach (int occupied in new[] { configuredLimit / 2, configuredLimit / 2 + 1, Math.Max(0, configuredLimit / 2 - 2), 0 })
            {
                GameMain.maxDustToDraw = configuredLimit;
                Reset();
                refreshCapacity.Invoke(null, null);
                // Warm a cached empty count before the unrelated dust appears.
                for (int i = 0; i < GameMain.maxDust; i++) GameMain.dust[i].active = false;
                limiter.GetMethod("TryReserveHalfCapacitySlot", All).Invoke(null, null);
                for (int i = 0; i < GameMain.maxDust; i++) GameMain.dust[i].active = i < occupied;
                DustCall("SpawnImpactScatter", center, Vector2.UnitX);
                int expected = Math.Clamp(configuredLimit / 2 - occupied, 0, 6);
                Console.WriteLine($"Impact splash budget: active={occupied}, limit={configuredLimit}, emitted={spawned.Count}, expected={expected}");
                Check(spawned.Count == expected, "impact splash stops at half the client's dust capacity including same-tick outside emissions");
                Check(spawned.All(d => Get<bool>(d.customData, "Loose") && Vector2.Distance(VisibleCenter(d), center) <= 6.01f),
                    "splash begins at contact and does not occupy the barrier grid");
                if (expected == 6)
                    Check(spawned.Count(d => d.scale >= 0.95f && Get<float>(d.customData, "Brightness") >= 0.75f) == 2,
                        "impact splash mixes two larger brighter accents with four softer particles");
            }
        }
        finally
        {
            GameMain.maxDustToDraw = savedDustLimit;
            for (int i = 0; i < savedDustActive.Length; i++) if (GameMain.dust[i] != null) GameMain.dust[i].active = savedDustActive[i];
            refreshCapacity.Invoke(null, null);
        }
        GameMain.maxDustToDraw = GameMain.maxDust;

        var sound = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        var sounds = new List<Vector2>();
        var soundStyles = new List<SoundStyle>();
        var barrierAccents = new List<SoundStyle>();
        var loopStyles = new List<SoundStyle>();
        var soundEvents = new List<string>();
        ActiveSound loopInstance = null;
        bool loopPlaying = false;
        int stoppedLoops = 0;
        VisualSound record = (in SoundStyle style, Vector2? p) =>
        {
            if (style.IsLooped)
            {
                soundEvents.Add("loop");
                loopStyles.Add(style);
                loopInstance = (ActiveSound)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ActiveSound));
                loopPlaying = true;
            }
            else if (style.SoundPath == "SariaMod/Sounds/Barrier") { barrierAccents.Add(style); soundEvents.Add("barrier"); }
            else if (p.HasValue) { sounds.Add(p.Value); soundStyles.Add(style); soundEvents.Add("magic"); }
            return default;
        };
        var findSound = typeof(SoundEngine).GetMethod("TryGetActiveSound", All);
        FindSweepSound find = (SlotId slot, out ActiveSound active) => { active = loopInstance; return loopPlaying; };
        var stopSound = typeof(ActiveSound).GetMethod("Stop", All);
        var isPlaying = typeof(ActiveSound).GetProperty("IsPlaying", All).GetMethod;
        Func<ActiveSound, bool> playing = active => active == loopInstance && loopPlaying;
        Action<ActiveSound> stop = active => { Check(active == loopInstance, "barrier stops only its own sweep handle"); soundEvents.Add("stop"); loopPlaying = false; stoppedLoops++; };
        HookEndpointManager.Add(sound, record);
        HookEndpointManager.Add(findSound, find);
        HookEndpointManager.Add(stopSound, stop);
        HookEndpointManager.Add(isPlaying, playing);
        var getEffect = typeof(SoundStyle).GetMethod("GetRandomSound", All);
        var getDuration = typeof(SoundEffect).GetProperty("Duration", All).GetMethod;
        var finishEffect = (SoundEffect)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(SoundEffect));
        GC.SuppressFinalize(finishEffect);
        FinishSoundEffect effect = (ref SoundStyle style) => finishEffect;
        Func<SoundEffect, TimeSpan> duration = _ => TimeSpan.FromMilliseconds(618);
        HookEndpointManager.Add(getEffect, effect);
        HookEndpointManager.Add(getDuration, duration);
        bool savedFocus = GameMain.hasFocus;
        GameMain.hasFocus = true;
        try
        {
            Reset();
            foreach (Projectile p in GameMain.projectile) p.active = false;
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            var owner = NewOwner(); owner.LinkCable = false; owner.Player.Center = center;
            var saria = NewSaria(); GameMain.projectile[0] = saria.Projectile;
            var flash = new FlashBarrier();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(flash, new Projectile { owner = 0, active = true, type = 600 });
            flash.SetDefaults(); flash.Projectile.ai[1] = saria.Projectile.identity;
            flash.AI();
            Check(sounds.Count == 1 && sounds[0] == center
                && soundStyles[0].Equals(SoundID.Item4 with { Volume = 0.35f, Pitch = 0.15f }),
                "initial core setup plays one restrained magic sound at its center");
            for (int i = 0; i < 60; i++) { flash.AI(); AdvanceDust(); }
            float[] coreSweep = Get<Dust[]>(Get<object>(flash, "shimmerPattern"), "Particles")
                .Select(d => d?.active == true ? Get<float>(d.customData, "SweepBrightness") : 0f).ToArray();
            for (int i = 0; i < 30; i++) { flash.AI(); AdvanceDust(); }
            float[] laterSweep = Get<Dust[]>(Get<object>(flash, "shimmerPattern"), "Particles")
                .Select(d => d?.active == true ? Get<float>(d.customData, "SweepBrightness") : 0f).ToArray();
            Check(coreSweep.Any(value => value > 0f) && !coreSweep.SequenceEqual(laterSweep),
                "small barrier edge highlights rotate during startup");
            for (int i = 90; i < 143; i++) { flash.AI(); AdvanceDust(); }
            Check(loopPlaying && loopStyles.Count == 1 && sounds.Count == 1, "opening loop runs until its finishing flash");
            Near(loopInstance.Volume, 1f, "opening loop retains its volume up to the transformation-style cutoff");
            flash.AI(); AdvanceDust();
            Console.WriteLine($"Core finish order: loop={loopPlaying}, events={string.Join(",", soundEvents.TakeLast(3))}, tick={Get<int>(flash, "setupShimmerTick")}");
            Check(!loopPlaying && sounds.Count == 2 && soundEvents.TakeLast(2).SequenceEqual(new[] { "stop", "magic" }),
                "core finishing cue starts in the same update after stopping the loop");
            Check(soundStyles[1].Equals(soundStyles[0]) && barrierAccents.Count == 0,
                "original core finish retains its pitch and volume without the removed Barrier accent");
            GameMain.hasFocus = false; Call(flash, "RefreshSweepSound");
            GameMain.hasFocus = true; Call(flash, "RefreshSweepSound");
            Check(!loopPlaying && loopStyles.Count == 1, "focus return cannot revive the loop after its finishing cue");
            for (int i = 145; i < 180; i++)
            {
                flash.AI(); AdvanceDust();
                Check(barrierAccents.Count == 0, "removed core accent never plays during the remaining startup");
            }
            flash.AI(); AdvanceDust();
            Check(!loopPlaying && stoppedLoops == 1 && spawned.All(d => !d.active),
                "small core startup shimmer completely fades instead of persisting on the player");
            int completedStartupDust = spawned.Count;
            for (int i = 0; i < 30; i++) { flash.AI(); AdvanceDust(); }
            Check(spawned.Count == completedStartupDust && flash.Projectile.width == 88,
                "ready core keeps its original size without restarting edge shimmer");
            Check(sounds.Count == 2 && soundStyles[1].SoundPath == SoundID.Item4.SoundPath
                && soundStyles[1].Pitch == 0.15f && soundStyles[1].Volume == 0.35f
                && barrierAccents.Count == 0
                && spawned.Count(d => Get<bool>(d.customData, "Loose")) == 10,
                "initial core finishes with only the original sound and existing small splash");
            Console.WriteLine($"Core finish: cues={sounds.Count}, splash={spawned.Count(d => Get<bool>(d.customData, "Loose"))}, loop={loopPlaying}");
            Check(loopStyles[0].SoundPath == "SariaMod/Sounds/FlashBarrierLoop" && loopStyles[0].Pitch > 0f
                && loopStyles[0].Identifier.StartsWith("SariaMod:FlashBarrierSweep:"), "sweep uses its dedicated pitched barrier sound");
            var matchSound = typeof(SoundStyle).GetMethod("IsTheSameAs", All);
            Check(matchSound != null, "native sound-instance matching method is available");
            SoundStyle transformLoop = new SoundStyle("SariaMod/Sounds/TransformLoop") { MaxInstances = 1, Volume = 0.7f };
            bool transformMatchesBarrier = (bool)matchSound.Invoke(transformLoop, new object[] { loopStyles[0] });
            bool barrierMatchesTransform = (bool)matchSound.Invoke(loopStyles[0], new object[] { transformLoop });
            Console.WriteLine($"Native loop matching: transformation-to-barrier={transformMatchesBarrier}, barrier-to-transformation={barrierMatchesTransform}");
            Check(!transformMatchesBarrier && !barrierMatchesTransform,
                "barrier and transformation loops cannot share an instance limit in either playback order");
            Dust[] Impacts() => spawned.Where(d => d.active && Get<float>(d.customData, "Brightness") > 0f
                && !Get<bool>(d.customData, "Loose")).ToArray();
            Vector2 firstDirection = new Vector2(1, 0).RotatedBy(0.21f);
            Vector2 firstHit = center + firstDirection * 44f;
            Call(flash, "OnProjectileReflection", firstHit, -firstDirection * 10);
            flash.AI();
            Check(sounds.Count == 3 && Vector2.Distance(sounds[2], firstHit) < 0.001f,
                "activation keeps a single short magic cue at the actual core contact");
            Check(loopPlaying && loopStyles.Count == 2 && loopStyles[^1].Pitch == 0f,
                "expanded guarding starts its quieter transformation loop immediately");
            Check(spawned.Count(d => d.active && Get<bool>(d.customData, "Loose")) == 6,
                "real barrier impact emits its six-particle splash");
            Check(Impacts().Length > 0 && Impacts().All(d => Vector2.Distance(VisibleCenter(d), firstHit) < 16f),
                "the impact itself starts at contact while the two rim highlights remain separate");
            for (int i = 0; i < 30; i++) { flash.AI(); AdvanceDust(); }
            var firstImpacts = Impacts();
            Check(firstImpacts.Length > 2 && firstImpacts.Length < 45, "the slightly fuller first hit stays localized");
            Vector2 direction = new Vector2(1, 0).RotatedBy(2.1f);
            Vector2 hit = center + direction * 130f;
            Call(flash, "OnProjectileReflection", hit, -direction * 8);
            for (int i = 0; i < 30; i++) { flash.AI(); AdvanceDust(); }
            var impacts = Impacts();
            Check(impacts.Length > firstImpacts.Length && sounds.Count == 4 && loopPlaying && loopStyles.Count == 2,
                "a second impact coexists with the first and keeps the same guarding loop");
            foreach (Dust d in impacts.Except(firstImpacts))
                Check(Vector2.Distance(VisibleCenter(d), hit) < 51f && Vector2.Distance(VisibleCenter(d), center) > 92f,
                    "surrounding impact is fuller but remains about three rows deep");
            var baseBrightness = impacts.Select(d => Get<float>(d.customData, "Brightness")).ToArray();
            int protectedSamples = 0;
            while (flash.Projectile.ai[0] > 1f)
            {
                flash.AI(); AdvanceDust();
                for (int i = 0; i < impacts.Length; i++)
                {
                    Dust d = impacts[i];
                    Check(d.active && d.frame.Y == 44 && d.rotation == 0f, "impacts remain upright throughout active guarding");
                    Near(Get<float>(d.customData, "Brightness"), baseBrightness[i], "orbit never changes saved impact brightness");
                    float overlay = Get<float>(d.customData, "SweepBrightness");
                    Near(overlay, 0f, "orbit does not overlay a reserved impact cell");
                    protectedSamples++;
                }
            }
            Console.WriteLine($"Impact protection: {protectedSamples} live samples, no overlay or retirement.");
            Check(protectedSamples > 100, "impacts remain protected for the entire active barrier");
            object heldPattern = Get<object>(flash, "shimmerPattern");
            int finishStart = spawned.Count;
            flash.AI();
            Check(impacts.All(d => d.active && d.frame.Y == 44) && flash.Projectile.ai[0] == -1f
                && ReferenceEquals(heldPattern, Get<object>(flash, "finishPattern")),
                "expiry transfers the same live impact pattern without removing or recreating its particles");
            Dust finishCenter = spawned.Skip(finishStart).Single(d => d.active && Vector2.Distance(VisibleCenter(d), center) < 0.01f);
            float centerAlpha = shimmer.GetAlpha(finishCenter, Color.Black).Value.A / 255f;
            Check(centerAlpha > 0.08f && centerAlpha < 0.16f, "closing fill starts at a faint center");
            Check(loopPlaying && loopStyles.Count == 3 && loopStyles[2].Pitch < 0f, "closing uses the pitched-down loop");
            Check(finishCenter.frame.Y == 66 && !Get<bool>(finishCenter.customData, "HoldThirdFrame"),
                "center starts its normal exit immediately when revealed instead of waiting for the rim");
            float previousAlpha = centerAlpha;
            int flickerRises = 0;
            var finishFrames = new HashSet<int> { finishCenter.frame.Y / 22 };
            float lastRadiusSquared = 0f;
            for (int tick = 1; tick < 24; tick++)
            {
                int previousCount = spawned.Count;
                flash.AI(); AdvanceDust();
                foreach (Vector2 p in positions.Skip(previousCount))
                {
                    float distance = Vector2.DistanceSquared(p, center);
                    if (distance + 0.05f < lastRadiusSquared) Console.WriteLine($"Closing fill: tick={tick}, last={lastRadiusSquared}, next={distance}");
                    Check(distance + 0.05f >= lastRadiusSquared, "new closing cells fill outward around the retained impacts");
                    lastRadiusSquared = distance;
                }
                Check(impacts.All(d => d.active), "the closing wave retains actual hit particles while starting their individual exits");
                float alpha = shimmer.GetAlpha(finishCenter, Color.Black).Value.A / 255f;
                if (alpha > previousAlpha + 0.005f) flickerRises++;
                previousAlpha = alpha;
                finishFrames.Add(finishCenter.frame.Y / 22);
                Check(!(bool)typeof(FlashBarrier).GetMethod("Intersects", All).Invoke(null, new object[] { flash.Projectile, flash.Projectile.Hitbox }),
                    "closing visuals do not extend protection");
            }
            var finishDust = Get<Dust[]>(heldPattern, "Particles").Where(d => d != null && d.active).ToArray();
            int expectedCells = ((List<Vector2>)DustCall("GetBarrierPatternOffsets", 130f)).Count;
            Check(finishDust.Length == expectedCells && impacts.All(finishDust.Contains), "closing fills all cells while reusing every hit particle");
            Check(finishDust.Select(VisibleCenter).Distinct().Count() == expectedCells, "impacts and full fill never stack duplicate grid cells");
            Check(finishDust.All(d => !Get<bool>(d.customData, "HoldThirdFrame"))
                && finishDust.Select(d => d.frame.Y).Distinct().Count() > 1,
                "inner and outer diamonds have independent exit frames with no shared hold");
            Check(finishDust.Any(d => Get<float>(d.customData, "SweepBrightness") > Get<float>(d.customData, "Brightness") + 0.05f),
                "rotating highlights remain visible during the closing fade");
            owner.Player.Center = center + new Vector2(10, -8);
            Dust[] loose = null;
            Vector2[] looseCenters = null;
            float[] looseRotations = null;
            float[] finishBrightness = finishDust.Select(d => Get<float>(d.customData, "Brightness")).ToArray();
            for (int tick = 24; tick < 60; tick++)
            {
                int previousCount = spawned.Count;
                flash.AI();
                if (tick == 24)
                {
                    loose = finishDust.Where(d => Get<bool>(d.customData, "Loose")).ToArray();
                    Console.WriteLine($"Closing conversion: detached={loose.Length}, newlySpawned={spawned.Count - previousCount}");
                    Check(loose.Length == 28 && spawned.Count == previousCount, "fade converts existing placements into loose shimmer without allocating duplicates");
                    looseCenters = loose.Select(VisibleCenter).ToArray();
                    looseRotations = loose.Select(d => d.rotation).ToArray();
                    Check(loose.All(d => d.velocity.Length() >= 1.19f && Get<object>(d.customData, "PatternOwner") == null),
                        "scatter has independent free velocity and no shield grid ownership");
                    Check(loose.All(d => { Color c = shimmer.GetAlpha(d, Color.White).Value; return c.A >= 216 && c.A <= 250 && c.B > c.R && c.R > c.G; }),
                        "finishing scatter is brighter purple-pink while retaining some transparency");
                    var actualOffsets = Get<List<Vector2>>(heldPattern, "Offsets");
                    Check(looseCenters.All(p => actualOffsets.Any(offset => Vector2.DistanceSquared(p, owner.Player.Center + offset) < 0.001f)),
                        "each loose particle bursts from an actual occupied shield placement");
                    Check(looseCenters.Select(p => Math.Min(2, (int)(Vector2.Distance(p, owner.Player.Center) / (130f / 3f)))).Distinct().Count() == 3
                        && looseCenters.Select(p => (p.X < owner.Player.Center.X ? 1 : 0) + (p.Y < owner.Player.Center.Y ? 2 : 0)).Distinct().Count() == 4,
                        "scatter covers the inner, middle and outer shield and every quadrant");
                    foreach (Dust d in loose)
                    {
                        Near(d.scale, 1.14f, "detached particles keep their placement size instead of popping to a new size");
                        Check(Get<float>(d.customData, "Brightness") > finishBrightness[Array.IndexOf(finishDust, d)]
                            && Math.Abs(Get<float>(d.customData, "SpinSpeed")) >= 0.07f,
                            "detached particles brighten above the old gradient and keep a definite spin");
                    }
                    Check(sounds.Count == 5 && soundStyles[4].SoundPath == SoundID.Item4.SoundPath
                        && soundStyles[4].Pitch == -0.15f && barrierAccents.Count == 0,
                        "expanded barrier finishes with only the original slower-pitched cue");
                    Console.WriteLine($"Expanded finish order: loop={loopPlaying}, events={string.Join(",", soundEvents.TakeLast(3))}, tick={Get<int>(flash, "finishShimmerTick")}");
                    Check(!loopPlaying && soundEvents.TakeLast(2).SequenceEqual(new[] { "stop", "magic" }),
                        "expanded closing stops its loop before the original final cue in the same update");
                    GameMain.hasFocus = false; Call(flash, "RefreshSweepSound");
                    GameMain.hasFocus = true; Call(flash, "RefreshSweepSound");
                    Check(!loopPlaying && loopStyles.Count == 3, "focus return during closing dust fade cannot restart finished audio");
                }
                AdvanceDust();
                Check(!loopPlaying && stoppedLoops == 3, "closing dust fades without the loop carrying past the final cue");
                Near(Vector2.Distance(VisibleCenter(finishCenter), owner.Player.Center), 0f, "closing circle follows the subject at its original expanded size");
                if (tick == 36)
                    Check(!finishCenter.active && finishDust.Any(d => d.active && !Get<bool>(d.customData, "Loose")),
                        "early center diamonds expire while later outer diamonds are still fading");
                float alpha = shimmer.GetAlpha(finishCenter, Color.Black).Value.A / 255f;
                if (alpha > previousAlpha + 0.005f) flickerRises++;
                previousAlpha = alpha;
                finishFrames.Add(finishCenter.frame.Y / 22);
            }
            Check(loose.Where((d, i) => Vector2.Distance(VisibleCenter(d), looseCenters[i]) > 5f && d.rotation != looseRotations[i]).Count() >= 24,
                "scattered shimmer moves and spins freely rather than snapping to a lattice");
            flash.AI();
            Check(flickerRises >= 2 && finishFrames.SetEquals(new[] { 3, 0, 1 }), "all shield particles retain their flickering fourth/first/second exit");
            Check(!loopPlaying && stoppedLoops == 3 && finishDust.All(d => !d.active) && loose.All(d => !d.active),
                "closing dust finishes its full duration after audio has cleanly handed over to the final cue");
            int completedCount = spawned.Count;
            for (int i = 0; i < 90; i++) flash.AI();
            Check(spawned.Count == completedCount && sounds.Count == 5 && barrierAccents.Count == 0,
                "recharge does not emit the removed accent or repeat fade dust or sounds");
            saria.FlashCooldownTimer = 0;
            flash.AI();
            Check(sounds.Count == 6 && soundStyles[5].Equals(soundStyles[0]) && loopPlaying && loopStyles.Count == 4,
                "core return restarts its normal setup cue and loop once");
            for (int i = 0; i < 144; i++) { flash.AI(); AdvanceDust(); }
            Check(sounds.Count == 7 && barrierAccents.Count == 0 && !loopPlaying
                && soundEvents.TakeLast(2).SequenceEqual(new[] { "stop", "magic" }),
                "recharge starts only the original finish sound immediately after the loop stops");
            for (int i = 144; i < 180; i++) { flash.AI(); AdvanceDust(); }
            Check(sounds.Count == 7 && soundStyles[6].Equals(soundStyles[1]) && !loopPlaying
                && barrierAccents.Count == 0 && spawned.All(d => !d.active),
                "recharged core repeats the original finish once and retires all startup shimmer");
            saria.FlashCooldownTimer = 1800;
            GameMain.myPlayer = 1; GameMain.netMode = NetmodeID.MultiplayerClient;
            flash.Projectile.ai[0] = 250f;
            for (int i = 0; i < 250; i++) { flash.AI(); AdvanceDust(); }
            object observerFinish = Get<object>(flash, "finishPattern");
            Check(observerFinish != null && Get<int>(flash, "finishShimmerTick") == 1 && flash.Projectile.ai[0] == 250f,
                "observer predicts the cosmetic finish without changing replicated protection");
            flash.Projectile.ai[0] = -1f;
            flash.AI();
            Check(ReferenceEquals(observerFinish, Get<object>(flash, "finishPattern"))
                && Get<int>(flash, "finishShimmerTick") == 2 && loopStyles.Count == 6,
                "late owner expiration does not restart observer fill or audio");
            flash.Kill(0);
            Check(spawned.All(d => !d.active) && !loopPlaying && stoppedLoops == 6, "unsummoning cleans up the in-progress sweep");

            GameMain.projectile[20] = flash.Projectile;
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(flash.Projectile, flash);
            var focusChanged = typeof(FlashBarrier).GetMethod("RefreshSoundFocus", All);
            foreach (int soundPhase in new[] { 1, 2, -1 })
            {
                Call(flash, "UpdateSweepSound", soundPhase, 10, 60);
                int loopCount = loopStyles.Count;
                typeof(FlashBarrier).GetField("lastSoundFocus", All).SetValue(null, true);
                GameMain.hasFocus = false;
                focusChanged.Invoke(null, new object[] { new GameTime() });
                Check(!loopPlaying && Get<int>(flash, "sweepSoundPhase") == soundPhase,
                    "focus loss stops playback during auto-pause but retains the intended sound phase");
                Call(flash, "UpdateSweepSound", soundPhase, 11, 60);
                Check(loopStyles.Count == loopCount, "background gameplay never restarts an unfocused loop");
                GameMain.hasFocus = true;
                focusChanged.Invoke(null, new object[] { new GameTime() });
                Check(loopPlaying && loopStyles.Count == loopCount + 1,
                    "focus return restores the phase's loop even before gameplay resumes");
                for (int i = 0; i < 10; i++) Call(flash, "UpdateSweepSound", soundPhase, 12 + i, 60);
                Check(loopStyles.Count == loopCount + 1, "a healthy loop is reused rather than stacked each frame");
                loopPlaying = false; // Sound engine discarded the handle.
                Call(flash, "UpdateSweepSound", soundPhase, 23, 60);
                Check(loopPlaying && loopStyles.Count == loopCount + 2,
                    "a discarded sound handle restarts without requiring a barrier phase change");
                Console.WriteLine($"Barrier audio recovery: phase={soundPhase}, recovered={loopStyles.Count - loopCount}, position={loopInstance.Position}");
                flash.Kill(0);
            }
            GameMain.projectile[20].active = false;

            Reset(); GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.SinglePlayer;
            var preview = new FlashBarrier();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(preview,
                new Projectile { owner = 0, active = true, type = 600, identity = 88 });
            preview.SetDefaults(); preview.Projectile.Center = center;
            preview.Projectile.ai[1] = -1f; preview.Projectile.ai[0] = 250f;
            for (int i = 0; i < 250; i++) { preview.AI(); AdvanceDust(); }
            Check(Get<int>(preview, "finishShimmerTick") == 1 && preview.Projectile.ai[0] < 0f,
                "staff shield remains for its cosmetic ending after its protection expires");
            for (int i = 1; i < 24; i++) { preview.AI(); AdvanceDust(); }
            object previewFinish = Get<object>(preview, "finishPattern");
            int previewCount = Get<Dust[]>(previewFinish, "Particles").Count(d => d != null && d.active);
            Console.WriteLine($"Staff closing fill: live={previewCount}, expected={expectedCells}, tick={Get<int>(preview, "finishShimmerTick")}");
            Check(previewCount == expectedCells, "staff closing fill is not blocked by its already-completed setup emissions");
            preview.Kill(0);

            int completedCues = sounds.Count;
            Call(preview, "FinishSweepSound", 0.15f);
            Check(sounds.Count == completedCues + 1 && barrierAccents.Count == 0 && soundEvents.Last() == "magic",
                "staff preview finish emits only the original cue immediately");
            preview.Kill(0);
            Check(sounds.Count == completedCues + 1 && barrierAccents.Count == 0,
                "unsummoning does not replay the finish or emit the removed accent");

            Reset();
            object late = DustCall("CreatePatternHandle");
            DustCall("InitializePattern", late, 130f);
            Vector2 lateDirection = new Vector2(1, 0).RotatedBy(0.6f);
            DustCall("ReactivateSide", late, 130f, lateDirection);
            for (int tick = 0; tick < 24; tick++)
            {
                DustCall("UpdateFinishPattern", late, center, 130f, tick);
                AdvanceDust();
            }
            Check(Get<float[]>(late, "PendingImpacts").All(value => value == 0f)
                && Get<Dust[]>(late, "Particles").Any(d => d != null && Get<float>(d.customData, "Brightness") > 0.4f),
                "a hit whose reveal delay crosses expiry joins the complete closing gradient");
            DustCall("RetirePattern", late);
            Reset();
            CheckObserverBarrierShimmer(AdvanceDust, spawned, () => sounds.Count);
            CheckBarrierAudioPreload();
            BenchmarkBarrierWork(Reset, AdvanceDust);
        }
        finally
        {
            HookEndpointManager.Remove(sound, record);
            HookEndpointManager.Remove(findSound, find);
            HookEndpointManager.Remove(stopSound, stop);
            HookEndpointManager.Remove(isPlaying, playing);
            HookEndpointManager.Remove(getEffect, effect);
            HookEndpointManager.Remove(getDuration, duration);
            GameMain.hasFocus = savedFocus;
            GameMain.maxDustToDraw = savedDustLimit;
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            foreach (Projectile p in GameMain.projectile) p.active = false;
        }
        CheckNativeReflectionTrail(shimmer, spawned);
        CheckReflectionTrailSync();
        CheckBarrierStaffShots();
        Check(DerpyRodUISystem.GetNPCName(139) == "Harpy" && DerpyRodUISystem.GetNPCType(139) == NPCID.Harpy,
            "Harpy appends a stable Derpy Rod spawn choice");
        Check(Enumerable.Range(0, DerpyRodUISystem.NPCMainOptionCount).Any(row => DerpyRodUISystem.GetNPCMainOptionIndex(row) == 139),
            "Harpy is reachable from the main Derpy Rod list");
        Console.WriteLine("PASS: continuous impact/closing particles, fuller patches, opposite CCW highlights, full-duration audio, loose purple-pink scatter, native staff reflection and reflected preview, observer timing and Harpy choice.");
    }

    private static void CheckBarrierStaffShots()
    {
        bool savedServer = GameMain.dedServ;
        GameMain.dedServ = true;
        try
        {
            foreach (Projectile p in GameMain.projectile) p.active = false;
            foreach (NPC n in GameMain.npc) n.active = false;
            var owner = NewOwner(); owner.LinkCable = false; owner.Player.Center = new Vector2(400, 400);
            var bolt = new BarrierTestBolt();
            var shot = new Projectile { owner = 0, whoAmI = 30, active = true, type = 602, damage = 10 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(bolt, shot);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(shot, bolt);
            Register(bolt); bolt.SetDefaults();
            var global = new FairyProjectile(); Register(global);
            var pelletSource = new SariaMod.Netcode.PsychicPelletSourceGlobal();
            Set(pelletSource, "Index", (ushort)1); Register(pelletSource);
            var globals = typeof(Projectile).GetField("globalProjectiles", All);
            Type entry = globals.FieldType.GetElementType();
            Array entries = Array.CreateInstance(entry, 2);
            entries.SetValue(Activator.CreateInstance(entry, All, null, new object[] { (ushort)0, global }, null), 0);
            entries.SetValue(Activator.CreateInstance(entry, All, null, new object[] { (ushort)1, pelletSource }, null), 1);
            globals.SetValue(shot, entries);
            Check(TestingStaffUISystem.ProjectileOptionCount == 23
                && TestingStaffUISystem.GetProjectileName(13) == "FlashBarrier"
                && TestingStaffUISystem.GetProjectileName(16) == "Psychic"
                && TestingStaffUISystem.GetProjectileName(18) == "oldpsychic"
                && TestingStaffUISystem.GetProjectileType(14) == 602 && TestingStaffUISystem.GetProjectileType(15) == 602,
                "staff retains both incoming and reflected shots after the locator loop choice");
            Vector2 cursor = new Vector2(700, 450);
            var motion = typeof(TestingStaffUISystem).GetMethod("GetBarrierTestShotMotion", All);
            object[] args = { owner.Player, 14, 4f, cursor, owner.Player.Center, Vector2.Zero, Vector2.Zero };
            motion.Invoke(null, args);
            Check((Vector2)args[5] == cursor && Vector2.Dot((Vector2)args[6], owner.Player.Center - cursor) > 0f,
                "incoming test shot starts at cursor and travels toward the player's core");
            var barrier = new FlashBarrier();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(barrier,
                new Projectile { owner = 0, type = 600, active = true, whoAmI = 20, width = 88, height = 88 });
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(barrier.Projectile, barrier);
            Register(barrier);
            barrier.Projectile.Center = new Vector2(1000, 700); barrier.Projectile.ai[1] = -1f;
            GameMain.projectile[20] = barrier.Projectile;
            motion.Invoke(null, args);
            Check(Vector2.Dot(Vector2.Normalize((Vector2)args[6]), Vector2.Normalize(barrier.Projectile.Center - cursor)) > 0.999f,
                "incoming shot can also target the staff's stationary shield preview");
            args[1] = 15; motion.Invoke(null, args);
            Check((Vector2)args[5] == owner.Player.Center && Vector2.Dot((Vector2)args[6], cursor - owner.Player.Center) > 0f,
                "reflected preview shoots outward using the usual staff aim");
            args[2] = 0f; motion.Invoke(null, args);
            Check((Vector2)args[5] == cursor && (Vector2)args[6] == Vector2.Zero, "zero-speed placement stays available");
            var staff = HoldTestingStaff(owner);
            staff.SelectedProjectileIndex = 14;
            TestingStaffUISystem.GetSpawnAI(owner.Player, 602, out float ai0, out _);
            Check(ai0 == 0f && shot.hostile && !shot.friendly, "incoming choice is a real hostile projectile");
            shot.Center = barrier.Projectile.Center; shot.velocity = new Vector2(-4, 0); shot.damage = 10;
            bolt.AI(); global.AI(shot);
            Check(!shot.hostile && shot.friendly && shot.velocity.X == 4 && Get<int>(global, "FlashBarrierTrailTicks") == 240,
                "incoming staff shot uses actual barrier reflection and receives the shimmer trail");
            bolt.AI();
            Check(!shot.hostile && shot.friendly && shot.velocity.X == 4, "test shot AI does not undo reflected allegiance or velocity");
            staff.SelectedProjectileIndex = 15;
            TestingStaffUISystem.GetSpawnAI(owner.Player, 602, out ai0, out _);
            Set(bolt, "initialized", false); shot.ai[0] = ai0; shot.hostile = true; shot.friendly = false;
            Set(global, "FlashBarrierTrailTicks", 0);
            bolt.AI();
            Check(ai0 == 1f && !shot.hostile && shot.friendly && Get<int>(global, "FlashBarrierTrailTicks") == 240,
                "reflected choice previews the existing effect without needing another incoming hit");
            // Native extra updates must not consume the four-second visual timer faster.
            shot.extraUpdates = 2;
            for (int tick = 0; tick < 240; tick++)
            {
                shot.numUpdates = 1; global.AI(shot);
                shot.numUpdates = 0; global.AI(shot);
                Check(Get<int>(global, "FlashBarrierTrailTicks") == 240 - tick,
                    "extra projectile updates do not shorten the reflection visual lifetime");
                shot.numUpdates = -1; global.AI(shot);
            }
            Check(Get<int>(global, "FlashBarrierTrailTicks") == 0, "reflection emission stops after four seconds without extending shot lifetime");
            Console.WriteLine("Staff reflection: incoming hostile -> friendly with 240-tick shimmer; preview flags, aim and extra-update countdown verified.");
        }
        finally
        {
            GameMain.dedServ = savedServer;
            foreach (Projectile p in GameMain.projectile) p.active = false;
        }
    }

    private static void CheckReflectionTrailSync()
    {
        foreach (int ticks in new[] { 0, 240, 120, 18, 1 })
        foreach (int damage in new[] { -1, 123 })
        {
            var source = new FairyProjectile { TestingStaffDamageOverride = damage };
            Set(source, "FlashBarrierTrailTicks", ticks);
            var bits = new BitWriter();
            using var payload = new MemoryStream();
            using var writer = new BinaryWriter(payload);
            source.SendExtraAI(new Projectile(), bits, writer);
            using var packet = new MemoryStream();
            using var packetWriter = new BinaryWriter(packet);
            bits.Flush(packetWriter); packetWriter.Write(payload.ToArray()); packet.Position = 0;
            using var reader = new BinaryReader(packet);
            var target = new FairyProjectile();
            target.ReceiveExtraAI(new Projectile(), new BitReader(reader), reader);
            Check(Get<int>(target, "FlashBarrierTrailTicks") == ticks && target.TestingStaffDamageOverride == damage
                && packet.Position == packet.Length, "reflected trail sync preserves the existing optional Testing Staff payload");
        }
    }
}
