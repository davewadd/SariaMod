namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private bool ShowFollowRouteDebug => Follow || _linkCableFollow;
        private bool ShowControlledHeadSuppression => _linkCableManual;
        internal string DescribeRelaxedFollow(int tick) =>
            $"follow tick={tick} relaxed={RelaxedFollowEnabled} follow={Follow} position={Projectile.position} velocity={Projectile.velocity}"
            + $" dots={_followTrailDots.Count} marker={_followMarkedNumber}:{_followMarkedPosition} node={_followPathIndex}/{_followPath.Count} teleport={_pathTeleportTimer}";
    }
}
