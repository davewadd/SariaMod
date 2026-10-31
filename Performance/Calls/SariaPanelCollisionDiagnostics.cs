using Microsoft.Xna.Framework;

namespace SariaMod.Diagnostics
{
    internal static class SariaPanelCollisionDiagnostics
    {
        private static int recorded;

        internal static void Record(bool sentryHeader, bool dragging, Rectangle requested, Rectangle resolved, Rectangle obstacle)
        {
            int flag = sentryHeader ? 1 : dragging ? 2 : 4;
            if (requested == resolved || (recorded & flag) != 0) return;
            recorded |= flag;
            SariaDebug.LogSilent("SariaPanelCollision",
                $"panel={(sentryHeader ? "sentry header" : "sickness bar")}, dragging={dragging}, requested={requested}, resolved={resolved}, obstacle={obstacle}, overlap={resolved.Intersects(obstacle)}, mouseMasked={UI.SariaSentryInputCapture.IsMaskingMouse}");
        }
    }
}
