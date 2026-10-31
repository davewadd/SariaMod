using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private void UpdateDirectFollowPath(float allowance)
        {
            // LinkCable A* planning: same path machinery as Follow but no trail dots.
            // _followMarkedPosition is already set to LinkCableTarget above.
            if (_followMarkedPosition != Vector2.Zero)
            {
                if (_followPathTimer > 0)
                    _followPathTimer--;

                bool goalChanged = Vector2.DistanceSquared(_followPathLastGoal, _followMarkedPosition) > (8f * 8f);
                bool pathActive  = _followPath.Count > 0 && _followPathIndex < _followPath.Count - 1;
                // Arrival deadzone: if she's resting near the marker with no active
                // path, don't re-path. This lets the ground probes nudge her for
                // clearance without A* yanking her back to the exact tile every tick.
                bool restingAtMarker = !pathActive
                    && Vector2.Distance(SariaNavRef, _followMarkedPosition) <= LinkCableArrivalDeadzone;
                bool wallBlockingPath = false;
                if (pathActive && _followPathIndex < _followPath.Count)
                {
                    Vector2 toNext = _followPath[_followPathIndex] - SariaNavRef;
                    if ((_wallPausedLeft  && toNext.X < 0f) ||
                        (_wallPausedRight && toNext.X > 0f))
                        wallBlockingPath = true;
                }
                if (!restingAtMarker && (goalChanged || wallBlockingPath || (!pathActive && _followPathTimer <= 0)))
                {
                    _followPathTimer    = FollowPathRecalcTicks;
                    _followPathLastGoal = _followMarkedPosition;

                    var newPath = SariaPathfinder.FindPath(
                        SariaNavRef, _followMarkedPosition,
                        FollowPathFootprintWidth, FollowPathFootprintHeight,
                        allowance, Transform == 1);

                    if (!FollowPathsEqual(_followPath, newPath))
                    {
                        _followPath.Clear();
                        if (newPath != null)
                            _followPath.AddRange(newPath);
                        _followPathIndex = 0;
                        Projectile.netUpdate = true;
                    }

                    // Teleport fallback if A* fails.
                    bool pathFailed = (_followPath.Count == 0) && _pathTeleportTimer <= 0
                                      && _inWallTeleportTimer <= 0;
                    if (pathFailed)
                    {
                        float distToGoal = Vector2.Distance(SariaNavRef, _followMarkedPosition);
                        const float directThresholdPx = PathTeleportDirectTiles * 16f;
                        if (distToGoal > directThresholdPx)
                        {
                            _pathTeleportTarget = _followMarkedPosition;
                        }
                        else
                        {
                            var reversePath = SariaPathfinder.FindPath(
                                _followMarkedPosition, SariaNavRef,
                                FollowPathFootprintWidth, FollowPathFootprintHeight,
                                allowance, Transform == 1);
                            _pathTeleportTarget = (reversePath != null && reversePath.Count > 0)
                                ? reversePath[0]
                                : _followMarkedPosition;
                        }
                        _pathTeleportTimer = PathTeleportDuration;
                        StartTeleportWindUp(_pathTeleportTarget, PathTeleportDuration);
                    }
                }
            }
            else if (_followPath.Count > 0)
            {
                _followPath.Clear();
                _followPathLastGoal = Vector2.Zero;
                Projectile.netUpdate = true;
            }
        }

        private Vector2 GetFollowPathDirection()
        {
            Vector2 direction;
            // Path exists — steer toward the current waypoint, bypassing
            // the separation halt so she keeps walking even when far away.
            // Clamp index in case the path shrank since last tick.
            if (_followPathIndex >= _followPath.Count)
                _followPathIndex = _followPath.Count - 1;

            bool atLastNode = _followPathIndex == _followPath.Count - 1;

            // Advance intermediate waypoints when close enough.
            // Owner-only: each client's SariaNavRef drifts slightly between syncs,
            // so letting all clients advance independently causes them to target
            // different waypoints and produce opposing velocity vectors → jitter.
            // The owner advances and immediately syncs the new index via netUpdate
            // so clients converge to the same waypoint within a frame or two.
            if (Main.myPlayer == Projectile.owner)
            {
                bool didAdvance = false;
                while (!atLastNode &&
                       Vector2.Distance(SariaNavRef, _followPath[_followPathIndex]) <= 28f)
                {
                    _followPathIndex++;
                    atLastNode = _followPathIndex == _followPath.Count - 1;
                    didAdvance = true;
                }
                if (didAdvance)
                    Projectile.netUpdate = true;
            }

            Vector2 toWaypoint = _followPath[_followPathIndex] - SariaNavRef;
            float dist = toWaypoint.Length();

            if (atLastNode)
            {
                // Final node: arrived.
                if (dist <= 16f)
                {
                    // State mutations are owner-only so non-owner clients never
                    // clear the path prematurely on their locally extrapolated position.
                    if (Main.myPlayer == Projectile.owner)
                    {
                        if (Follow)
                        {
                            // Cursed mode: consume the trail dot and clear the mark so
                            // the next evaluation can pick the next dot.
                            for (int di = _followTrailDots.Count - 1; di >= 0; di--)
                            {
                                if (_followTrailDots[di].Position == _followMarkedPosition)
                                {
                                    _followTrailDots.RemoveAt(di);
                                    break;
                                }
                            }
                            _followPath.Clear();
                            _followPathLastGoal   = Vector2.Zero;
                            _followMarkedPosition = Vector2.Zero;
                            _followMarkedNumber   = -1;
                            Projectile.netUpdate  = true;
                        }
                        else
                        {
                            // LinkCable mode: arrived at marker — hold position, clear path
                            // but keep _followMarkedPosition so she stays put.
                            _followPath.Clear();
                            _followPathLastGoal = Vector2.Zero;
                            Projectile.netUpdate = true;
                        }
                    }
                    direction = Vector2.Zero;
                }
                else
                {
                    // Approaching final node: scale force by distance so she
                    // decelerates smoothly rather than oscillating.
                    float scale = Math.Min(dist, 100f);
                    direction = dist > 0.01f ? toWaypoint / dist * scale : Vector2.Zero;
                }
            }
            else
            {
                // Intermediate node: full saturated force.
                direction = dist > 0.01f ? toWaypoint / dist * 100f : Vector2.Zero;
            }

            // Keep speed-scale at 1 while following path (no bleed-off).
            _cursedSpeedScale   = Math.Min(_cursedSpeedScale + 0.04f, 1f);
            _cursedSeparated    = false;
            return direction;
        }

        private void UpdateFollowRecovery(Player player)
        {
            // InWall detection — uses the body-fit box and orange box to detect solid tile coverage.
            {
                Vector2 iwSpritePos = new Vector2(
                    (int)Projectile.position.X,
                    (float)Math.Round(Projectile.position.Y));

                SariaDetector.GetFacingDir(_detectorConfigs[0].RotationDegrees, out int iw0x, out int iw0y);
                SariaDetector.GetFacingDir(_detectorConfigs[2].RotationDegrees, out int iw2x, out int iw2y);
                SariaDetector.GetFacingDir(_detectorConfigs[3].RotationDegrees, out int iw3x, out int iw3y);

                SariaDetector.GetProbeRects(in _detectorConfigs[0], iwSpritePos, iw0x, iw0y,
                    out _, out Rectangle iwFeet, out _,
                    Projectile.width, Projectile.spriteDirection);
                SariaDetector.GetProbeRects(in _detectorConfigs[2], iwSpritePos, iw2x, iw2y,
                    out Rectangle iwWallLPink, out Rectangle iwWallL, out _);
                SariaDetector.GetProbeRects(in _detectorConfigs[3], iwSpritePos, iw3x, iw3y,
                    out Rectangle iwWallRPink, out Rectangle iwWallR, out _);

                // Body-fit box scan (inner green faces + feet bottom).
                // bBottom stops one pixel above the feet green bottom so the ground
                // tile itself is never counted — prevents false positives when moving fast.
                Rectangle detectorBody = GetDetectorBodyRect(iwSpritePos, Projectile.width, Projectile.spriteDirection);
                int bLeft = detectorBody.Left;
                int bRight = detectorBody.Right;
                int bTop = detectorBody.Top;
                int bBottom = detectorBody.Bottom - 3;

                int tLeft   = bLeft  / 16;
                int tRight  = (bRight  - 1) / 16;
                int tTop    = bTop    / 16;
                int tBottom = (bBottom - 1) / 16;

                int total = 0, solid = 0;
                for (int tx = tLeft; tx <= tRight; tx++)
                {
                    for (int ty = tTop; ty <= tBottom; ty++)
                    {
                        total++;
                        if (tx < 0 || ty < 0 || tx >= Main.maxTilesX || ty >= Main.maxTilesY)
                        { solid++; continue; }
                        Tile t = Main.tile[tx, ty];
                        if (t.HasTile && Main.tileSolid[t.TileType]
                            && !Main.tileSolidTop[t.TileType] && !t.IsActuated
                            && t.Slope == SlopeType.Solid && !t.IsHalfBlock)
                            solid++;
                    }
                }
                bool overallCoverage = total > 0 && (float)solid / total >= 0.25f;

                int tCenterX = (bLeft + bRight) / 2 / 16;
                bool spineSolid = true;
                for (int ty = tTop; ty <= tBottom; ty++)
                {
                    if (tCenterX < 0 || ty < 0 || tCenterX >= Main.maxTilesX || ty >= Main.maxTilesY)
                        continue;
                    Tile t = Main.tile[tCenterX, ty];
                    if (!(t.HasTile && Main.tileSolid[t.TileType]
                          && !Main.tileSolidTop[t.TileType] && !t.IsActuated))
                    { spineSolid = false; break; }
                }
                if (tTop > tBottom) spineSolid = false;

                // Orange box scan (wall probe pink rects) — 40% coverage triggers inwall.
                int obLeft   = iwWallLPink.Left;
                int obRight  = iwWallRPink.Right - 2;
                int obTop    = Math.Min(iwWallLPink.Top,    iwWallRPink.Top);
                int obBottom = Math.Max(iwWallLPink.Bottom, iwWallRPink.Bottom);

                int obTLeft   = obLeft  / 16;
                int obTRight  = (obRight  - 1) / 16;
                int obTTop    = obTop    / 16;
                int obTBottom = (obBottom - 1) / 16;

                int obTotal = 0, obSolid = 0;
                for (int tx = obTLeft; tx <= obTRight; tx++)
                {
                    for (int ty = obTTop; ty <= obTBottom; ty++)
                    {
                        obTotal++;
                        if (tx < 0 || ty < 0 || tx >= Main.maxTilesX || ty >= Main.maxTilesY)
                        { obSolid++; continue; }
                        Tile t = Main.tile[tx, ty];
                        if (t.HasTile && Main.tileSolid[t.TileType]
                            && !Main.tileSolidTop[t.TileType] && !t.IsActuated)
                            obSolid++;
                    }
                }
                bool orangeCoverage = obTotal > 0 && (float)obSolid / obTotal >= 0.25f;

                _inWall = overallCoverage || spineSolid || orangeCoverage;
                _dbgOverallCoverage = total > 0 ? (float)solid / total : 0f;
                _dbgOrangeCoverage  = obTotal > 0 ? (float)obSolid / obTotal : 0f;
            }

            // Escape-target search and teleport state machine — owner-only.
            // Phase 1: _inWall true → _inWallStuckTimer counts up to InWallStuckThreshold.
            // Phase 2: threshold reached → _inWallTeleportTimer set to InWallTeleportDuration;
            //          target locked, cannot be changed, stuck timer halted.
            // Phase 3: teleport timer reaches 0 → teleport executed, everything reset.
            if (Main.myPlayer == Projectile.owner)
            {
                if (_inWallTeleportTimer > 0)
                {
                    // ── Teleport phase: target is locked, count down ──
                    _inWallTeleportTimer--;

                    if (_inWallTeleportTimer == 0)
                    {
                        // Execute teleport.
                        if (_inWallEscapeTarget != Vector2.Zero)
                        {
                            // Align body-fit box bottom (spritePos.Y + 76) with the footprint bottom.
                            const float bBottomOffset     = 76f;
                            float footprintHalfPx = FollowPathFootprintHeight * 8f; // 3 * 8 = 24
                            Projectile.position = new Vector2(
                                _inWallEscapeTarget.X - Projectile.width  * 0.5f,
                                _inWallEscapeTarget.Y + footprintHalfPx - bBottomOffset);
                            Projectile.velocity  = Vector2.Zero;
                            Projectile.netUpdate = true;
                        }
                        // Reset all in-wall escape state.
                        bool wasInWallEscape = _pathTeleportTimer <= 0 && _idleTeleportTimer <= 0;
                        _inWallEscapeTarget = Vector2.Zero;
                        _inWallStuckTimer   = 0;
                        _tpActiveDuration   = 0;

                        // Re-enable probes after a pure in-wall escape teleport so she
                        // snaps back to normal collision handling at the new position.
                        if (wasInWallEscape)
                            ProbesActive = true;

                        // If this was a path-teleport, clear the path so she replans from
                        // the new position rather than resuming the old broken path.
                        if (_pathTeleportTimer > 0)
                        {
                            _pathTeleportTimer    = 0;
                            _pathTeleportTarget   = Vector2.Zero;
                            _followPath.Clear();
                            _followPathLastGoal   = Vector2.Zero;
                            Projectile.netUpdate  = true;
                        }

                        // If this was an idle far-teleport, clear its state.
                        if (_idleTeleportTimer > 0)
                        {
                            _idleTeleportTimer  = 0;
                            _idleTeleportTarget = Vector2.Zero;
                        }
                    }
                }
                else if (_inWall)
                {
                    // ── Phase 1: accumulate stuck time ──
                    _inWallStuckTimer++;

                    // Search for escape target every tick while stuck so it stays fresh.
                    // Priority target depends on separation state:
                    //   _cursedSeparated true  → bias toward player (she wants to get back)
                    //   _cursedSeparated false → bias toward marked location (continue the path)
                    int iwOriginX = (int)Math.Floor(Projectile.Center.X / 16f) - FollowPathFootprintWidth  / 2;
                    int iwOriginY = (int)Math.Floor(Projectile.Center.Y / 16f) - FollowPathFootprintHeight / 2;
                    var iwOrigin = new Microsoft.Xna.Framework.Point(iwOriginX, iwOriginY);

                    Vector2 iwPriority = _cursedSeparated
                        ? (_followMarkedPosition != Vector2.Zero ? _followMarkedPosition : player.Center)
                        : player.Center;

                    var iwCandidate = SariaPathfinder.NudgeTowardTarget(
                        iwOrigin, FollowPathFootprintWidth, FollowPathFootprintHeight, iwPriority);

                    _inWallEscapeTarget = iwCandidate.X != int.MinValue
                        ? new Vector2(
                            (iwCandidate.X + FollowPathFootprintWidth  * 0.5f) * 16f,
                            (iwCandidate.Y + FollowPathFootprintHeight * 0.5f) * 16f)
                        : Vector2.Zero;

                    // Threshold reached → lock target and enter teleport phase.
                    if (_inWallStuckTimer >= InWallStuckThreshold && _inWallEscapeTarget != Vector2.Zero)
                    {
                        // Target is now frozen for the entire teleport wind-up.
                        StartTeleportWindUp(_inWallEscapeTarget, InWallTeleportDuration);
                    }
                }
                else
                {
                    // Not stuck — reset both timers and clear target.
                    _inWallStuckTimer   = 0;
                    _inWallEscapeTarget = Vector2.Zero;
                    // Note: _inWallTeleportTimer is NOT reset here; once teleport is
                    // committed it runs to completion even if _inWall briefly clears.
                }
            }
        }
    }
}
