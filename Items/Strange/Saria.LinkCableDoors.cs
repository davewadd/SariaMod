using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        // Shared by dot-trail traversal and manual Link Cable movement. Keep
        // the original probe footprint, hinge tracking and close-behind rules.
        private void UpdateTraversalDoors()
        {
            bool traversing = _followPath.Count > 0 || _linkCableManual;
            if (Main.myPlayer != Projectile.owner || (!traversing && _sariaOpenedDoors.Count == 0))
                return;
            // Use the orange hitbox — the bounding rect of the two pink wall-probe
            // rectangles (configs [2] left and [3] right), exactly as drawn by the
            // debug overlay. This is the narrow center-body box, not the full hitbox.
            Vector2 spritePos = new Vector2(
                (float)Math.Round(Projectile.position.X),
                (float)Math.Round(Projectile.position.Y));

            SariaDetector.GetFacingDir(_detectorConfigs[2].RotationDegrees, out int owlx, out int owly);
            SariaDetector.GetFacingDir(_detectorConfigs[3].RotationDegrees, out int owrx, out int owry);
            SariaDetector.GetProbeRects(in _detectorConfigs[2], spritePos, owlx, owly,
                out Rectangle orangeWallL, out _, out _);
            SariaDetector.GetProbeRects(in _detectorConfigs[3], spritePos, owrx, owry,
                out Rectangle orangeWallR, out _, out _);

            // Bounding rect of both pink probes (matches the orange box in the debug overlay).
            int orangeLeft   = orangeWallL.Left;
            int orangeRight  = orangeWallR.Right;
            int orangeTop    = Math.Min(orangeWallL.Top,    orangeWallR.Top);
            int orangeBottom = Math.Max(orangeWallL.Bottom, orangeWallR.Bottom);

            // Convert pixel rect to tile range, extended 1 tile out on each side in X.
            int fpLeft   = (int)Math.Floor((float)orangeLeft  / 16f) - 1;
            int fpRight  = (int)Math.Floor((float)orangeRight / 16f) + 1;
            int fpTop    = (int)Math.Floor((float)orangeTop    / 16f);
            int fpBottom = (int)Math.Floor((float)orangeBottom / 16f);

            var touchingDoors = new System.Collections.Generic.HashSet<Point>();

            for (int tx = fpLeft; tx <= fpRight; tx++)
            {
                for (int ty = fpTop; ty <= fpBottom; ty++)
                {
                    if (tx < 0 || ty < 0 || tx >= Main.maxTilesX || ty >= Main.maxTilesY)
                        continue;
                    Tile t = Main.tile[tx, ty];
                    if (!t.HasTile) continue;

                    if (traversing && (t.TileType == TileID.ClosedDoor || t.TileType == TileID.TallGateClosed))
                    {
                        if (WorldGen.IsLockedDoor(tx, ty))
                            continue;
                        bool tallGate = t.TileType == TileID.TallGateClosed;
                        // Normalize ty to the TOP tile of this door column so the stored key
                        // is the same no matter which tile in the 3-tall multi-tile the scan
                        // happens to hit. Without this, a single-pixel shift in Saria's
                        // vertical position changes fpTop/fpBottom, dropping the stored ty
                        // out of the scan range — the open-door tiles then add a different
                        // (tx, otherTy) to touchingDoors, the key isn't found, and the door
                        // is spuriously closed then immediately re-opened on the next tick.
                        int closedTopTy = ty;
                        while (closedTopTy > 0
                               && Main.tile[tx, closedTopTy - 1].HasTile
                               && Main.tile[tx, closedTopTy - 1].TileType == t.TileType)
                            closedTopTy--;

                        // Try spriteDirection first; if blocked try the other side.
                        int dir     = Projectile.spriteDirection;
                        int usedDir = dir;
                        bool opened = tallGate ? WorldGen.ShiftTallGate(tx, ty, false) : WorldGen.OpenDoor(tx, ty, dir);
                        if (!opened && !tallGate)
                        {
                            usedDir = -dir;
                            opened  = WorldGen.OpenDoor(tx, ty, -dir);
                        }

                        if (opened)
                        {
                            // Key is the HINGE column (original tx) at the normalized top tile.
                            // After opening, the hinge tile keeps TileID.OpenDoor so the scan
                            // always finds it at the same position, making the key stable.
                            // Using the panel column (tx+usedDir) was wrong because the panel
                            // often falls outside the narrow wall-probe scan range, so the key
                            // was never matched → spurious close+reopen every tick.
                            var openKey = new Point(tx, closedTopTy);
                            _sariaOpenedDoors.Add(openKey);
                            touchingDoors.Add(openKey);
                            // Broadcast the open so all clients + server update. The owner is
                            // usually a client, so gating on Server alone never synced. Action 0 = open.
                            if (Main.netMode != NetmodeID.SinglePlayer)
                                NetMessage.SendData(MessageID.ToggleDoorState, -1, -1, null, tallGate ? 4 : 0, tx, ty, usedDir);
                            if (_linkCableManual)
                            {
                                PsychicInteractionProjectile.Spawn(Projectile, new Vector2(tx * 16 + 8, ty * 16 + 8));
                            }
                        }
                    }

                    if (t.TileType == TileID.OpenDoor || t.TileType == TileID.TallGateOpen)
                    {
                        // Normalize to the top tile of this open door column so the key here
                        // matches the key stored in _sariaOpenedDoors on the open tick.
                        int openTopTy = ty;
                        while (openTopTy > 0
                               && Main.tile[tx, openTopTy - 1].HasTile
                               && Main.tile[tx, openTopTy - 1].TileType == t.TileType)
                            openTopTy--;
                        touchingDoors.Add(new Point(tx, openTopTy));
                    }
                }
            }

            // Close doors she opened that she's no longer touching.
            var toClose = new System.Collections.Generic.List<Point>();
            foreach (Point dp in _sariaOpenedDoors)
            {
                if (!touchingDoors.Contains(dp))
                    toClose.Add(dp);
            }
            foreach (Point dp in toClose)
            {
                if (dp.X >= 0 && dp.Y >= 0 && dp.X < Main.maxTilesX && dp.Y < Main.maxTilesY)
                {
                    bool tallGate = Main.tile[dp.X, dp.Y].TileType == TileID.TallGateOpen;
                    bool closed = tallGate ? WorldGen.ShiftTallGate(dp.X, dp.Y, true) : WorldGen.CloseDoor(dp.X, dp.Y, false);
                    if (closed || !Main.tile[dp.X, dp.Y].HasTile
                        || (Main.tile[dp.X, dp.Y].TileType != TileID.OpenDoor
                            && Main.tile[dp.X, dp.Y].TileType != TileID.TallGateOpen))
                        _sariaOpenedDoors.Remove(dp);
                    // Broadcast the close so all clients + server update. Action 1 = close.
                    if (closed && Main.netMode != NetmodeID.SinglePlayer)
                        NetMessage.SendData(MessageID.ToggleDoorState, -1, -1, null, tallGate ? 5 : 1, dp.X, dp.Y, 0);
                }
                else
                    _sariaOpenedDoors.Remove(dp);
            }
        }
    }
}
