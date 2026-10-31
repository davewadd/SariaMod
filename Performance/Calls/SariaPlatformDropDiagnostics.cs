using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.Performance
{
    internal static class SariaPlatformDropDiagnostics
    {
        // Opt-in harness trace, never polled by gameplay or written per frame in-game.
        internal static string FormatStep(Projectile projectile, int row, SariaDetectorResult[] probes, int tick)
        {
            return $"platform-drop tick={tick} row={row} position={projectile.position} velocity={projectile.velocity}"
                + $" feet={probes[0].Pink}/{probes[0].Green}"
                + $" left={probes[2].Pink}/{probes[2].GreenPaused} right={probes[3].Pink}/{probes[3].GreenPaused}";
        }
    }
}
