using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ReLogic.Utilities;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;

namespace SariaMod
{
    public sealed class SariaExtinguishSoundSystem : ModSystem
    {
        internal const string SoundPath = "SariaMod/Sounds/mist";
        private const int MaximumActiveSounds = 2;
        private const int StartCooldownTicks = 12;
        private static readonly SoundStyle ImpactStyle = new SoundStyle(SoundPath)
        {
            Identifier = "SariaMod:ExtinguishMist",
            MaxInstances = MaximumActiveSounds,
            SoundLimitBehavior = SoundLimitBehavior.IgnoreNew
        };
        private static readonly List<SlotId> impacts = new(MaximumActiveSounds);
        private static readonly List<FadingSoundPlayer> loops = new(MaximumActiveSounds);
        private static ulong nextStartTick;

        internal static bool TryPlayImpact(Vector2 position)
        {
            if (!CanStart()) return false;
            SlotId slot = SoundEngine.PlaySound(ImpactStyle, position);
            if (!SoundEngine.TryGetActiveSound(slot, out _)) return false;
            impacts.Add(slot);
            nextStartTick = Main.GameUpdateCount + StartCooldownTicks;
            return true;
        }

        internal static bool TryPlayLoop(FadingSoundPlayer sound, Func<bool> lifetimePredicate)
        {
            if (sound.IsPlaying || !CanStart()) return false;
            sound.PlayManaged(SoundPath, lifetimePredicate);
            if (!sound.IsPlaying) return false;
            loops.Add(sound);
            nextStartTick = Main.GameUpdateCount + StartCooldownTicks;
            return true;
        }

        private static bool CanStart()
        {
            if (Main.dedServ || Main.gameMenu || !Main.hasFocus || !SoundEngine.IsAudioSupported
                || Main.GameUpdateCount < nextStartTick)
                return false;

            // Fading and paused loops still occupy their slots until stopped.
            impacts.RemoveAll(slot => !SoundEngine.TryGetActiveSound(slot, out _));
            loops.RemoveAll(sound => !sound.IsPlaying);
            return impacts.Count + loops.Count < MaximumActiveSounds;
        }

        public override void OnWorldLoad() => Reset();
        public override void OnWorldUnload() => Reset();
        public override void Unload() => Reset();

        private static void Reset()
        {
            foreach (SlotId slot in impacts)
                if (SoundEngine.TryGetActiveSound(slot, out ActiveSound sound)) sound.Stop();
            foreach (FadingSoundPlayer sound in loops)
                sound.StopImmediate();
            impacts.Clear();
            loops.Clear();
            nextStartTick = 0;
        }
    }
}
