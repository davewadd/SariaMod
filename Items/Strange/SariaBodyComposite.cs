using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Saria's body sheet with its idle frames (F1 to F4) and its sneeze and sleep
    /// frames (F13 to F36) built from the parts, the same for every form:
    /// <list type="bullet">
    /// <item>Idle: {n}ESariaBody frame N with the normal {n}ESariaHead slot N on top. The idle
    /// legs and the back of the dress (GetBack) are drawn in their own passes underneath.</item>
    /// <item>Layer order wherever the parts are built: head, body (front of the dress), legs,
    /// {n}ESariaBody2 (back of the dress, same slot as the body), wings, water fin.</item>
    /// <item>Wings: a form with an {n}ESariaWings sheet (the bug) gets the wings slot for the
    /// body's bob under the body on idle, sneeze and sleep frames, as drawn.</item>
    /// <item>Charging (F5 to F12): {n}ESariaHead and {n}ESariaBody for the frame's bob, the
    /// {n}SariaLegs frame from the charging table, the chest rows of the body mirrored, and
    /// {n}ESariaWings (only the bug has one) mirrored the same way under the body.</item>
    /// <item>Sneeze and sleep: {n}ESariaBody for the frame's bob, the {n}SariaLegs frame
    /// and the {n}ESariaHead slot from the tables below (head on top, then legs, then body).</item>
    /// <item>Walking, running, flying up and falling (F37 to F43, F98, F99): built from the
    /// {n}ESariaBody and {n}ESariaBody2 slots 5 to 12, the {n}SariaLegs slots 6 to 11 and the
    /// bug's {n}ESariaWings slot 1 (see the movement tables), then the {n}ESariaHead slot from
    /// the movement table is moved and drawn over it.</item>
    /// </list>
    /// The water form also gets the 2ESariaHeadFin slot (same slot as the head) underneath.
    /// Extras (the fin and the fire hair) follow the head's slot and move, except falling
    /// (slots 6 and 7, up 1) and running (slots 13 to 15 as drawn). Running and flying up
    /// share F41 to F43, so a sheet with extras also gets a running copy.
    /// Every other frame is copied from {n}SariaBody unchanged, so the result has the same
    /// 99 frame layout and is used everywhere the body sheet was (the body draw,
    /// charging body, masks, glows, cursed tint, rock dust, water dash afterimages
    /// and the silhouette). The fire form's normal hair sheet gets the same treatment
    /// from 3ESariaHair, using the head slots. Those frames can then be blanked on the sheets.
    /// One texture per form plus one hair texture, built once on the main thread and
    /// disposed on unload; if a sheet is missing or has an unexpected size, the
    /// original sheet (or that section of it) is used as it is.
    /// </summary>
    public class SariaBodyComposite : ILoadable
    {
        private const int FormCount = 7;
        private const int FrameWidth = 128;
        private const int FrameHeight = 80;
        private const int FramePixels = FrameWidth * FrameHeight;
        private const int IdleFrames = 4;

        // Sneeze and sleep section: F13 to F36 (sleep loops inside it). One entry per
        // frame, 1 based: the head slot ({n}ESariaHead, 12 slots) and the legs frame
        // ({n}SariaLegs, B1 to B18). The body is the frame's bob.
        private const int SneezeFirstFrame = 12;
        private static readonly int[] SneezeHeads = { 1, 2, 3, 4, 1, 2, 3, 4, 1, 6, 9, 10, 11, 12, 9, 10, 11, 12, 9, 10, 11, 2, 7, 4 };
        internal static readonly int[] SneezeLegs = { 1, 14, 7, 8, 9, 10, 11, 8, 9, 10, 11, 8, 9, 10, 11, 8, 9, 10, 11, 8, 9, 10, 17, 18 };
        private const int HeadSlots = 12;
        private const int LegFrames = SariaLegPoses.Poses;   // legs sheet slots needed (the 5 poses; see SariaLegPoses)

        // Charging section: F5 to F12. The head, body and wings (when the form has a
        // {n}ESariaWings sheet) use the frame's bob; the legs come from this table (1 based).
        // Her chest faces the other way while she charges: body rows 0 to the ChestRows
        // entry (64x40 rows, so twice that plus one at full size) are mirrored in place, and the
        // wings are mirrored the same way, which flips them and moves them right 14.
        private const int ChargingFirstFrame = 4;
        internal static readonly int[] ChargingLegs = { 1, 14, 7, 8, 9, 8, 11, 8 };
        private static readonly int[] ChargingChestRows = { 18, 19, 20, 19, 18, 19, 20, 19 };
        private const int ChargingMirror = 141;   // full size: a pixel at x comes from 141 - x

        // Walking (F37 to F40), running and flying up (F41 to F43) and falling (F98, F99).
        // The frame is built from the parts, then the head is drawn over it.
        // One entry per frame: the frame (0 based), the head slot (1 based) and how far that
        // slot is moved right and down from where it sits on the head sheet, in 64x40 pixels.
        internal static readonly int[] MoveFrames = { 36, 37, 38, 39, 40, 41, 42, 97, 98 };
        private static readonly int[] MoveHeads = { 1, 2, 3, 4, 2, 3, 4, 12, 10 };
        private static readonly int[] MoveRight = { 0, 0, 0, 1, 2, 2, 2, 1, 1 };
        private static readonly int[] MoveDown = { 0, 1, -1, 1, 1, -1, 0, 1, 1 };
        private const int FirstRunningMove = 4;   // F41 to F43
        private const int FirstFallingMove = 7;   // F98, F99

        // The parts for those frames, one entry per MoveFrames entry: the {n}ESariaBody and
        // {n}ESariaBody2 slot (1 based; walking 5 to 8, running 9 and 10, falling 11 and 12), the
        // {n}SariaLegs slot (1 based; walking 6 to 9, running 10, falling 11), how far the body,
        // body2 and legs are moved down, and how far the bug's wings (slot 1) are moved right and
        // down. Moves are full size pixels; a negative down moves it up.
        private static readonly int[] MoveBodySlots = { 5, 6, 7, 8, 10, 9, 10, 11, 12 };
        internal static readonly int[] MoveLegSlots = { 6, 7, 8, 9, 10, 10, 10, 11, 11 };
        internal static readonly int[] MovePartsDown = { 0, 0, 0, 0, 2, 0, 0, 0, 0 };
        private static readonly int[] MoveWingsRight = { 0, 0, 0, 2, 2, 2, 2, 2, 2 };
        private static readonly int[] MoveWingsDown = { 0, 4, 2, 4, -4, -8, -8, 2, 2 };
        private const int MoveWingsSlot = 0;
        private const int MoveBodySlotCount = 12;
        private const int MoveLegSlotCount = SariaLegPoses.Slots;

        // Extras (the fire hair and the water fin) follow the head's slot and move, except:
        // falling uses slots 6 and 7 moved up 1, and running uses slots 13 to 15 as drawn.
        private static readonly int[] FallingExtras = { 6, 7 };
        private static readonly int[] RunningExtras = { 13, 14, 15 };
        private const int ExtrasSlots = 15;

        private const int WaterTransform = 1;
        private const string StrangePath = "SariaMod/Items/Strange/";

        // The zora's back of the dress (2ESariaBody2) is used like every other form's, but drawn at this opacity
        // (0 = fully see-through). Its sheet is unchanged.
        private const float ZoraBackOpacity = 0f;

        /// <summary>
        /// How see-through a form's back of the dress ({n}ESariaBody2) is drawn: 1 for every form but the zora.
        /// Used by the idle back pass, the built body frames and the eating frames.
        /// </summary>
        internal static float BackOpacity(int transform) => transform == WaterTransform ? ZoraBackOpacity : 1f;

        // The back of the dress pixels at the form's opacity.
        private static void FadeBack(Color[] back, int transform)
        {
            float opacity = BackOpacity(transform);
            if (back == null || opacity >= 1f)
                return;
            for (int i = 0; i < back.Length; i++)
                back[i] *= opacity;
        }

        // The zora's over the shoulder tunic (2ESariaTunicExtra): part of the body layer. Slots 1 to 12 match
        // 2ESariaBody and are laid over the body slot wherever they have art, so they go everywhere that body slot
        // does. Slots 13 to 26 are the attack F44 to F57, laid over the body sheet's attack frames.
        // Facing left uses 2ESariaTunicExtraLeft (stored the way it looks facing left), in its own left body sheets:
        // it is mirrored before it is laid on, since the body sheet is drawn flipped facing left.
        internal const string TunicExtraName = "ESariaTunicExtra";
        internal const string TunicExtraLeftName = "ESariaTunicExtraLeft";
        private const int AttackTunicFirstSlot = 12;   // slot 13

        // The zora's attack visuals ({n}ESariaAttackVisuals, 14 slots, F44 to F57): drawn over the attack body and its
        // tunic, under the head. The other forms have theirs drawn into their body sheet.
        private const string AttackVisualsName = "ESariaAttackVisuals";

        /// <summary>Lays the zora's tunic for that side over its body slots (in place). Other forms are left as they are.</summary>
        internal static void AddTunic(Color[] body, int transform, bool left = false)
        {
            Color[] tunic = body == null ? null : ReadTunic(transform, left);
            if (tunic == null)
                return;
            for (int i = 0; i < body.Length && i < tunic.Length; i++)
                if (tunic[i].A != 0)
                    body[i] = tunic[i];
        }

        // The zora's tunic for that side the way its body sheet holds it (the left one mirrored), or null.
        private static Color[] ReadTunic(int transform, bool left)
        {
            if (transform != WaterTransform)
                return null;
            Color[] tunic = ReadPart($"{StrangePath}{transform + 1}SariaAnimations/{transform + 1}{(left ? TunicExtraLeftName : TunicExtraName)}");
            if (tunic == null || !left)
                return tunic;
            var mirrored = new Color[tunic.Length];
            for (int i = 0; i < tunic.Length; i++)
            {
                int x = i % FrameWidth;
                mirrored[i] = tunic[i - x + FrameWidth - 1 - x];
            }
            return mirrored;
        }

        // Charging with a left tunic: her chest turns the other way, so above a cut 4 lower than the body's chest cut
        // the tunic comes from the opposite side, where the mirrored chest puts it (that side's sheet tunic mirrored at
        // 141, the same as the chest); below it, the side's own tunic as it is. The body is cut and mirrored as usual.
        private const int ChargingTunicCutDown = 4;

        private sealed class ChargingTunic
        {
            public Color[] Body;    // the body without a tunic
            public Color[] Own;     // this side's tunic, as its sheet holds it
            public Color[] Other;   // the opposite side's tunic, as its sheet holds it
        }

        // True for a form with its own left tunic, which gets left body sheets.
        private static bool HasLeftTunic(int transform)
            => transform == WaterTransform
                && ModContent.HasAsset($"{StrangePath}{transform + 1}SariaAnimations/{transform + 1}{TunicExtraLeftName}");

        // The ghost's hood ({n}ESariaHoodExtra, 4 slots): drawn under the head and over the body wherever the head
        // is, with the head's move, but it never turns with the head: each head slot takes the hood slot (0 based)
        // below, the same pairing the hood was first drawn with (head slots 9 to 12 used hood 3, 2, 1, 4).
        internal const string HoodExtraName = "ESariaHoodExtra";
        private static readonly int[] HoodSlotForHead = { 0, 1, 2, 3, 0, 1, 2, 3, 2, 1, 0, 3 };

        /// <summary>The hood slot (0 based) for a head slot (0 based).</summary>
        internal static int HoodSlot(int headSlot)
            => headSlot >= 0 && headSlot < HoodSlotForHead.Length ? HoodSlotForHead[headSlot] : headSlot % IdleFrames;

        // The attack F44 to F57, one table per form (forms without one keep their sheet's frames as drawn): the body
        // sheet holds the hand drawn frames with the head (and the ghost's hood) cut out and the attack arm laid in,
        // and the head is built back in at the very front, as for every other frame, with the hood under it and over
        // the body. One entry per frame: head slot (0 based), how far it is moved right and down (full size),
        // then the hood slot (0 based; the ghost's slot 5 is F47's own hood), whether it is mirrored (1), and how far
        // it is moved right and down (forms without a hood leave these 0). Found by matching the parts to each form's
        // hand drawn frames.
        private const int AttackFirstFrame = 43;   // F44
        private static readonly int[] NormalAttackParts =
        {
            0, -4, 2,    0, 0, 0, 0,      // F44
            0, -12, 0,   0, 0, 0, 0,      // F45
            0, -14, -4,  0, 0, 0, 0,      // F46
            0, -10, 0,   0, 0, 0, 0,      // F47
            8, -8, 0,    0, 0, 0, 0,      // F48
            8, 0, 4,     0, 0, 0, 0,      // F49
            8, 6, 2,     0, 0, 0, 0,      // F50
            0, 10, 2,    0, 0, 0, 0,      // F51
            0, 12, -2,   0, 0, 0, 0,      // F52
            0, 10, -4,   0, 0, 0, 0,      // F53
            0, 8, -4,    0, 0, 0, 0,      // F54
            0, 6, -4,    0, 0, 0, 0,      // F55
            0, 4, -2,    0, 0, 0, 0,      // F56
            0, 2, 2,     0, 0, 0, 0,      // F57
        };
        private static readonly int[] GemAttackParts =
        {
            0, -4, 2,    0, 0, 0, 0,      // F44
            0, -12, 0,   0, 0, 0, 0,      // F45
            0, -14, -4,  0, 0, 0, 0,      // F46
            0, -10, 0,   0, 0, 0, 0,      // F47
            8, -8, 0,    0, 0, 0, 0,      // F48
            8, 0, 4,     0, 0, 0, 0,      // F49
            8, 6, 2,     0, 0, 0, 0,      // F50
            0, 10, 2,    0, 0, 0, 0,      // F51
            0, 12, -2,   0, 0, 0, 0,      // F52
            0, 10, -4,   0, 0, 0, 0,      // F53
            0, 8, -4,    0, 0, 0, 0,      // F54
            0, 6, -4,    0, 0, 0, 0,      // F55
            0, 4, -2,    0, 0, 0, 0,      // F56
            0, 2, 2,     0, 0, 0, 0,      // F57
        };
        private static readonly int[] WaterAttackParts =
        {
            0, -4, 2,    0, 0, 0, 0,      // F44
            0, -12, 0,   0, 0, 0, 0,      // F45
            0, -14, -4,  0, 0, 0, 0,      // F46
            0, -10, 0,   0, 0, 0, 0,      // F47
            8, -8, 0,    0, 0, 0, 0,      // F48
            8, 0, 4,     0, 0, 0, 0,      // F49
            8, 6, 2,     0, 0, 0, 0,      // F50
            0, 10, 2,    0, 0, 0, 0,      // F51
            0, 12, -2,   0, 0, 0, 0,      // F52
            0, 10, -4,   0, 0, 0, 0,      // F53
            0, 8, -4,    0, 0, 0, 0,      // F54
            0, 6, -4,    0, 0, 0, 0,      // F55
            0, 4, -2,    0, 0, 0, 0,      // F56
            0, 2, 2,     0, 0, 0, 0,      // F57
        };
        private static readonly int[] FireAttackParts =
        {
            0, -4, 2,    0, 0, 0, 0,      // F44
            0, -12, 0,   0, 0, 0, 0,      // F45
            0, -14, -4,  0, 0, 0, 0,      // F46
            0, -10, 0,   0, 0, 0, 0,      // F47
            8, -8, 0,    0, 0, 0, 0,      // F48
            8, 0, 4,     0, 0, 0, 0,      // F49
            8, 6, 2,     0, 0, 0, 0,      // F50
            0, 10, 2,    0, 0, 0, 0,      // F51
            0, 12, -2,   0, 0, 0, 0,      // F52
            0, 10, -4,   0, 0, 0, 0,      // F53
            0, 8, -4,    0, 0, 0, 0,      // F54
            0, 6, -4,    0, 0, 0, 0,      // F55
            0, 4, -2,    0, 0, 0, 0,      // F56
            0, 2, 2,     0, 0, 0, 0,      // F57
        };
        private static readonly int[] ElectricAttackParts =
        {
            0, -4, 2,    0, 0, 0, 0,      // F44
            0, -12, 0,   0, 0, 0, 0,      // F45
            0, -14, -4,  0, 0, 0, 0,      // F46
            0, -10, 0,   0, 0, 0, 0,      // F47
            8, -8, 0,    0, 0, 0, 0,      // F48
            8, 0, 4,     0, 0, 0, 0,      // F49
            8, 6, 2,     0, 0, 0, 0,      // F50
            0, 10, 2,    0, 0, 0, 0,      // F51
            0, 12, -2,   0, 0, 0, 0,      // F52
            0, 10, -4,   0, 0, 0, 0,      // F53
            0, 8, -4,    0, 0, 0, 0,      // F54
            0, 6, -4,    0, 0, 0, 0,      // F55
            0, 4, -2,    0, 0, 0, 0,      // F56
            0, 2, 2,     0, 0, 0, 0,      // F57
        };
        private static readonly int[] BugAttackParts =
        {
            0, -4, 2,    0, 0, 0, 0,      // F44
            1, -12, -2,  0, 0, 0, 0,      // F45
            2, -14, -8,  0, 0, 0, 0,      // F46
            0, -10, 0,   0, 0, 0, 0,      // F47
            11, -8, 2,   0, 0, 0, 0,      // F48
            8, 0, 4,     0, 0, 0, 0,      // F49
            9, 6, 4,     0, 0, 0, 0,      // F50
            3, 10, 0,    0, 0, 0, 0,      // F51
            2, 12, -6,   0, 0, 0, 0,      // F52
            1, 10, -6,   0, 0, 0, 0,      // F53
            2, 8, -8,    0, 0, 0, 0,      // F54
            3, 6, -6,    0, 0, 0, 0,      // F55
            2, 4, -6,    0, 0, 0, 0,      // F56
            1, 2, 0,     0, 0, 0, 0,      // F57
        };
        private static readonly int[] GhostAttackParts =
        {
            0, -4, 2,    0, 1, 10, 2,     // F44
            1, -12, -2,  1, 1, 2, -2,     // F45
            2, -14, -8,  0, 1, 0, -4,     // F46
            1, -10, -2,  4, 0, -10, -2,   // F47
            9, -8, 2,    3, 0, -8, 2,     // F48
            8, 0, 4,     0, 0, 0, 8,      // F49
            11, 6, 4,    1, 0, 6, 4,      // F50
            3, 10, 0,    3, 0, 10, 0,     // F51
            0, 12, -2,   0, 0, 12, -2,    // F52
            1, 10, -6,   1, 0, 10, -6,    // F53
            2, 8, -8,    0, 0, 8, -4,     // F54
            3, 6, -6,    3, 1, 20, -6,    // F55
            1, 4, -4,    1, 1, 18, -4,    // F56
            0, 2, 2,     0, 1, 16, 2,     // F57
        };
        private const int AttackEntry = 7;

        // Each form's table (by transform), null where the form's attack frames are still drawn whole.
        private static readonly int[][] AttackPartsByForm =
            { NormalAttackParts, WaterAttackParts, FireAttackParts, ElectricAttackParts, GemAttackParts, BugAttackParts, GhostAttackParts };

        private static int[] AttackParts(int transform)
            => transform >= 0 && transform < AttackPartsByForm.Length ? AttackPartsByForm[transform] : null;

        // Draws the head at the very front of the attack frames, with the hood under the head and over the frame.
        // A form with its attack tunic and visuals in their own sheets has them between the two: visuals, then tunic.
        private static void BuildAttackFrames(Color[] pixels, int[] parts, Color[] head, Color[] hood, Color[] tunic, Color[] visuals)
        {
            int frames = parts.Length / AttackEntry;
            for (int k = 0; k < frames; k++)
            {
                int target = (AttackFirstFrame + k) * FramePixels;
                if (target + FramePixels > pixels.Length)
                    return;
                int e = k * AttackEntry;
                int headSlot = parts[e], headDx = parts[e + 1], headDy = parts[e + 2];
                int hoodSlot = parts[e + 3], hoodDx = parts[e + 5], hoodDy = parts[e + 6];
                bool hoodMirrored = parts[e + 4] == 1;
                for (int y = 0; y < FrameHeight; y++)
                {
                    for (int x = 0; x < FrameWidth; x++)
                    {
                        int i = target + y * FrameWidth + x;
                        Color pixel = Sample(head, headSlot, x - headDx, y - headDy);
                        if (pixel.A == 0 && hood != null)
                        {
                            int hx = x - hoodDx;
                            pixel = Sample(hood, hoodSlot, hoodMirrored ? FrameWidth - 1 - hx : hx, y - hoodDy);
                        }
                        if (pixel.A == 0) pixel = Sample(visuals, k, x, y);
                        if (pixel.A == 0) pixel = Sample(tunic, AttackTunicFirstSlot + k, x, y);
                        if (pixel.A != 0)
                            pixels[i] = pixel;
                    }
                }
            }
        }
        // The fire hair: 3ESariaHair holds the 15 hair slots (the 12 head slots and the 3 running slots), then
        // the hand drawn attack hair F44 to F57 as slots 16 to 29.
        private const string FireHairPartsPath = StrangePath + "3SariaAnimations/3ESariaHair";
        private const int FireHairFrames = 99;
        private const int FireHairFirstAttackFrame = 43;   // F44
        private const int FireHairAttackCount = 14;        // F44 to F57
        private const int FireHairSlots = 29;

        private static readonly Texture2D[] _bodies = new Texture2D[FormCount];
        private static readonly Texture2D[] _runningBodies = new Texture2D[FormCount];
        // Facing left, only for a form with its own left tunic (the zora); null otherwise.
        private static readonly Texture2D[] _leftBodies = new Texture2D[FormCount];
        private static readonly Texture2D[] _leftRunningBodies = new Texture2D[FormCount];
        private static readonly bool[] _attempted = new bool[FormCount];
        private static Texture2D _fireHair;
        private static Texture2D _runningFireHair;
        private static bool _fireHairAttempted;
        private static readonly Texture2D[] _backs = new Texture2D[FormCount];
        private static readonly bool[] _backAttempted = new bool[FormCount];

        public void Load(Mod mod) { }

        public void Unload()
        {
            Texture2D[] bodies = (Texture2D[])_bodies.Clone();
            Texture2D[] runningBodies = (Texture2D[])_runningBodies.Clone();
            Texture2D[] leftBodies = (Texture2D[])_leftBodies.Clone();
            Texture2D[] leftRunningBodies = (Texture2D[])_leftRunningBodies.Clone();
            Array.Clear(_leftBodies, 0, _leftBodies.Length);
            Array.Clear(_leftRunningBodies, 0, _leftRunningBodies.Length);
            Texture2D fireHair = _fireHair;
            Texture2D runningFireHair = _runningFireHair;
            Texture2D[] backs = (Texture2D[])_backs.Clone();
            Array.Clear(_backs, 0, _backs.Length);
            Array.Clear(_backAttempted, 0, _backAttempted.Length);
            Array.Clear(_bodies, 0, _bodies.Length);
            Array.Clear(_runningBodies, 0, _runningBodies.Length);
            Array.Clear(_attempted, 0, _attempted.Length);
            Array.Clear(_headLayers, 0, _headLayers.Length);
            Array.Clear(_headLayerAttempted, 0, _headLayerAttempted.Length);
            _fireHair = null;
            _runningFireHair = null;
            _fireHairAttempted = false;
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D body in bodies)
                    body?.Dispose();
                foreach (Texture2D body in runningBodies)
                    body?.Dispose();
                foreach (Texture2D body in leftBodies)
                    body?.Dispose();
                foreach (Texture2D body in leftRunningBodies)
                    body?.Dispose();
                fireHair?.Dispose();
                runningFireHair?.Dispose();
                foreach (Texture2D back in backs)
                    back?.Dispose();
            });
        }

        /// <summary>
        /// The back of the dress ({n}ESariaBody2) for the idle frames, in the body sheet's
        /// 99 frame layout: F1 to F4 hold the slot for their bob, every other frame is empty
        /// (sneeze, sleep and charging already have the back built into the body). Drawn in its
        /// own pass under the idle legs, which are under the body. Null for a form without one.
        /// </summary>
        internal static Texture2D GetBack(int transform)
        {
            if (transform < 0 || transform >= FormCount)
                return null;
            if (_backAttempted[transform])
                return _backs[transform];
            _backAttempted[transform] = true;
            int formNumber = transform + 1;
            string dir = $"{StrangePath}{formNumber}SariaAnimations/{formNumber}";
            Texture2D sheet = RequestSheet(dir + "SariaBody");
            Color[] back = ReadPart(dir + "ESariaBody2");
            if (sheet == null || back == null)
                return null;
            FadeBack(back, transform);
            var pixels = new Color[sheet.Width * sheet.Height];
            for (int frame = 0; frame < IdleFrames; frame++)
                CopySlot(pixels, frame, back, frame, 0, 0);
            var texture = new Texture2D(sheet.GraphicsDevice, sheet.Width, sheet.Height);
            texture.SetData(pixels);
            _backs[transform] = texture;
            return texture;
        }

        /// <summary>
        /// True while Saria plays F41 to F43 as running rather than flying up: moving sideways
        /// at 4 or more without falling fast, the same check her animation uses to pick running.
        /// </summary>
        internal static bool UsesRunningExtras(Projectile projectile)
            => projectile != null && Math.Abs(projectile.velocity.X) >= 4f && projectile.velocity.Y < 4f;

        /// <summary>The form's body sheet with its built frames, picking the running extras and the side she faces for this projectile.</summary>
        internal static Texture2D GetBody(int transform, Projectile projectile)
            => GetBody(transform, projectile, projectile != null && projectile.spriteDirection == -1);

        /// <summary>The same, for a given side (an afterimage keeps the side it was made facing).</summary>
        internal static Texture2D GetBody(int transform, Projectile projectile, bool left)
            => GetBody(transform, UsesRunningExtras(projectile) || transform == WaterTransform && IsFloatingWalk(projectile), left);

        /// <summary>
        /// True while the water form floats in deep water at walking speed: the water swaps her walk to F41 to F43
        /// (Saria.ApplySubmergedWalkingFrame), which then use the running fin. Built only from what every client
        /// sees (in water to the shoulders, on F41 to F43, walking speed, not rising), so it looks the same in multiplayer.
        /// </summary>
        private static bool IsFloatingWalk(Projectile projectile)
            => projectile?.ModProjectile is Saria saria && projectile.wet
                && projectile.frame >= 40 && projectile.frame <= 42
                && Math.Abs(projectile.velocity.X) > 0.25f && Math.Abs(projectile.velocity.X) < 4f
                && projectile.velocity.Y >= -1f && projectile.velocity.Y < 4f
                && saria.IsSubmergedToShoulders();

        /// <summary>The form's body sheet with the idle, charging, sneeze, sleep, walking, running, flying up and falling frames built from the parts.</summary>
        /// Facing left, a form with its own left tunic gets its left sheets; every other form uses the same sheet both ways.
        internal static Texture2D GetBody(int transform, bool running = false, bool left = false)
        {
            if (transform < 0 || transform >= FormCount)
                return null;
            int formNumber = transform + 1;
            string dir = $"{StrangePath}{formNumber}SariaAnimations/{formNumber}";
            Texture2D sheet = RequestSheet(dir + "SariaBody");
            if (sheet == null)
                return null;
            if (!_attempted[transform])
            {
                _attempted[transform] = true;
                Color[] head = ReadPart(dir + "ESariaHead");
                Color[] legs = ReadPart(dir + "SariaLegs");
                Color[] plainBody = ReadPart(dir + "ESariaBody");
                Color[] body = plainBody == null ? null : (Color[])plainBody.Clone();
                AddTunic(body, transform);
                Color[] fin = transform == WaterTransform ? ReadPart(dir + "ESariaHeadFin") : null;
                Color[] wings = ReadPart(dir + "ESariaWings");
                Color[] back = ReadPart(dir + "ESariaBody2");
                FadeBack(back, transform);
                Color[] hood = ReadPart(dir + HoodExtraName);
                bool needsFin = transform == WaterTransform;
                int[] attackParts = AttackParts(transform);
                // A form with a left tunic charges with the tunic from both sides (ChargingTunic).
                bool hasLeftTunic = plainBody != null && HasLeftTunic(transform);
                ChargingTunic rightCharging = null, leftCharging = null;
                Color[] rightTunic = ReadTunic(transform, false), leftTunic = null;
                Color[] attackVisuals = ReadPart(dir + AttackVisualsName);
                if (hasLeftTunic)
                {
                    leftTunic = ReadTunic(transform, true);
                    rightCharging = new ChargingTunic { Body = plainBody, Own = rightTunic, Other = leftTunic };
                    leftCharging = new ChargingTunic { Body = plainBody, Own = leftTunic, Other = rightTunic };
                }
                _bodies[transform] = BuildFrames(sheet, head, legs, body, fin, needsFin, running: false, wings: wings, back: back, hood: hood,
                    attackParts: attackParts, chargingTunic: rightCharging, attackTunic: rightTunic, attackVisuals: attackVisuals);
                // Only a sheet with extras looks different while running.
                if (fin != null && Slots(fin) >= ExtrasSlots)
                    _runningBodies[transform] = BuildFrames(sheet, head, legs, body, fin, needsFin, running: true, wings: wings, back: back, hood: hood,
                        attackParts: attackParts, chargingTunic: rightCharging, attackTunic: rightTunic, attackVisuals: attackVisuals);
                // The same sheets with the left tunic, for facing left.
                if (hasLeftTunic)
                {
                    Color[] leftBody = (Color[])plainBody.Clone();
                    AddTunic(leftBody, transform, left: true);
                    _leftBodies[transform] = BuildFrames(sheet, head, legs, leftBody, fin, needsFin, running: false, wings: wings, back: back, hood: hood,
                        attackParts: attackParts, chargingTunic: leftCharging, attackTunic: leftTunic, attackVisuals: attackVisuals);
                    if (fin != null && Slots(fin) >= ExtrasSlots)
                        _leftRunningBodies[transform] = BuildFrames(sheet, head, legs, leftBody, fin, needsFin, running: true, wings: wings, back: back,
                            hood: hood, attackParts: attackParts, chargingTunic: leftCharging, attackTunic: leftTunic, attackVisuals: attackVisuals);
                }
            }
            if (left && _leftBodies[transform] != null)
            {
                if (running && _leftRunningBodies[transform] != null)
                    return _leftRunningBodies[transform];
                return _leftBodies[transform];
            }
            if (running && _runningBodies[transform] != null)
                return _runningBodies[transform];
            return _bodies[transform] ?? sheet;
        }

        /// <summary>The fire form's normal hair sheet with its built frames, picking the running hair for this projectile.</summary>
        internal static Texture2D GetFireHair(Projectile projectile)
            => GetFireHair(UsesRunningExtras(projectile));

        /// <summary>
        /// The fire form's normal hair sheet (99 frames), built from 3ESariaHair alone: the idle, sneeze,
        /// sleep and movement frames from the head slots, and the attack frames F44 to F57 from slots 16 to 29.
        /// </summary>
        internal static Texture2D GetFireHair(bool running = false)
        {
            if (!_fireHairAttempted)
            {
                _fireHairAttempted = true;
                Color[] hair = ReadPart(FireHairPartsPath);
                if (hair != null && Slots(hair) >= FireHairSlots)
                {
                    _fireHair = BuildFrames(Main.graphics.GraphicsDevice, FireHairAttackFrames(hair), hair, null, null, null, false,
                        running: false, extrasOnly: true);
                    _runningFireHair = BuildFrames(Main.graphics.GraphicsDevice, FireHairAttackFrames(hair), hair, null, null, null, false,
                        running: true, extrasOnly: true);
                }
            }
            if (running && _runningFireHair != null)
                return _runningFireHair;
            return _fireHair;
        }

        // 99 empty frames with the attack hair (slots 16 to 29) on F44 to F57; the build fills in the rest.
        private static Color[] FireHairAttackFrames(Color[] hair)
        {
            var pixels = new Color[FireHairFrames * FramePixels];
            Array.Copy(hair, ExtrasSlots * FramePixels, pixels, FireHairFirstAttackFrame * FramePixels,
                FireHairAttackCount * FramePixels);
            return pixels;
        }

        private static readonly Color[][] _headLayers = new Color[FormCount][];
        private static readonly bool[] _headLayerAttempted = new bool[FormCount];

        /// <summary>
        /// Only the head pixels the parts put on each built frame (idle, sneeze and sleep,
        /// walking, running, flying up and falling), in the body sheet's 99 frame layout, with the
        /// ghost's hood (where the head is empty) counted as head, so it shows over the arm too.
        /// Frames that keep their hand drawn head are left empty. Null if the parts are missing.
        /// </summary>
        internal static Color[] GetHeadLayer(int transform)
        {
            if (transform < 0 || transform >= FormCount)
                return null;
            if (_headLayerAttempted[transform])
                return _headLayers[transform];
            _headLayerAttempted[transform] = true;
            int formNumber = transform + 1;
            string dir = $"{StrangePath}{formNumber}SariaAnimations/{formNumber}";
            Texture2D sheet = RequestSheet(dir + "SariaBody");
            Color[] head = ReadPart(dir + "ESariaHead");
            if (sheet == null || head == null || Slots(head) < HeadSlots)
                return null;
            Color[] hood = ReadPart(dir + HoodExtraName);
            var layer = new Color[sheet.Width * sheet.Height];
            for (int frame = 0; frame < IdleFrames; frame++)
                CopyHead(layer, frame, head, hood, frame, 0, 0);
            for (int k = 0; k < SneezeHeads.Length; k++)
                CopyHead(layer, SneezeFirstFrame + k, head, hood, SneezeHeads[k] - 1, 0, 0);
            for (int k = 0; k < ChargingLegs.Length; k++)
                CopyHead(layer, ChargingFirstFrame + k, head, hood, (ChargingFirstFrame + k) % IdleFrames, 0, 0);
            for (int k = 0; k < MoveFrames.Length; k++)
                CopyHead(layer, MoveFrames[k], head, hood, MoveHeads[k] - 1, MoveRight[k] * 2, MoveDown[k] * 2);
            _headLayers[transform] = layer;
            return layer;
        }

        // The head slot moved, with the hood (when there is one) under it.
        private static void CopyHead(Color[] layer, int frame, Color[] head, Color[] hood, int slot, int dx, int dy)
        {
            CopySlot(layer, frame, head, slot, dx, dy);
            if (hood == null)
                return;
            int target = frame * FramePixels, hoodSlot = HoodSlot(slot);
            if (target + FramePixels > layer.Length)
                return;
            for (int y = 0; y < FrameHeight; y++)
                for (int x = 0; x < FrameWidth; x++)
                {
                    int i = target + y * FrameWidth + x;
                    if (layer[i].A == 0)
                        layer[i] = Sample(hood, hoodSlot, x - dx, y - dy);
                }
        }

        private static void CopySlot(Color[] layer, int frame, Color[] part, int slot, int dx, int dy)
        {
            int target = frame * FramePixels;
            if (target + FramePixels > layer.Length)
                return;
            for (int y = 0; y < FrameHeight; y++)
                for (int x = 0; x < FrameWidth; x++)
                    layer[target + y * FrameWidth + x] = Sample(part, slot, x - dx, y - dy);
        }

        /// <summary>Builds every form's body and the fire hair now, instead of on first draw.</summary>
        internal static void PreloadAll()
        {
            for (int transform = 0; transform < FormCount; transform++)
            {
                GetBody(transform);
                GetBack(transform);
            }
            GetFireHair();
        }

        // Copies the sheet and rebuilds the idle frames, then the sneeze and sleep frames
        // when the parts have enough slots for them. Layers are listed top first (head,
        // legs, body, bottom); each pixel takes the first layer that has art there.
        // The head and bottom use the head slot, the body uses the frame's bob.
        // With extrasOnly, "head" is an extras sheet (the fire hair) and its movement frames use the extras rows.
        private static Texture2D BuildFrames(Texture2D sheet, Color[] head, Color[] legs, Color[] body, Color[] bottom, bool needsBottom,
            bool running, bool extrasOnly = false, Color[] wings = null, Color[] back = null, Color[] hood = null, int[] attackParts = null,
            ChargingTunic chargingTunic = null, Color[] attackTunic = null, Color[] attackVisuals = null)
        {
            if (sheet.Width != FrameWidth)
                return null;
            Color[] pixels = new Color[sheet.Width * sheet.Height];
            sheet.GetData(pixels);
            return BuildFrames(sheet.GraphicsDevice, pixels, head, legs, body, bottom, needsBottom, running, extrasOnly, wings, back, hood,
                attackParts, chargingTunic, attackTunic, attackVisuals);
        }

        // The same, starting from frames already in memory (pixels is filled in place, 128 wide).
        private static Texture2D BuildFrames(GraphicsDevice device, Color[] pixels, Color[] head, Color[] legs, Color[] body, Color[] bottom,
            bool needsBottom, bool running, bool extrasOnly = false, Color[] wings = null, Color[] back = null, Color[] hood = null,
            int[] attackParts = null, ChargingTunic chargingTunic = null, Color[] attackTunic = null, Color[] attackVisuals = null)
        {
            int sheetHeight = pixels.Length / FrameWidth;
            if (sheetHeight < IdleFrames * FrameHeight || head == null || (needsBottom && bottom == null))
                return null;
            for (int frame = 0; frame < IdleFrames; frame++)
                BuildFrame(pixels, frame, head, frame, null, -1, body, frame, bottom, overSheet: false, wings, hood: hood);

            bool hasSneezeParts = sheetHeight >= (SneezeFirstFrame + SneezeHeads.Length) * FrameHeight
                && Slots(head) >= HeadSlots
                && (bottom == null || Slots(bottom) >= HeadSlots)
                && (body == null || legs != null && Slots(legs) >= LegFrames);
            if (hasSneezeParts)
            {
                for (int k = 0; k < SneezeHeads.Length; k++)
                {
                    int frame = SneezeFirstFrame + k;
                    // Drawn over the sheet's own frame: where the parts are empty, the sheet shows.
                    BuildFrame(pixels, frame, head, SneezeHeads[k] - 1, body == null ? null : legs, SneezeLegs[k] - 1,
                        body, frame % IdleFrames, bottom, overSheet: true, wings, back, hood);
                }
            }

            bool hasChargingParts = sheetHeight >= (ChargingFirstFrame + ChargingLegs.Length) * FrameHeight
                && (extrasOnly || body != null && legs != null && Slots(legs) >= LegFrames);
            if (hasChargingParts)
            {
                for (int k = 0; k < ChargingLegs.Length; k++)
                    BuildChargingFrame(pixels, ChargingFirstFrame + k, head, body == null ? null : legs, ChargingLegs[k] - 1,
                        body, wings, bottom, (ChargingChestRows[k] + 1) * 2, back, hood, chargingTunic);
            }

            bool hasMovementParts = !extrasOnly && body != null && back != null && legs != null
                && Slots(body) >= MoveBodySlotCount && Slots(back) >= MoveBodySlotCount && Slots(legs) >= MoveLegSlotCount;
            if (hasMovementParts)
                BuildMovementBodies(pixels, legs, body, back, wings);

            if (Slots(head) >= HeadSlots)
            {
                if (extrasOnly)
                    BuildMovementFrames(pixels, null, head, running, replaceWithExtras: true);
                else
                    BuildMovementFrames(pixels, head, bottom, running, replaceWithExtras: false, hood);
            }

            if (attackParts != null && !extrasOnly && Slots(head) >= HeadSlots)
                BuildAttackFrames(pixels, attackParts, head, hood, attackTunic, attackVisuals);

            var texture = new Texture2D(device, FrameWidth, sheetHeight);
            texture.SetData(pixels);
            return texture;
        }

        // Layers top first: head, hood (only the ghost, see HoodSlot), body (the front of the dress), legs, back
        // (the back of the dress, {n}ESariaBody2, same slot as the body), wings (only the bug, same slot), bottom.
        // Idle frames pass no legs and no back: those are drawn in their own passes under the body.
        private static void BuildFrame(Color[] pixels, int frame, Color[] head, int headSlot, Color[] legs, int legsFrame,
            Color[] body, int bodySlot, Color[] bottom, bool overSheet, Color[] wings = null, Color[] back = null, Color[] hood = null)
        {
            int target = frame * FramePixels;
            int hoodSlot = HoodSlot(headSlot);
            for (int i = 0; i < FramePixels; i++)
            {
                Color pixel = head[headSlot * FramePixels + i];
                if (pixel.A == 0 && hood != null) pixel = Sample(hood, hoodSlot, i % FrameWidth, i / FrameWidth);
                if (pixel.A == 0 && body != null) pixel = body[bodySlot * FramePixels + i];
                if (pixel.A == 0 && legs != null) pixel = SariaLegPoses.Sample(legs, legsFrame, i % FrameWidth, i / FrameWidth);
                if (pixel.A == 0 && body != null && back != null && bodySlot < Slots(back)) pixel = back[bodySlot * FramePixels + i];
                if (pixel.A == 0 && body != null && wings != null && bodySlot < Slots(wings)) pixel = wings[bodySlot * FramePixels + i];
                if (pixel.A == 0 && bottom != null) pixel = bottom[headSlot * FramePixels + i];
                if (pixel.A == 0 && overSheet)
                    continue;
                pixels[target + i] = pixel;
            }
        }

        // Charging: layers top first are the head, legs, body (chest rows mirrored), wings
        // (mirrored), then the bottom extra (the water fin). Head, body, wings and fin use the
        // frame's bob. The frame is replaced, since the sheet's charging frames are blank.
        // For an extras sheet (the fire hair) "head" is the hair and it follows the head slot.
        private static void BuildChargingFrame(Color[] pixels, int frame, Color[] head, Color[] legs, int legsFrame,
            Color[] body, Color[] wings, Color[] bottom, int chestEnd, Color[] back = null, Color[] hood = null, ChargingTunic tunic = null)
        {
            int target = frame * FramePixels;
            if (target + FramePixels > pixels.Length)
                return;
            int slot = frame % IdleFrames;
            int tunicEnd = chestEnd + ChargingTunicCutDown;
            for (int y = 0; y < FrameHeight; y++)
            {
                for (int x = 0; x < FrameWidth; x++)
                {
                    Color pixel = Sample(head, slot, x, y);
                    if (pixel.A == 0 && hood != null) pixel = Sample(hood, HoodSlot(slot), x, y);
                    if (pixel.A == 0 && body != null && tunic != null)
                    {
                        // The tunic from both sides (ChargingTunic), over the body without one.
                        pixel = y < tunicEnd ? Sample(tunic.Other, slot, ChargingMirror - x, y) : Sample(tunic.Own, slot, x, y);
                        if (pixel.A == 0) pixel = Sample(tunic.Body, slot, y < chestEnd ? ChargingMirror - x : x, y);
                    }
                    if (pixel.A == 0 && body != null && tunic == null) pixel = Sample(body, slot, y < chestEnd ? ChargingMirror - x : x, y);
                    if (pixel.A == 0 && legs != null) pixel = SariaLegPoses.Sample(legs, legsFrame, x, y);
                    if (pixel.A == 0 && back != null) pixel = Sample(back, slot, x, y);
                    if (pixel.A == 0 && wings != null) pixel = Sample(wings, slot, ChargingMirror - x, y);
                    if (pixel.A == 0 && bottom != null) pixel = Sample(bottom, slot, x, y);
                    pixels[target + y * FrameWidth + x] = pixel;
                }
            }
        }

        // Walking, running, flying up and falling: the frame is replaced by the parts. Layers top
        // first: body (the front of the dress), legs, body2 (the back of the dress), then the
        // wings (only the bug, slot 1 moved). The head and extras go on afterwards in BuildMovementFrames.
        private static void BuildMovementBodies(Color[] pixels, Color[] legs, Color[] body, Color[] back, Color[] wings)
        {
            for (int k = 0; k < MoveFrames.Length; k++)
            {
                int target = MoveFrames[k] * FramePixels;
                if (target + FramePixels > pixels.Length)
                    continue;

                int bodySlot = MoveBodySlots[k] - 1, legSlot = MoveLegSlots[k] - 1, down = MovePartsDown[k];
                for (int y = 0; y < FrameHeight; y++)
                {
                    for (int x = 0; x < FrameWidth; x++)
                    {
                        Color pixel = Sample(body, bodySlot, x, y - down);
                        if (pixel.A == 0) pixel = Sample(legs, legSlot, x, y - down);
                        if (pixel.A == 0) pixel = Sample(back, bodySlot, x, y - down);
                        if (pixel.A == 0 && wings != null) pixel = Sample(wings, MoveWingsSlot, x - MoveWingsRight[k], y - MoveWingsDown[k]);
                        pixels[target + y * FrameWidth + x] = pixel;
                    }
                }
            }
        }

        // Walking, running, flying up and falling: the head slot is moved and drawn over the
        // frame built from the parts (or the sheet's own frame if the parts are missing); extras
        // go under everything (or, for an extras sheet such as the fire hair, replace its frame).
        private static void BuildMovementFrames(Color[] pixels, Color[] head, Color[] extras, bool running, bool replaceWithExtras,
            Color[] hood = null)
        {
            bool hasRunningExtras = extras != null && Slots(extras) >= ExtrasSlots;
            for (int k = 0; k < MoveFrames.Length; k++)
            {
                int target = MoveFrames[k] * FramePixels;
                if (target + FramePixels > pixels.Length)
                    continue;

                int headSlot = MoveHeads[k] - 1, headDx = MoveRight[k] * 2, headDy = MoveDown[k] * 2;
                int extraSlot = headSlot, extraDx = headDx, extraDy = headDy;
                if (k >= FirstFallingMove)
                {
                    extraSlot = FallingExtras[k - FirstFallingMove] - 1;
                    extraDx = 0;
                    extraDy = -2;
                }
                else if (running && hasRunningExtras && k >= FirstRunningMove)
                {
                    extraSlot = RunningExtras[k - FirstRunningMove] - 1;
                    extraDx = 0;
                    extraDy = 0;
                }

                for (int y = 0; y < FrameHeight; y++)
                {
                    for (int x = 0; x < FrameWidth; x++)
                    {
                        int i = target + y * FrameWidth + x;
                        if (replaceWithExtras)
                        {
                            pixels[i] = Sample(extras, extraSlot, x - extraDx, y - extraDy);
                            continue;
                        }
                        Color headPixel = head != null ? Sample(head, headSlot, x - headDx, y - headDy) : Color.Transparent;
                        if (headPixel.A != 0)
                        {
                            pixels[i] = headPixel;
                            continue;
                        }
                        // The hood goes with the head (same move), under it and over the body.
                        Color hoodPixel = hood != null ? Sample(hood, HoodSlot(headSlot), x - headDx, y - headDy) : Color.Transparent;
                        if (hoodPixel.A != 0)
                        {
                            pixels[i] = hoodPixel;
                            continue;
                        }
                        if (pixels[i].A == 0 && extras != null)
                        {
                            Color extraPixel = Sample(extras, extraSlot, x - extraDx, y - extraDy);
                            if (extraPixel.A != 0)
                                pixels[i] = extraPixel;
                        }
                    }
                }
            }
        }

        private static Color Sample(Color[] part, int slot, int x, int y)
        {
            if (part == null || slot < 0 || slot >= Slots(part) || x < 0 || y < 0 || x >= FrameWidth || y >= FrameHeight)
                return Color.Transparent;
            return part[slot * FramePixels + y * FrameWidth + x];
        }

        private static int Slots(Color[] part) => part.Length / FramePixels;

        private static Texture2D RequestSheet(string path)
            => ModContent.HasAsset(path) ? ModContent.Request<Texture2D>(path, AssetRequestMode.ImmediateLoad).Value : null;

        // A part sheet with at least the four idle slots, or null.
        private static Color[] ReadPart(string path)
        {
            Texture2D texture = RequestSheet(path);
            if (texture == null || texture.Width != FrameWidth || texture.Height < IdleFrames * FrameHeight)
                return null;
            Color[] pixels = new Color[texture.Width * texture.Height];
            texture.GetData(pixels);
            return pixels;
        }
    }
}
