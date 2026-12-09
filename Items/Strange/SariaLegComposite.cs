using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Saria's legs sheet ({n}SariaLegs) holds 5 leg poses (plus the walking, running and falling legs
    /// the movement frames use). The idle animation, sneeze, charging and eating still think in the old
    /// 18 legs frames (B1 to B18), so the full 18 frame legs sheet is built from the poses once per
    /// form, using the SariaLegPoses table (which pose, and how far it is moved down), the same way
    /// SariaArmComposite builds the idle arms and SariaBodyComposite builds the body. Everything that
    /// draws the idle legs (the legs, their glows, the outline) uses that sheet with the old frame
    /// number. Built textures are disposed on unload.
    /// </summary>
    public class SariaLegComposite : ILoadable
    {
        private const int FormCount = 7;
        private const int FrameWidth = 128;
        private const int FrameHeight = 80;
        private const int FramePixels = FrameWidth * FrameHeight;
        private const string StrangePath = "SariaMod/Items/Strange/";

        private static readonly Texture2D[] _legs = new Texture2D[FormCount];
        private static readonly bool[] _attempted = new bool[FormCount];

        public void Load(Mod mod) { }

        public void Unload()
        {
            var built = (Texture2D[])_legs.Clone();
            Array.Clear(_legs, 0, _legs.Length);
            Array.Clear(_attempted, 0, _attempted.Length);
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D texture in built)
                    texture?.Dispose();
            });
        }

        /// <summary>
        /// The form's idle legs with all 18 old frames, built from the pose sheet. Null if the form
        /// has no legs sheet or it does not have the 5 poses.
        /// </summary>
        internal static Texture2D GetIdleLegs(int transform)
        {
            if (transform < 0 || transform >= FormCount)
                return null;
            if (!_attempted[transform])
            {
                _attempted[transform] = true;
                _legs[transform] = Build(transform);
            }
            return _legs[transform];
        }

        /// <summary>Builds every form's idle legs now, instead of on first draw.</summary>
        internal static void PreloadAll()
        {
            for (int transform = 0; transform < FormCount; transform++)
                GetIdleLegs(transform);
        }

        private static Texture2D Build(int transform)
        {
            string path = $"{StrangePath}{transform + 1}SariaAnimations/{transform + 1}SariaLegs";
            if (!ModContent.HasAsset(path))
                return null;
            Texture2D sheet = ModContent.Request<Texture2D>(path, AssetRequestMode.ImmediateLoad).Value;
            if (sheet.Width != FrameWidth || sheet.Height < SariaLegPoses.Poses * FrameHeight)
                return null;

            var poses = new Color[sheet.Width * sheet.Height];
            sheet.GetData(poses);
            var pixels = new Color[SariaLegPoses.OldFrames * FramePixels];
            for (int frame = 0; frame < SariaLegPoses.OldFrames; frame++)
                for (int y = 0; y < FrameHeight; y++)
                    for (int x = 0; x < FrameWidth; x++)
                        pixels[frame * FramePixels + y * FrameWidth + x] = SariaLegPoses.Sample(poses, frame, x, y);

            var texture = new Texture2D(sheet.GraphicsDevice, FrameWidth, SariaLegPoses.OldFrames * FrameHeight);
            texture.SetData(pixels);
            return texture;
        }
    }
}
