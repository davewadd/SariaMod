using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// The psychic glow on Saria's arm stump (GlobalSariaAnimations/SariaArmRight and SariaArmLeft,
    /// shared by every form) is condensed to 6 glow stages on disk. The glow is still drawn with the
    /// body's 99 frame layout (and with the eating frame numbers while she eats), so the full 99 frame
    /// sheet is built from the 6 stages once per side, the same way the idle arms, legs and body are
    /// built, and the glow draw uses that. Each body frame takes one of the 6 stages (0 = no glow),
    /// moved right and down by the table below (full size pixels, a negative down moves it up).
    /// A sheet that still has its 99 frames is used as it is. Built textures are disposed on unload.
    /// See Learning/SariaEatingAnimationSetup.txt, "Psychic arm glow".
    /// </summary>
    public class SariaArmGlowComposite : ILoadable
    {
        private const int FrameWidth = 128;
        private const int FrameHeight = 80;
        private const int FramePixels = FrameWidth * FrameHeight;
        private const int BodyFrames = 99;
        private const int GlowStages = 6;
        private const string GlobalPath = "SariaMod/Items/Strange/GlobalSariaAnimations/SariaArm";

        private static readonly int[] RightGlow = { 1, 2, 3, 2, 4, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 5, 4, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 3 };
        private static readonly int[] RightRight = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 8, 8, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 6, 6 };
        private static readonly int[] RightDown = { 0, 0, 0, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 2, 2, 2, -4, -4, -6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, -4, -6 };
        private static readonly int[] LeftGlow = { 1, 2, 3, 2, 4, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 6, 5, 4, 5, 5, 4, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 3 };
        private static readonly int[] LeftRight = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, -2, -2, -2, -2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        private static readonly int[] LeftDown = { 0, 0, 0, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 2, 2, 2, -4, -4, -6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, -4, -6 };

        private static readonly Texture2D[] _glows = new Texture2D[2];
        private static readonly bool[] _attempted = new bool[2];

        public void Load(Mod mod) { }

        public void Unload()
        {
            var built = (Texture2D[])_glows.Clone();
            Array.Clear(_glows, 0, _glows.Length);
            Array.Clear(_attempted, 0, _attempted.Length);
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D texture in built)
                    texture?.Dispose();
            });
        }

        /// <summary>The psychic arm glow with all 99 body frames, for the side she faces. Null if the sheet is missing.</summary>
        internal static Texture2D GetGlow(bool right)
        {
            string path = GlobalPath + (right ? "Right" : "Left");
            if (!ModContent.HasAsset(path))
                return null;
            Texture2D sheet = ModContent.Request<Texture2D>(path, AssetRequestMode.ImmediateLoad).Value;
            int side = right ? 0 : 1;
            if (!_attempted[side])
            {
                _attempted[side] = true;
                _glows[side] = Build(sheet, right);
            }
            return _glows[side] ?? sheet;
        }

        /// <summary>Builds both sides now, instead of on first draw.</summary>
        internal static void PreloadAll()
        {
            GetGlow(true);
            GetGlow(false);
        }

        // Null when the sheet is not the condensed 6 stage sheet (it is then used as it is).
        private static Texture2D Build(Texture2D sheet, bool right)
        {
            if (sheet.Width != FrameWidth || sheet.Height != GlowStages * FrameHeight)
                return null;

            var source = new Color[sheet.Width * sheet.Height];
            sheet.GetData(source);
            int[] glow = right ? RightGlow : LeftGlow;
            int[] moveRight = right ? RightRight : LeftRight;
            int[] moveDown = right ? RightDown : LeftDown;

            var pixels = new Color[BodyFrames * FramePixels];
            for (int frame = 0; frame < BodyFrames; frame++)
            {
                if (glow[frame] == 0)
                    continue;
                int stage = glow[frame] - 1, dx = moveRight[frame], dy = moveDown[frame];
                int target = frame * FramePixels;
                for (int y = 0; y < FrameHeight; y++)
                {
                    int sy = y - dy;
                    if (sy < 0 || sy >= FrameHeight)
                        continue;
                    for (int x = 0; x < FrameWidth; x++)
                    {
                        int sx = x - dx;
                        if (sx < 0 || sx >= FrameWidth)
                            continue;
                        pixels[target + y * FrameWidth + x] = source[stage * FramePixels + sy * FrameWidth + sx];
                    }
                }
            }

            var texture = new Texture2D(sheet.GraphicsDevice, FrameWidth, BodyFrames * FrameHeight);
            texture.SetData(pixels);
            return texture;
        }
    }
}
