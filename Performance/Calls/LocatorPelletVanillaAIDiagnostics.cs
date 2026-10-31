using System;
using SariaMod.Items.Strange;
using Terraria.ModLoader;

namespace SariaMod.Diagnostics
{
    internal static class LocatorPelletVanillaAIDiagnostics
    {
        internal static void Record(Mod mod, Exception error = null)
        {
            string message = "Pellet native zero-style AI: " + LocatorPelletVanillaAI.State
                + "; verified conditions=" + LocatorPelletVanillaAI.VerifiedConditions;
            if (error == null) mod.Logger.Info(message); else mod.Logger.Warn(message, error);
        }
        internal static object CaptureState() => new { enabled = LocatorPelletVanillaAI.Active,
            status = LocatorPelletVanillaAI.State.ToString(), targetModule = LocatorPelletVanillaAI.TargetModule,
            verifiedConditions = LocatorPelletVanillaAI.VerifiedConditions };
    }
}
