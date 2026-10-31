using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Utilities;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;
using OpCodes = Mono.Cecil.Cil.OpCodes;
using EmitOpCodes = System.Reflection.Emit.OpCodes;

namespace SariaMod.Items.Strange
{
    public sealed class LocatorPelletSoundPlayback : ModSystem
    {
        private static readonly Guid nativeModule = new("600e0ddc-4ede-4e2b-97a1-f312fbbd4be8");
        private static readonly Guid slotsModule = new("7ec8c08c-b00c-426e-922c-2a72b901bdb5");
        private const string NativeFingerprint = "AC3961F17092EDA4ED7325BE5CEB582B8A5B022A03A465E5AB3F99D5348E94B2";
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly ILContext.Manipulator patch = PatchPlayback;
        private static MethodInfo hookedMethod;
        private delegate bool Advance(SlotVector<ActiveSound> slots, ref int index, out SlotVector<ActiveSound>.ItemPair pair);
        private static Advance advance;
        [ThreadStatic] private static int startupDepth;
        internal static bool Active { get; private set; }
        internal static string Status { get; private set; } = "Not loaded";

        internal readonly struct PlaybackScope : IDisposable
        {
            private readonly int previousDepth;
            private readonly bool entered;
            internal PlaybackScope(bool enabled)
            {
                previousDepth = startupDepth;
                entered = enabled;
                if (enabled) startupDepth++;
            }
            public void Dispose() { if (entered) startupDepth = previousDepth; }
        }

        internal static PlaybackScope Begin() => new(Active);

        public override void Load()
        {
            if (Main.dedServ) return;
            try { TryInstall(); LocatorPelletSoundDiagnostics.Record(Mod); }
            catch (Exception error)
            {
                RemovePatch();
                Status = "Unavailable";
                LocatorPelletSoundDiagnostics.Record(Mod, error);
            }
        }

        internal static bool TryInstall()
        {
            if (Active) return true;
            RemovePatch();
            if (typeof(SoundPlayer).Module.ModuleVersionId != nativeModule
                || typeof(SlotVector<>).Module.ModuleVersionId != slotsModule)
            {
                Status = "Unrecognized version";
                return false;
            }
            advance = CreateAdvance();
            // Prepare the generated traversal before the first volley.
            var warmSlots = new SlotVector<ActiveSound>(1);
            int warmIndex = -1;
            advance(warmSlots, ref warmIndex, out _);
            hookedMethod = typeof(SoundPlayer).GetMethod("Play_Inner", PrivateInstance);
            HookEndpointManager.Modify(hookedMethod, patch);
            return Active;
        }

        private static void PatchPlayback(ILContext il)
        {
            Active = false;
            string fingerprint = Fingerprint(il);
            LocatorPelletSoundDiagnostics.RecordStructure(fingerprint);
            Status = "Unrecognized IL";
            if (il.Body.Instructions.Count != 79 || il.Body.Variables.Count != 8
                || il.Body.ExceptionHandlers.Count != 1 || fingerprint != NativeFingerprint) return;
            var cursor = new ILCursor(il);
            if (!cursor.TryGotoNext(instruction => instruction.OpCode == OpCodes.Callvirt
                && instruction.Operand is MethodReference method && method.Name == "GetEnumerator"
                && method.DeclaringType.FullName.StartsWith("System.Collections.Generic.IEnumerable`1<", StringComparison.Ordinal))) return;
            cursor.Remove();
            cursor.Emit(OpCodes.Call, typeof(LocatorPelletSoundPlayback).GetMethod(nameof(CreateEnumerator),
                BindingFlags.NonPublic | BindingFlags.Static));
            Active = true;
            Status = "Active";
        }

        private static IEnumerator<SlotVector<ActiveSound>.ItemPair> CreateEnumerator(SlotVector<ActiveSound> slots)
            => startupDepth > 0 && advance != null ? new StartupEnumerator(slots, advance)
                : ((IEnumerable<SlotVector<ActiveSound>.ItemPair>)slots).GetEnumerator();

        private sealed class StartupEnumerator : IEnumerator<SlotVector<ActiveSound>.ItemPair>
        {
            private SlotVector<ActiveSound> slots;
            private readonly Advance traversal;
            private int index = -1;
            private SlotVector<ActiveSound>.ItemPair current;
            internal StartupEnumerator(SlotVector<ActiveSound> slots, Advance traversal)
            { this.slots = slots; this.traversal = traversal; }
            public SlotVector<ActiveSound>.ItemPair Current => current;
            object IEnumerator.Current => Current;
            public bool MoveNext() => traversal(slots, ref index, out current);
            public void Reset() { index = -1; current = new SlotVector<ActiveSound>.ItemPair(null, SlotId.Invalid); }
            public void Dispose() => slots = null;
        }

