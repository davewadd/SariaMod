using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.Diagnostics
{
    /// <summary>
    /// Temporary, behavior-neutral trace for Ice WaterBalls that remain at
    /// Saria's hand. Remove this file and its call sites after the lifecycle
    /// failure has been identified.
    ///
    /// Runtime lines are written by SariaDebug to the existing SariaModLogs
    /// folder and are tagged IceWaterBallStuckDiag so they can be filtered.
    /// </summary>
    internal static class IceWaterBallStuckDiagnostics
    {
        internal const int StationarySampleIntervalTicks = 15;

        private const string Tag = "IceWaterBallStuckDiag";

        internal static void LogSpawn(
            Projectile sariaProjectile,
            Projectile waterBallProjectile,
            int spawnFrame,
            int exitFrame)
        {
            Log(
                "Spawn",
                $"saria={sariaProjectile.whoAmI}, "
                    + $"sariaIdentity={sariaProjectile.identity}, "
                    + $"waterBall={waterBallProjectile.whoAmI}, "
                    + $"waterBallIdentity={waterBallProjectile.identity}, "
                    + $"owner={waterBallProjectile.owner}, "
                    + $"spawnFrame={spawnFrame}, "
                    + $"exitFrame={exitFrame}, "
                    + $"ai0={waterBallProjectile.ai[0]}, "
                    + $"ai1={waterBallProjectile.ai[1]}, "
                    + $"center={waterBallProjectile.Center}, "
                    + $"position={waterBallProjectile.position}, "
                    + $"velocity={waterBallProjectile.velocity}, "
                    + $"timeLeft={waterBallProjectile.timeLeft}, "
                    + $"netMode={Main.netMode}.");
        }

        internal static void LogAttachment(
            Projectile projectile,
            string eventName,
            string details)
        {
            if (projectile?.ModProjectile is not IceImbuedWaterBall)
                return;

            Log(
                "Attachment",
                $"event={eventName}, "
                    + $"projectile={projectile.whoAmI}, "
                    + $"identity={projectile.identity}, "
                    + $"owner={projectile.owner}, "
                    + $"center={projectile.Center}, "
                    + $"position={projectile.position}, "
                    + $"velocity={projectile.velocity}, "
                    + $"ai0={projectile.ai[0]}, "
                    + $"ai1={projectile.ai[1]}, "
                    + $"timeLeft={projectile.timeLeft}, "
                    + $"details={details}, "
                    + $"netMode={Main.netMode}.");
        }

        internal static void LogHandoffCheckpoint(
            Projectile sariaProjectile,
            IceImbuedWaterBall waterBall,
            bool attachmentFollowing,
            string checkpoint)
        {
            if (sariaProjectile == null || waterBall == null)
                return;

            Projectile projectile = waterBall.Projectile;
            Saria saria = sariaProjectile.ModProjectile as Saria;

            Log(
                "Handoff",
                $"checkpoint={checkpoint}, "
                    + $"saria={sariaProjectile.whoAmI}, "
                    + $"sariaIdentity={sariaProjectile.identity}, "
                    + $"sequence={(saria?.AttackSequenceId ?? -1)}, "
                    + $"sariaFrame={sariaProjectile.frame}, "
                    + $"sariaAi0={sariaProjectile.ai[0]}, "
                    + $"waterBall={projectile.whoAmI}, "
                    + $"waterBallIdentity={projectile.identity}, "
                    + $"attachmentFollowing={attachmentFollowing}, "
                    + $"releaseCommitted={waterBall.HasReleaseBeenCommitted}, "
                    + $"starting={waterBall.IsStarting}, "
                    + $"expiring={waterBall.IsExpiring}, "
                    + $"center={projectile.Center}, "
                    + $"position={projectile.position}, "
                    + $"velocity={projectile.velocity}, "
                    + $"speed={projectile.velocity.Length()}, "
                    + $"timeLeft={projectile.timeLeft}, "
                    + $"frame={projectile.frame}, "
                    + $"frameCounter={projectile.frameCounter}, "
                        + $"ai0={projectile.ai[0]}, "
                        + $"ai1={projectile.ai[1]}, "
                        + $"netMode={Main.netMode}.");
        }

        internal static void LogProjectileState(
            Projectile projectile,
            string checkpoint,
            bool sariaManaged,
            bool attachmentFollowing,
            bool releaseCommitted,
            bool starting,
            bool expiring,
            int diagnosticCooldown)
        {
            if (projectile?.ModProjectile is not IceImbuedWaterBall)
                return;

            Projectile parent = null;
            if (Main.projectile.IndexInRange((int)projectile.ai[0]))
            {
                Projectile candidate = Main.projectile[(int)projectile.ai[0]];
                if (candidate.active && candidate.ModProjectile is Saria)
                    parent = candidate;
            }

            Log(
                "ProjectileState",
                $"checkpoint={checkpoint}, "
                    + $"projectile={projectile.whoAmI}, "
                    + $"identity={projectile.identity}, "
                    + $"owner={projectile.owner}, "
                    + $"sariaManaged={sariaManaged}, "
                    + $"attachmentFollowing={attachmentFollowing}, "
                    + $"releaseCommitted={releaseCommitted}, "
                    + $"starting={starting}, "
                    + $"expiring={expiring}, "
                    + $"center={projectile.Center}, "
                    + $"position={projectile.position}, "
                    + $"velocity={projectile.velocity}, "
                    + $"speed={projectile.velocity.Length()}, "
                    + $"timeLeft={projectile.timeLeft}, "
                    + $"frame={projectile.frame}, "
                    + $"frameCounter={projectile.frameCounter}, "
                    + $"ai0={projectile.ai[0]}, "
                    + $"ai1={projectile.ai[1]}, "
                    + $"parentActive={parent != null}, "
                    + $"parent={parent?.whoAmI ?? -1}, "
                    + $"parentFrame={parent?.frame ?? -1}, "
                    + $"parentAi0={parent?.ai[0] ?? -1f}, "
                    + $"diagnosticCooldown={diagnosticCooldown}, "
                    + $"netMode={Main.netMode}.");
        }

        internal static void LogReleaseCommand(
            Projectile projectile,
            string source,
            Vector2 requestedVelocity,
            bool releaseCommitted,
            bool expiring)
        {
            if (projectile?.ModProjectile is not IceImbuedWaterBall)
                return;

            Log(
                "ReleaseCommand",
                $"source={source}, "
                    + $"projectile={projectile.whoAmI}, "
                    + $"identity={projectile.identity}, "
                    + $"requestedVelocity={requestedVelocity}, "
                    + $"requestedSpeed={requestedVelocity.Length()}, "
                    + $"existingVelocity={projectile.velocity}, "
                    + $"existingSpeed={projectile.velocity.Length()}, "
                    + $"releaseCommitted={releaseCommitted}, "
                    + $"expiring={expiring}, "
                    + $"center={projectile.Center}, "
                    + $"timeLeft={projectile.timeLeft}, "
                    + $"netMode={Main.netMode}.");
        }

        internal static void LogNoMatchingChildAtRelease(
            Projectile sariaProjectile,
            int transform,
            int channelAttack,
            int scannedProjectiles)
        {
            if (sariaProjectile == null)
                return;

            Log(
                "Handoff",
                $"checkpoint=NoMatchingChildAtRelease, "
                    + $"saria={sariaProjectile.whoAmI}, "
                    + $"sariaIdentity={sariaProjectile.identity}, "
                    + $"owner={sariaProjectile.owner}, "
                    + $"sequence={(sariaProjectile.ModProjectile as Saria)?.AttackSequenceId ?? -1}, "
                    + $"frame={sariaProjectile.frame}, "
                    + $"sariaAi0={sariaProjectile.ai[0]}, "
                    + $"transform={transform}, "
                    + $"channelAttack={channelAttack}, "
                    + $"scannedProjectiles={scannedProjectiles}, "
                    + $"netMode={Main.netMode}.");
        }

        internal static void LogReceiveExtraAI(
            Projectile projectile,
            bool previousReleaseCommitted,
            bool resultingReleaseCommitted,
            bool receivedReleaseCommitted,
            int previousSplashSequence,
            int resultingSplashSequence,
            int receivedSplashSequence,
            bool attachmentFollowing,
            bool sariaManaged,
            bool starting,
            bool expiring)
        {
            if (projectile?.ModProjectile is not IceImbuedWaterBall)
                return;

            Log(
                "NetworkReceive",
                $"checkpoint=ReceiveExtraAI, "
                    + $"projectile={projectile.whoAmI}, "
                    + $"identity={projectile.identity}, "
                    + $"owner={projectile.owner}, "
                    + $"previousReleaseCommitted={previousReleaseCommitted}, "
                    + $"receivedReleaseCommitted={receivedReleaseCommitted}, "
                    + $"resultingReleaseCommitted={resultingReleaseCommitted}, "
                    + $"previousSplashSequence={previousSplashSequence}, "
                    + $"receivedSplashSequence={receivedSplashSequence}, "
                    + $"resultingSplashSequence={resultingSplashSequence}, "
                    + $"attachmentFollowing={attachmentFollowing}, "
                    + $"sariaManaged={sariaManaged}, "
                    + $"starting={starting}, "
                    + $"expiring={expiring}, "
                    + $"center={projectile.Center}, "
                    + $"position={projectile.position}, "
                    + $"velocity={projectile.velocity}, "
                    + $"speed={projectile.velocity.Length()}, "
                    + $"timeLeft={projectile.timeLeft}, "
                    + $"ai0={projectile.ai[0]}, "
                    + $"ai1={projectile.ai[1]}, "
                    + $"netMode={Main.netMode}.");
        }

        private static void Log(string eventName, string details)
        {
            SariaDebug.LogSilent(
                Tag,
                $"event={eventName}, {details}");
        }
    }
}
