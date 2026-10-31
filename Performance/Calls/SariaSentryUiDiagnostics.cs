using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Diagnostics
{
    internal static class SariaSentryUiDiagnostics
    {
        private static bool titleRecorded;
        private static int slideDirectionsRecorded;

        internal static void RecordSlideClip(Rectangle clip, int titleRight, int buttonLeft, bool collapsing, float openAmount)
        {
            int direction = collapsing ? 1 : 2;
            if ((slideDirectionsRecorded & direction) != 0 || openAmount <= 0.2f || openAmount >= 0.8f || clip.Height <= 0)
                return;
            slideDirectionsRecorded |= direction;
            bool gapCovered = clip.Left <= titleRight && clip.Right >= buttonLeft;
            SariaDebug.LogSilent("SariaSentrySlide",
                $"collapsing={collapsing}, openAmount={openAmount:0.00}, clip={clip}, headerGap={buttonLeft - titleRight}, gapCovered={gapCovered}");
        }

        internal static void RecordTitle(Rectangle bounds, Rectangle content, Rectangle lettering, float scale, Vector2 position, Color color)
        {
            if (titleRecorded) return;
            titleRecorded = true;
            SariaDebug.LogSilent("SariaSentryUI",
                $"title='Saria Sentries', box={bounds}, brownInterior={content}, glyphBounds={lettering}, fontScale={scale}, visibleSize={lettering.Size() * scale}, visibleTopLeft={position - lettering.Size() * scale * 0.5f}, center={position}, color={color}; centered cropped glyphs without a black outline.");
        }
    }
}
