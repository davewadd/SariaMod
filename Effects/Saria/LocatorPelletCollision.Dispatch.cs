using System;
using System.Collections.Generic;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour.HookGen;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed partial class LocatorPelletCollision
    {
        private static readonly MethodInfo collidingMethod = typeof(Projectile).GetMethod(nameof(Projectile.Colliding),
            BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Microsoft.Xna.Framework.Rectangle), typeof(Microsoft.Xna.Framework.Rectangle) }, null);
        private static readonly ILContext.Manipulator dispatchPatch = PatchDispatch;
        private static bool dispatchInstalled;
        internal static string DispatchStatus { get; private set; } = "NotLoaded";
        private const string TypeField = "System.Int32 Terraria.Projectile::type";
        private const string StyleField = "System.Int32 Terraria.Projectile::aiStyle";
        private const string WhipField = "System.Boolean[] Terraria.ID.ProjectileID/Sets::IsAWhip";

        private static void InstallDispatch()
        {
            if (!IsSupportedMethod(collidingMethod)) { DispatchStatus = "UnrecognizedVersion"; return; }
            try
            {
                dispatchInstalled = true;
                HookEndpointManager.Modify(collidingMethod, dispatchPatch);
            }
            catch
            {
                RemoveDispatch();
                DispatchStatus = "Unavailable";
            }
        }
        private static void RemoveDispatch()
        {
            if (dispatchInstalled) HookEndpointManager.Unmodify(collidingMethod, dispatchPatch);
            dispatchInstalled = false;
            DispatchStatus = "NotLoaded";
        }

        private static void PatchDispatch(ILContext il)
        {
            DispatchStatus = "UnrecognizedPath";
            if (il.Body.ExceptionHandlers.Count != 0) return;
            var code = il.Body.Instructions;
            int loader = -1, post = -1, final = code.Count - 2;
            for (int i = 3; i < code.Count; i++)
                if (code[i].Operand is MethodReference m && m.DeclaringType.FullName == typeof(ProjectileLoader).FullName
                    && m.Name == nameof(ProjectileLoader.Colliding)) loader = i - 3;
            if (loader < 0 || code[loader].OpCode != OpCodes.Ldarg_0 || code[loader + 1].OpCode != OpCodes.Ldarg_1
                || code[loader + 2].OpCode != OpCodes.Ldarg_2 || code[final].OpCode != OpCodes.Ldc_I4_0
                || code[final + 1].OpCode != OpCodes.Ret) return;
            for (int i = loader + 4; i + 1 < code.Count; i++)
                if (code[i].Operand is MethodReference m && m.DeclaringType.FullName == "Microsoft.Xna.Framework.Rectangle"
                    && m.Name == "Intersects")
                {
                    if (code[i + 1].OpCode != OpCodes.Brfalse && code[i + 1].OpCode != OpCodes.Brfalse_S) return;
                    post = code.IndexOf(BranchTarget(code[i + 1]));
                    break;
                }
            if (post <= loader || post >= final || !ProveDispatch(il, 0, loader, true)
                || !ProveDispatch(il, post, final, false)) return;
            ILLabel originalLoader = new ILCursor(il) { Index = loader }.MarkLabel();
            ILLabel originalFalse = new ILCursor(il) { Index = final }.MarkLabel();
            var postCursor = new ILCursor(il) { Index = post };
            postCursor.MoveAfterLabels();
            postCursor.Emit(OpCodes.Ldarg_0);
            postCursor.Emit(OpCodes.Ldfld, typeof(Projectile).GetField(nameof(Projectile.type)));
            postCursor.Emit(OpCodes.Ldc_I4, (int)ProjectileID.Count);
            postCursor.Emit(OpCodes.Bge, originalFalse);
            var cursor = new ILCursor(il);
            ILLabel fallback = cursor.DefineLabel();
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Ldfld, typeof(Projectile).GetField(nameof(Projectile.type)));
            cursor.Emit(OpCodes.Ldc_I4, (int)ProjectileID.Count);
            cursor.Emit(OpCodes.Blt, fallback);
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Ldfld, typeof(Projectile).GetField(nameof(Projectile.aiStyle)));
            cursor.Emit(OpCodes.Brtrue, fallback);
            cursor.Emit(OpCodes.Ldsfld, typeof(ProjectileID.Sets).GetField(nameof(ProjectileID.Sets.IsAWhip)));
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Ldfld, typeof(Projectile).GetField(nameof(Projectile.type)));
            cursor.Emit(OpCodes.Ldelem_U1);
            cursor.Emit(OpCodes.Brtrue, fallback);
            cursor.Emit(OpCodes.Br, originalLoader);
            cursor.MarkLabel(fallback);
            DispatchStatus = "Active";
        }

        private enum Symbol { Integer, ModType, Receiver, WhipArray }
        private readonly record struct Value(Symbol Kind, int Number = 0);
        private static Instruction BranchTarget(Instruction branch) => branch.Operand is ILLabel label
            ? label.Target : branch.Operand as Instruction;

        private static bool ProveDispatch(ILContext il, int start, int end, bool beforeLoader)
        {
            var code = il.Body.Instructions;
            var positions = new Dictionary<Instruction, int>(code.Count);
            for (int i = 0; i < code.Count; i++) positions.Add(code[i], i);
            var stack = new Stack<Value>();
            var visited = new HashSet<int>();
            int index = start, whipReads = 0;
            while (index != end)
            {
                if (index < 0 || index >= code.Count || visited.Count >= 1024 || !visited.Add(index)) return false;
                Instruction instruction = code[index++];
                if (instruction.OpCode == OpCodes.Ldarg_0) { stack.Push(new(Symbol.Receiver)); continue; }
                if (instruction.OpCode == OpCodes.Ldfld)
                {
                    if (!stack.TryPop(out Value receiver) || receiver.Kind != Symbol.Receiver
                        || instruction.Operand is not FieldReference field) return false;
                    if (field.FullName == TypeField) stack.Push(new(Symbol.ModType));
                    else if (beforeLoader && field.FullName == StyleField) stack.Push(new(Symbol.Integer));
                    else return false;
                    continue;
                }
                if (beforeLoader && instruction.OpCode == OpCodes.Ldsfld && instruction.Operand is FieldReference f
                    && f.FullName == WhipField) { stack.Push(new(Symbol.WhipArray)); continue; }
                if (beforeLoader && instruction.OpCode == OpCodes.Ldelem_U1)
                {
                    if (!stack.TryPop(out Value subscript) || subscript.Kind != Symbol.ModType
                        || !stack.TryPop(out Value array) || array.Kind != Symbol.WhipArray || ++whipReads > 1) return false;
                    stack.Push(new(Symbol.Integer)); continue;
                }
                if (TryInteger(instruction, out int constant)) { stack.Push(new(Symbol.Integer, constant)); continue; }
                if (instruction.OpCode == OpCodes.Br || instruction.OpCode == OpCodes.Br_S)
                {
                    if (!positions.TryGetValue(BranchTarget(instruction), out index)) return false;
                    continue;
                }
                bool taken;
                if (instruction.OpCode == OpCodes.Brfalse || instruction.OpCode == OpCodes.Brfalse_S
                    || instruction.OpCode == OpCodes.Brtrue || instruction.OpCode == OpCodes.Brtrue_S)
                {
                    if (!stack.TryPop(out Value test) || test.Kind is not (Symbol.Integer or Symbol.ModType)) return false;
                    taken = (test.Kind == Symbol.ModType || test.Number != 0)
                        == (instruction.OpCode == OpCodes.Brtrue || instruction.OpCode == OpCodes.Brtrue_S);
                }
                else
                {
                    if (!stack.TryPop(out Value right) || !stack.TryPop(out Value left) || !Compare(left, right, out int comparison)) return false;
                    switch (instruction.OpCode.Code)
                    {
                        case Code.Beq: case Code.Beq_S: taken = comparison == 0; break;
                        case Code.Bne_Un: case Code.Bne_Un_S: taken = comparison != 0; break;
                        case Code.Bge: case Code.Bge_S: taken = comparison >= 0; break;
                        case Code.Bgt: case Code.Bgt_S: taken = comparison > 0; break;
                        case Code.Ble: case Code.Ble_S: taken = comparison <= 0; break;
                        case Code.Blt: case Code.Blt_S: taken = comparison < 0; break;
                        default: return false;
                    }
                }
                if (taken && !positions.TryGetValue(BranchTarget(instruction), out index)) return false;
            }
            return stack.Count == 0 && whipReads == (beforeLoader ? 1 : 0);
        }

        private static bool Compare(Value left, Value right, out int result)
        {
            result = 0;
            if (left.Kind == Symbol.Integer && right.Kind == Symbol.Integer) result = left.Number.CompareTo(right.Number);
            else if (left.Kind == Symbol.ModType && right.Kind == Symbol.ModType) result = 0;
            else if (left.Kind == Symbol.ModType && right.Kind == Symbol.Integer && right.Number < ProjectileID.Count) result = 1;
            else if (right.Kind == Symbol.ModType && left.Kind == Symbol.Integer && left.Number < ProjectileID.Count) result = -1;
            else return false;
            return true;
        }
        private static bool TryInteger(Instruction instruction, out int value)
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
    }
}
