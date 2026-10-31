using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;

namespace SariaMod.SubWorlds
{
    public sealed partial class TrainingDimensionSession
    {
        private static bool musicBoxInteracted;
        private static bool RequiresMusicBox => Index == 55 || Index == 93;
        private static Point MusicBoxTile => Index == 55 ? new Point(1020, 229) : new Point(1375, 261);

        internal static bool AcceptMusicBoxInteraction(Projectile actor, int x, int y)
        {
            if (!TrainingDimensionTravel.InTraining || !Started || Paused || Busy || CountdownTicks > 0
                || !RequiresMusicBox || activeSaria?.Projectile != actor) return false;
            Point target = MusicBoxTile;
            if (System.Math.Abs(x - target.X) > 1 || System.Math.Abs(y - target.Y) > 1) return false;
            musicBoxInteracted = true;
            return true;
        }

        private static void UpdateMusicBoxExercise(Saria saria)
        {
            if (!Observing || !RequiresMusicBox || musicBoxInteracted || !saria.TrainingCanAdvance) return;
            Point target = MusicBoxTile;
            Tile tile = Main.tile[target.X, target.Y];
            if (!tile.HasTile || tile.IsActuated || tile.TileType != TileID.MusicBoxes) return;
            Player geometry = Main.LocalPlayer.Fairy().GetLinkCableInteractionGeometry(saria.Projectile);
            if (!geometry.IsInTileInteractionRange(target.X, target.Y)) return;
            short frame = tile.TileFrameX;
            WorldGen.SwitchMB(target.X, target.Y);
            if (tile.TileFrameX == frame) return;
            TrainingDimensionRecorder.Interaction(saria.Projectile, target.X, target.Y, TileID.MusicBoxes);
            PsychicInteractionProjectile.Spawn(saria.Projectile, target.ToVector2() * 16f + new Vector2(8));
        }
    }
}
