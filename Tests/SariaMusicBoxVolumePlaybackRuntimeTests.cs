using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework.Audio;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.Utils;
using ReLogic.Content.Sources;
using SariaMod.MusicChanges;
using Terraria;
using Terraria.Audio;
using GameMain = Terraria.Main;

internal static class SariaMusicBoxVolumePlaybackRuntimeTests
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private delegate void PlayTrack(LegacyAudioSystem self, bool active, int index, float volume, ref float fade);
    private delegate void StopTrack(LegacyAudioSystem self, int index, float volume, ref float fade, bool mainAudible);
    private static int checks;

    internal static void Run(bool expectCorrection)
    {
        var savedAudio = GameMain.audioSystem;
        float savedAmbient = GameMain.ambientVolume;
        GameMain.ambientVolume = 0f;
        GameMain.gameMenu = false;
        GameMain.dedServ = false;
        GameMain.showSplash = false;
        GameMain.player[0] = new Player();
        GameMain.myPlayer = 0;
        GameMain.musicFade = new float[110];
        GameMain.SettingMusicReplayDelayEnabled = false;
        NPC.MoonLordCountdown = 0;
        try
        {
            var audio = new PlaybackSystem();
            GameMain.audioSystem = audio;
            Action<GameMain> update = BuildAudioUpdate(expectCorrection);
            foreach (float background in new[] { 0f, 0.65f })
            {
                Reset(audio, background);
                for (int tick = 0; tick < 240; tick++) update(null);
                Check(GameMain.curMusic == 95 && audio.Tracks[95].IsPlaying && audio.Tracks[95].Volume == 0.7f,
                    "a box finishes its native fade-in at its own volume");
                GameMain.SceneMetrics.ActiveMusicBox = -1;
                update(null);
                Console.WriteLine($"Range exit with Music={background}: boxFade={GameMain.musicFade[95]}, "
                    + $"boxVolume={audio.Tracks[95].Volume}, playing={audio.Tracks[95].IsPlaying}, nextTrack={GameMain.curMusic}");
                if (!expectCorrection && background == 0f)
                {
                    Check(GameMain.musicFade[95] == 0f && !audio.Tracks[95].IsPlaying,
                        "the installed previous implementation hard-stops the box on its first out-of-range frame");
                    Console.WriteLine("REPRODUCED: Music=0 makes the native outgoing-box fade drop from 1 to 0 in one update.");
                    continue;
                }
                Check(audio.Tracks[95].IsPlaying && GameMain.musicFade[95] > 0.99f,
                    "leaving range retains the outgoing box for a gradual fade");
                Check(GameMain.curMusic == (background > 0f ? 17 : 0),
                    "the normal background or silence takes selection immediately");
                int fadeTicks = 0;
                float previousFade = GameMain.musicFade[95];
                float previousVolume = audio.Tracks[95].Volume;
                while (audio.Tracks[95].IsPlaying && fadeTicks < 300)
                {
                    update(null);
                    Check(GameMain.musicFade[95] <= previousFade && previousFade - GameMain.musicFade[95] <= 0.00501f,
                        "the outgoing box uses Terraria's native 0.005-per-update fade rate");
                    Check(audio.Tracks[95].Volume <= previousVolume + 0.00001f,
                        "outgoing box volume falls without jumping back up");
                    previousFade = GameMain.musicFade[95];
                    previousVolume = audio.Tracks[95].Volume;
                    fadeTicks++;
                }
                Check(fadeTicks >= 198 && fadeTicks <= 260 && GameMain.musicFade[95] == 0f,
                    "the box stops only after the full native fade finishes");
                Check(GameMain.musicVolume == background, "fading a box never changes the Music setting");
                Console.WriteLine($"PASS: box exit at Music={background} fades to silence in {fadeTicks} further updates.");
            }

            if (expectCorrection)
            {
                Reset(audio, 0f);
                for (int tick = 0; tick < 240; tick++) update(null);
                GameMain.SceneMetrics.ActiveMusicBox = -1;
                for (int tick = 0; tick < 80; tick++) update(null);
                int starts = audio.Tracks[95].Starts;
                float halfway = GameMain.musicFade[95];
                GameMain.SceneMetrics.ActiveMusicBox = 95;
                update(null);
                Check(GameMain.musicFade[95] > halfway && audio.Tracks[95].Starts == starts,
                    "returning within range reverses the fade without restarting the song");
                SariaMusicBoxVolumeSystem.Volume = 0f;
                update(null);
                Check(!audio.Tracks[95].IsPlaying && audio.Tracks[95].Volume == 0f,
                    "explicitly muting Music Boxes still silences it immediately");

                Reset(audio, 0.65f);
                GameMain.SceneMetrics.ActiveMusicBox = -1;
                for (int tick = 0; tick < 240; tick++) update(null);
                GameMain.musicVolume = 0f;
                update(null);
                Check(!audio.Tracks[17].IsPlaying && GameMain.musicFade[17] == 0f,
                    "muting ordinary music retains Terraria's immediate stop behavior");
                Check((int)typeof(GameMain).GetField("musicError", All).GetValue(null) == 0,
                    "the complete audio loop produced no swallowed audio exceptions");
            }
        }
        finally { GameMain.audioSystem = savedAudio; GameMain.ambientVolume = savedAmbient; }
        Console.WriteLine($"PASS: {checks} complete audio-loop and native playback fade checks.");
    }

    private static void Reset(PlaybackSystem audio, float background)
    {
        new SariaMusicBoxVolumeSystem().OnWorldLoad();
        Array.Clear(GameMain.musicFade);
        GameMain.SceneMetrics = new SceneMetrics { ActiveMusicBox = 95 };
        GameMain.musicBox2 = -1;
        GameMain.curMusic = GameMain.newMusic = 0;
        GameMain.musicVolume = background;
        SariaMusicBoxVolumeSystem.Volume = 0.7f;
        foreach (var track in audio.Tracks) { track.Stop(AudioStopOptions.Immediate); track.Volume = 0f; track.Starts = 0; }
        typeof(GameMain).GetField("musicError", All).SetValue(null, 0);
    }

    private static void DecideBackground() => GameMain.newMusic = GameMain.musicVolume > 0f ? 17 : 0;

    private static Action<GameMain> BuildAudioUpdate(bool includeFadeFix)
    {
        using var definition = new DynamicMethodDefinition(typeof(GameMain).GetMethod("UpdateAudio", All));
        using var context = new ILContext(definition.Definition);
        context.Invoke(il =>
        {
            ((ILContext.Manipulator)typeof(SariaMusicBoxVolumeSystem).GetMethod("SeparateMusicBoxVolume", All)
                .CreateDelegate(typeof(ILContext.Manipulator)))(il);
            var cursor = new ILCursor(il);
            foreach (Instruction instruction in il.Body.Instructions.ToArray())
            {
                if (!includeFadeFix && instruction.Operand is MethodReference fade && fade.Name == "ShouldFadeOutTrack")
                {
                    // Keep the original audible flag and discard only the added track index.
                    instruction.OpCode = OpCodes.Pop;
                    instruction.Operand = null;
                }
                else if (instruction.MatchCall(typeof(SoundEngine), "get_IsAudioSupported"))
                {
                    instruction.OpCode = OpCodes.Ldc_I4_1;
                    instruction.Operand = null;
                }
                else if (instruction.MatchLdfld<GameMain>("_musicLoaded"))
                {
                    instruction.Previous.OpCode = OpCodes.Nop; // volatile prefix
                    instruction.OpCode = OpCodes.Pop;
                    instruction.Operand = null;
                    cursor.Goto(instruction, MoveType.After);
                    cursor.Emit(OpCodes.Ldc_I4_1);
                }
                else if (instruction.MatchCall(typeof(SoundEngine), "Update"))
                {
                    instruction.OpCode = OpCodes.Nop;
                    instruction.Operand = null;
                }
                else if (instruction.Operand is MethodReference method && method.Name == "get_IsActive"
                    && method.DeclaringType.FullName == "Microsoft.Xna.Framework.Game")
                {
                    instruction.OpCode = OpCodes.Pop;
                    instruction.Operand = null;
                    cursor.Goto(instruction, MoveType.After);
                    cursor.Emit(OpCodes.Ldc_I4_1);
                }
                else if (instruction.Operand is MethodReference decision && decision.Name.StartsWith("UpdateAudio_DecideOn"))
                {
                    instruction.OpCode = OpCodes.Pop;
                    instruction.Operand = null;
                    cursor.Goto(instruction, MoveType.After);
                    cursor.EmitDelegate<Action>(DecideBackground);
                }
            }
        });
        ExpandBranches(definition);
        return (Action<GameMain>)definition.Generate().CreateDelegate(typeof(Action<GameMain>));
    }

    private static T NativePlayback<T>(string method) where T : Delegate
    {
        using var definition = new DynamicMethodDefinition(typeof(LegacyAudioSystem).GetMethod(method, All));
        using var context = new ILContext(definition.Definition);
        context.Invoke(il =>
        {
            var cursor = new ILCursor(il);
            cursor.GotoNext(i => i.MatchCallvirt<WaveBank>("get_IsPrepared"));
            cursor.Next.OpCode = OpCodes.Pop;
            cursor.Next.Operand = null;
            cursor.Index++;
            cursor.Emit(OpCodes.Ldc_I4_1);
        });
        ExpandBranches(definition);
        return (T)definition.Generate().CreateDelegate(typeof(T));
    }

    private static void ExpandBranches(DynamicMethodDefinition definition)
    {
        foreach (Instruction instruction in definition.Definition.Body.Instructions)
            if (instruction.OpCode.OperandType == OperandType.ShortInlineBrTarget)
                instruction.OpCode = (OpCode)typeof(OpCodes).GetField(instruction.OpCode.Code.ToString()[..^2]).GetValue(null);
    }

    private sealed class PlaybackTrack : IAudioTrack
    {
        public bool IsPlaying { get; private set; }
        public bool IsStopped => !IsPlaying && !IsPaused;
        public bool IsPaused { get; private set; }
        internal float Volume;
        internal int Starts;
        public void Play() { IsPlaying = true; IsPaused = false; Starts++; }
        public void Stop(AudioStopOptions options) { IsPlaying = false; IsPaused = false; }
        public void Pause() { IsPlaying = false; IsPaused = true; }
        public void Resume() { IsPlaying = true; IsPaused = false; }
        public void SetVariable(string name, float value) { if (name == "Volume") Volume = value; }
        public void Reuse() { }
        public void Update() { }
        public void Dispose() { }
    }

    private sealed class PlaybackSystem : IAudioSystem
    {
        internal readonly PlaybackTrack[] Tracks = Enumerable.Range(0, 110).Select(_ => new PlaybackTrack()).ToArray();
        private readonly LegacyAudioSystem legacy = (LegacyAudioSystem)FormatterServices.GetUninitializedObject(typeof(LegacyAudioSystem));
        private readonly PlayTrack play = NativePlayback<PlayTrack>("UpdateCommonTrack");
        private readonly StopTrack stop = NativePlayback<StopTrack>("UpdateCommonTrackTowardStopping");
        internal PlaybackSystem() { legacy.AudioTracks = Tracks; }
        public void UpdateCommonTrack(bool active, int i, float volume, ref float fade) => play(legacy, active, i, volume, ref fade);
        public void UpdateCommonTrackTowardStopping(int i, float volume, ref float fade, bool audible) => stop(legacy, i, volume, ref fade, audible);
        public void UpdateMisc() => legacy.UpdateMisc();
        public bool IsTrackPlaying(int i) => Tracks[i].IsPlaying;
        public void PauseAll() { }
        public void ResumeAll() { }
        public void UpdateAudioEngine() { }
        public void UpdateAmbientCueState(int i, bool active, ref float volume, float systemVolume) { }
        public void UpdateAmbientCueTowardStopping(int i, float speed, ref float volume, float systemVolume) { }
        public void LoadCue(int index, string cue) { }
        public void UseSources(List<IContentSource> sources) { }
        public IEnumerator PrepareWaveBank() { yield break; }
        public void LoadFromSources() { }
        public void Update() { }
        public void Dispose() { }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        checks++;
    }
}
