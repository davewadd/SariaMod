using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.IO;
using Terraria.ModLoader;

namespace SariaMod.MusicChanges
{
    public sealed class SariaMusicBoxVolumeSystem : ModSystem
    {
        private const string VolumeSetting = "SariaMusicBoxVolume";
        private static readonly HashSet<int> MusicBoxTracks = new();
        private static float volume = 1f;
        private static int visibleMusicBox = -1;
        private static bool hasVisualScan;

        public static float Volume
        {
            get => volume;
            set => volume = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
        }

        public override void Load()
        {
            if (Main.dedServ)
                return;

            volume = Main.musicVolume;
            Main.Configuration.Get(VolumeSetting, ref volume);
            Volume = volume;
            ResetMusicSources();
            IL.Terraria.Main.UpdateAudio += SeparateMusicBoxVolume;
            On.Terraria.SceneMetrics.ScanAndExportToMain += RememberVisibleMusicBox;
            Main.Configuration.OnSave += SaveVolumeSetting;
        }

        public override void Unload()
        {
            if (!Main.dedServ)
            {
                IL.Terraria.Main.UpdateAudio -= SeparateMusicBoxVolume;
                On.Terraria.SceneMetrics.ScanAndExportToMain -= RememberVisibleMusicBox;
                Main.Configuration.OnSave -= SaveVolumeSetting;
            }

            ResetMusicSources();
            volume = 1f;
        }

        public override void OnWorldLoad() => ResetMusicSources();

        public override void OnWorldUnload() => ResetMusicSources();

        private static void ResetMusicSources()
        {
            MusicBoxTracks.Clear();
            visibleMusicBox = -1;
            hasVisualScan = false;
            SariaMusicBoxVolumeDiagnostics.ResetAudio();
        }

        private static void RememberVisibleMusicBox(On.Terraria.SceneMetrics.orig_ScanAndExportToMain orig,
            SceneMetrics self, SceneMetricsScanSettings settings)
        {
            orig(self, settings);
            // Only visual scans detect placed boxes. Biome-only scans reset the
            // scene's box field without checking the tiles that produce music.
            if (!Main.gameMenu && settings.VisualScanArea.HasValue)
            {
                visibleMusicBox = self.ActiveMusicBox;
                hasVisualScan = true;
            }
        }

        internal static int SelectMusicBox()
        {
            if (Main.gameMenu || Volume <= 0f)
                return -1;

            int box = Main.musicBox2 >= 0 ? Main.musicBox2
                : hasVisualScan ? visibleMusicBox : Main.SceneMetrics.ActiveMusicBox;
            // Modded boxes use music slots directly; ignore unloaded slots.
            return box >= 91 && box >= Main.musicFade.Length ? -1 : box;
        }

        // Main.SaveSettings clears every preference before writing its own,
        // so the value is added from the save event that runs after that clear.
        private static void SaveVolumeSetting(Preferences preferences)
            => preferences.Put(VolumeSetting, Volume);

        internal static float KeepMusicBoxSelection(float musicVolume, int selectedMusicBox)
            => selectedMusicBox >= 0 ? 1f : musicVolume;

        internal static void RememberSelectedTrack(int selectedMusicBox)
        {
            if (selectedMusicBox >= 0 && Main.curMusic > 0)
                MusicBoxTracks.Add(Main.curMusic);
            else
                MusicBoxTracks.Remove(Main.curMusic);
            SariaMusicBoxVolumeDiagnostics.RecordAudioSelection(selectedMusicBox, visibleMusicBox, hasVisualScan);
        }

        internal static float GetTrackVolume(float musicVolume, int track)
        {
            if (!MusicBoxTracks.Contains(track))
                return musicVolume;

            if (track != Main.curMusic && Main.musicFade[track] <= 0f)
            {
                MusicBoxTracks.Remove(track);
                return musicVolume;
            }

            return Volume;
        }

        internal static bool ShouldFadeOutTrack(bool isMainTrackAudible, int track)
        {
            if (isMainTrackAudible || Main.curMusic != 0 || Volume <= 0f || !MusicBoxTracks.Contains(track))
                return isMainTrackAudible;

            // An outgoing box still has its own audible volume when the next
            // track is silence. Use the native fade instead of its hard stop.
            SariaMusicBoxVolumeDiagnostics.RecordBoxFadeOut(track);
            return true;
        }

        private static void SeparateMusicBoxVolume(ILContext il)
        {
            var reads = il.Body.Instructions.Where(instruction => instruction.MatchLdsfld<Main>("musicVolume")).ToArray();
            var boxReads = il.Body.Instructions.Where(instruction => instruction.MatchCallvirt<SceneMetrics>("get_ActiveMusicBox")).ToArray();
            var stoppingCall = il.Body.Instructions.Single(instruction => instruction.MatchCallvirt<Terraria.Audio.IAudioSystem>("UpdateCommonTrackTowardStopping"));
            var trackRead = reads.Single(instruction => instruction.Previous.OpCode == OpCodes.Ldelem_R4);
            int trackIndex = -1;
            if (!trackRead.Previous.Previous.MatchLdloc(out trackIndex))
                throw new InvalidOperationException("Music box volume could not locate the audio track index.");

            var cursor = new ILCursor(il);
            if (reads.Length != 4 || boxReads.Length == 0 || !cursor.TryGotoNext(MoveType.After,
                instruction => instruction.MatchStsfld<Main>("curMusic"),
                instruction => instruction.MatchLdcR4(1f)))
                throw new InvalidOperationException("Music box volume could not locate the audio selection hooks.");

            var selectedBox = new VariableDefinition(il.Import(typeof(int)));
            il.Body.Variables.Add(selectedBox);

            // The selection and volume gates share one source for this update,
            // including when an audio caller temporarily swaps scene metrics.
            cursor.Index--;
            cursor.Emit(OpCodes.Ldloc, selectedBox);
            cursor.EmitDelegate<Action<int>>(RememberSelectedTrack);

            cursor.Goto(reads[0], MoveType.Before);
            cursor.MoveAfterLabels();
            cursor.EmitDelegate<Func<int>>(SelectMusicBox);
            cursor.Emit(OpCodes.Stloc, selectedBox);

            foreach (Instruction read in boxReads)
            {
                cursor.Goto(read, MoveType.After);
                cursor.Emit(OpCodes.Pop);
                cursor.Emit(OpCodes.Ldloc, selectedBox);
            }

            foreach (Instruction read in reads)
            {
                cursor.Goto(read, MoveType.After);
                if (read == trackRead)
                {
                    cursor.Emit(OpCodes.Ldloc, il.Body.Variables[trackIndex]);
                    cursor.EmitDelegate<Func<float, int, float>>(GetTrackVolume);
                }
                else
                {
                    cursor.Emit(OpCodes.Ldloc, selectedBox);
                    cursor.EmitDelegate<Func<float, int, float>>(KeepMusicBoxSelection);
                }
            }

            cursor.Goto(stoppingCall, MoveType.Before);
            cursor.MoveAfterLabels();
            cursor.Emit(OpCodes.Ldloc, il.Body.Variables[trackIndex]);
            cursor.EmitDelegate<Func<bool, int, bool>>(ShouldFadeOutTrack);

            SariaMusicBoxVolumeDiagnostics.AddAudioErrorLogging(il);
        }
    }
}
