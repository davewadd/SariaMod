using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;

namespace SariaMod.Diagnostics
{
    internal static class SariaMusicBoxVolumeDiagnostics
    {
        private static readonly HashSet<int> CompletedSettingsCategories = new();
        private static readonly HashSet<int> CompletedMainMenus = new();
        private static (int track, int box, bool camera) lastAudioSelection;
        private static readonly HashSet<int> FadingBoxTracks = new();
        private static int audioSelections;
        private static int audioErrors;
        private static int boxFades;

        internal static void ResetAudio()
        {
            audioSelections = 0;
            audioErrors = 0;
            boxFades = 0;
            FadingBoxTracks.Clear();
        }

        internal static void RecordAudioSelection(int selectedBox, int visibleBox, bool hasVisualScan)
        {
            if (selectedBox >= 0)
                FadingBoxTracks.Remove(Main.curMusic);
            var selection = (Main.curMusic, selectedBox, SariaPerceptionSystem.InSariaContextScan);
            if (audioSelections >= 40 || audioSelections > 0 && selection == lastAudioSelection)
                return;

            lastAudioSelection = selection;
            audioSelections++;
            global::SariaMod.SariaMod.Instance?.Logger.Info(
                $"Music box audio selection: track={Main.curMusic}, selectedBox={selectedBox}, "
                + $"visualBox={visibleBox}, hasVisualScan={hasVisualScan}, sceneBox={Main.SceneMetrics.ActiveMusicBox}, "
                + $"equippedBox={Main.musicBox2}, cameraContext={SariaPerceptionSystem.InSariaContextScan}, "
                + $"music={Main.musicVolume}, boxes={MusicChanges.SariaMusicBoxVolumeSystem.Volume}.");
        }

        internal static void RecordBoxFadeOut(int track)
        {
            if (boxFades >= 20 || !FadingBoxTracks.Add(track))
                return;
            boxFades++;
            global::SariaMod.SariaMod.Instance?.Logger.Info(
                $"Music box fading out to silence: track={track}, fade={Main.musicFade[track]}, "
                + $"music={Main.musicVolume}, boxes={MusicChanges.SariaMusicBoxVolumeSystem.Volume}, nativeFadeStep=0.005.");
        }

        internal static void RecordAudioError(object error)
        {
            if (audioErrors++ >= 3)
                return;

            global::SariaMod.SariaMod.Instance?.Logger.Error(
                $"Music box audio update failed: track={Main.curMusic}, nextTrack={Main.newMusic}, "
                + $"fadeSlots={Main.musicFade.Length}, sceneBox={Main.SceneMetrics.ActiveMusicBox}, "
                + $"equippedBox={Main.musicBox2}, cameraContext={SariaPerceptionSystem.InSariaContextScan}, "
                + $"music={Main.musicVolume}, boxes={MusicChanges.SariaMusicBoxVolumeSystem.Volume}. Error: {error}");
        }

        internal static void AddAudioErrorLogging(ILContext il)
        {
            // Terraria otherwise swallows audio errors before muting Music.
            var cursor = new ILCursor(il);
            foreach (var handler in il.Body.ExceptionHandlers.Where(handler => handler.HandlerType == ExceptionHandlerType.Catch))
            {
                cursor.Goto(handler.HandlerStart, MoveType.Before);
                cursor.MoveAfterLabels();
                cursor.Emit(OpCodes.Dup);
                cursor.EmitDelegate<Action<object>>(RecordAudioError);
            }
        }

        internal static void Reset()
        {
            CompletedSettingsCategories.Clear();
            CompletedMainMenus.Clear();
        }

        internal static void RecordCapacityChange(int scalesBefore, int slotsBefore)
        {
            global::SariaMod.SariaMod.Instance?.Logger.Info(
                $"Music box settings capacity: scales={scalesBefore}->{IngameOptions.rightScale.Length}, "
                + $"slots={slotsBefore}->{IngameOptions.skipRightSlot.Length}, highestGeneralRow=16.");
        }

        internal static void RecordIngameDrawCompleted()
        {
            if (!CompletedSettingsCategories.Add(IngameOptions.category))
                return;

            global::SariaMod.SariaMod.Instance?.Logger.Info(
                $"Music box settings draw completed after cursor: category={IngameOptions.category}, "
                + $"scales={IngameOptions.rightScale.Length}, slots={IngameOptions.skipRightSlot.Length}.");
        }

        internal static void RecordMainMenuDrawCompleted()
        {
            if (!CompletedMainMenus.Add(Main.menuMode))
                return;

            global::SariaMod.SariaMod.Instance?.Logger.Info(
                $"Music box main-menu draw completed after cursor: menuMode={Main.menuMode}.");
        }
    }
}
