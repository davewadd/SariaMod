using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.Performance
{
    internal static class SariaFollowPerformanceDiagnostics
    {
        internal static void ReusedFailedPath() => PerformanceProfiler.IncrementCounter(PerformanceCounter.SariaPathCacheHits);
        internal static PerformanceScope BeginPathSearch()
        {
            PerformanceProfiler.IncrementCounter(PerformanceCounter.SariaPathSearches);
            return PerformanceProfiler.Measure(PerformanceCategory.SariaPathfinding);
        }

        // Return the original result without copying or changing the planner's route.
        internal static List<Vector2> PathResult(List<Vector2> path, int expanded, bool nodeLimit = false)
        {
            PerformanceProfiler.IncrementCounter(PerformanceCounter.SariaPathExpandedNodes, expanded);
            if (path == null)
                PerformanceProfiler.IncrementCounter(PerformanceCounter.SariaPathFailures);
            if (nodeLimit)
                PerformanceProfiler.IncrementCounter(PerformanceCounter.SariaPathNodeLimits);
            return path;
        }

        internal static SariaFollowPerformanceEntry[] CaptureStates()
        {
            var states = new List<SariaFollowPerformanceEntry>();
            if (Main.projectile != null)
                foreach (var projectile in Main.projectile)
                    if (projectile != null && projectile.active && projectile.ModProjectile is Saria saria)
                        states.Add(new(projectile.whoAmI, projectile.identity, projectile.owner,
                            saria.GetFollowPerformanceState()));
            return states.ToArray();
        }
    }

    internal readonly record struct SariaFollowPerformanceEntry(
        int Slot, int Identity, int Owner, SariaFollowPerformanceState State);

    // Value snapshots avoid per-update allocations and preserve the state before
    // the background writer serializes a slow entity. Timings remain inclusive.
    internal readonly record struct SariaFollowPerformanceState(
        bool Follow, bool Relaxed, bool Cursed, bool LinkCableFollow,
        bool Manual, bool Remote, int Form, float X, float Y, float VelocityX,
        float VelocityY, int TrailDots, int Marker, float GoalX, float GoalY,
        int PathNodes, int PathIndex, int RepathTicks, int TeleportTicks,
        bool WallLeft, bool WallRight);

    internal struct SariaFollowPerformanceTotals
    {
        private int followers, dots, nodes, teleports;

        internal void Observe(Saria saria)
        {
            var state = saria.GetFollowPerformanceState();
            if (!state.Follow && !state.LinkCableFollow) return;
            followers++;
            dots += state.TrailDots;
            nodes += state.PathNodes;
            if (state.TeleportTicks > 0) teleports++;
        }

        internal void Publish()
        {
            PerformanceProfiler.SetCounter(PerformanceCounter.SariaFollowing, followers);
            PerformanceProfiler.SetCounter(PerformanceCounter.SariaFollowTrailDots, dots);
            PerformanceProfiler.SetCounter(PerformanceCounter.SariaFollowPathNodes, nodes);
            PerformanceProfiler.SetCounter(PerformanceCounter.SariaFollowTeleporting, teleports);
        }
    }
}

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        internal Performance.SariaFollowPerformanceState GetFollowPerformanceState() => new(
            Follow, RelaxedFollowEnabled, Cursed, _linkCableFollow,
            _linkCableManual, IsRemoteClient, Transform, Projectile.position.X,
            Projectile.position.Y, Projectile.velocity.X, Projectile.velocity.Y,
            _followTrailDots.Count, _followMarkedNumber, _followMarkedPosition.X,
            _followMarkedPosition.Y, _followPath.Count, _followPathIndex,
            _followPathTimer, _pathTeleportTimer, _wallPausedLeft, _wallPausedRight);
    }
}
