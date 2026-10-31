using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Performance
{
    public sealed class FrozenMovementDiagnostics : ModSystem
    {
        private static int samples;
        public override void OnWorldLoad() => samples = 0;

        internal static void Record(NPC npc, Vector2 start)
        {
            if (samples >= 24 || Vector2.DistanceSquared(start, npc.position) < 1f) return;
            samples++;
            SariaMod.Instance?.Logger.Info($"[FrozenMovement] mode={Main.netMode} npc={npc.whoAmI} type={npc.type} " +
                $"tick={Main.GameUpdateCount} retained={start} overridden={npc.position}; using pre-update frozen position.");
        }
    }
}
