using System;
using System.Collections.Generic;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed class LocatorPelletVanillaAI : ModSystem
    {
        private static readonly Guid supportedModule = new("600e0ddc-4ede-4e2b-97a1-f312fbbd4be8");
        private static readonly ILContext.Manipulator patch = PatchVanillaAI;
        private static MethodInfo hookedMethod;
        internal enum PatchState { NotLoaded, UnrecognizedVersion, UnrecognizedPath, Active, Unavailable }
        internal static PatchState State { get; private set; }
        internal static bool Active => State == PatchState.Active;
        internal static int VerifiedConditions { get; private set; }
        internal static string TargetModule { get; private set; } = "";

        public override void Load()
        {
            try { TryInstall(); LocatorPelletVanillaAIDiagnostics.Record(Mod); }
            catch (Exception error)
            {
                RemovePatch(); State = PatchState.Unavailable;
                LocatorPelletVanillaAIDiagnostics.Record(Mod, error);
            }
        }

        internal static bool TryInstall(MethodInfo method = null)
        {
            method ??= typeof(Projectile).GetMethod(nameof(Projectile.VanillaAI));
            if (hookedMethod == method) return Active;
            RemovePatch();
            TargetModule = method.Module.ModuleVersionId.ToString();
            if (method.Module.ModuleVersionId != supportedModule || method.DeclaringType != typeof(Projectile)
                || method.Name != nameof(Projectile.VanillaAI) || method.IsStatic
                || method.ReturnType != typeof(void) || method.GetParameters().Length != 0)
            {
                State = PatchState.UnrecognizedVersion;
                return false;
            }
            hookedMethod = method;
            HookEndpointManager.Modify(method, patch);
            return Active;
        }

        private static void PatchVanillaAI(ILContext il)
        {
            State = PatchState.UnrecognizedPath;
            VerifiedConditions = 0;
            if (!VerifyZeroStylePath(il, out int count)) return;
            var cursor = new ILCursor(il);
            ILLabel fallback = cursor.DefineLabel();
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Ldfld, typeof(Projectile).GetField(nameof(Projectile.aiStyle)));
            cursor.Emit(OpCodes.Brtrue, fallback);
            cursor.Emit(OpCodes.Ret);
            cursor.MarkLabel(fallback);
            VerifiedConditions = count;
            State = PatchState.Active;
        }

        private static bool VerifyZeroStylePath(ILContext il, out int count)
        {
            count = 0;
            var positions = new Dictionary<Instruction, int>(il.Body.Instructions.Count);
            for (int i = 0; i < il.Body.Instructions.Count; i++) positions.Add(il.Body.Instructions[i], i);
            int index = 0;
            while (count <= 188 && index >= 0 && index < il.Body.Instructions.Count)
            {
                if (Protected(index)) return false;
                if (il.Body.Instructions[index].OpCode == OpCodes.Ret) return count == 188;
                if (index + 3 >= il.Body.Instructions.Count) return false;
                for (int i = 1; i <= 3; i++) if (Protected(index + i)) return false;
                Instruction load = il.Body.Instructions[index], field = il.Body.Instructions[index + 1],
                    constant = il.Body.Instructions[index + 2], branch = il.Body.Instructions[index + 3];
                if (load.OpCode != OpCodes.Ldarg_0 || field.OpCode != OpCodes.Ldfld
                    || field.Operand is not FieldReference f || f.FullName != "System.Int32 Terraria.Projectile::aiStyle"
                    || !TryConstant(constant, out int style)) return false;
                bool notEqual = branch.OpCode == OpCodes.Bne_Un || branch.OpCode == OpCodes.Bne_Un_S;
                bool equal = branch.OpCode == OpCodes.Beq || branch.OpCode == OpCodes.Beq_S;
                if (!notEqual && !equal) return false;
                bool taken = notEqual ? style != 0 : style == 0;
                if (taken)
                {
                    object target = branch.Operand is ILLabel label ? label.Target : branch.Operand;
                    if (target is not Instruction instruction || !positions.TryGetValue(instruction, out index)) return false;
                }
                else index += 4;
                count++;
            }
            return false;

            bool Protected(int at)
            {
                foreach (ExceptionHandler handler in il.Body.ExceptionHandlers)
                    if (Inside(handler.TryStart, handler.TryEnd) || Inside(handler.HandlerStart, handler.HandlerEnd)
                        || handler.FilterStart != null && Inside(handler.FilterStart, handler.HandlerStart)) return true;
                return false;
                bool Inside(Instruction start, Instruction end) => start != null && positions[start] <= at
                    && (end == null || at < positions[end]);
            }
        }

        private static bool TryConstant(Instruction instruction, out int value)
        {
            value = instruction.OpCode.Code switch
            {
                Code.Ldc_I4_M1 => -1, Code.Ldc_I4_0 => 0, Code.Ldc_I4_1 => 1, Code.Ldc_I4_2 => 2,
                Code.Ldc_I4_3 => 3, Code.Ldc_I4_4 => 4, Code.Ldc_I4_5 => 5, Code.Ldc_I4_6 => 6,
                Code.Ldc_I4_7 => 7, Code.Ldc_I4_8 => 8,
                Code.Ldc_I4 or Code.Ldc_I4_S => Convert.ToInt32(instruction.Operand), _ => 0
            };
            return instruction.OpCode.Code is >= Code.Ldc_I4_M1 and <= Code.Ldc_I4_8 or Code.Ldc_I4 or Code.Ldc_I4_S;
        }

        internal static void RemovePatch()
        {
            if (hookedMethod != null) HookEndpointManager.Unmodify(hookedMethod, patch);
            hookedMethod = null;
            State = PatchState.NotLoaded;
            VerifiedConditions = 0;
        }
        public override void Unload() => RemovePatch();
    }
}
