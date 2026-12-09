using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// The fire form's scar, which is drawn a little differently for each facing direction, so it keeps a
    /// right and a left version: 3ESariaScarRight and 3ESariaScarLeft, 26 slots each. Slots 1 to 12 follow the
    /// body slots in the same order as 3ESariaBody (bobs 1 to 4, walking 5 to 8, running 9 and 10, falling 11
    /// and 12). Slots 13 to 26 are the hand drawn attack frames F44 to F57, untouched. The full 99 frame scar
    /// is built once per side and drawn as its own layer right over the body, the way the scar was always
    /// drawn. The eating build uses 3ESariaScarRight (eating is drawn facing right). Built textures are
    /// disposed on unload.
    /// See Learning/SariaEatingAnimationSetup.txt, "Fire scar".
    /// </summary>
    public class SariaScarComposite : ILoadable
    {
        private const int FrameWidth = 128;
        private const int FrameHeight = 80;
        private const int FramePixels = FrameWidth * FrameHeight;
        private const int BodyFrames = 99;
        private const int BodySlots = 12;
        private const int FirstAttackFrame = 43;   // F44
        private const int AttackFrames = 14;       // F44 to F57, slots 13 to 26
        private const int ScarSlots = BodySlots + AttackFrames;
        private const string FirePath = "SariaMod/Items/Strange/3SariaAnimations/3";
        internal const string EatingSlotsPath = FirePath + "ESariaScarRight";

        // Body frames (0 based) built from the slots, with the slot (1 based) and how far it is moved down
        // (full size), the same as the body: F1 to F36 use the frame's bob, then walking, running and falling.
        private static readonly int[] MoveFrames = { 36, 37, 38, 39, 40, 41, 42, 97, 98 };
        private static readonly int[] MoveSlots = { 5, 6, 7, 8, 10, 9, 10, 11, 12 };
        private static readonly int[] MoveDown = { 0, 0, 0, 0, 2, 0, 0, 0, 0 };
        private const int BobFrames = 36;   // F1 to F36 use slot (frame % 4) + 1

        private static readonly Texture2D[] _scars = new Texture2D[2];
        private static readonly bool[] _attempted = new bool[2];

        public void Load(Mod mod) { }

        public void Unload()
        {
            var built = (Texture2D[])_scars.Clone();
            Array.Clear(_scars, 0, _scars.Length);
            Array.Clear(_attempted, 0, _attempted.Length);
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D texture in built)
                    texture?.Dispose();
            });
        }

        /// <summary>The fire scar with all 99 body frames for the side she faces. Null if the sheet is missing.</summary>
        internal static Texture2D GetScar(bool right)
        {
            int index = right ? 0 : 1;
            if (!_attempted[index])
            {
                _attempted[index] = true;
                string slotsPath = FirePath + "ESariaScar" + (right ? "Right" : "Left");
                if (ModContent.HasAsset(slotsPath))
                    _scars[index] = Build(ModContent.Request<Texture2D>(slotsPath, AssetRequestMode.ImmediateLoad).Value);
            }
            return _scars[index];
        }

        /// <summary>Builds both sides now, instead of on first draw.</summary>
        internal static void PreloadAll()
        {
            GetScar(true);
            GetScar(false);
        }

        // Null when the sheet has an unexpected size.
        private static Texture2D Build(Texture2D slots)
        {
            if (slots.Width != FrameWidth || slots.Height < ScarSlots * FrameHeight)
                return null;

            var slotPixels = new Color[slots.Width * slots.Height];
            slots.GetData(slotPixels);

            var pixels = new Color[BodyFrames * FramePixels];
            // The attack keeps its own hand drawn scar, untouched (slots 13 to 26 are F44 to F57).
            Array.Copy(slotPixels, BodySlots * FramePixels, pixels, FirstAttackFrame * FramePixels, AttackFrames * FramePixels);
            for (int frame = 0; frame < BobFrames; frame++)
                CopySlot(slotPixels, frame % 4, pixels, frame, 0);
            for (int k = 0; k < MoveFrames.Length; k++)
                CopySlot(slotPixels, MoveSlots[k] - 1, pixels, MoveFrames[k], MoveDown[k]);

            var texture = new Texture2D(slots.GraphicsDevice, FrameWidth, BodyFrames * FrameHeight);
            texture.SetData(pixels);
            return texture;
        }

        private static void CopySlot(Color[] slots, int slot, Color[] pixels, int frame, int down)
        {
            for (int y = 0; y < FrameHeight; y++)
            {
                int sy = y - down;
                if (sy < 0 || sy >= FrameHeight)
                    continue;
                Array.Copy(slots, slot * FramePixels + sy * FrameWidth, pixels, frame * FramePixels + y * FrameWidth, FrameWidth);
            }
        }
    }
}
