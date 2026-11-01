using Microsoft.Xna.Framework;
using SariaMod.Netcode.FireSoundSync;
using Terraria;

namespace SariaMod
{
    // Fire explosion sounds (normal, eruption and meteor) may play at most twice
    // within 20 ticks in the same area. Only nearby explosions count, so a busy
    // eruption far away never silences a new one close by. The bomb and impact
    // layers are counted separately, so an explosion keeps both or neither.
    internal static class FireExplosionSoundLimiter
    {
        internal const int MaximumSounds = 2;
        internal const int WindowTicks = 20;
        internal const float Radius = 480f;
        private const int HistoryLength = 16;
        private const int LayerCount = 2;

        // Tick + 1 of each recent sound (0 = empty slot), and where it played.
        private static readonly uint[] playedTicks = new uint[LayerCount * HistoryLength];
        private static readonly Vector2[] playedPositions = new Vector2[LayerCount * HistoryLength];
        private static readonly int[] nextSlot = new int[LayerCount];

        // Returns whether the sound may play, and records it when it may.
        internal static bool Admit(FireSoundId soundId, Vector2 position)
            => Admit(soundId, position, Main.GameUpdateCount);

        internal static bool Admit(FireSoundId soundId, Vector2 position, uint tick)
        {
            int layer = GetLayer(soundId);
            if (layer < 0)
                return true;

            int start = layer * HistoryLength;
            int nearbyCount = 0;
            for (int i = start; i < start + HistoryLength; i++)
            {
                uint played = playedTicks[i];
                if (played == 0 || tick - (played - 1) >= WindowTicks)
                    continue;
                if (Vector2.DistanceSquared(playedPositions[i], position) < Radius * Radius
                    && ++nearbyCount >= MaximumSounds)
                    return false;
            }

            int slot = start + nextSlot[layer];
            playedTicks[slot] = tick + 1;
            playedPositions[slot] = position;
            nextSlot[layer] = (nextSlot[layer] + 1) % HistoryLength;
            return true;
        }

        internal static void Reset()
        {
            System.Array.Clear(playedTicks, 0, playedTicks.Length);
            System.Array.Clear(nextSlot, 0, nextSlot.Length);
        }

        private static int GetLayer(FireSoundId soundId) => soundId switch
        {
            FireSoundId.Bomb or FireSoundId.EruptionBomb or FireSoundId.MeteorBomb => 0,
            FireSoundId.Item116 or FireSoundId.EruptionImpact or FireSoundId.MeteorImpact => 1,
            _ => -1
        };
    }
}
