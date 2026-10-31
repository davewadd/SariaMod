using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed partial class LocatorPelletCollision : ModSystem
    {
        private static readonly Guid supportedModule = new("600e0ddc-4ede-4e2b-97a1-f312fbbd4be8");
        private sealed class Target
        {
            internal readonly MethodInfo Method;
            internal readonly string Name;
            internal readonly string Fingerprint;
            internal readonly ILContext.Manipulator Patch;
            internal string Status = "NotLoaded";
            internal bool Installed;
            internal Target(Type loader, string method, string fingerprint, params Type[] parameters)
            {
                Name = loader.Name + "." + method;
                Method = loader.GetMethod(method, BindingFlags.Public | BindingFlags.Static, null, parameters, null);
                Fingerprint = fingerprint;
                Patch = il => PatchEmptyLoop(il, this);
            }
        }
        private static readonly Target[] targets =
        {
            new(typeof(NPCLoader), "CanBeHitByProjectile", "1DAD3AAD27F054EE6529C9EF1FBBCAEA39F471A99FC5FD583052A6481ACD41A5", typeof(NPC), typeof(Projectile)),
            new(typeof(PlayerLoader), "CanHitNPCWithProj", "313D3571D6DCFE0EA8F653DBB7BF29DBCF46D321F2BD413F13C98CD29F28A2AA", typeof(Projectile), typeof(NPC)),
            new(typeof(ProjectileLoader), "Colliding", "5D26CA30AD6214C07DEC73A1E8AC4A26905BC6589C2CC66C0D7312ED284B161D", typeof(Projectile), typeof(Rectangle), typeof(Rectangle))
        };

        public override void Load()
        {
            TryInstall();
            LocatorPelletCombatDiagnostics.Record(Mod);
        }

        internal static void TryInstall()
        {
            RemovePatch();
            foreach (Target target in targets)
            {
                if (!IsSupportedMethod(target.Method)) { target.Status = "UnrecognizedVersion"; continue; }
                try
                {
                    target.Installed = true;
                    HookEndpointManager.Modify(target.Method, target.Patch);
                }
                catch
                {
                    if (target.Installed) HookEndpointManager.Unmodify(target.Method, target.Patch);
                    target.Installed = false;
                    target.Status = "Unavailable";
                }
            }
            InstallDispatch();
        }

        private static bool IsSupportedMethod(MethodBase method) => method?.Module.ModuleVersionId == supportedModule;

        private static void PatchEmptyLoop(ILContext il, Target target)
        {
            target.Status = "UnrecognizedIl";
            if (il.Body.ExceptionHandlers.Count != 0 || LocatorAlphaCompatibility.Fingerprint(il) != target.Fingerprint) return;
            int start = -1, enumerate = -1, end = -1;
            for (int i = 0; i < il.Body.Instructions.Count; i++)
            {
                if (il.Body.Instructions[i].Operand is FieldReference f && f.Name.StartsWith("Hook", StringComparison.Ordinal)) start = i;
                if (il.Body.Instructions[i].Operand is MethodReference e && e.Name == "Enumerate") enumerate = i;
                if (il.Body.Instructions[i].Operand is MethodReference m && m.Name == "MoveNext") end = i + 2;
            }
            if (start < 0 || enumerate <= start || end <= enumerate || end >= il.Body.Instructions.Count) return;
            var hookField = (FieldReference)il.Body.Instructions[start].Operand;
            FieldInfo runtimeHookField = target.Method.DeclaringType.GetField(hookField.Name, BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo indices = runtimeHookField?.FieldType.GetField("indices", BindingFlags.NonPublic | BindingFlags.Instance);
            if (indices?.FieldType != typeof(int[])) return;
            Instruction enumerateCall = il.Body.Instructions[enumerate];
            ILLabel afterLoop = new ILCursor(il) { Index = end }.MarkLabel();
            var capturedHook = new VariableDefinition(hookField.FieldType);
            il.Body.Variables.Add(capturedHook);
            var cursor = new ILCursor(il) { Index = start + 1 };
            cursor.Emit(OpCodes.Dup);
            cursor.Emit(OpCodes.Stloc, capturedHook);
            cursor.Goto(enumerateCall);
            ILLabel nonempty = cursor.DefineLabel();
            cursor.Emit(OpCodes.Ldloc, capturedHook);
            cursor.Emit(OpCodes.Ldfld, indices);
            cursor.Emit(OpCodes.Ldlen);
            cursor.Emit(OpCodes.Brtrue, nonempty);
            cursor.Emit(OpCodes.Pop);
            cursor.Emit(OpCodes.Pop);
            cursor.Emit(OpCodes.Br, afterLoop);
            cursor.MarkLabel(nonempty);
            target.Status = "Active";
        }

        internal static int TargetCount => targets.Length;
        internal static string MethodName(int index) => targets[index].Name;
        internal static string Status(int index) => targets[index].Status;

        internal static void RemovePatch()
        {
            RemoveDispatch();
            foreach (Target target in targets)
            {
                if (target.Installed) HookEndpointManager.Unmodify(target.Method, target.Patch);
                target.Installed = false;
                target.Status = "NotLoaded";
            }
        }
        public override void Unload() => RemovePatch();
    }
}
