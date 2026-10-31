using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SariaMod.Diagnostics;
using SariaMod.Items.Sapphire;

namespace SariaMod.Items.Strange
{
    internal enum SariaAttackAttachmentPhase : byte
    {
        None,
        FollowingHand,
        Detached
    }

    /// <summary>
    /// Shared hand-following lifecycle for Saria attack effects. Individual
    /// effects only receive normal projectile state; this controller owns the
    /// optional attachment and release behavior.
    /// </summary>
    internal static class SariaAttackAttachment
    {
        internal static int SpawnFollowingProjectile(
            Projectile saria,
            Vector2 center,
            Vector2 velocity,
            int projectileType,
            int damage,
            float knockback,
            int owner,
            int spawnFrame,
            int exitFrame,
            float ai0 = 0f,
            float ai1 = 0f)
        {
            int projectileIndex = Projectile.NewProjectile(
                saria.GetSource_FromThis(),
                center,
                velocity,
                projectileType,
                damage,
                knockback,
                owner,
                ai0,
                ai1);

            if (!Main.projectile.IndexInRange(projectileIndex))
                return projectileIndex;

            Projectile effect = Main.projectile[projectileIndex];
            effect.Center = center;
            if (effect.ModProjectile is WaterBall waterBall)
                waterBall.SynchronizeVisualLayerCenters();
            effect.GetGlobalProjectile<SariaAttackAttachmentGlobalProjectile>()
                .Configure(effect, saria, spawnFrame, exitFrame);

            return projectileIndex;
        }
    }

    public sealed class SariaAttackAttachmentGlobalProjectile : GlobalProjectile
    {
        private const float HandFollowLerp = 0.85f;
        private const int ParentLookupGraceTicks = 30;

        private SariaAttackAttachmentPhase phase;
        private int parentOwner = -1;
        private int parentIdentity = -1;
        private int parentWhoAmI = -1;
        private int expectedAttackSequence;
        private int expectedTransform;
        private int expectedChannelAttack;
        private float expectedAttackState;
        private int spawnFrame;
        private int exitFrame;
        private int lastParentFrame = -1;
        private int parentLookupTicks;
        private bool pendingInitialSync;

        public override bool InstancePerEntity => true;

        internal void Configure(
            Projectile effect,
            Projectile saria,
            int configuredSpawnFrame,
            int configuredExitFrame)
        {
            if (saria.ModProjectile is not Saria sariaModProjectile)
                return;

            phase = SariaAttackAttachmentPhase.FollowingHand;
            parentOwner = saria.owner;
            parentIdentity = saria.identity;
            parentWhoAmI = saria.whoAmI;
            expectedAttackSequence = sariaModProjectile.AttackSequenceId;
            expectedTransform = sariaModProjectile.Transform;
            expectedChannelAttack = sariaModProjectile.ChannelAttack;
            expectedAttackState = saria.ai[0];
            spawnFrame = configuredSpawnFrame;
            exitFrame = configuredExitFrame;
            if (exitFrame <= spawnFrame
                && SariaAttackMarkedSpot.TryGetLastMarkedFrame(saria, out int lastMarkedFrame))
            {
                exitFrame = lastMarkedFrame;
            }

            lastParentFrame = saria.frame;
            parentLookupTicks = 0;
            _releasePosition = Vector2.Zero;
            _hasReleasePosition = false;
            pendingInitialSync = true;
            effect.netUpdate = true;
            IceWaterBallStuckDiagnostics.LogAttachment(
                effect,
                "Configure",
                $"parent={parentIdentity}, "
                    + $"parentWhoAmI={parentWhoAmI}, "
                    + $"sequence={expectedAttackSequence}, "
                    + $"spawnFrame={spawnFrame}, "
                    + $"exitFrame={exitFrame}, "
                    + $"sariaFrame={saria.frame}.");

#if DEBUG
            SariaDebug.LogSilent(
                "SariaAttackAttachment",
                $"Attached effect type={effect.type}, identity={effect.identity}, "
                    + $"parent={parentIdentity}, sequence={expectedAttackSequence}, "
                    + $"frames={spawnFrame}->{exitFrame}.");
#endif
        }

        public override bool PreAI(Projectile projectile)
        {
            // NewProjectile sends before Configure, and Update clears netUpdate
            // before AI. Request the configured snapshot from inside the first AI.
            if (pendingInitialSync && IsLifecycleAuthority(projectile))
            {
                pendingInitialSync = false;
                projectile.netUpdate = true;
            }

            if (phase != SariaAttackAttachmentPhase.FollowingHand)
                return true;

            Projectile saria = FindParentSaria();
            if (saria == null)
            {
                parentLookupTicks++;
                if (IsLifecycleAuthority(projectile)
                    && parentLookupTicks > ParentLookupGraceTicks)
                {
                    Detach(projectile, "ParentMissing");
                }

                return true;
            }

            parentLookupTicks = 0;
            if (IsLifecycleAuthority(projectile)
                && ShouldDetachForParentState(saria))
            {
                Detach(projectile, "AttackInterrupted");
                return true;
            }

            if (phase != SariaAttackAttachmentPhase.FollowingHand)
                return true;

            if (SariaAttackMarkedSpot.TryGetInterpolatedMarkedSpotPosition(
                saria,
                saria.frame + 0.5f,
                out Vector2 handPosition))
            {
                projectile.Center = Vector2.Lerp(
                    projectile.Center,
                    handPosition,
                    HandFollowLerp);
            }

            return true;
        }

        public override bool ShouldUpdatePosition(Projectile projectile)
        {
            return phase != SariaAttackAttachmentPhase.FollowingHand;
        }

