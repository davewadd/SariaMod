using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Saria's charging masks ({n}SariaChargingRightMask1 and {n}SariaChargingLeftMask1: the charging glow, the
    /// attack glow and the attack arm) hold only the frames that have art, 31 on disk, the same layout on both
    /// sides (a side with no art on a frame has it blank): frames 1 to 8 are charging F5 to F12, 9 to 29 are
    /// walking, flying and attack F37 to F57, and 30 and 31 are falling F98 and F99. The full 99 frame sheet is
    /// built once per form and side, with the other frames blank, and everything that draws the masks uses that.
    /// A sheet that still has its 99 frames is used as it is. Built textures are disposed on unload.
    /// See Learning/SariaEatingAnimationSetup.txt, "Charging masks".
    /// </summary>
    public class SariaChargingMaskComposite : ILoadable
    {
        private const int FormCount = 7;
        private const int FrameWidth = 128;
        private const int FrameHeight = 80;
        private const int FramePixels = FrameWidth * FrameHeight;
        private const int MainFrames = 99;

        // The runs of frames on the sheet, in order: the first frame (0 based) and how many.
        private static readonly int[] RunStart = { 4, 36, 97 };    // F5, F37, F98
        private static readonly int[] RunLength = { 8, 21, 2 };    // F5 to F12, F37 to F57, F98 and F99
        private const int SheetFrames = 31;

        private static readonly Texture2D[,] _masks = new Texture2D[FormCount, 2];
        private static readonly bool[,] _attempted = new bool[FormCount, 2];

        public void Load(Mod mod) { }

        public void Unload()
        {
            var built = (Texture2D[,])_masks.Clone();
            Array.Clear(_masks, 0, _masks.Length);
            Array.Clear(_attempted, 0, _attempted.Length);
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D texture in built)
                    texture?.Dispose();
            });
        }

        /// <summary>The asset path of a form's charging mask sheet on disk.</summary>
        internal static string SheetPath(int transform, bool right)
            => $"SariaMod/Items/Strange/{transform + 1}SariaAnimations/{transform + 1}SariaCharging{(right ? "Right" : "Left")}Mask1";

        /// <summary>
        /// The form's charging mask for the side with all 99 frames, built from the condensed sheet, or the sheet
        /// itself if it still has 99 frames. Null if the form has no charging mask.
        /// </summary>
        internal static Texture2D GetMask(int transform, bool right)
        {
            if (transform < 0 || transform >= FormCount)
                return null;
            string path = SheetPath(transform, right);
            if (!ModContent.HasAsset(path))
                return null;
            Texture2D sheet = ModContent.Request<Texture2D>(path, AssetRequestMode.ImmediateLoad).Value;
            int side = right ? 0 : 1;
            if (!_attempted[transform, side])
            {
                _attempted[transform, side] = true;
                _masks[transform, side] = Build(sheet);
            }
            return _masks[transform, side] ?? sheet;
        }

        /// <summary>Builds every form's charging masks now, instead of on first draw.</summary>
        internal static void PreloadAll()
        {
            for (int transform = 0; transform < FormCount; transform++)
            {
                GetMask(transform, true);
                GetMask(transform, false);
            }
        }

        // Null when the sheet is not the condensed 31 frame sheet (it is then used as it is).
        private static Texture2D Build(Texture2D sheet)
        {
            if (sheet.Width != FrameWidth || sheet.Height != SheetFrames * FrameHeight)
                return null;
            var source = new Color[sheet.Width * sheet.Height];
            sheet.GetData(source);
            var pixels = new Color[MainFrames * FramePixels];
            int sheetFrame = 0;
            for (int run = 0; run < RunStart.Length; run++)
            {
                Array.Copy(source, sheetFrame * FramePixels, pixels, RunStart[run] * FramePixels, RunLength[run] * FramePixels);
                sheetFrame += RunLength[run];
            }
            var texture = new Texture2D(sheet.GraphicsDevice, FrameWidth, MainFrames * FrameHeight);
            texture.SetData(pixels);
            return texture;
        }
    }
}