        private static Advance CreateAdvance()
        {
            Type vector = typeof(SlotVector<ActiveSound>), pair = typeof(SlotVector<ActiveSound>.ItemPair);
            FieldInfo array = vector.GetField("_array", PrivateInstance);
            FieldInfo used = vector.GetField("_usedSpaceLength", PrivateInstance);
            MethodInfo isActive = typeof(SlotId).GetProperty("IsActive", PrivateInstance)?.GetMethod
                ?? throw new MissingMemberException(typeof(SlotId).FullName, "IsActive");
            if (array?.FieldType != pair.MakeArrayType() || used?.FieldType != typeof(uint))
                throw new NotSupportedException();
            var method = new DynamicMethod("AdvancePelletStartupSound", typeof(bool),
                new[] { vector, typeof(int).MakeByRefType(), pair.MakeByRefType() }, typeof(LocatorPelletSoundPlayback), true);
            ILGenerator il = method.GetILGenerator();
            LocalBuilder items = il.DeclareLocal(pair.MakeArrayType());
            Label loop = il.DefineLabel(), done = il.DefineLabel();
            il.MarkLabel(loop);
            il.Emit(EmitOpCodes.Ldarg_1); il.Emit(EmitOpCodes.Ldarg_1); il.Emit(EmitOpCodes.Ldind_I4);
            il.Emit(EmitOpCodes.Ldc_I4_1); il.Emit(EmitOpCodes.Add); il.Emit(EmitOpCodes.Stind_I4);
            il.Emit(EmitOpCodes.Ldarg_1); il.Emit(EmitOpCodes.Ldind_I4); il.Emit(EmitOpCodes.Conv_I8);
            il.Emit(EmitOpCodes.Ldarg_0); il.Emit(EmitOpCodes.Ldfld, used); il.Emit(EmitOpCodes.Conv_U8);
            il.Emit(EmitOpCodes.Bge, done);
            il.Emit(EmitOpCodes.Ldarg_1); il.Emit(EmitOpCodes.Ldind_I4); il.Emit(EmitOpCodes.Ldc_I4_0);
            il.Emit(EmitOpCodes.Blt, loop);
            il.Emit(EmitOpCodes.Ldarg_1); il.Emit(EmitOpCodes.Ldind_I4); il.Emit(EmitOpCodes.Ldarg_0);
            il.Emit(EmitOpCodes.Call, vector.GetProperty("Count").GetMethod); il.Emit(EmitOpCodes.Bge, loop);
            il.Emit(EmitOpCodes.Ldarg_0); il.Emit(EmitOpCodes.Ldfld, array); il.Emit(EmitOpCodes.Stloc, items);
            il.Emit(EmitOpCodes.Ldarg_1); il.Emit(EmitOpCodes.Ldind_I4); il.Emit(EmitOpCodes.Ldloc, items);
            il.Emit(EmitOpCodes.Ldlen); il.Emit(EmitOpCodes.Conv_I4); il.Emit(EmitOpCodes.Bge, loop);
            il.Emit(EmitOpCodes.Ldloc, items); il.Emit(EmitOpCodes.Ldarg_1); il.Emit(EmitOpCodes.Ldind_I4);
            il.Emit(EmitOpCodes.Ldelema, pair); il.Emit(EmitOpCodes.Ldflda, pair.GetField("Id"));
            il.Emit(EmitOpCodes.Call, isActive); il.Emit(EmitOpCodes.Brfalse, loop);
            il.Emit(EmitOpCodes.Ldarg_2); il.Emit(EmitOpCodes.Ldloc, items); il.Emit(EmitOpCodes.Ldarg_1);
            il.Emit(EmitOpCodes.Ldind_I4); il.Emit(EmitOpCodes.Ldelem, pair); il.Emit(EmitOpCodes.Stobj, pair);
            il.Emit(EmitOpCodes.Ldc_I4_1); il.Emit(EmitOpCodes.Ret);
            il.MarkLabel(done);
            il.Emit(EmitOpCodes.Ldc_I4_0); il.Emit(EmitOpCodes.Ret);
            return (Advance)method.CreateDelegate(typeof(Advance));
        }

        private static string Fingerprint(ILContext il)
        {
            var text = new StringBuilder();
            foreach (Instruction instruction in il.Body.Instructions)
            {
                if (text.Length > 0) text.Append('|');
                text.Append(instruction.OpCode.Code).Append(':');
                object operand = instruction.Operand;
                if (operand is ILLabel label) operand = label.Target;
                text.Append(operand switch
                {
                    null => "",
                    Instruction target => "@" + il.Body.Instructions.IndexOf(target),
                    MethodReference method => method.FullName,
                    FieldReference field => field.FullName,
                    TypeReference type => type.FullName,
                    VariableDefinition variable => "v" + variable.Index,
                    ParameterDefinition parameter => "p" + parameter.Index,
                    _ => Convert.ToString(operand, CultureInfo.InvariantCulture)
                });
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        }

        internal static void RemovePatch()
        {
            if (hookedMethod != null) HookEndpointManager.Unmodify(hookedMethod, patch);
            hookedMethod = null;
            Active = false;
            Status = "Not loaded";
            advance = null;
        }
        public override void Unload() => RemovePatch();
    }
}
