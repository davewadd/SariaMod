using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-21: "identify where these extra hikes are coming from").
    // Terraria redraws its solid tiles on every fourth frame and its walls on the
    // frame after: 7 to 8.5 ms and 5 to 6 ms with the effects on in the 2026-11-21
    // recording. The fire's every-8-tick work (its publish, about 3 ms, and its
    // graphics card rebuild, about 4.8 ms) landed on the solid tile frame every
    // time, and those frames were 81% of the frames over 24 ms. This keeps count of
    // which draws carried a redraw, so periodic effect work can wait a frame or two
    // for one that does not.
    public sealed class TerrariaRedrawRhythm : ModSystem
    {
        private const ulong Never = ulong.MaxValue;
        private static ulong drawFrame, solidFrame = Never, wallFrame = Never;

        public override void Load()
        {
            if (Main.dedServ) return;
            Main.OnPreDraw += CountDraw;
            On.Terraria.Main.RenderTiles += SeeSolidRedraw;
            On.Terraria.Main.RenderWalls += SeeWallRedraw;
        }

        public override void Unload()
        {
            if (!Main.dedServ)
            {
                Main.OnPreDraw -= CountDraw;
                On.Terraria.Main.RenderTiles -= SeeSolidRedraw;
                On.Terraria.Main.RenderWalls -= SeeWallRedraw;
            }
            drawFrame = 0;
            solidFrame = wallFrame = Never;
        }

        private static void CountDraw(GameTime time) => drawFrame++;

        private static void SeeSolidRedraw(On.Terraria.Main.orig_RenderTiles orig, Main self)
        {
            orig(self);
            solidFrame = drawFrame;
        }

        private static void SeeWallRedraw(On.Terraria.Main.orig_RenderWalls orig, Main self)
        {
            orig(self);
            wallFrame = drawFrame;
        }

        // Asked while drawing: this draw redrew Terraria's solid tiles or walls.
        internal static bool DrawIsBusy => drawFrame == solidFrame || drawFrame == wallFrame;

        // Asked from an update, which runs before its draw: the coming draw is expected
        // to redraw them. Terraria's count can restart (a camera jump), so this is a
        // guess that corrects itself at the next redraw it sees.
        internal static bool NextDrawIsBusy => OnRhythm(drawFrame + 1, solidFrame) || OnRhythm(drawFrame + 1, wallFrame);

        private static bool OnRhythm(ulong frame, ulong seen) => seen != Never && frame > seen && (frame - seen) % 4 == 0;

        // For the regression harnesses, which have no game loop.
        internal static void SetForTest(ulong frame, ulong solid, ulong wall)
        {
            drawFrame = frame; solidFrame = solid; wallFrame = wall;
        }
    }
}
