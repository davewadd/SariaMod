using System;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Timing rows and part rules for Saria's layered eating animation, from
    /// Learning/SariaEatingAnimationSetup.txt. The notes give positions at the
    /// 64x40 test size; every pixel value here is doubled for the mod's 128x80
    /// frames. Frame arguments are 0-based (F1 = 0), row values stay 1-based as
    /// written in the notes.
    ///
    /// Pixels are packed RGBA in XNA <c>Color.PackedValue</c> order
    /// (R | G &lt;&lt; 8 | B &lt;&lt; 16 | A &lt;&lt; 24), premultiplied like loaded textures.
    /// This class has no game types so the composite builder in
    /// <see cref="SariaEatingComposite"/> is plain array work.
    /// </summary>
    internal static class SariaEatingLayout
    {
        internal const int FrameCount = 38;
        internal const int FrameWidth = 128;
        internal const int FrameHeight = 80;
        internal const int FramePixels = FrameWidth * FrameHeight;

        internal const int BodySlots = 4;
        // Head, water fin and fire hair sheets: slots 1-10 used by eating, 11-12 (looking down
        // at bob 1 and bob 2) added for the sneeze frames.
        internal const int HeadSlots = 12;
        internal const int ArmSlots = 5;
        internal const int FireArmSlots = 8;
        internal const int YogurtTiles = 7;
        internal const int IdleSheetFrames = 16;

        internal const int WaterForm = 2;
        internal const int FireForm = 3;
        internal const int BugForm = 6;

        //                                       F1 ............................................................................................................ F38
        private static readonly byte[] BobRow = { 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2 };
        private static readonly byte[] HeadRow = { 1, 2, 3, 4, 1, 2, 3, 10, 1, 6, 7, 8, 5, 6, 7, 8, 5, 6, 7, 8, 5, 2, 9, 4, 5, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 6 };
        private static readonly byte[] BodyRow = { 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2 };
        private static readonly byte[] LegsRow = { 1, 2, 3, 4, 5, 6, 7, 4, 5, 6, 7, 4, 5, 6, 7, 4, 5, 6, 7, 4, 5, 6, 7, 4, 5, 6, 7, 4, 5, 6, 7, 4, 5, 6, 7, 4, 5, 6 };
        private static readonly byte[] ArmRow = { 1, 1, 1, 1, 1, 1, 1, 2, 3, 4, 4, 5, 5, 5, 5, 4, 5, 5, 5, 5, 4, 3, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 4, 3 };
        private static readonly byte[] YogurtRow = { 1, 1, 1, 1, 1, 1, 1, 1, 2, 3, 3, 4, 4, 4, 4, 3, 4, 4, 4, 4, 5, 6, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7 };
        private static readonly byte[] YogurtXRow = { 35, 35, 35, 35, 35, 35, 35, 35, 34, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 34, 35, 35, 35, 35, 35, 35, 35, 35, 35, 35, 35, 35, 35, 35, 34, 33 };
        private static readonly byte[] YogurtYRow = { 12, 12, 13, 13, 12, 12, 13, 13, 10, 10, 11, 9, 8, 9, 10, 10, 8, 9, 10, 9, 12, 15, 20, 20, 19, 19, 20, 20, 19, 19, 20, 20, 19, 19, 20, 20, 17, 19 };
        // The bug form keeps a sturdy grip: its own YogurtY row.
        private static readonly byte[] BugYogurtYRow = { 12, 13, 14, 13, 12, 13, 14, 13, 10, 10, 11, 9, 8, 9, 10, 10, 8, 9, 10, 9, 12, 15, 21, 20, 19, 20, 21, 20, 19, 20, 21, 20, 19, 20, 21, 20, 17, 19 };

        // Pixels added to the height on bob 1-4 (0, 1, 2, 1 at 64x40).
        private static readonly int[] BobHeight = { 0, 2, 4, 2 };
        // The frame (1-based) each arm is stored from: arm 1 F1, arm 2 F2, arm 3 F9, arm 4 F10, arm 5 F12.
        private static readonly int[] ArmStoredFrame = { 1, 2, 9, 10, 12 };
        // Legs value 1-7 to the 1-based frame of the 16 frame idle legs and feet sheets.
        private static readonly int[] LegsIdleSheetFrame = { 5, 6, 7, 12, 9, 10, 11 };
        // Fire form: when the Arm row says 1 or 2 the arm slot follows the bob and is not moved.
        private static readonly int[] FireArmSlotByBob = { 1, 2, 7, 8 };
        private const int ScaleToFullSize = 2;

        // Eating 4 yogurt recolor (RGB). Cherry, stem and cup colors are not listed and stay the same.
        private static readonly (uint From, uint To)[] YogurtRecolor =
        {
            (0x5F58C2, 0xFF7925),
            (0x3F49A3, 0xE94426),
            (0x8E76F7, 0xF99E46),
            (0x1C1C59, 0xB10029),
            (0xC5A1F5, 0xFCB77E),
            (0xF9D4F4, 0xF9C999),
            (0x252876, 0xE56815),
            (0x202C44, 0xC54D27),
            (0xC4A886, 0xF61800),
            (0x61434A, 0xD1103D),
        };

        // Cup greys (RGB). The yogurt glow covers the yogurt, cherry and stem but never the cup, like the old overlays.
        private static readonly uint[] CupColors = { 0x323232, 0x787878, 0xBEBEBE, 0xEBEBEB, 0xFFFFFF };

        /// <summary>Main yogurt color and its Eating 4 recolor, used for the faint yogurt light (RGB).</summary>
        internal const uint YogurtLightColor = 0x5F58C2;
        internal const uint RecoloredYogurtLightColor = 0xFF7925;

        internal static int ClampFrame(int frameIndex) => Math.Clamp(frameIndex, 0, FrameCount - 1);

        internal static int BobIndex(int frameIndex) => BobRow[ClampFrame(frameIndex)] - 1;

        internal static int BodySlot(int frameIndex) => BodyRow[ClampFrame(frameIndex)] - 1;

        internal static int HeadSlot(int frameIndex) => HeadRow[ClampFrame(frameIndex)] - 1;

        /// <summary>0-based frame on the 16 frame idle legs and feet sheets for this eating frame.</summary>
        internal static int LegsIdleFrame(int frameIndex) => LegsIdleSheetFrame[LegsRow[ClampFrame(frameIndex)] - 1] - 1;

        /// <summary>0-based arm slot and the vertical move to apply to it on this frame.</summary>
        internal static void GetArm(int form, int frameIndex, out int slot, out int moveY)
        {
            frameIndex = ClampFrame(frameIndex);
            int arm = ArmRow[frameIndex];
            int bob = BobRow[frameIndex] - 1;
            if (form == FireForm && (arm == 1 || arm == 2))
            {
                slot = FireArmSlotByBob[bob] - 1;
                moveY = 0;
                return;
            }

            slot = arm - 1;
            int storedBob = BobRow[ArmStoredFrame[arm - 1] - 1] - 1;
            moveY = BobHeight[bob] - BobHeight[storedBob];
        }

        /// <summary>0-based yogurt tile and where the left edge and top of its art sit in the frame.</summary>
        internal static void GetYogurt(int form, int frameIndex, out int tile, out int left, out int top)
        {
            frameIndex = ClampFrame(frameIndex);
            tile = YogurtRow[frameIndex] - 1;
            left = YogurtXRow[frameIndex] * ScaleToFullSize;
            top = (form == BugForm ? BugYogurtYRow : YogurtYRow)[frameIndex] * ScaleToFullSize;
        }

        /// <summary>
        /// The parts one form's eating frames are built from. Every sheet is
        /// 128 wide with 80 tall slots, stacked vertically.
        /// </summary>
        internal sealed class FormParts
        {
            public int Form;
            public uint[] HeadFin;   // water form only, 10 slots like the head
            public uint[] Wings;     // bug only, 4 slots like the body, drawn under it
            public uint[] Back;      // back of the dress ({n}ESariaBody2), 4 slots like the body, under the legs
            public uint[] Body;      // 4 slots
            public uint[] Scar;      // fire only: 3ESariaScarRight, slots like the body, drawn right over the body
            public uint[] Legs;      // legs sheet: the 5 leg poses (old legs frames are turned into a pose by SariaLegPoses)
            public uint[] Head;      // 10 slots
            public uint[] Hood;      // ghost only: {n}ESariaHoodExtra, 4 slots, counted as head where the head is empty (SariaBodyComposite.HoodSlot)
            public uint[] Arm;       // 5 slots (8 for the fire form)
            public uint[] Yogurt;    // 7 shared tiles
        }

        /// <summary>
        /// Builds all 38 frames: water fin, body, legs, then head, yogurt and arm with
        /// the loop rule. <paramref name="yogurtVisible"/> receives only the yogurt
        /// pixels that win their spot. Both outputs must hold 38 frames.
        /// </summary>
        internal static void Compose(FormParts parts, uint[] composite, uint[] yogurtVisible)
        {
            Array.Clear(composite, 0, composite.Length);
            Array.Clear(yogurtVisible, 0, yogurtVisible.Length);
            var tileBounds = new (int Left, int Top, bool Empty)[YogurtTiles];
            for (int t = 0; t < YogurtTiles; t++)
                tileBounds[t] = FindArtBounds(parts.Yogurt, t);

            for (int f = 0; f < FrameCount; f++)
            {
                int dest = f * FramePixels;
                int headSlot = HeadSlot(f);
                if (parts.HeadFin != null)
                    DrawSlotOver(composite, dest, parts.HeadFin, headSlot);
                if (parts.Wings != null)
                    DrawSlotOver(composite, dest, parts.Wings, BodySlot(f));
                // Back of the dress, then the legs, then the front of the dress over them.
                if (parts.Back != null)
                    DrawSlotOver(composite, dest, parts.Back, BodySlot(f));
                DrawLegsOver(composite, dest, parts.Legs, LegsIdleFrame(f));
                DrawSlotOver(composite, dest, parts.Body, BodySlot(f));
                // The fire scar is part of her body: same slot as the body, under the head, arm and yogurt.
                if (parts.Scar != null)
                    DrawSlotOver(composite, dest, parts.Scar, BodySlot(f));

                GetArm(parts.Form, f, out int armSlot, out int armMoveY);
                GetYogurt(parts.Form, f, out int tile, out int yogurtLeft, out int yogurtTop);
                var bounds = tileBounds[tile];
                int yogurtShiftX = yogurtLeft - bounds.Left;
                int yogurtShiftY = yogurtTop - bounds.Top;

                int headBase = headSlot * FramePixels;
                int hoodBase = SariaBodyComposite.HoodSlot(headSlot) * FramePixels;
                int armBase = armSlot * FramePixels;
                int tileBase = tile * FramePixels;
                for (int y = 0; y < FrameHeight; y++)
                {
                    for (int x = 0; x < FrameWidth; x++)
                    {
                        uint head = parts.Head[headBase + y * FrameWidth + x];
                        // The ghost's hood counts as head where the head is empty: under the head, over the
                        // body, and over the arm by the same loop rule.
                        if ((head >> 24) == 0 && parts.Hood != null)
                            head = parts.Hood[hoodBase + y * FrameWidth + x];
                        uint arm = Sample(parts.Arm, armBase, x, y - armMoveY);
                        uint yogurt = bounds.Empty ? 0u : Sample(parts.Yogurt, tileBase, x - yogurtShiftX, y - yogurtShiftY);
                        bool hasHead = (head >> 24) != 0;
                        bool hasArm = (arm >> 24) != 0;
                        bool hasYogurt = (yogurt >> 24) != 0;

                        // Loop rule: arm+yogurt = arm, yogurt+head = yogurt, arm+head = head, all three = arm.
                        bool armWins = hasArm && (!hasHead || hasYogurt);
                        bool yogurtWins = !armWins && hasYogurt;
                        uint top;
                        if (armWins)
                            top = arm;
                        else if (yogurtWins)
                            top = yogurt;
                        else if (hasHead)
                            top = head;
                        else
                            continue;

                        int i = dest + y * FrameWidth + x;
                        composite[i] = Over(composite[i], top);
                        if (yogurtWins && !IsCupColor(yogurt))
                            yogurtVisible[i] = yogurt;
                    }
                }
            }
        }

        /// <summary>38 fire hair frames from the 10 hair slots, following the Head row.</summary>
        internal static uint[] BuildHeadRowFrames(uint[] slots)
        {
            uint[] frames = new uint[FrameCount * FramePixels];
            for (int f = 0; f < FrameCount; f++)
                Array.Copy(slots, HeadSlot(f) * FramePixels, frames, f * FramePixels, FramePixels);
            return frames;
        }

        /// <summary>Copy of the yogurt pixels with the Eating 4 colors swapped.</summary>
        internal static uint[] RecolorYogurt(uint[] yogurt)
        {
            uint[] result = new uint[yogurt.Length];
            for (int i = 0; i < yogurt.Length; i++)
            {
                uint pixel = yogurt[i];
                result[i] = pixel;
                if ((pixel >> 24) != 255)
                    continue;
                uint rgb = ((pixel & 0xFF) << 16) | (pixel & 0xFF00) | ((pixel >> 16) & 0xFF);
                foreach (var (from, to) in YogurtRecolor)
                {
                    if (rgb != from)
                        continue;
                    result[i] = 0xFF000000u | ((to >> 16) & 0xFF) | (to & 0xFF00) | ((to & 0xFF) << 16);
                    break;
                }
            }
            return result;
        }

        /// <summary>True when the sheet holds at least <paramref name="slots"/> 128x80 slots.</summary>
        internal static bool HasSlots(uint[] sheet, int width, int height, int slots)
            => sheet != null && width == FrameWidth && height >= slots * FrameHeight && sheet.Length >= slots * FramePixels;

        private static (int Left, int Top, bool Empty) FindArtBounds(uint[] sheet, int slot)
        {
            int left = FrameWidth, top = FrameHeight;
            int start = slot * FramePixels;
            for (int y = 0; y < FrameHeight; y++)
            {
                for (int x = 0; x < FrameWidth; x++)
                {
                    if ((sheet[start + y * FrameWidth + x] >> 24) == 0)
                        continue;
                    if (x < left) left = x;
                    if (y < top) top = y;
                }
            }
            return left == FrameWidth ? (0, 0, true) : (left, top, false);
        }

        private static bool IsCupColor(uint pixel)
        {
            if ((pixel >> 24) != 255)
                return false;
            uint rgb = ((pixel & 0xFF) << 16) | (pixel & 0xFF00) | ((pixel >> 16) & 0xFF);
            return Array.IndexOf(CupColors, rgb) >= 0;
        }

        private static uint Sample(uint[] sheet, int slotStart, int x, int y)
        {
            if (x < 0 || y < 0 || x >= FrameWidth || y >= FrameHeight)
                return 0u;
            return sheet[slotStart + y * FrameWidth + x];
        }

        // Draws an old legs frame (0 based) from the 5 pose legs sheet, moved the way SariaLegPoses says.
        private static void DrawLegsOver(uint[] target, int targetStart, uint[] legs, int oldFrame)
        {
            for (int i = 0; i < FramePixels; i++)
            {
                uint pixel = SariaLegPoses.Sample(legs, oldFrame, i % FrameWidth, i / FrameWidth);
                if ((pixel >> 24) != 0)
                    target[targetStart + i] = Over(target[targetStart + i], pixel);
            }
        }

        private static void DrawSlotOver(uint[] target, int targetStart, uint[] sheet, int slot)
        {
            int source = slot * FramePixels;
            for (int i = 0; i < FramePixels; i++)
            {
                uint pixel = sheet[source + i];
                if ((pixel >> 24) != 0)
                    target[targetStart + i] = Over(target[targetStart + i], pixel);
            }
        }

        // Premultiplied "source over destination".
        private static uint Over(uint destination, uint source)
        {
            uint sourceAlpha = source >> 24;
            if (sourceAlpha == 255 || (destination >> 24) == 0)
                return source;
            if (sourceAlpha == 0)
                return destination;
            uint keep = 255 - sourceAlpha;
            uint result = 0;
            for (int shift = 0; shift < 32; shift += 8)
            {
                uint channel = ((source >> shift) & 0xFF) + (((destination >> shift) & 0xFF) * keep + 127) / 255;
                result |= Math.Min(channel, 255u) << shift;
            }
            return result;
        }
    }
}
