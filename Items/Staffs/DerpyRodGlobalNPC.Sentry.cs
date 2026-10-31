using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class DerpyRodGlobalNPC
    {
        private bool sentryPartPlacementPending;

        private bool PrepareSentryAI(NPC npc)
        {
            npc.aiStyle = originalAIStyle;
            npc.friendly = false;
            npc.timeLeft = 750;
            npc.netAlways = true;
            if (sentryPartPlacementPending && segmentHeadIndex >= 0)
                SeparateOverlappingSegment(npc);
            else
                HoldSentryPosition(npc);

            // Real player targeting, with no follow-slot redirect or attack
            // suppression. Native AI owns aiming, attack timers and projectiles.
            npc.TargetClosest();
            // Flying sprites such as Harpies normally face their X velocity.
            // They still need to turn toward the target when translation is held.
            if (originalAIStyle == 14)
                npc.spriteDirection = npc.direction;
            return npc.target >= 0 && npc.target < Main.maxPlayers
                && Main.player[npc.target].active && !Main.player[npc.target].dead
                && !Main.player[npc.target].ghost;
        }

        private void HoldSentryPosition(NPC npc)
        {
            if (sentryPartPlacementPending) return;
            npc.Center = guardPosition;
            npc.velocity = Vector2.Zero;
            npc.netOffset = Vector2.Zero;
        }

        private static void KeepSentryPositionAfterUpdate(On.Terraria.NPC.orig_UpdateNPC orig, NPC npc, int index)
        {
            if (!npc.active || !npc.TryGetGlobalNPC(out DerpyRodGlobalNPC control)
                || !control.IsDerpyRodSpawned || control.AIMode != DerpyRodAIMode.Sentry)
            {
                orig(npc, index);
                return;
            }

            control.HoldSentryPosition(npc);
            try
            {
                orig(npc, index);
            }
            finally
            {
                // UpdateNPC applies gravity, collisions and network smoothing
                // after PostAI. Pin again afterward without changing those flags
                // or stopping the native AI, buffs, attacks or contact checks.
                if (npc.active && npc.TryGetGlobalNPC(out DerpyRodGlobalNPC current)
                    && current.IsDerpyRodSpawned && current.AIMode == DerpyRodAIMode.Sentry)
                    current.HoldSentryPosition(npc);
            }
        }
    }
}
