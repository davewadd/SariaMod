using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Saria's arms ({n}SariaArmRight and {n}SariaArmLeft) are 41 frames on disk: the 10 shared idle frames plus,
    /// right after frame 4, the walking arms F37 to F40 (frames 5 to 8, see FirstWalkingSheetFrame) and the flying
    /// arms F41 to F43 (frames 9 to 11), and after the shared frames the falling arms F98 and F99 (frames 18 and 19),
    /// the charging arms F5 to F12 (frames 20 to 27) and the attack arms F44 to F57 (frames 28 to 41).
    /// The idle animation still uses 16 arm frames (4 arm states of 4), so the full 16 frame sheet is
    /// built from the 10 frames once per form and side, the same way SariaBodyComposite builds the
    /// body sheet, and everything that draws the idle arms (the arm, its glows, the ghost's head over
    /// the arm, the outline) uses that. Each old frame takes one of the 10 frames, moved by the table
    /// below. Forms 1 to 5 and the ghost share one table; the bug's pairs sit differently, so it has
    /// its own moves (and its right and left arms differ for old frames 7 and 14).
    /// Built textures are disposed on unload.
    /// See Learning/SariaEatingAnimationSetup.txt, "Fire idle right arm condensed" and the sections after it.
    /// </summary>
    public class SariaArmComposite : ILoadable
    {
        private const int FormCount = 7;
        private const int BugTransform = 5;
        private const int FrameWidth = 128;
        private const int FrameHeight = 80;
        private const int FramePixels = FrameWidth * FrameHeight;
        private const int IdleArmFrames = 16;
        private const int CondensedFrames = 10;
        // The sheets have more frames than the 10 shared ones: right after frame 4, frames 5 to 8 are the walking
        // arms F37 to F40 and frames 9 to 11 the flying arms F41 to F43, so frames 5 to 10 of the tables below sit
        // seven lower, at 12 to 17; after them come the falling arms F98 and F99 (18 and 19), the charging arms
        // F5 to F12 (20 to 27) and the attack arms F44 to F57 (28 to 41). Every table counts the 10 shared frames;
        // an older sheet with only middle frames (14 or 16) is still read by how many it has.
        private const int WalkingSheetFrames = 14;   // the fewest frames a sheet with the walking arms has
        private const int MovementSheetFrames = 19;  // the fewest frames a sheet with the flying and falling arms has
        private const int FullSheetFrames = 41;
        private const int FirstExtraFrame = 5;
        private const int FirstWalkingSheetFrame = 5;
        private const int FirstFlyingSheetFrame = 9;     // F41 to F43
        private const int FirstFallingSheetFrame = 18;   // F98, F99
        private const int FirstChargingSheetFrame = 20;  // F5 to F12
        private const int FirstAttackSheetFrame = 28;    // F44 to F57
        private const int MovementMiddleFrames = 7;      // walking and flying, between frame 4 and the shared frames

        private static int SheetFrames(Texture2D sheet) => sheet.Height / FrameHeight;

        private static bool HasMovementArms(Texture2D sheet) => SheetFrames(sheet) >= MovementSheetFrames;

        private static bool HasChargingAndAttackArms(Texture2D sheet) => SheetFrames(sheet) >= FullSheetFrames;

        private static bool IsCondensed(Texture2D sheet)
            => sheet.Width == FrameWidth && sheet.Height % FrameHeight == 0
                && SheetFrames(sheet) >= CondensedFrames && SheetFrames(sheet) <= FullSheetFrames;

        // How many frames sit between frame 4 and the shared frames 5 to 10.
        private static int MiddleFrames(Texture2D sheet)
            => HasMovementArms(sheet) ? MovementMiddleFrames : SheetFrames(sheet) - CondensedFrames;

        // A table's frame (1 based, of the 10 shared frames) as a 0 based frame on this sheet.
        private static int SheetFrame(int tableFrame, Texture2D sheet)
            => tableFrame >= FirstExtraFrame ? tableFrame - 1 + MiddleFrames(sheet) : tableFrame - 1;
        private const string StrangePath = "SariaMod/Items/Strange/";

        // One entry per old idle arm frame (1 to 16): the condensed frame (1 based) and how far it
        // is moved right and down, in full size pixels (a negative down moves it up).
        private static readonly int[] SharedFrame = { 1, 2, 3, 4, 5, 6, 10, 7, 8, 9, 7, 9, 9, 10, 6, 5 };
        private static readonly int[] SharedRight = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        private static readonly int[] SharedDown = { 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 2, 0, -2, 0, 2, 2 };

        private static readonly int[] BugRightRight = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 2, 0 };
        private static readonly int[] BugRightDown = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 4, 0, -2, 0, 0, 0 };
        private static readonly int[] BugLeftRight = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0 };
        private static readonly int[] BugLeftDown = { 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 4, 0, -2, 0, 0, 0 };

        // The arm layer: every arm that is not the idle arm (charging, the sneeze F13 to F36 with sleep inside it,
        // walking, flying, attack and falling) comes from the arm sheet, drawn as its own 99 frame layer the way the
        // old direction arm sheets ({n}SariaRight and {n}SariaLeft, now removed) were: not flipped, the left side 2
        // pixels left.
        private const int FirstSneezeFrame = 12;   // F13
        private const int SneezeFrames = 24;       // F13 to F36
        private const int MainFrames = 99;

        // Facing right: per form (1 to 7), per sneeze frame F13 to F36: the condensed idle arm frame (1 based),
        // then how far it is moved right and down (full size pixels, a negative down moves it up).
        private static readonly int[][] SneezeRight =
        {
            new[] { 1, 0, 0,  2, 0, 0,  3, 0, 0,  2, 0, 0,  1, 0, 0,  2, 0, 0,  3, 0, 0,  5, 0, 2,  6, 0, -2,  10, 0, 0,  7, 0, 2,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 2,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 2,  7, 0, 0,  10, 0, -2,  6, 0, 0,  5, 0, 4,  2, 0, 0 },   // form 1
            new[] { 1, 0, 0,  2, 0, 0,  3, 0, 0,  2, 0, 0,  1, 0, 0,  2, 0, 0,  3, 0, 0,  5, 0, 2,  6, 0, -2,  10, 0, 0,  7, 0, 2,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 2,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 2,  7, 0, 0,  10, 0, -2,  6, 0, 0,  5, 0, 4,  2, 0, 0 },   // form 2
            new[] { 1, 0, 0,  2, 0, 0,  3, 0, 0,  1, 0, 2,  1, 0, 0,  2, 0, 0,  3, 0, 0,  5, 0, 2,  6, 0, -2,  10, 0, 0,  7, 0, 2,  9, 0, 0,  8, 0, 0,  9, 0, 0,  7, 0, 2,  9, 0, 0,  8, 0, 0,  9, 0, 0,  7, 0, 2,  9, 0, 0,  10, 0, -2,  6, 0, 0,  5, 0, 4,  1, 0, 2 },   // form 3
            new[] { 1, 0, 0,  2, 0, 0,  3, 0, 0,  2, 0, 0,  1, 0, 0,  2, 0, 0,  3, 0, 0,  5, 0, 2,  6, 0, -2,  10, 0, 0,  7, 0, 2,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 2,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 2,  7, 0, 0,  10, 0, -2,  6, 0, 0,  5, 0, 4,  2, 0, 0 },   // form 4
            new[] { 1, 0, 0,  2, 0, 0,  3, 0, 0,  2, 0, 0,  1, 0, 0,  2, 0, 0,  3, 0, 0,  5, 0, 2,  6, 0, -2,  10, 0, 0,  7, 0, 2,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 2,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 2,  7, 0, 0,  10, 0, -2,  6, 0, 0,  5, 0, 4,  2, 0, 0 },   // form 5
            new[] { 1, 0, 0,  2, 0, 0,  3, 0, 0,  2, 0, 0,  1, 0, 0,  2, 0, 0,  3, 0, 0,  5, 0, 2,  6, 0, -2,  10, 0, -2,  7, 0, 2,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 4,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 4,  7, 0, 0,  8, 2, 0,  7, 0, 0,  7, -2, 4,  2, 0, 0 },   // form 6
            new[] { 1, 0, 0,  2, 0, 0,  3, 0, 0,  3, 0, 0,  1, 0, 0,  2, 0, 0,  3, 0, 0,  5, 0, 2,  8, 0, 0,  7, 0, 0,  7, 0, 2,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 2,  7, 0, 0,  8, 0, 0,  7, 0, 0,  7, 0, 2,  7, 0, 0,  8, 0, 0,  6, 0, 0,  5, 0, 4,  3, 0, 0 },   // form 7
        };
        // Facing left: per form (1 to 7), per sneeze frame F13 to F36: the condensed idle arm frame (1 based),
        // then how far it is moved right and down. Right moves are for the mirrored arm and include the 2 the left draw takes off.
        private static readonly int[][] SneezeLeft =
        {
            new[] { 1, 2, 0,  2, 2, 0,  3, 2, 0,  2, 2, 0,  1, 2, 0,  2, 2, 0,  3, 2, 0,  5, 2, 2,  6, 2, -2,  10, 2, 0,  7, 2, 2,  7, 2, 0,  8, 2, 0,  7, 2, 0,  7, 2, 2,  7, 2, 0,  8, 2, 0,  7, 2, 0,  7, 2, 2,  7, 2, 0,  10, 2, -2,  6, 2, 0,  5, 2, 4,  2, 2, 0 },   // form 1
            new[] { 1, 2, 0,  2, 2, 0,  3, 2, 0,  2, 2, 0,  1, 2, 0,  2, 2, 0,  3, 2, 0,  5, 2, 2,  6, 2, -2,  10, 2, 0,  7, 2, 2,  7, 2, 0,  8, 2, 0,  7, 2, 0,  7, 2, 2,  7, 2, 0,  8, 2, 0,  7, 2, 0,  7, 2, 2,  7, 2, 0,  10, 2, -2,  6, 2, 0,  5, 2, 4,  2, 2, 0 },   // form 2
            new[] { 1, 2, 0,  2, 2, 0,  3, 2, 0,  4, 2, 0,  1, 2, 0,  2, 2, 0,  3, 2, 0,  5, 2, 2,  6, 2, -2,  10, 2, 0,  7, 2, 2,  8, 2, 2,  8, 2, 0,  7, 2, 0,  7, 2, 2,  8, 2, 2,  8, 2, 0,  7, 2, 0,  7, 2, 2,  8, 2, 2,  10, 2, -2,  6, 2, 0,  5, 2, 4,  4, 2, 0 },   // form 3
            new[] { 1, 2, 0,  2, 2, 0,  3, 2, 0,  2, 2, 0,  1, 2, 0,  2, 2, 0,  3, 2, 0,  5, 2, 2,  6, 2, -2,  10, 2, 0,  7, 2, 2,  7, 2, 0,  8, 2, 0,  7, 2, 0,  7, 2, 2,  7, 2, 0,  8, 2, 0,  7, 2, 0,  7, 2, 2,  7, 2, 0,  10, 2, -2,  6, 2, 0,  5, 2, 4,  2, 2, 0 },   // form 4
            new[] { 1, 2, 0,  2, 2, 0,  3, 2, 0,  2, 2, 0,  1, 2, 0,  2, 2, 0,  3, 2, 0,  5, 2, 2,  6, 2, -2,  10, 2, 0,  7, 2, 2,  7, 2, 0,  8, 2, 0,  7, 2, 0,  7, 2, 2,  7, 2, 0,  8, 2, 0,  7, 2, 0,  7, 2, 2,  7, 2, 0,  10, 2, -2,  6, 2, 0,  5, 2, 4,  2, 2, 0 },   // form 5
            new[] { 1, 2, 0,  2, 2, 0,  3, 2, 0,  1, 2, 2,  1, 2, 0,  2, 2, 0,  3, 2, 0,  5, 2, 2,  7, 2, 0,  7, 4, 0,  6, 2, 0,  7, 2, 0,  8, 2, 0,  7, 2, 0,  5, 4, 2,  7, 2, 0,  8, 2, 0,  7, 2, 0,  6, 2, 2,  7, 2, 0,  8, 2, 0,  7, 0, 0,  5, 2, 2,  1, 2, 2 },   // form 6
            new[] { 1, 2, 0,  1, 2, 2,  3, 2, 0,  1, 2, 2,  1, 2, 0,  1, 2, 2,  3, 2, 0,  5, 2, 2,  6, 2, -2,  10, 2, 0,  7, 2, 2,  7, 2, 0,  8, 2, 0,  7, 2, 0,  7, 2, 2,  7, 2, 0,  8, 2, 0,  7, 2, 0,  7, 2, 2,  7, 2, 0,  8, 2, 0,  6, 2, 0,  5, 2, 4,  1, 2, 2 },   // form 7
        };

        // Walking F37 to F40, every form: the walking arms are sheet frames 5 to 8 (F37 to F40 in order), the old
        // walking frames of the direction arm sheets, used as they are (not moved, and not mirrored facing left, where
        // the art is already drawn facing left, exactly like the left direction arm).
        private const int FirstWalkingFrame = 36;   // F37
        private const int WalkingFrames = 4;        // F37 to F40
        // Flying F41 to F43 (sheet frames 9 to 11) and falling F98, F99 (sheet frames 18 and 19), every form, used
        // as they are the same way as walking.
        private const int FirstFlyingFrame = 40;    // F41
        private const int FlyingFrames = 3;         // F41 to F43
        private const int FirstFallingFrame = 97;   // F98
        private const int FallingFrames = 2;        // F98, F99
        // Charging F5 to F12 (sheet frames 20 to 27) and attack F44 to F57 (sheet frames 28 to 41), every form, used
        // as they are; a side with no art on a frame has it blank.
        private const int FirstChargingFrame = 4;   // F5
        private const int ChargingFrames = 8;       // F5 to F12
        private const int FirstAttackFrame = 43;    // F44
        private const int AttackFrames = 14;        // F44 to F57

        private static readonly Texture2D[,] _arms = new Texture2D[FormCount, 2];
        private static readonly bool[,] _attempted = new bool[FormCount, 2];
        private static readonly Texture2D[,] _layers = new Texture2D[FormCount, 2];
        private static readonly bool[,] _layerAttempted = new bool[FormCount, 2];

        public void Load(Mod mod) { }

        public void Unload()
        {
            var built = (Texture2D[,])_arms.Clone();
            var layers = (Texture2D[,])_layers.Clone();
            Array.Clear(_arms, 0, _arms.Length);
            Array.Clear(_attempted, 0, _attempted.Length);
            Array.Clear(_layers, 0, _layers.Length);
            Array.Clear(_layerAttempted, 0, _layerAttempted.Length);
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D texture in built)
                    texture?.Dispose();
                foreach (Texture2D texture in layers)
                    texture?.Dispose();
            });
        }

        /// <summary>
        /// True on the frames the arm layer covers for this form: charging F5 to F12, the sneeze F13 to F36, walking
        /// F37 to F40, flying F41 to F43, attack F44 to F57 and falling F98, F99.
        /// </summary>
        internal static bool IsArmLayerFrame(int transform, int frame)
        {
            if (frame >= FirstSneezeFrame && frame < FirstSneezeFrame + SneezeFrames)
                return true;
            if (transform < 0 || transform >= FormCount)
                return false;
            return frame >= FirstChargingFrame && frame < FirstChargingFrame + ChargingFrames
                || frame >= FirstWalkingFrame && frame < FirstFlyingFrame + FlyingFrames
                || frame >= FirstAttackFrame && frame < FirstAttackFrame + AttackFrames
                || frame >= FirstFallingFrame && frame < FirstFallingFrame + FallingFrames;
        }

        /// <summary>
        /// The arm layer for the side she faces (99 frames, art on the sneeze, walking, flying and falling frames), drawn exactly like
        /// the direction arm sheet. Built once from the condensed idle arm sheet.
        /// Null if that sheet is missing.
        /// </summary>
        internal static Texture2D GetArmLayer(int transform, bool right)
        {
            if (transform < 0 || transform >= FormCount)
                return null;
            int side = right ? 0 : 1;
            if (!_layerAttempted[transform, side])
            {
                _layerAttempted[transform, side] = true;
                string path = SheetPath(transform, right);
                if (ModContent.HasAsset(path))
                    _layers[transform, side] = BuildLayer(ModContent.Request<Texture2D>(path, AssetRequestMode.ImmediateLoad).Value, transform, right);
            }
            return _layers[transform, side];
        }

        // Each frame takes its idle arm frame, moved by the table. Facing left the idle arm is drawn flipped, while
        // this layer is drawn like the left direction arm (not flipped, 2 left), so the frame is mirrored here and
        // the table's moves already include the 2.
        private static Texture2D BuildLayer(Texture2D sheet, int transform, bool right)
        {
            if (!IsCondensed(sheet))
                return null;
            var source = new Color[sheet.Width * sheet.Height];
            sheet.GetData(source);
            var pixels = new Color[MainFrames * FramePixels];
            int[] sneeze = (right ? SneezeRight : SneezeLeft)[transform];
            for (int k = 0; k < SneezeFrames; k++)
                CopyArm(source, SheetFrame(sneeze[k * 3], sheet), sneeze[k * 3 + 1], sneeze[k * 3 + 2], right, pixels, FirstSneezeFrame + k);
            // Walking needs the walking frames, so only a sheet that has them gets it: frames 5 to 8 copied as they are.
            if (SheetFrames(sheet) >= WalkingSheetFrames)
                Array.Copy(source, (FirstWalkingSheetFrame - 1) * FramePixels, pixels, FirstWalkingFrame * FramePixels, WalkingFrames * FramePixels);
            // Flying and falling the same way, only on a sheet that has them.
            if (HasMovementArms(sheet))
            {
                Array.Copy(source, (FirstFlyingSheetFrame - 1) * FramePixels, pixels, FirstFlyingFrame * FramePixels, FlyingFrames * FramePixels);
                Array.Copy(source, (FirstFallingSheetFrame - 1) * FramePixels, pixels, FirstFallingFrame * FramePixels, FallingFrames * FramePixels);
            }
            // Charging and attack the same way, only on a sheet that has them.
            if (HasChargingAndAttackArms(sheet))
            {
                Array.Copy(source, (FirstChargingSheetFrame - 1) * FramePixels, pixels, FirstChargingFrame * FramePixels, ChargingFrames * FramePixels);
                Array.Copy(source, (FirstAttackSheetFrame - 1) * FramePixels, pixels, FirstAttackFrame * FramePixels, AttackFrames * FramePixels);
            }
            var texture = new Texture2D(sheet.GraphicsDevice, FrameWidth, MainFrames * FrameHeight);
            texture.SetData(pixels);
            return texture;
        }

        private static void CopyArm(Color[] source, int sheetFrame, int dx, int dy, bool right, Color[] pixels, int frame)
        {
            int target = frame * FramePixels;
            for (int y = 0; y < FrameHeight; y++)
            {
                int sy = y - dy;
                if (sy < 0 || sy >= FrameHeight)
                    continue;
                for (int x = 0; x < FrameWidth; x++)
                {
                    int ux = x - dx;
                    if (ux < 0 || ux >= FrameWidth)
                        continue;
                    int sx = right ? ux : FrameWidth - 1 - ux;
                    pixels[target + y * FrameWidth + x] = source[sheetFrame * FramePixels + sy * FrameWidth + sx];
                }
            }
        }
        /// <summary>The asset path of a form's idle arm sheet on disk.</summary>
        internal static string SheetPath(int transform, bool right)
            => $"{StrangePath}{transform + 1}SariaAnimations/{transform + 1}SariaArm{(right ? "Right" : "Left")}";

        /// <summary>
        /// The form's idle arm sheet with all 16 idle frames, built from the condensed sheet.
        /// Null if the form has no idle arm sheet.
        /// </summary>
        internal static Texture2D GetIdleArm(int transform, bool right)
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
                _arms[transform, side] = Build(sheet, transform, right);
            }
            return _arms[transform, side] ?? sheet;
        }

        /// <summary>Builds every form's idle arms now, instead of on first draw.</summary>
        internal static void PreloadAll()
        {
            for (int transform = 0; transform < FormCount; transform++)
            {
                GetIdleArm(transform, true);
                GetIdleArm(transform, false);
                GetArmLayer(transform, true);
                GetArmLayer(transform, false);
            }
        }

        // Null when the sheet is not a condensed 10 to 41 frame sheet (it is then used as it is).
        private static Texture2D Build(Texture2D sheet, int transform, bool right)
        {
            if (!IsCondensed(sheet))
                return null;

            var source = new Color[sheet.Width * sheet.Height];
            sheet.GetData(source);
            int[] moveRight = SharedRight, moveDown = SharedDown;
            if (transform == BugTransform)
            {
                moveRight = right ? BugRightRight : BugLeftRight;
                moveDown = right ? BugRightDown : BugLeftDown;
            }

            var pixels = new Color[IdleArmFrames * FramePixels];
            for (int frame = 0; frame < IdleArmFrames; frame++)
            {
                int slot = SheetFrame(SharedFrame[frame], sheet), dx = moveRight[frame], dy = moveDown[frame];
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
                        pixels[target + y * FrameWidth + x] = source[slot * FramePixels + sy * FrameWidth + sx];
                    }
                }
            }

            var texture = new Texture2D(sheet.GraphicsDevice, FrameWidth, IdleArmFrames * FrameHeight);
            texture.SetData(pixels);
            return texture;
        }
    }
}
