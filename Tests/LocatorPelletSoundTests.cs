using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using MonoMod.RuntimeDetour.HookGen;
using MonoMod.Cil;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ReLogic.Content;
using ReLogic.Utilities;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static partial class LocatorPelletScalingTests
{
    private delegate SlotId NativeSound(SoundPlayer self, in SoundStyle style, Vector2? position);

    private static Asset<SoundEffect> AudioAsset(SoundEffect sound)
    {
        var asset = (Asset<SoundEffect>)Activator.CreateInstance(typeof(Asset<SoundEffect>), All, null,
            new object[] { "native-pellet-sound" }, null);
        foreach (FieldInfo field in typeof(Asset<SoundEffect>).GetFields(All).Where(f => !f.IsStatic))
        {
            if (field.FieldType == typeof(SoundEffect)) field.SetValue(asset, sound);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        return asset;
    }

    private static void CheckPelletStartupSound(Microsoft.Xna.Framework.Content.ContentManager content)
    {
        Type playback = typeof(SariaMod.Items.Strange.LocatorPellet).Assembly
            .GetType("SariaMod.Items.Strange.LocatorPelletSoundPlayback", true);
        var install = (Func<bool>)playback.GetMethod("TryInstall", All).CreateDelegate(typeof(Func<bool>));
        var remove = (Action)playback.GetMethod("RemovePatch", All).CreateDelegate(typeof(Action));
        var factory = (Func<SlotVector<ActiveSound>, IEnumerator<SlotVector<ActiveSound>.ItemPair>>)playback
            .GetMethod("CreateEnumerator", All).CreateDelegate(typeof(Func<SlotVector<ActiveSound>, IEnumerator<SlotVector<ActiveSound>.ItemPair>>));
        var begin = Expression.Lambda<Func<IDisposable>>(Expression.Convert(
            Expression.Call(playback.GetMethod("Begin", All)), typeof(IDisposable))).Compile();
        string State() => System.Text.Json.JsonSerializer.Serialize(playback.Assembly
            .GetType("SariaMod.Diagnostics.LocatorPelletSoundDiagnostics").GetMethod("CaptureState", All).Invoke(null, null));
        Check(install(), "native startup sound patch recognizes exact code: " + State());
        try
        {
            var objects = Enumerable.Range(0, 40).Select(_ => (ActiveSound)FormatterServices.GetUninitializedObject(typeof(ActiveSound))).ToArray();
            foreach (int hole in new[] { -1, 0, 2, 5, 12 })
            {
                var reference = new SlotVector<ActiveSound>(40); var candidate = new SlotVector<ActiveSound>(40);
                var ids = new List<SlotId>();
                for (int i = 0; i < 16; i++)
                {
                    SlotId expected = reference.Add(objects[i]), actual = candidate.Add(objects[i]); ids.Add(expected);
                    Check(expected == actual, "fixture has identical initial slot identities");
                }
                if (hole >= 0) { reference.Remove(ids[hole]); candidate.Remove(ids[hole]); }
                using var native = ((IEnumerable<SlotVector<ActiveSound>.ItemPair>)reference).GetEnumerator();
                using var scope = begin();
                using var fast = factory(candidate);
                int step = 0;
                while (true)
                {
                    bool expected = native.MoveNext(), actual = fast.MoveNext();
                    Check(expected == actual, "live native iterator termination matches through holes/mutation");
                    if (!expected) break;
                    Check(native.Current.Id == fast.Current.Id && ReferenceEquals(native.Current.Value, fast.Current.Value),
                        "live native slot order, value and generation remain exact");
                    if (step == 1) { reference.Remove(ids[6]); candidate.Remove(ids[6]); }
                    if (step == 3)
                        Check(reference.Add(objects[20]) == candidate.Add(objects[20]), "native slot reuse during traversal remains exact");
                    if (step == 5)
                        Check(reference.Add(objects[21]) == candidate.Add(objects[21]), "native live used length growth remains exact");
                    step++;
                }
            }
            var empty = new SlotVector<ActiveSound>(4);
            Check(factory(empty).GetType().FullName.Contains("SlotVector"), "unscoped sounds keep the native enumerator");
            try { using var scope = begin(); using var nested = begin(); throw new ApplicationException("fixture"); }
            catch (ApplicationException) { }
            Check(factory(empty).GetType().FullName.Contains("SlotVector"), "nested exceptional startup scopes restore unrelated sound behavior");
            Check((int)playback.GetField("startupDepth", All).GetValue(null) == 0, "startup scope depth returns to zero");
            using (begin())
                Check(System.Threading.Tasks.Task.Run(() => factory(new SlotVector<ActiveSound>(1))
                    .GetType().FullName.Contains("SlotVector")).GetAwaiter().GetResult(),
                    "startup playback scope does not leak to another thread");
            var fullSlots = new SlotVector<ActiveSound>(4096);
            for (int i = 0; i < 4096; i++) fullSlots.Add(objects[0]);
            using (begin())
            using (var actual = factory(fullSlots))
            using (var expected = ((IEnumerable<SlotVector<ActiveSound>.ItemPair>)fullSlots).GetEnumerator())
            {
                int count = 0;
                while (expected.MoveNext())
                {
                    Check(actual.MoveNext() && actual.Current.Id == expected.Current.Id, "full4096-slot native traversal remains exact");
                    count++;
                }
                Check(count == 4096 && !actual.MoveNext(), "full native sound pool retains every slot and termination");
            }

            typeof(Terraria.Program).GetField("<MainThread>k__BackingField", All).SetValue(null, Thread.CurrentThread);
            GameMain.soundVolume = 1; GameMain.ambientVolume = 1; GameMain.musicVolume = 1;
            var assets = Enumerable.Range(0, 3).Select(i => AudioAsset(content.Load<SoundEffect>(
                "Sounds/Custom/dd2_sky_dragons_fury_shot_" + i))).ToArray();
            FieldInfo parentEffect = typeof(SoundEffectInstance).GetField("parentEffect", All);
            bool benchmarkOnly = Environment.GetEnvironmentVariable("SARIA_SOUND_BENCHMARK_ONLY") == "1";
            SoundStyle MakeStyle(int maximum, SoundLimitBehavior behavior, string identifier = null, string path = null)
            {
                SoundStyle value = SoundID.DD2_SkyDragonsFuryShot with { MaxInstances = maximum,
                    SoundLimitBehavior = behavior, Identifier = identifier, PitchVariance = .2f };
                object boxed = value;
                typeof(SoundStyle).GetField("variantsEffectCache", All).SetValue(boxed, assets);
                if (path != null) typeof(SoundStyle).GetField("<SoundPath>k__BackingField", All).SetValue(boxed, path);
                return (SoundStyle)boxed;
            }
            var play = (NativeSound)typeof(SoundPlayer).GetMethod("Play_Inner", All).CreateDelegate(typeof(NativeSound));
            FieldInfo tracked = typeof(SoundPlayer).GetField("_trackedSounds", All);
            var soundRandom = (UnifiedRandom)typeof(SoundStyle).GetField("Random", All).GetValue(null);
            void Seed()
            {
                var fresh = new UnifiedRandom(7919);
                foreach (FieldInfo field in typeof(UnifiedRandom).GetFields(All).Where(f => !f.IsStatic))
                {
                    object value = field.GetValue(fresh);
                    field.SetValue(soundRandom, value is Array array ? array.Clone() : value);
                }
            }
            void DisposePlayer(SoundPlayer player)
            {
                var slots = (SlotVector<ActiveSound>)tracked.GetValue(player);
                Array pairs = (Array)slots.GetType().GetField("_array", All).GetValue(slots);
                foreach (object pair in pairs)
                {
                    var value = (ActiveSound)pair.GetType().GetField("Value").GetValue(pair);
                    value?.Sound?.Dispose();
                }
            }
            string Trace(bool optimized, SoundStyle style, int count)
            {
                Seed(); var player = new SoundPlayer();
                try
                {
                    using var buffer = new MemoryStream(); using var writer = new BinaryWriter(buffer);
                    using var scope = optimized ? begin() : null;
                    for (int i = 0; i < count; i++)
                    {
                        SlotId id = play(player, in style, new Vector2(1100 + i, 1200));
                        writer.Write(id.Value);
                        var slots = (SlotVector<ActiveSound>)tracked.GetValue(player);
                        if (slots.TryGetValue(id, out ActiveSound sound))
                        {
                            writer.Write(sound.Sound.Pitch); writer.Write(sound.Sound.Volume); writer.Write(sound.Sound.Pan);
                            writer.Write(sound.Position.Value.X); writer.Write(sound.Position.Value.Y);
                            int variant = Array.FindIndex(assets, asset => ReferenceEquals(asset.Value, parentEffect.GetValue(sound.Sound)));
                            Check(variant >= 0, "created native voice uses a known original sound variant");
                            writer.Write(variant);
                        }
                    }
                    var values = (SlotVector<ActiveSound>)tracked.GetValue(player);
                    writer.Write(values.Count);
                    foreach (var pair in (IEnumerable<SlotVector<ActiveSound>.ItemPair>)values)
                    {
                        writer.Write(pair.Id.Value); writer.Write(pair.Value.IsPlaying);
                        writer.Write(pair.Value.Style.SoundPath); writer.Write(pair.Value.Sound.Pitch);
                    }
                    player.Update();
                    writer.Write(values.Count);
                    foreach (var pair in (IEnumerable<SlotVector<ActiveSound>.ItemPair>)values)
                    {
                        writer.Write(pair.Id.Value);
                        writer.Write(player.TryGetActiveSound(pair.Id, out ActiveSound retrieved)
                            && ReferenceEquals(retrieved, pair.Value));
                    }
                    writer.Write(soundRandom.Next()); writer.Flush();
                    return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(buffer.ToArray()));
                }
                finally { DisposePlayer(player); }
            }
            if (!benchmarkOnly)
            {
            foreach (int maximum in new[] { 0, 1, 2, 5 })
            foreach (SoundLimitBehavior behavior in Enum.GetValues<SoundLimitBehavior>())
            {
                SoundStyle style = MakeStyle(maximum, behavior);
                Check(Trace(false, style, 24) == Trace(true, style, 24),
                    "native sound handles, pitch/variant RNG, position, volume and playing states match: " + maximum + "/" + behavior);
            }
            CheckSoundCallbacks(playback, begin, install, remove, factory, play, tracked,
                () => Seed(), MakeStyle, () => soundRandom.Next(), DisposePlayer);
            remove();
            var nativePlay = typeof(SoundPlayer).GetMethod("Play_Inner", All);
            ILContext.Manipulator change = il => il.Body.Instructions[8].OpCode = Mono.Cecil.Cil.OpCodes.Ldc_I4_M1;
            HookEndpointManager.Modify(nativePlay, change);
            try
            {
                Check(!install() && State().Contains("Unrecognized IL"),
                    "same-length edited native IL is rejected and never falsely reports active");
                using (begin())
                    Check(factory(empty).GetType().FullName.Contains("SlotVector"), "unrecognized code retains native traversal");
            }
            finally { remove(); HookEndpointManager.Unmodify(nativePlay, change); }
            Check(install(), "startup sound optimization recovers after original native IL is restored");
            Console.WriteLine("PASS: native live sound iterator, holes, slot reuse, nested exception scope, native voice/pitch/RNG/handle and limit comparisons.");
            }

            SoundStyle burstStyle = MakeStyle(1, SoundLimitBehavior.ReplaceOldest);
            bool reverse = Environment.GetEnvironmentVariable("SARIA_SOUND_REVERSE") == "1";
            foreach (bool optimized in reverse ? new[] { true, false } : new[] { false, true })
            {
                remove();
                if (optimized) Check(install(), "sound traversal reinstalls for fresh native benchmark");
                var measuredPlay = (NativeSound)typeof(SoundPlayer).GetMethod("Play_Inner", All).CreateDelegate(typeof(NativeSound));
                var times = new List<double>();
                for (int pass = 0; pass < 7; pass++)
                {
                    var player = new SoundPlayer(); Seed();
                    try
                    {
                        using var scope = optimized ? begin() : null;
                        var watch = Stopwatch.StartNew();
                        for (int i = 0; i < 994; i++) measuredPlay(player, in burstStyle, new Vector2(1100, 1200));
                        watch.Stop();
                        Check(((SlotVector<ActiveSound>)tracked.GetValue(player)).Count == 994,
                            "994 startup calls keep every native tracked handle");
                        if (pass >= 2) times.Add(watch.Elapsed.TotalMilliseconds);
                    }
                    finally { DisposePlayer(player); }
                }
                times.Sort();
                Console.WriteLine($"Native 994-sound burst, optimized={optimized}, median={times[times.Count / 2]:F3} ms, samples={string.Join(",", times.Select(t => t.ToString("F3")))}");
            }
            remove();
            Check(!((bool)playback.GetProperty("Active", All).GetValue(null)), "sound patch unload restores native playback");
        }
        finally { remove(); }
    }

    private static void CheckSoundCallbacks(Type playback, Func<IDisposable> begin, Func<bool> install, Action remove,
        Func<SlotVector<ActiveSound>, IEnumerator<SlotVector<ActiveSound>.ItemPair>> factory, NativeSound play,
        FieldInfo tracked, Action seed, Func<int, SoundLimitBehavior, string, string, SoundStyle> make,
        Func<int> nextRandom, Action<SoundPlayer> dispose)
    {
        SoundPlayer currentPlayer = null;
        SlotVector<ActiveSound> originalSlots = null;
        var log = new List<string>();
        var sounds = new List<ActiveSound>();
        bool observing = false, changed = false;
        int scene = 0, playingCalls = 0;
        int Number(ActiveSound sound)
        {
            int index = sounds.FindIndex(s => ReferenceEquals(s, sound));
            if (index >= 0) return index;
            sounds.Add(sound); return sounds.Count - 1;
        }
        var getter = typeof(ActiveSound).GetProperty("IsPlaying").GetMethod;
        Func<Func<ActiveSound, bool>, ActiveSound, bool> playing = (original, sound) =>
        {
            if (!observing) return original(sound);
            playingCalls++;
            log.Add("playing:" + Number(sound));
            if (!changed)
            {
                changed = true;
                if (scene == 1)
                {
                    originalSlots.Remove(originalSlots.GetPair(5).Id);
                    originalSlots.Add(sounds[2]); originalSlots.Add(sounds[3]);
                }
                if (scene == 2) originalSlots.Remove(originalSlots.GetPair(0).Id);
                if (scene == 3)
                {
                    SoundStyle nestedStyle = make(1, SoundLimitBehavior.ReplaceOldest, "nested", "nested-path");
                    using var nested = begin();
                    SlotId nestedId = play(currentPlayer, in nestedStyle, null);
                    log.Add("nested:" + nestedId.Value);
                }
                if (scene == 4) tracked.SetValue(currentPlayer, new SlotVector<ActiveSound>(4096));
                if (scene == 5) throw new ApplicationException("sound callback fixture");
                if (scene == 8) remove();
            }
            return original(sound);
        };
        var stopMethod = typeof(SoundEffectInstance).GetMethod("Stop", new[] { typeof(bool) });
        Action<Action<SoundEffectInstance, bool>, SoundEffectInstance, bool> stopping = (original, voice, immediate) =>
        {
            if (observing) log.Add("stop:" + sounds.FindIndex(s => ReferenceEquals(s.Sound, voice)) + ":" + immediate);
            original(voice, immediate);
        };
        remove();
        HookEndpointManager.Add(getter, playing);
        HookEndpointManager.Add(stopMethod, stopping);
        Check(install(), "sound traversal installs after sound-facing callback hooks");
        try
        {
            string Run(bool optimized)
            {
                if (!(bool)playback.GetProperty("Active", All).GetValue(null)) Check(install(), "callback fixture restores playback patch");
                seed(); log.Clear(); sounds.Clear(); observing = changed = false; playingCalls = 0;
                currentPlayer = new SoundPlayer();
                originalSlots = (SlotVector<ActiveSound>)tracked.GetValue(currentPlayer);
                try
                {
                    for (int i = 0; i < 12; i++)
                    {
                        string identifier = i % 3 == 0 ? "shared" : "other";
                        string path = i % 3 == 1 ? "different-path" : null;
                        SoundStyle style = make(0, SoundLimitBehavior.ReplaceOldest, identifier, path);
                        SlotId id = play(currentPlayer, in style, null);
                        Number(originalSlots[id]);
                    }
                    if (scene == 6) { sounds[0].Sound.Pause(); sounds[2].Sound.Stop(true); }
                    if (scene == 7) sounds[0].Sound.Dispose();
                    SoundStyle incoming = make(2, SoundLimitBehavior.ReplaceOldest, "shared", null);
                    try
                    {
                        using var scope = optimized ? begin() : null;
                        observing = true;
                        SlotId id = play(currentPlayer, in incoming, new Vector2(1120, 1130));
                        log.Add("returned:" + id.Value);
                    }
                    catch (Exception error) { log.Add("exception:" + error.GetType().FullName); }
                    finally { observing = false; }
                    Check(playingCalls > 0, "sound-facing IsPlaying callback really runs in fixture scene" + scene);
                    var finalSlots = (SlotVector<ActiveSound>)tracked.GetValue(currentPlayer);
                    log.Add("count:" + finalSlots.Count);
                    foreach (var pair in (IEnumerable<SlotVector<ActiveSound>.ItemPair>)finalSlots)
                    {
                        log.Add("slot:" + pair.Id.Value + ":" + Number(pair.Value));
                        log.Add("pitch:" + pair.Value.Sound.Pitch.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    log.Add("random:" + nextRandom());
                    Check((int)playback.GetField("startupDepth", All).GetValue(null) == 0,
                        "native callback exceptions and nested playback restore startup scope");
                    Check(factory(new SlotVector<ActiveSound>(1)).GetType().FullName.Contains("SlotVector"),
                        "subsequent unrelated playback retains native enumeration");
                    return string.Join("|", log);
                }
                finally
                {
                    observing = false;
                    foreach (ActiveSound sound in sounds) sound.Sound?.Dispose();
                    dispose(currentPlayer);
                }
            }
            for (scene = 0; scene < 9; scene++)
            {
                string expected = Run(false), actual = Run(true);
                Check(expected == actual, $"native callback order, style OR matching, live mutation/reentrancy and handles scene{scene}\nExpected:{expected}\nActual:{actual}");
            }
            Console.WriteLine("PASS: native sound-facing callback ordering, mixed styles, live future/current removal, add/reuse, nested playback, vector replacement, paused/stopped/disposed voices and callback exceptions.");
        }
        finally
        {
            remove();
            HookEndpointManager.Remove(getter, playing);
            HookEndpointManager.Remove(stopMethod, stopping);
            Check(install(), "sound traversal reinstalls without trace hooks");
        }
    }
}
