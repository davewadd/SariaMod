using System;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod
{
    public sealed class SariaLinkCableRunStatsSystem : ModSystem
    {
        public override void Load() => IL.Terraria.Player.Update += CaptureBeforeFloorMovement;
        public override void Unload() => IL.Terraria.Player.Update -= CaptureBeforeFloorMovement;

        private static void CaptureBeforeFloorMovement(ILContext il)
        {
            var cursor = new ILCursor(il);
            if (!cursor.TryGotoNext(MoveType.AfterLabel,
                i => i.MatchLdarg(0), i => i.MatchLdfld<Player>(nameof(Player.sticky)),
                i => i.MatchBrfalse(out _)))
                throw new InvalidOperationException("Saria could not locate the player's floor movement calculation.");

            // Read only. Native player terrain physics and its networking still
            // run normally; Saria consumes this separate equipment-speed copy.
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.EmitDelegate<Action<Player>>(CaptureRunStats);
        }

        private static void CaptureRunStats(Player player)
        {
            if (Main.netMode != NetmodeID.Server && player.whoAmI == Main.myPlayer)
                player.Fairy().CaptureLinkCableRunStats();
        }
    }
}
