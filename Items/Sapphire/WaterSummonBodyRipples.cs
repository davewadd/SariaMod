using System;
using System.Collections.Generic;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterSummonBodyRipples : ModSystem
    {
        public override void Load()
        {
            if (!Main.dedServ) IL.Terraria.GameContent.Shaders.WaterShaderData.DrawWaves += PatchBodyWaves;
        }

        public override void Unload()
        {
            if (!Main.dedServ) IL.Terraria.GameContent.Shaders.WaterShaderData.DrawWaves -= PatchBodyWaves;
        }

        private static bool DrawNativeBody(Terraria.Entity entity)
        {
            if (!WaterBallLiquidSystem.IntersectsSummonField(entity.position, entity.width, entity.height)) return true;
            // The field refracts the whole submerged scene. Repeated native body
            // stamps accumulate over visible characters instead of just a water
            // surface. Its boundary crossings and pulse already queue native waves.
            WaterSummonDiagnostics.RecordBodyWaveSuppression(entity);
            return false;
        }

        private static void PatchBodyWaves(ILContext il)
        {
            var patched = new HashSet<int>();
            var cursor = new ILCursor(il);
            while (cursor.TryGotoNext(MoveType.Before, i => i.MatchCallvirt<Terraria.Entity>("get_Center")))
            {
                Instruction load = cursor.Prev;
                if (!load.MatchLdloc(out int index) || patched.Contains(index)) { cursor.Index++; continue; }
                string type = il.Body.Variables[index].VariableType.FullName;
                if (type != typeof(Player).FullName && type != typeof(NPC).FullName && type != typeof(Projectile).FullName)
                { cursor.Index++; continue; }
                ILLabel nextEntity = null;
                for (Instruction previous = load.Previous; previous != null; previous = previous.Previous)
                    if (previous.OpCode.FlowControl == FlowControl.Cond_Branch && previous.Operand is ILLabel target
                        && il.Instrs.IndexOf(target.Target) > cursor.Index)
                    { nextEntity = target; break; }
                if (nextEntity == null) throw new InvalidOperationException("Water body loop continuation was not found for " + type);
                cursor.Goto(load, MoveType.Before);
                cursor.MoveAfterLabels();
                cursor.Emit(OpCodes.Ldloc, il.Body.Variables[index]);
                cursor.EmitDelegate<Func<Terraria.Entity, bool>>(DrawNativeBody);
                cursor.Emit(OpCodes.Brfalse, nextEntity);
                patched.Add(index);
                cursor.Index += 2;
            }
            if (patched.Count != 3) throw new InvalidOperationException("Water body wave hooks did not cover all three entity loops.");
        }
    }
}
