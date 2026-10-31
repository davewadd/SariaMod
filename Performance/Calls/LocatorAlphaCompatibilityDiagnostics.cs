using System;
using SariaMod.Items.Strange;
using Terraria.ModLoader;

namespace SariaMod.Diagnostics
{
    internal static class LocatorAlphaCompatibilityDiagnostics
    {
        private static string fingerprint = "";
        private static int instructions, locals, handlers;
        internal static string StatusText(LocatorAlphaCompatibility.PatchState state) => state switch
        {
            LocatorAlphaCompatibility.PatchState.UnrecognizedVersion => "Unrecognized version, original hook retained",
            LocatorAlphaCompatibility.PatchState.UnrecognizedIl => "Unrecognized IL, original hook retained",
            LocatorAlphaCompatibility.PatchState.Active => "Friendly projectile player scan avoided; original alpha callbacks retained",
            LocatorAlphaCompatibility.PatchState.Unavailable => "Hook unavailable",
            _ => "Not loaded"
        };

        internal static void RecordStructure(int instructionCount, int localCount, int handlerCount, string value)
        {
            instructions = instructionCount;
            locals = localCount;
            handlers = handlerCount;
            fingerprint = value;
        }
        internal static void Record(Mod mod, Exception error = null)
        {
            string message = "Locator alpha compatibility: " + LocatorAlphaCompatibility.Status
                + "; Alchemist module " + LocatorAlphaCompatibility.TargetModule + "; IL " + fingerprint;
            if (error == null) mod.Logger.Info(message);
            else mod.Logger.Warn(message, error);
        }

        internal static object CaptureState() => new
        {
            enabled = LocatorAlphaCompatibility.Active,
            status = LocatorAlphaCompatibility.Status,
            fingerprint,
            instructions,
            locals,
            handlers,
            targetModuleId = LocatorAlphaCompatibility.TargetModule
        };
    }
}
