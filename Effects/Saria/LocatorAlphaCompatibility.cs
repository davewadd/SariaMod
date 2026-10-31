using System;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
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
    public sealed class LocatorAlphaCompatibility : ModSystem
    {
        private static readonly Guid supportedModule = new("9f950048-c0a9-4d39-962a-69059231b806");
        private const string SupportedFingerprint = "7363FF9493AD5D0018C0096E2BCC7F19131CB9DDA5B2F5B65DB9A2B7B03EF11A";
        private static readonly ILContext.Manipulator patch = PatchAlpha;
        private static MethodInfo hookedMethod;
        internal enum PatchState { NotLoaded, UnrecognizedVersion, UnrecognizedIl, Active, Unavailable }
        internal static PatchState State { get; private set; }
        internal static bool Active => State == PatchState.Active;
        internal static string Status => LocatorAlphaCompatibilityDiagnostics.StatusText(State);
        internal static string TargetModule { get; private set; } = "";

        public override void PostSetupContent()
        {
            if (Main.dedServ || !ModLoader.TryGetMod("AlchemistNPCLite", out Mod alchemist)) return;
            try
            {
                MethodInfo method = alchemist.Code.GetType("AlchemistNPCLite.Projectiles.AlchemistGlobalProjectile")
                    ?.GetMethod("GetAlpha", new[] { typeof(Projectile), typeof(Color) });
                TryInstall(method);
            }
            catch (Exception error)
            {
                State = PatchState.Unavailable;
                LocatorAlphaCompatibilityDiagnostics.Record(Mod, error);
                return;
            }
            LocatorAlphaCompatibilityDiagnostics.Record(Mod);
        }

        internal static bool TryInstall(MethodInfo method)
        {
            if (hookedMethod == method && method != null) return Active;
            RemovePatch();
            TargetModule = method?.Module.ModuleVersionId.ToString() ?? "";
            if (method == null || method.Module.ModuleVersionId != supportedModule
                || method.DeclaringType?.FullName != "AlchemistNPCLite.Projectiles.AlchemistGlobalProjectile"
                || method.ReturnType != typeof(Color?))
            {
                State = PatchState.UnrecognizedVersion;
                return false;
            }
            hookedMethod = method;
            try { HookEndpointManager.Modify(method, patch); }
            catch
            {
                try { RemovePatch(); }
                finally { State = PatchState.Unavailable; }
                throw;
            }
            return Active;
        }

        private static void PatchAlpha(ILContext il)
        {
            State = PatchState.UnrecognizedIl;
            LocatorAlphaCompatibilityDiagnostics.RecordStructure(il.Body.Instructions.Count, il.Body.Variables.Count,
                il.Body.ExceptionHandlers.Count, Fingerprint(il));
            if (il.Body.Instructions.Count != 41 || il.Body.ExceptionHandlers.Count != 0
                || il.Body.Variables.Count != 2 || il.Body.Variables[0].VariableType.FullName != "System.Int32"
                || il.Body.Variables[1].VariableType.FullName != "Terraria.Player"
                || Fingerprint(il) != SupportedFingerprint) return;

            var fallbackCursor = new ILCursor(il) { Index = 36 };
            ILLabel fallback = fallbackCursor.MarkLabel();
            var cursor = new ILCursor(il);
            cursor.Emit(OpCodes.Ldarg_1);
            cursor.Emit(OpCodes.Ldfld, typeof(Projectile).GetField(nameof(Projectile.hostile)));
            cursor.Emit(OpCodes.Brfalse, fallback);
            cursor.Emit(OpCodes.Ldarg_1);
            cursor.Emit(OpCodes.Ldfld, typeof(Projectile).GetField(nameof(Projectile.friendly)));
            cursor.Emit(OpCodes.Brtrue, fallback);
            State = PatchState.Active;
        }

        internal static string Fingerprint(ILContext il)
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
            State = PatchState.NotLoaded;
        }

        public override void Unload() => RemovePatch();
    }
}
