using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private void UpdateFollowTrail(Vector2 playerCenter)
        {
            // Owner-only; dots are purely local draw-side data.
            if (Main.myPlayer == Projectile.owner && !_linkCableManual)
            {
                if (!Follow && !_linkCableFollow)
                {
                    // Clear trail when Follow is inactive; reset everything for next session.
                    if (_followTrailDots.Count > 0)
                    {
                        _followTrailDots.Clear();
                        _followTrailDistAccum = 0f;
                    }
                    _followTrailNextNumber = 1;
                    _playerVisibleToSaria  = false;
                    _followTrailLastPos    = playerCenter;
                    if (_followMarkedPosition != Vector2.Zero)
                    {
                        _followMarkedPosition = Vector2.Zero;
                        _followMarkedNumber   = -1;
                        Projectile.netUpdate  = true;
                    }
                    if (_followPath.Count > 0)
                    {
                        _followPath.Clear();
                        _followPathLastGoal = Vector2.Zero;
                        Projectile.netUpdate = true;
                    }
                }
                else if (Follow)
                {
                    // Sight check: player within 500 world units AND clear line to Saria.
                    bool currentlyVisible =
                        Vector2.Distance(playerCenter, Projectile.Center) <= 500f &&
                        Collision.CanHitLine(playerCenter, 1, 1, Projectile.Center, 1, 1);

                    if (currentlyVisible)
                    {
                        // Player is visible — no trail needed; wipe any existing dots.
                        if (_followTrailDots.Count > 0)
                        {
                            _followTrailDots.Clear();
                            _followTrailDistAccum = 0f;
                            _followTrailNextNumber = 1;
                        }
                        _followTrailLastPos = playerCenter;
                    }
                    else
                    {
                        // Falling edge (visible → not visible): reset and immediately drop dot #1.
                        if (_playerVisibleToSaria)
                        {
                            _followTrailDots.Clear();
                            _followTrailDistAccum  = 0f;
                            _followTrailNextNumber = 1;
                            _followTrailDots.Add((playerCenter, _followTrailNextNumber++));
                            _followTrailLastPos = playerCenter;
                        }

                        // Regular distance accumulation and dot placement while out of sight.
                        if (_followTrailLastPos == Vector2.Zero)
                            _followTrailLastPos = playerCenter;

                        float moved = Vector2.Distance(playerCenter, _followTrailLastPos);
                        _followTrailLastPos    = playerCenter;
                        _followTrailDistAccum += moved;

                        if (_followTrailDistAccum >= FollowTrailInterval)
                        {
                            // Use % to drain the full backlog in one step — prevents a fast
                            // jump from building up a remainder that fires a cluster of
                            // delayed dots over the following ticks.
                            _followTrailDistAccum %= FollowTrailInterval;
                            _followTrailDots.Add((playerCenter, _followTrailNextNumber++));
                            if (_followTrailDots.Count > FollowTrailMaxDots)
                                _followTrailDots.RemoveAt(0);
                        }
                    }

                    _playerVisibleToSaria = currentlyVisible;

                    // Marked location selection.
                    // When player is within FollowMarkerRange with clear LoS, path directly to them.
                    // Otherwise target the highest-numbered visible trail dot.
                    bool playerNearAndVisible =
                        Vector2.Distance(playerCenter, Projectile.Center) <= FollowMarkerRange &&
                        Collision.CanHitLine(playerCenter, 1, 1, Projectile.Center, 1, 1);

                    Vector2 newMarked       = Vector2.Zero;
                    int     newMarkedNumber = -1;
                    if (playerNearAndVisible)
                    {
                        // Direct sight to player — path straight to them for the final approach.
                        newMarked       = playerCenter;
                        newMarkedNumber = int.MaxValue;
                    }
                    else if (_followTrailDots.Count == 0)
                    {
                        // No dots and player not visible — place one at player's position immediately.
                        int newNum = _followTrailNextNumber++;
                        _followTrailDots.Add((playerCenter, newNum));
                        newMarked       = playerCenter;
                        newMarkedNumber = newNum;
                        Projectile.netUpdate = true;
                    }
                    else if (_followTrailDots.Count > 0)
                    {
                        // Prefer highest-numbered dot within FollowMarkerRange with clear LoS from Saria.
                        int     bestNumber = -1;
                        Vector2 bestPos    = Vector2.Zero;
                        for (int di = 0; di < _followTrailDots.Count; di++)
                        {
                            var dot = _followTrailDots[di];
                            if (Vector2.Distance(Projectile.Center, dot.Position) <= FollowMarkerRange &&
                                Collision.CanHitLine(Projectile.Center, 1, 1, dot.Position, 1, 1) &&
                                dot.Number > bestNumber)
                            {
                                bestNumber = dot.Number;
                                bestPos    = dot.Position;
                            }
                        }
                        // Fall back to oldest dot if none are visible within range.
                        if (bestPos != Vector2.Zero)
                        {
                            newMarked       = bestPos;
                            newMarkedNumber = bestNumber;
                        }
                        else
                        {
                            newMarked       = _followTrailDots[0].Position;
                            newMarkedNumber = _followTrailDots[0].Number;
                        }

                        // Shortcut: scan within FollowShortcutRange for a higher-numbered dot
                        // with clear LoS. If found, skip ahead to it and prune all dots below it.
                        int     shortcutBestNumber = newMarkedNumber;
                        Vector2 shortcutBestPos    = Vector2.Zero;
                        for (int di = 0; di < _followTrailDots.Count; di++)
                        {
                            var dot = _followTrailDots[di];
                            if (dot.Number > shortcutBestNumber &&
                                Vector2.Distance(Projectile.Center, dot.Position) <= FollowShortcutRange &&
                                Collision.CanHitLine(Projectile.Center, 1, 1, dot.Position, 1, 1))
                            {
                                shortcutBestNumber = dot.Number;
                                shortcutBestPos    = dot.Position;
                            }
                        }
                        if (shortcutBestPos != Vector2.Zero)
                        {
                            // Prune all dots with a number lower than the shortcut target.
                            for (int di = _followTrailDots.Count - 1; di >= 0; di--)
                            {
                                if (_followTrailDots[di].Number < shortcutBestNumber)
                                    _followTrailDots.RemoveAt(di);
                            }
                            newMarked       = shortcutBestPos;
                            newMarkedNumber = shortcutBestNumber;
                        }
                    }

                    bool markMoved   = Vector2.DistanceSquared(_followMarkedPosition, newMarked) > (8f * 8f);
                    bool numberShift = _followMarkedNumber != newMarkedNumber;
                    _followMarkedPosition = newMarked;
                    _followMarkedNumber   = newMarkedNumber;
                    if (markMoved || numberShift)
                        Projectile.netUpdate = true;

                    // A* path planning to the marked location (owner-only).
                    // Runs only when a marked dot exists; recomputes on goal change
                    // or on the FollowPathRecalcTicks throttle. The resulting tile
                    // trail is synced to all clients (path change => netUpdate).
                    if (_followMarkedPosition != Vector2.Zero)
                    {
                        if (_followPathTimer > 0)
                            _followPathTimer--;

                        bool goalChanged = Vector2.DistanceSquared(_followPathLastGoal, _followMarkedPosition) > (8f * 8f);
                        // Only run the periodic timer replan when she has no active path
                        // (empty or already at the last node) — avoids resetting mid-traversal.
                        bool pathActive = _followPath.Count > 0 &&
                                          _followPathIndex < _followPath.Count - 1;
                        // Wall-block exception: if a wall is blocking her direction toward the
                        // current waypoint while mid-path, allow an immediate replan so she can
                        // route around newly placed tiles.
                        bool wallBlockingPath = false;
                        if (pathActive && _followPathIndex < _followPath.Count)
                        {
                            Vector2 toNext = _followPath[_followPathIndex] - SariaNavRef;
                            if ((_wallPausedLeft  && toNext.X < 0f) ||
                                (_wallPausedRight && toNext.X > 0f))
                                wallBlockingPath = true;
                        }
                        if (goalChanged || wallBlockingPath || (!pathActive && _followPathTimer <= 0))
                        {
                            _followPathTimer    = FollowPathRecalcTicks;
                            _followPathLastGoal = _followMarkedPosition;

                            float pathAllowance = _followMarkedNumber == int.MaxValue
                                ? FollowPathPlayerAllowance
                                : FollowPathAllowance;
                            var newPath = SariaPathfinder.FindPath(
                                SariaNavRef, _followMarkedPosition,
                                FollowPathFootprintWidth, FollowPathFootprintHeight,
                                pathAllowance, Transform == 1);

                            if (!FollowPathsEqual(_followPath, newPath))
                            {
                                _followPath.Clear();
                                if (newPath != null)
                                    _followPath.AddRange(newPath);
                                _followPathIndex = 0;
                                Projectile.netUpdate = true;
                            }

                            // A* failed — path is null or empty and we have no existing path.
                            // Trigger the path-blocked teleport if not already running.
                            bool pathFailed = (_followPath.Count == 0) && _pathTeleportTimer <= 0
                                              && _inWallTeleportTimer <= 0;
                            if (pathFailed && _followMarkedPosition != Vector2.Zero)
                            {
                                float distToGoal = Vector2.Distance(SariaNavRef, _followMarkedPosition);
                                const float directThresholdPx = PathTeleportDirectTiles * 16f;

                                if (distToGoal > directThresholdPx)
                                {
                                    // Too far — teleport directly on top of the dot.
                                    _pathTeleportTarget = _followMarkedPosition;
                                }
                                else
                                {
                                    // Nearby — run reverse A* from dot toward Saria for
                                    // the closest reachable landing spot.
                                    var reversePath = SariaPathfinder.FindPath(
                                        _followMarkedPosition, SariaNavRef,
                                        FollowPathFootprintWidth, FollowPathFootprintHeight,
                                        FollowPathAllowance, Transform == 1);
                                    _pathTeleportTarget = (reversePath != null && reversePath.Count > 0)
                                        ? reversePath[0]
                                        : _followMarkedPosition;
                                }

                                // Lock destination and start 5-second wind-up.
                                _pathTeleportTimer = PathTeleportDuration;
                                StartTeleportWindUp(_pathTeleportTarget, PathTeleportDuration);
                            }
                        }
                    }
                    else if (_followPath.Count > 0)
                    {
                        // Marked location cleared while following — drop the path.
                        _followPath.Clear();
                        _followPathLastGoal = Vector2.Zero;
                        Projectile.netUpdate = true;
                    }
                }
                else if (_linkCableFollow)
                {
                    UpdateDirectFollowPath(FollowPathPlayerAllowance);
                }
            }
        }
    }
}
