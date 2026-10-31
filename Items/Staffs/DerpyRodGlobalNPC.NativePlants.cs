using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class DerpyRodGlobalNPC
    {
        private static void InitializePlantAnchor(NPC npc)
        {
            if (npc.aiStyle != 13)
                return;
            npc.ai[0] = Math.Clamp((npc.Center.X - 8f) / 16f, 1f, Math.Max(1, Main.maxTilesX - 2));
            npc.ai[1] = Math.Clamp((npc.Center.Y - 8f) / 16f, 1f,
                Math.Max(1, Math.Min(Main.maxTilesX, Main.maxTilesY) - 2));
        }

        private static void MovePlantAnchor(NPC npc, Vector2 offset)
        {
            if (npc.GetGlobalNPC<DerpyRodGlobalNPC>().originalAIStyle != 13)
                return;
            npc.ai[0] = Math.Clamp(npc.ai[0] + offset.X / 16f, 1f, Math.Max(1, Main.maxTilesX - 2));
            npc.ai[1] = Math.Clamp(npc.ai[1] + offset.Y / 16f, 1f,
                Math.Max(1, Math.Min(Main.maxTilesX, Main.maxTilesY) - 2));
        }

        private static void UpdateMobilePlantAnchor(NPC npc)
        {
            if (npc.GetGlobalNPC<DerpyRodGlobalNPC>().originalAIStyle == 13)
                MovePlantAnchor(npc, npc.velocity);
        }

        private static bool IsNativeCall(Instruction instruction, string declaringType, string name)
        {
            return instruction.OpCode == OpCodes.Call && instruction.Operand is MethodReference method
                && method.DeclaringType.FullName == declaringType && method.Name == name;
        }

        private static void KeepControlledPlantAnchors(ILContext il)
        {
            Instruction[] protectCalls = il.Body.Instructions.Where(instruction =>
                IsNativeCall(instruction, "Terraria.GameContent.FixExploitManEaters", "ProtectSpot")).ToArray();
            if (protectCalls.Length != 1)
                throw new InvalidOperationException($"Derpy Rod expected one native plant anchor guard, found {protectCalls.Length}.");
            Instruction activeCheck = protectCalls[0].Previous;
            int searchBudget = 32;
            while (activeCheck != null && searchBudget-- > 0
                && !IsNativeCall(activeCheck, "Terraria.Tile", "active"))
                activeCheck = activeCheck.Previous;
            if (activeCheck == null || !IsNativeCall(activeCheck, "Terraria.Tile", "active")
                || activeCheck.Next == null
                || (activeCheck.Next.OpCode != OpCodes.Brtrue && activeCheck.Next.OpCode != OpCodes.Brtrue_S)
                || !activeCheck.Next.Next.MatchLdarg(0) || !activeCheck.Next.Next.Next.MatchLdcI4(-1)
                || !activeCheck.Next.Next.Next.Next.MatchStfld<NPC>(nameof(NPC.life)))
                throw new InvalidOperationException("Derpy Rod could not match the native plant anchor death guard.");

            var cursor = new ILCursor(il);
            // These two reads belong to Plantera and its hook. Other native
            // UnderworldLayer uses have different units and remain untouched.
            int depthReads = 0;
            cursor.Index = 0;
            while (cursor.TryGotoNext(MoveType.Before,
                instruction => IsNativeCall(instruction, "Terraria.Main", "get_UnderworldLayer"),
                instruction => instruction.MatchLdcI4(16),
                instruction => instruction.OpCode == OpCodes.Mul,
                instruction => instruction.OpCode == OpCodes.Conv_R4))
            {
                depthReads++;
                cursor.Index += 4;
            }
            if (depthReads != 2)
                throw new InvalidOperationException($"Derpy Rod expected two native Plantera depth checks, found {depthReads}.");
            cursor.Goto(activeCheck, MoveType.After);
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.EmitDelegate<Func<bool, NPC, bool>>(AcceptControlledPlantAnchor);
            cursor.Index = 0;
            while (cursor.TryGotoNext(MoveType.Before,
                instruction => IsNativeCall(instruction, "Terraria.Main", "get_UnderworldLayer"),
                instruction => instruction.MatchLdcI4(16),
                instruction => instruction.OpCode == OpCodes.Mul,
                instruction => instruction.OpCode == OpCodes.Conv_R4))
            {
                cursor.Index++;
                cursor.Emit(OpCodes.Ldarg_0);
                cursor.EmitDelegate<Func<int, NPC, int>>(GetControlledPlanteraDepth);
            }
            ModContent.GetInstance<DerpyRodGlobalNPC>()?.Mod?.Logger?.Debug(
                "Derpy Rod native environment: patched one plant anchor guard and two Plantera depth checks.");
        }

        private static bool AcceptControlledPlantAnchor(bool nativeActive, NPC npc)
        {
            DerpyRodGlobalNPC global = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            return nativeActive || global.IsDerpyRodSpawned && global.originalAIStyle == 13;
        }

        private static int GetControlledPlanteraDepth(int nativeDepth, NPC npc)
        {
            if (npc.type != NPCID.Plantera && npc.type != NPCID.PlanterasHook && npc.type != NPCID.PlanterasTentacle)
                return nativeDepth;
            return npc.GetGlobalNPC<DerpyRodGlobalNPC>().IsDerpyRodSpawned
                ? Math.Max(nativeDepth, Main.maxTilesY) : nativeDepth;
        }

        private static void KeepControlledDukeInNormalBiome(ILContext il)
        {
            var cursor = new ILCursor(il);
            if (!cursor.TryGotoNext(MoveType.After,
                instruction => instruction.MatchLdcR4(800f),
                instruction => instruction.OpCode == OpCodes.Blt || instruction.OpCode == OpCodes.Blt_S)
                || cursor.Prev.Operand is not ILLabel enrageLabel)
                throw new InvalidOperationException("Derpy Rod could not find Duke Fishron's native ocean enrage branch.");
            if (!cursor.TryGotoNext(MoveType.After,
                instruction => instruction.MatchLdcR4(6400f),
                instruction => instruction.OpCode == OpCodes.Ble_Un || instruction.OpCode == OpCodes.Ble_Un_S)
                || cursor.Prev.Operand is not ILLabel normalLabel
                || !enrageLabel.Target.MatchLdcI4(20))
                throw new InvalidOperationException("Derpy Rod could not match Duke Fishron's native ocean enrage block.");

            cursor.Goto(enrageLabel.Target, MoveType.AfterLabel);
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.EmitDelegate<Func<NPC, bool>>(UsesControlledDukeBiome);
            cursor.Emit(OpCodes.Brtrue, normalLabel);
            ModContent.GetInstance<DerpyRodGlobalNPC>()?.Mod?.Logger?.Debug(
                "Derpy Rod native environment: scoped one Duke Fishron ocean enrage block.");
        }

        private static bool UsesControlledDukeBiome(NPC npc) => npc.type == NPCID.DukeFishron
            && npc.GetGlobalNPC<DerpyRodGlobalNPC>().IsDerpyRodSpawned;
    }
}
