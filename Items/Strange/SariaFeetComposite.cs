using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Saria's glowing feet, one set for every form (drawn flipped when she faces left), built from two sheets:
    /// SariaFeet (18 slots): slots 1 to 4 are one foot in the 4 step cycle (solid, ring, dotted, ring), each
    /// stored where it sits on idle B1 to B4; slots 5 to 18 are the hand drawn attack frames F44 to F57, untouched.
    /// SariaFeetSpots (11 slots, the same slots as {n}SariaLegs): a 2x2 blue dot on the back foot and a 2x2 red
    /// dot on the front foot (drawn on top), placed on the normal form's legs.
    /// The game puts a cycle foot on each dot, moved like the legs, and builds the 18 frame idle feet (old leg
    /// frames B1 to B18, also used by the eating feet) and the 99 frame feet once. Feet draw 3 pixels lower than
    /// the legs, so a dot's spot on the legs is the foot's spot plus 3.
    /// Built textures are disposed on unload.
    /// See Learning/SariaEatingAnimationSetup.txt, "Feet".
    /// </summary>
    public class SariaFeetComposite : ILoadable
    {
        private const int FrameWidth = 128;
        private const int FrameHeight = 80;
        private const int FramePixels = FrameWidth * FrameHeight;
        private const int CycleSteps = 4;
        private const int AttackFrames = 14;        // F44 to F57, slots 5 to 18
        private const int FirstAttackFrame = 43;    // F44
        private const int FeetSlots = CycleSteps + AttackFrames;
        private const int SpotSlots = SariaLegPoses.Slots;
        private const int MainFrames = 99;
        private const int LegToFeet = 3;            // the legs draw 1 lower than the frame, the feet 4 lower
        private const int FirstChargingFrame = 4, FirstSneezeFrame = 12, LastSneezeFrame = 35;   // F5, F13, F36
        private const string FeetPath = "SariaMod/Items/Strange/GlobalSariaAnimations/SariaFeet";
        private const string SpotsPath = "SariaMod/Items/Strange/GlobalSariaAnimations/SariaFeetSpots";

        // The cycle step (0 based) of the back and front foot on the walking, running, flying up and falling
        // frames (same order as SariaBodyComposite.MoveFrames), the way they were drawn.
        private static readonly int[] MoveBackStep = { 1, 0, 1, 0, 2, 1, 0, 0, 1 };
        private static readonly int[] MoveFrontStep = { 1, 2, 1, 2, 2, 1, 0, 1, 2 };

        private static Texture2D _feet;
        private static Texture2D _idleFeet;
        private static bool _attempted;

        public void Load(Mod mod) { }

        public void Unload()
        {
            Texture2D feet = _feet, idleFeet = _idleFeet;
            _feet = null;
            _idleFeet = null;
            _attempted = false;
            Main.QueueMainThreadAction(() =>
            {
                feet?.Dispose();
                idleFeet?.Dispose();
            });
        }

        /// <summary>The 99 frame feet. Null if a sheet is missing or has an unexpected size.</summary>
        internal static Texture2D GetFeet()
        {
            EnsureBuilt();
            return _feet;
        }

        /// <summary>The 18 frame idle feet (old leg frames B1 to B18), also used while eating.</summary>
        internal static Texture2D GetIdleFeet()
        {
            EnsureBuilt();
            return _idleFeet;
        }

        /// <summary>Builds both now, instead of on first draw.</summary>
        internal static void PreloadAll() => EnsureBuilt();

        private static void EnsureBuilt()
        {
            if (_attempted)
                return;
            _attempted = true;
            if (!ModContent.HasAsset(FeetPath) || !ModContent.HasAsset(SpotsPath))
                return;
            Texture2D feetSheet = ModContent.Request<Texture2D>(FeetPath, AssetRequestMode.ImmediateLoad).Value;
            Texture2D spotsSheet = ModContent.Request<Texture2D>(SpotsPath, AssetRequestMode.ImmediateLoad).Value;
            if (feetSheet.Width != FrameWidth || feetSheet.Height < FeetSlots * FrameHeight
                || spotsSheet.Width != FrameWidth || spotsSheet.Height < SpotSlots * FrameHeight)
                return;

            var slots = new Color[feetSheet.Width * feetSheet.Height];
            feetSheet.GetData(slots);
            var spotPixels = new Color[spotsSheet.Width * spotsSheet.Height];
            spotsSheet.GetData(spotPixels);
            int[][] spots = ReadSpots(spotPixels);

            var middles = new Point[CycleSteps];
            for (int step = 0; step < CycleSteps; step++)
                middles[step] = Middle(slots, step);

            var idle = new Color[SariaLegPoses.OldFrames * FramePixels];
            for (int legFrame = 0; legFrame < SariaLegPoses.OldFrames; legFrame++)
                DrawLegFrame(slots, middles, spots, legFrame, idle, legFrame);

            var main = new Color[MainFrames * FramePixels];
            // Charging F5 to F12 and sneeze/sleep F13 to F36 use the same old leg frame as the body.
            for (int frame = FirstChargingFrame; frame <= LastSneezeFrame; frame++)
            {
                int legFrame = frame < FirstSneezeFrame
                    ? SariaBodyComposite.ChargingLegs[frame - FirstChargingFrame] - 1
                    : SariaBodyComposite.SneezeLegs[frame - FirstSneezeFrame] - 1;
                DrawLegFrame(slots, middles, spots, legFrame, main, frame);
            }
            // Walking, running, flying up and falling use the legs' movement slot and move.
            for (int k = 0; k < SariaBodyComposite.MoveFrames.Length; k++)
            {
                int[] spot = spots[SariaBodyComposite.MoveLegSlots[k] - 1];
                int down = SariaBodyComposite.MovePartsDown[k];
                int frame = SariaBodyComposite.MoveFrames[k];
                Stamp(slots, middles, MoveBackStep[k], spot[0], spot[1] + down, main, frame);
                Stamp(slots, middles, MoveFrontStep[k], spot[2], spot[3] + down, main, frame);
            }
            // The attack keeps its own hand drawn feet, untouched.
            Array.Copy(slots, CycleSteps * FramePixels, main, FirstAttackFrame * FramePixels, AttackFrames * FramePixels);

            _idleFeet = new Texture2D(feetSheet.GraphicsDevice, FrameWidth, SariaLegPoses.OldFrames * FrameHeight);
            _idleFeet.SetData(idle);
            _feet = new Texture2D(feetSheet.GraphicsDevice, FrameWidth, MainFrames * FrameHeight);
            _feet.SetData(main);
        }

        // An old leg frame: the pose's dots moved like the legs, both feet on the frame's cycle step.
        private static void DrawLegFrame(Color[] slots, Point[] middles, int[][] spots, int legFrame, Color[] pixels, int frame)
        {
            int[] spot = spots[SariaLegPoses.Pose(legFrame)];
            int down = SariaLegPoses.Down(legFrame);
            int step = legFrame % CycleSteps;
            Stamp(slots, middles, step, spot[0], spot[1] + down, pixels, frame);
            Stamp(slots, middles, step, spot[2], spot[3] + down, pixels, frame);
        }

        // Draws the cycle foot for this step with its middle at (x, y), over what is already there.
        private static void Stamp(Color[] slots, Point[] middles, int step, int x, int y, Color[] pixels, int frame)
        {
            int dx = x - middles[step].X, dy = y - middles[step].Y;
            for (int sy = 0; sy < FrameHeight; sy++)
            {
                int ty = sy + dy;
                if (ty < 0 || ty >= FrameHeight)
                    continue;
                for (int sx = 0; sx < FrameWidth; sx++)
                {
                    int tx = sx + dx;
                    Color pixel = slots[step * FramePixels + sy * FrameWidth + sx];
                    if (pixel.A == 0 || tx < 0 || tx >= FrameWidth)
                        continue;
                    pixels[frame * FramePixels + ty * FrameWidth + tx] = pixel;
                }
            }
        }

        // The foot's middle: the top left of the 2x2 at the center of the foot (every style is centered on its core).
        private static Point Middle(Color[] slots, int step)
        {
            int left = FrameWidth, top = FrameHeight, right = -1, bottom = -1;
            for (int y = 0; y < FrameHeight; y++)
                for (int x = 0; x < FrameWidth; x++)
                    if (slots[step * FramePixels + y * FrameWidth + x].A > 0)
                    {
                        left = Math.Min(left, x); right = Math.Max(right, x);
                        top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    }
            return new Point((left + right - 1) / 2, (top + bottom - 1) / 2);
        }

        // Per legs slot: back x, back y, front x, front y (feet spots, so 3 above the dots).
        private static int[][] ReadSpots(Color[] pixels)
        {
            var spots = new int[SpotSlots][];
            for (int slot = 0; slot < SpotSlots; slot++)
            {
                int backX = FrameWidth, backY = FrameHeight, frontX = FrameWidth, frontY = FrameHeight;
                for (int y = 0; y < FrameHeight; y++)
                {
                    for (int x = 0; x < FrameWidth; x++)
                    {
                        Color c = pixels[slot * FramePixels + y * FrameWidth + x];
                        if (c.A != 255)
                            continue;
                        if (c.R == 0 && c.G == 0 && c.B == 255) { backX = Math.Min(backX, x); backY = Math.Min(backY, y); }
                        else if (c.R == 255 && c.G == 0 && c.B == 0) { frontX = Math.Min(frontX, x); frontY = Math.Min(frontY, y); }
                    }
                }
                spots[slot] = new[] { backX, backY - LegToFeet, frontX, frontY - LegToFeet };
            }
            return spots;
        }
    }
}