        internal static bool IsFollowingHand(Projectile projectile)
        {
            return projectile != null
                && projectile.GetGlobalProjectile<SariaAttackAttachmentGlobalProjectile>()
                    .phase == SariaAttackAttachmentPhase.FollowingHand;
        }

        public override void SendExtraAI(
            Projectile projectile,
            BitWriter bitWriter,
            BinaryWriter binaryWriter)
        {
            bool configured = phase != SariaAttackAttachmentPhase.None;
            bitWriter.WriteBit(configured);
            if (!configured)
                return;

            binaryWriter.Write((byte)phase);
            binaryWriter.Write(parentOwner);
            binaryWriter.Write(parentIdentity);
            binaryWriter.Write(expectedAttackSequence);
            binaryWriter.Write(expectedTransform);
            binaryWriter.Write(expectedChannelAttack);
            binaryWriter.Write(expectedAttackState);
            binaryWriter.Write(spawnFrame);
            binaryWriter.Write(exitFrame);
            binaryWriter.Write(lastParentFrame);
        }

        public override void ReceiveExtraAI(
            Projectile projectile,
            BitReader bitReader,
            BinaryReader binaryReader)
        {
            pendingInitialSync = false;
            if (!bitReader.ReadBit())
            {
                Reset();
                return;
            }

            phase = (SariaAttackAttachmentPhase)binaryReader.ReadByte();
            parentOwner = binaryReader.ReadInt32();
            parentIdentity = binaryReader.ReadInt32();
            expectedAttackSequence = binaryReader.ReadInt32();
            expectedTransform = binaryReader.ReadInt32();
            expectedChannelAttack = binaryReader.ReadInt32();
            expectedAttackState = binaryReader.ReadSingle();
            spawnFrame = binaryReader.ReadInt32();
            exitFrame = binaryReader.ReadInt32();
            lastParentFrame = binaryReader.ReadInt32();
            parentWhoAmI = -1;
            parentLookupTicks = 0;
        }

        private bool ShouldDetachForParentState(Projectile saria)
        {
            if (saria.ModProjectile is not Saria sariaModProjectile)
                return true;

            if (sariaModProjectile.AttackSequenceId != expectedAttackSequence
                || sariaModProjectile.Transform != expectedTransform
                || sariaModProjectile.ChannelAttack != expectedChannelAttack
                || Math.Abs(saria.ai[0] - expectedAttackState) > 0.01f)
            {
                return true;
            }

            if (saria.frame < spawnFrame)
                return true;

            if (lastParentFrame >= spawnFrame
                && saria.frame > lastParentFrame + 1)
            {
                return true;
            }

            if (saria.frame >= exitFrame)
            {
                if (SariaAttackMarkedSpot.TryGetMarkedSpotPosition(
                    saria,
                    exitFrame,
                    out Vector2 releasePosition))
                {
                    _releasePosition = releasePosition;
                    _hasReleasePosition = true;
                }

                return true;
            }

            lastParentFrame = saria.frame;
            return false;
        }

        private Vector2 _releasePosition;
        private bool _hasReleasePosition;

        private void Detach(Projectile projectile, string reason)
        {
            if (phase != SariaAttackAttachmentPhase.FollowingHand)
                return;

            if (_hasReleasePosition)
                projectile.Center = _releasePosition;

            phase = SariaAttackAttachmentPhase.Detached;
            projectile.netUpdate = true;
            IceWaterBallStuckDiagnostics.LogAttachment(
                projectile,
                "Detach",
                $"reason={reason}, "
                    + $"parent={parentIdentity}, "
                    + $"parentWhoAmI={parentWhoAmI}, "
                    + $"sequence={expectedAttackSequence}, "
                    + $"spawnFrame={spawnFrame}, "
                    + $"exitFrame={exitFrame}, "
                    + $"releasePositionCached={_hasReleasePosition}.");

#if DEBUG
            SariaDebug.LogSilent(
                "SariaAttackAttachment",
                $"Detached effect type={projectile.type}, identity={projectile.identity}, "
                    + $"reason={reason}, center={projectile.Center}, velocity={projectile.velocity}.");
#endif
        }

        private Projectile FindParentSaria()
        {
            if (Main.projectile.IndexInRange(parentWhoAmI))
            {
                Projectile candidate = Main.projectile[parentWhoAmI];
                if (IsMatchingParent(candidate))
                    return candidate;
            }

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile candidate = Main.projectile[i];
                if (IsMatchingParent(candidate))
                {
                    parentWhoAmI = i;
                    return candidate;
                }
            }

            return null;
        }

        private bool IsMatchingParent(Projectile candidate)
        {
            return candidate.active
                && candidate.owner == parentOwner
                && candidate.identity == parentIdentity
                && candidate.ModProjectile is Saria;
        }

        private static bool IsLifecycleAuthority(Projectile projectile)
        {
            return Main.netMode == NetmodeID.SinglePlayer
                || (Main.netMode == NetmodeID.MultiplayerClient
                    && Main.myPlayer == projectile.owner);
        }

        private void Reset()
        {
            pendingInitialSync = false;
            phase = SariaAttackAttachmentPhase.None;
            parentOwner = -1;
            parentIdentity = -1;
            parentWhoAmI = -1;
            expectedAttackSequence = 0;
            expectedTransform = 0;
            expectedChannelAttack = 0;
            expectedAttackState = 0f;
            spawnFrame = 0;
            exitFrame = 0;
            lastParentFrame = -1;
            parentLookupTicks = 0;
            _releasePosition = Vector2.Zero;
            _hasReleasePosition = false;
        }
    }
}
