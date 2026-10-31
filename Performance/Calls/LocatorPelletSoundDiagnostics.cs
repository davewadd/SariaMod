using System;
using SariaMod.Items.Strange;
using Terraria.ModLoader;

namespace SariaMod.Diagnostics
{
    internal static class LocatorPelletSoundDiagnostics
    {
        private static string fingerprint = "";
        internal static void RecordStructure(string value) => fingerprint = value;
        internal static void Record(Mod mod, Exception error = null)
        {
            string message = "Pellet startup sound traversal: " + LocatorPelletSoundPlayback.Status + "; IL " + fingerprint;
            if (error == null) mod.Logger.Info(message); else mod.Logger.Warn(message, error);
        }
        internal static object CaptureState() => new { enabled = LocatorPelletSoundPlayback.Active,
            status = LocatorPelletSoundPlayback.Status, fingerprint };
    }
}
