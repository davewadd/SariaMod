using System;
using System.Collections.Generic;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed class LocatorPelletDefaults : ModSystem
    {
        private static readonly Guid supportedModule = new("600e0ddc-4ede-4e2b-97a1-f312fbbd4be8");
        private static readonly MethodInfo nativeMethod = typeof(Projectile).GetMethod(nameof(Projectile.SetDefaults),
            BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(int) }, null);
        private static readonly ILContext.Manipulator patch = PatchDefaults;
        private static bool installed;
        internal static string Status { get; private set; } = "NotLoaded";
        internal static int VerifiedConditions { get; private set; }

        public override void Load()
        {
            TryInstall();
            LocatorPelletCombatDiagnostics.RecordDefaults(Mod);
        }

        internal static void TryInstall()
        {
            RemovePatch();
            if (nativeMethod?.Module.ModuleVersionId != supportedModule) { Status = "UnrecognizedVersion"; return; }
            try
            {
                installed = true;
                HookEndpointManager.Modify(nativeMethod, patch);
            }
            catch
            {
                RemovePatch();
                Status = "Unavailable";
            }
        }

        private static void PatchDefaults(ILContext il)
        {
            Status = "UnrecognizedPath";
            VerifiedConditions = 0;
            if (il.Body.ExceptionHandlers.Count != 0) return;
            var code = il.Body.Instructions;
            int start = -1, end = -1;
            for (int i = 0; i + 3 < code.Count; i++)
            {
                if (!IsTypeComparison(i, out int constant)) continue;
                if (start < 0) start = i;
                if (constant == ProjectileID.Count && code[i + 3].OpCode.Code is Code.Bge or Code.Bge_S)
                { end = i; break; }
            }
            if (start < 0 || end <= start) return;
            var visited = new HashSet<int>();
            int at = start;
            while (at != end)
            {
                if (visited.Count >= 1024 || !visited.Add(at) || !IsTypeComparison(at, out int constant)
                    || constant >= ProjectileID.Count) return;
                Instruction branch = code[at + 3];
                bool taken;
                switch (branch.OpCode.Code)
                {
                    case Code.Bne_Un: case Code.Bne_Un_S: case Code.Bge: case Code.Bge_S:
                    case Code.Bgt: case Code.Bgt_S: taken = true; break;
                    case Code.Beq: case Code.Beq_S: case Code.Blt: case Code.Blt_S:
                    case Code.Ble: case Code.Ble_S: taken = false; break;
                    default: return;
                }
                at = taken ? code.IndexOf(branch.Operand is ILLabel label ? label.Target : branch.Operand as Instruction) : at + 4;
            }
            if (visited.Count != 865) return;
            ILLabel common = new ILCursor(il) { Index = end }.MarkLabel();
            var cursor = new ILCursor(il) { Index = start };
            cursor.MoveAfterLabels();
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Ldfld, typeof(Projectile).GetField(nameof(Projectile.type)));
            cursor.Emit(OpCodes.Ldc_I4, (int)ProjectileID.Count);
            cursor.Emit(OpCodes.Bge, common);
            VerifiedConditions = visited.Count;
            Status = "Active";

            bool IsTypeComparison(int index, out int constant)
            {
                constant = 0;
                if (index < 0 || index + 3 >= code.Count || code[index].OpCode != OpCodes.Ldarg_0
                    || code[index + 1].OpCode != OpCodes.Ldfld
                    || code[index + 1].Operand is not FieldReference field
                    || field.FullName != "System.Int32 Terraria.Projectile::type") return false;
                Instruction value = code[index + 2];
                constant = value.OpCode.Code switch
                {
                    Code.Ldc_I4_M1 => -1, Code.Ldc_I4_0 => 0, Code.Ldc_I4_1 => 1, Code.Ldc_I4_2 => 2,
                    Code.Ldc_I4_3 => 3, Code.Ldc_I4_4 => 4, Code.Ldc_I4_5 => 5, Code.Ldc_I4_6 => 6,
                    Code.Ldc_I4_7 => 7, Code.Ldc_I4_8 => 8,
                    Code.Ldc_I4 or Code.Ldc_I4_S => Convert.ToInt32(value.Operand), _ => 0
                };
                return value.OpCode.Code is >= Code.Ldc_I4_M1 and <= Code.Ldc_I4_8 or Code.Ldc_I4 or Code.Ldc_I4_S;
            }
        }

        internal static void RemovePatch()
        {
            if (installed) HookEndpointManager.Unmodify(nativeMethod, patch);
            installed = false;
            Status = "NotLoaded";
            VerifiedConditions = 0;
        }
        public override void Unload() => RemovePatch();
    }
}
