using System;
using System.Linq;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class DerpyRodGlobalNPC
    {
        private static int nativePlanteraDrawReadCount;

        private static void ResolvePlanteraDrawParents(ILContext il)
        {
            var cursor = new ILCursor(il);
            int npcIndexLocal = -1;
            if (!cursor.TryGotoNext(MoveType.Before,
                instruction => instruction.MatchLdsfld<Main>(nameof(Main.npc)),
                instruction => instruction.MatchLdloc(out npcIndexLocal),
                instruction => instruction.OpCode == OpCodes.Ldelem_Ref,
                instruction => instruction.MatchLdfld<global::Terraria.Entity>(nameof(NPC.active))))
                throw new InvalidOperationException("Derpy Rod could not find the native NPC drawing loop for Plantera attachments.");

            int nativeReads = il.Body.Instructions.Count(
                instruction => instruction.MatchLdsfld<NPC>(nameof(NPC.plantBoss)));
            if (nativeReads != 9)
                throw new InvalidOperationException($"Derpy Rod expected 9 native Plantera drawing references but found {nativeReads}.");

            cursor.Index = 0;
            int patchedReads = 0;
            while (cursor.TryGotoNext(MoveType.After,
                instruction => instruction.MatchLdsfld<NPC>(nameof(NPC.plantBoss))))
            {
                // DrawNPCs renders chains before individual NPC draw callbacks.
                // Resolve every native guard and coordinate read for this part,
                // leaving the native artwork, offsets and chain slices intact.
                cursor.Emit(OpCodes.Ldloc, il.Body.Variables[npcIndexLocal]);
                cursor.EmitDelegate<Func<int, int, int>>(GetPlanteraDrawParent);
                patchedReads++;
            }
            nativePlanteraDrawReadCount = patchedReads;
            ModContent.GetInstance<DerpyRodGlobalNPC>()?.Mod?.Logger?.Debug(
                $"Derpy Rod Plantera drawing: resolved {patchedReads} native parent reads using NPC local {npcIndexLocal}.");
        }

        private static int GetPlanteraDrawParent(int nativeParent, int npcIndex)
        {
            if (npcIndex < 0 || npcIndex >= Main.maxNPCs)
                return nativeParent;
            NPC npc = Main.npc[npcIndex];
            if (npc == null || !npc.active
                || (npc.type != NPCID.PlanterasHook && npc.type != NPCID.PlanterasTentacle))
                return nativeParent;
            DerpyRodGlobalNPC global = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            if (!global.IsDerpyRodSpawned)
                return nativeParent;
            NPC controller = GetController(global.controllerIndex, global.familyId);
            return controller != null && controller.type == NPCID.Plantera ? controller.whoAmI : -1;
        }
    }
}
