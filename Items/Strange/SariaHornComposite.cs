using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Saria's horn, one sheet for every form (drawn flipped when she faces left): SariaHorn, 26 slots.
    /// Slots 1 to 12 follow the body slots in the same order as {n}ESariaBody (bobs 1 to 4, walking 5 to 8,
    /// running 9 and 10, falling 11 and 12). Slots 13 to 26 are the hand drawn attack frames F44 to F57,
    /// untouched. The full 99 frame horn is built once: F1 to F36 use the frame's bob, and on the
    /// charging frames F5 to F12 the horn is mirrored like the charging chest (a pixel at x comes from
    /// 141 - x). Built texture is disposed on unload.
    /// See Learning/SariaEatingAnimationSetup.txt, "Horn".
    /// </summary>
    public class SariaHornComposite : ILoadable
    {
        private const int FrameWidth = 128;
        private const int FrameHeight = 80;
        private const int FramePixels = FrameWidth * FrameHeight;
        private const int Frames = 99;
        private const int BodySlots = 12;
        private const int FirstAttackFrame = 43;   // F44
        private const int AttackFrames = 14;       // F44 to F57, slots 13 to 26
        private const int HornSlots = BodySlots + AttackFrames;
        private const int BobFrames = 36;          // F1 to F36 use slot (frame % 4) + 1
        private const int FirstChargingFrame = 4, LastChargingFrame = 11;   // F5 to F12
        private const int ChargingMirror = 141;
        private const string SlotsPath = "SariaMod/Items/Strange/GlobalSariaAnimations/SariaHorn";

        // Walking, running and falling frames (0 based), with the slot (1 based) and how far it is moved
        // down (full size), the same as the body.
        private static readonly int[] MoveFrames = { 36, 37, 38, 39, 40, 41, 42, 97, 98 };
        private static readonly int[] MoveSlots = { 5, 6, 7, 8, 10, 9, 10, 11, 12 };
        private static readonly int[] MoveDown = { 0, 0, 0, 0, 2, 0, 0, 0, 0 };

        // Where the horn is in slots 1 to 12, measured in the picture (full size).
        private static readonly Vector2[] SlotCenters =
        {
            new(72f, 33f), new(72f, 35f), new(72f, 37f), new(72f, 35f), new(72f, 33f), new(72f, 37f),
            new(72f, 35f), new(74f, 37f), new(76f, 35f), new(76f, 35f), new(74f, 37f), new(74f, 37f),
        };

        /// <summary>
        /// Where the horn sits in the world, for things that come out of it. It moves with her bob, her steps and her side.
        /// Charging and attack frames, which have horns of their own, count as standing.
        /// </summary>
        internal static Vector2 PositionOn(Projectile saria)
        {
            int moving = Array.IndexOf(MoveFrames, saria.frame);
            Vector2 inPicture = SlotCenters[saria.frame % 4];
            if (moving >= 0) inPicture = SlotCenters[MoveSlots[moving] - 1] + new Vector2(0f, MoveDown[moving]);
            // Drawn one pixel lower than her middle, see SariaExtensions1.SariaHornDraw.
            Vector2 offset = inPicture - new Vector2(FrameWidth, FrameHeight) * 0.5f + new Vector2(0f, 1f);
            if (saria.spriteDirection == -1) offset.X = -offset.X;
            return saria.Center + offset + new Vector2(0f, saria.gfxOffY);
        }

        private static Texture2D _horn;
        private static bool _attempted;

        public void Load(Mod mod) { }

        public void Unload()
        {
            Texture2D built = _horn;
            _horn = null;
            _attempted = false;
            Main.QueueMainThreadAction(() => built?.Dispose());
        }

        /// <summary>The horn with all 99 frames. Null if the sheet is missing or has an unexpected size.</summary>
        internal static Texture2D GetHorn()
        {
            if (!_attempted)
            {
                _attempted = true;
                if (ModContent.HasAsset(SlotsPath))
                    _horn = Build(ModContent.Request<Texture2D>(SlotsPath, AssetRequestMode.ImmediateLoad).Value);
            }
            return _horn;
        }

        /// <summary>Builds the horn now, instead of on first draw.</summary>
        internal static void PreloadAll() => GetHorn();

        private static Texture2D Build(Texture2D slots)
        {
            if (slots.Width != FrameWidth || slots.Height < HornSlots * FrameHeight)
                return null;

            var slotPixels = new Color[slots.Width * slots.Height];
            slots.GetData(slotPixels);

            var pixels = new Color[Frames * FramePixels];
            // The attack keeps its own hand drawn horn, untouched (slots 13 to 26 are F44 to F57).
            Array.Copy(slotPixels, BodySlots * FramePixels, pixels, FirstAttackFrame * FramePixels, AttackFrames * FramePixels);
            for (int frame = 0; frame < BobFrames; frame++)
            {
                bool charging = frame >= FirstChargingFrame && frame <= LastChargingFrame;
                int source = (frame % 4) * FramePixels;
                for (int y = 0; y < FrameHeight; y++)
                {
                    for (int x = 0; x < FrameWidth; x++)
                    {
                        int sx = charging ? ChargingMirror - x : x;
                        if (sx >= 0 && sx < FrameWidth)
                            pixels[frame * FramePixels + y * FrameWidth + x] = slotPixels[source + y * FrameWidth + sx];
                    }
                }
            }
            for (int k = 0; k < MoveFrames.Length; k++)
            {
                for (int y = 0; y < FrameHeight; y++)
                {
                    int sy = y - MoveDown[k];
                    if (sy < 0 || sy >= FrameHeight)
                        continue;
                    Array.Copy(slotPixels, (MoveSlots[k] - 1) * FramePixels + sy * FrameWidth,
                        pixels, MoveFrames[k] * FramePixels + y * FrameWidth, FrameWidth);
                }
            }

            var texture = new Texture2D(slots.GraphicsDevice, FrameWidth, Frames * FrameHeight);
            texture.SetData(pixels);
            return texture;
        }
    }
}
