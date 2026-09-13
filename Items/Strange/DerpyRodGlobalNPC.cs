using System;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SariaMod.Items.Strange
{
    public class DerpyRodGlobalNPC : GlobalNPC
    {
        private const float CombatTargetRange = 1200f;
        private const float GuardRadius = 600f;
        private const float FollowDistance = 80f;
        private const float FollowTeleportDistance = 1200f;
        private const float FollowStopDistance = 12f;
        private const float PatrolSpeed = 1.8f;
        private const float PatrolTurnDistance = 240f;
        private const int FriendlyContactCooldownTicks = 30;
        private const int FriendlyContactHitboxPadding = 8;

        private static bool redirectedPlayer;
        private static int redirectedPlayerIndex = -1;
        private static Vector2 redirectedPlayerPosition;
        private static Vector2 redirectedPlayerVelocity;
        private static bool followMovementTarget;

        private bool followingTarget;
        private bool ignoreTarget;
        private float patrolDistance;
        private int friendlyContactAttackCooldown;
        private int friendlyContactDefenseCooldown;
        private Vector2 guardPosition;
        private bool atFollowDestination;
        private int originalAIStyle;

        public override bool InstancePerEntity => true;

        public override void Load()
        {
            On.Terraria.Collision.CanHitLine += ForceFollowTargetLineInvisible;
        }

        public override void Unload()
        {
            On.Terraria.Collision.CanHitLine -= ForceFollowTargetLineInvisible;
            followMovementTarget = false;
        }

        public bool IsDerpyRodSpawned;
        public int OwnerPlayerIndex = -1;
        public DerpyRodAIMode AIMode = DerpyRodAIMode.Stand;
        public DerpyRodCondition Condition = DerpyRodCondition.None;
        public int DurationSeconds;
        public int PatrolDirection = 1;

        internal static bool IsFollowMovementTargetActive => followMovementTarget;

        public override void SetDefaults(NPC npc)
        {
            IsDerpyRodSpawned = false;
            OwnerPlayerIndex = -1;
            AIMode = DerpyRodAIMode.Stand;
            Condition = DerpyRodCondition.None;
            DurationSeconds = 0;
            PatrolDirection = 1;
            followingTarget = false;
            ignoreTarget = false;
            patrolDistance = 0f;
            friendlyContactAttackCooldown = 0;
            friendlyContactDefenseCooldown = 0;
            guardPosition = Vector2.Zero;
            atFollowDestination = false;
            originalAIStyle = npc.aiStyle;
        }

        public void Configure(
            NPC npc,
            int ownerPlayerIndex,
            DerpyRodAIMode aiMode,
            DerpyRodCondition condition,
            int durationSeconds)
        {
            IsDerpyRodSpawned = true;
            OwnerPlayerIndex = ownerPlayerIndex;
            AIMode = aiMode;
            Condition = condition;
            DurationSeconds = durationSeconds;
            PatrolDirection = npc.direction < 0 ? -1 : 1;
            patrolDistance = 0f;
            friendlyContactAttackCooldown = 0;
            friendlyContactDefenseCooldown = 0;
            guardPosition = npc.Center;
            atFollowDestination = false;
            originalAIStyle = npc.aiStyle;

            if (aiMode == DerpyRodAIMode.Stand)
            {
                // This is intentionally the original Derpy Rod setup. Stand does
                // not run a replacement AI or keep resetting velocity each tick.
                npc.friendly = false;
                npc.aiStyle = 0;
                npc.velocity = Vector2.Zero;
                npc.netUpdate = true;
                return;
            }

            npc.netAlways = true;
            npc.friendly = aiMode == DerpyRodAIMode.Follow;
            if (aiMode == DerpyRodAIMode.Patrol)
                npc.aiStyle = 0;
            npc.velocity = Vector2.Zero;
            npc.netUpdate = true;
        }

        public override bool CheckActive(NPC npc)
        {
            if (!IsDerpyRodSpawned || AIMode == DerpyRodAIMode.Stand || npc.life <= 0)
                return true;

            // Derpy Rod NPCs are controlled training companions. Keep them active
            // even when they leave the screen so Follow can bring them back.
            npc.timeLeft = 750;
            npc.netAlways = true;
            return false;
        }

        private static bool ForceFollowTargetLineInvisible(
            On.Terraria.Collision.orig_CanHitLine orig,
            Vector2 position1,
            int width1,
            int height1,
            Vector2 position2,
            int width2,
            int height2)
        {
            if (followMovementTarget)
                return false;

            return orig(position1, width1, height1, position2, width2, height2);
        }

        public bool UsesFriendlyProjectiles(NPC npc)
        {
            return IsDerpyRodSpawned
                && (AIMode == DerpyRodAIMode.Follow
                    || AIMode == DerpyRodAIMode.Ignore
                    || AIMode == DerpyRodAIMode.AttackAndDefend);
        }

        public bool CanFriendlyProjectileHit(NPC target)
        {
            if (!IsDerpyRodSpawned || target == null || !target.active)
                return false;

            return AIMode switch
            {
                DerpyRodAIMode.Follow => !IsFriendlyTarget(target),
                DerpyRodAIMode.Ignore => IsFriendlyTarget(target),
                DerpyRodAIMode.AttackAndDefend => IsGuardTarget(target),
                _ => false,
            };
        }

        public override bool PreAI(NPC npc)
        {
            RestoreRedirectedPlayer();
            followMovementTarget = false;
            followingTarget = false;
            ignoreTarget = false;
            atFollowDestination = false;

            if (!IsDerpyRodSpawned)
                return true;

            if (AIMode == DerpyRodAIMode.Stand)
            {
                npc.aiStyle = 0;
                return true;
            }

            npc.timeLeft = 750;
            npc.netAlways = true;
            npc.friendly = AIMode == DerpyRodAIMode.Follow;

            switch (AIMode)
            {
                case DerpyRodAIMode.Patrol:
                    StopNPC(npc);
                    return false;

                case DerpyRodAIMode.Aggressive:
                    return true;

                case DerpyRodAIMode.Follow:
                    return PrepareFollowAI(npc);

                case DerpyRodAIMode.Ignore:
                    return PrepareIgnoreAI(npc);

                case DerpyRodAIMode.AttackAndDefend:
                    return PrepareAttackAndDefendAI(npc);

                default:
                    StopNPC(npc);
                    return false;
            }
        }

        public override void PostAI(NPC npc)
        {
            RestoreRedirectedPlayer();

            if (IsDerpyRodSpawned && npc.type == NPCID.DemonEye && Main.dayTime)
            {
                // Derpy Rod Demon Eyes stay available for daytime testing instead of
                // inheriting vanilla's upward escape behavior when the sun is out.
                npc.velocity.Y = 0f;
                npc.timeLeft = 750;
            }

            if (!IsDerpyRodSpawned || AIMode == DerpyRodAIMode.Stand)
                return;

            if (friendlyContactAttackCooldown > 0)
                friendlyContactAttackCooldown--;
            if (friendlyContactDefenseCooldown > 0)
                friendlyContactDefenseCooldown--;

            if (AIMode == DerpyRodAIMode.Patrol)
            {
                UpdatePatrolMovement(npc);
                return;
            }

            if (AIMode == DerpyRodAIMode.Follow)
            {
                npc.friendly = true;
                followMovementTarget = false;
                if (!OwnerIsValid())
                {
                    StopNPC(npc);
                }
                else if (followingTarget)
                {
                    Vector2 targetCenter = GetFollowTargetCenter(npc);
                    if (Vector2.DistanceSquared(npc.Center, targetCenter)
                        > FollowTeleportDistance * FollowTeleportDistance)
                        TryTeleportToFollowSlot(npc, targetCenter);
                }
                else
                {
                    Vector2 targetCenter = GetFollowTargetCenter(npc);
                    if (atFollowDestination
                        || Vector2.DistanceSquared(npc.Center, targetCenter)
                        <= FollowStopDistance * FollowStopDistance)
                    {
                        Vector2 targetPosition = targetCenter
                            - new Vector2(npc.width * 0.5f, npc.height * 0.5f);
                        if (IsSafeTeleportPosition(targetPosition, npc.width, npc.height))
                        {
                            npc.position = targetPosition;
                            atFollowDestination = true;
                            EnterFollowStand(npc);
                        }
                    }
                }
                ApplyFriendlyContactDamage(npc);
                return;
            }

            npc.friendly = false;
            if (AIMode == DerpyRodAIMode.AttackAndDefend)
            {
                if (followingTarget)
                    KeepInsideGuardRadius(npc);
                else
                    StopNPC(npc);
            }
            else if (AIMode == DerpyRodAIMode.Ignore && !ignoreTarget)
            {
                StopNPC(npc);
            }
        }

        public override bool CanHitPlayer(NPC npc, Player target, ref int cooldownSlot)
        {
            if (IsDerpyRodSpawned
                && (AIMode == DerpyRodAIMode.Follow
                    || AIMode == DerpyRodAIMode.Ignore
                    || AIMode == DerpyRodAIMode.AttackAndDefend))
            {
                return false;
            }

            return true;
        }

        public override bool? CanHitNPC(NPC npc, NPC target)
        {
            if (!IsDerpyRodSpawned || target == null || !target.active)
                return null;

            if (AIMode == DerpyRodAIMode.Follow && !IsFriendlyTarget(target))
                return true;
            if (AIMode == DerpyRodAIMode.Ignore && IsFriendlyTarget(target))
                return true;
            if (AIMode == DerpyRodAIMode.AttackAndDefend && IsGuardTarget(target))
                return true;

            return null;
        }

        public override void SendExtraAI(NPC npc, BitWriter bitWriter, BinaryWriter binaryWriter)
        {
            bitWriter.WriteBit(IsDerpyRodSpawned);
            if (!IsDerpyRodSpawned)
                return;

            binaryWriter.Write((byte)(OwnerPlayerIndex < 0 ? 255 : OwnerPlayerIndex));
            binaryWriter.Write((byte)AIMode);
            binaryWriter.Write((byte)Condition);
            binaryWriter.Write((short)DurationSeconds);
            binaryWriter.Write((byte)(PatrolDirection < 0 ? 255 : 1));
            binaryWriter.Write(guardPosition.X);
            binaryWriter.Write(guardPosition.Y);
        }

        public override void ReceiveExtraAI(NPC npc, BitReader bitReader, BinaryReader binaryReader)
        {
            IsDerpyRodSpawned = bitReader.ReadBit();
            if (!IsDerpyRodSpawned)
            {
                OwnerPlayerIndex = -1;
                AIMode = DerpyRodAIMode.Stand;
                Condition = DerpyRodCondition.None;
                DurationSeconds = 0;
                PatrolDirection = 1;
                return;
            }

            int savedOwner = binaryReader.ReadByte();
            OwnerPlayerIndex = savedOwner == 255 ? -1 : savedOwner;
            AIMode = (DerpyRodAIMode)binaryReader.ReadByte();
            Condition = (DerpyRodCondition)binaryReader.ReadByte();
            DurationSeconds = binaryReader.ReadInt16();
            PatrolDirection = binaryReader.ReadByte() == 255 ? -1 : 1;
            guardPosition = new Vector2(binaryReader.ReadSingle(), binaryReader.ReadSingle());
        }

        private bool PrepareFollowAI(NPC npc)
        {
            if (!OwnerIsValid())
            {
                StopNPC(npc);
                return false;
            }

            Vector2 targetCenter = GetFollowTargetCenter(npc);
            bool tooFarFromFollowSlot = Vector2.DistanceSquared(npc.Center, targetCenter)
                > FollowTeleportDistance * FollowTeleportDistance;

            if (tooFarFromFollowSlot && TryTeleportToFollowSlot(npc, targetCenter))
                return false;

            NPC target = FindNearestNPC(npc, wantFriendly: false, maxRange: CombatTargetRange);
            int targetPlayerIndex = OwnerPlayerIndex;

            if (target != null)
            {
                // With a target, use the selected NPC's normal attack AI. The
                // owner's player copy is placed at the hostile NPC and restored
                // immediately after this NPC's AI update.
                npc.friendly = false;
                npc.aiStyle = originalAIStyle;
                followMovementTarget = false;
                BeginPlayerRedirect(targetPlayerIndex, target.Center);
                npc.target = targetPlayerIndex;
                followingTarget = true;
                return true;
            }

            if (Vector2.DistanceSquared(npc.Center, targetCenter)
                <= FollowStopDistance * FollowStopDistance)
            {
                Vector2 targetPosition = targetCenter
                    - new Vector2(npc.width * 0.5f, npc.height * 0.5f);
                if (IsSafeTeleportPosition(targetPosition, npc.width, npc.height))
                {
                    npc.position = targetPosition;
                    atFollowDestination = true;
                    EnterFollowStand(npc);
                    return false;
                }
            }

            // The follower slot is a real vanilla-AI movement target, but it is
            // deliberately invisible to all collision/line-of-sight checks while
            // this AI update runs. That makes ranged NPCs walk toward the slot
            // without treating it as something to attack.
            npc.friendly = false;
            npc.aiStyle = originalAIStyle;
            BeginPlayerRedirect(targetPlayerIndex, targetCenter);
            npc.target = targetPlayerIndex;
            followMovementTarget = true;
            return true;
        }

        private bool PrepareIgnoreAI(NPC npc)
        {
            NPC target = FindNearestNPC(npc, wantFriendly: true, maxRange: CombatTargetRange);
            if (target == null)
            {
                StopNPC(npc);
                return false;
            }

            int targetPlayerIndex = FindTargetPlayer(npc);
            if (targetPlayerIndex < 0)
            {
                StopNPC(npc);
                return false;
            }

            BeginPlayerRedirect(targetPlayerIndex, target.Center);
            npc.target = targetPlayerIndex;
            ignoreTarget = true;
            return true;
        }

        private bool PrepareAttackAndDefendAI(NPC npc)
        {
            NPC hostileTarget = FindNearestNPC(
                npc,
                wantFriendly: false,
                maxRange: GuardRadius);
            NPC target = hostileTarget ?? FindTrainingDummy(npc, GuardRadius);
            if (target == null)
            {
                StopNPC(npc);
                return false;
            }

            int targetPlayerIndex = FindTargetPlayer(npc);
            if (targetPlayerIndex < 0)
            {
                StopNPC(npc);
                return false;
            }

            BeginPlayerRedirect(targetPlayerIndex, target.Center);
            npc.target = targetPlayerIndex;
            followingTarget = true;
            return true;
        }

        private static Vector2 GetFollowTargetCenter(NPC npc)
        {
            Player owner = Main.player[npc.GetGlobalNPC<DerpyRodGlobalNPC>().OwnerPlayerIndex];
            float facingDirection = owner.direction < 0 ? -1f : 1f;
            int followerCount = 0;
            int followerSlot = 0;

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC candidate = Main.npc[i];
                if (!candidate.active)
                    continue;

                DerpyRodGlobalNPC candidateGlobal = candidate.GetGlobalNPC<DerpyRodGlobalNPC>();
                if (!candidateGlobal.IsDerpyRodSpawned
                    || candidateGlobal.AIMode != DerpyRodAIMode.Follow
                    || candidateGlobal.OwnerPlayerIndex != npc.GetGlobalNPC<DerpyRodGlobalNPC>().OwnerPlayerIndex)
                {
                    continue;
                }

                followerCount++;
                if (candidate.whoAmI < npc.whoAmI)
                    followerSlot++;
            }

            float sideOffset = (followerSlot - (followerCount - 1) * 0.5f) * 36f;
            return owner.Center + new Vector2(-facingDirection * FollowDistance, sideOffset);
        }

        private void UpdatePatrolMovement(NPC npc)
        {
            float speed = npc.noGravity ? 2.4f : PatrolSpeed;
            Vector2 start = new Vector2(npc.position.X, npc.oldPosition.Y);
            Vector2 requestedMovement = new Vector2(PatrolDirection * speed, 0f);
            Vector2 resolvedMovement = Collision.TileCollision(
                start,
                requestedMovement,
                npc.width,
                npc.height,
                fallThrough: false,
                fall2: false,
                gravDir: 1);

            npc.position = start + resolvedMovement;
            npc.velocity = Vector2.Zero;
            npc.target = Main.maxPlayers;
            npc.direction = PatrolDirection;
            patrolDistance += Math.Abs(resolvedMovement.X);

            if (Math.Abs(resolvedMovement.X) < speed * 0.5f
                || patrolDistance >= PatrolTurnDistance)
            {
                PatrolDirection *= -1;
                patrolDistance = 0f;
                npc.direction = PatrolDirection;
                npc.netUpdate = true;
            }
        }

        private static void StopNPC(NPC npc)
        {
            npc.velocity = Vector2.Zero;
            npc.target = Main.maxPlayers;
        }

        private void EnterFollowStand(NPC npc)
        {
            npc.aiStyle = 0;
            StopNPC(npc);
        }

        private static bool TryTeleportToFollowSlot(NPC npc, Vector2 targetCenter)
        {
            Vector2 targetPosition = targetCenter
                - new Vector2(npc.width * 0.5f, npc.height * 0.5f);
            if (!IsSafeTeleportPosition(targetPosition, npc.width, npc.height))
                return false;

            npc.position = targetPosition;
            npc.velocity = Vector2.Zero;
            npc.target = Main.maxPlayers;
            npc.collideX = false;
            npc.collideY = false;
            npc.netUpdate = true;
            return true;
        }

        private static bool IsSafeTeleportPosition(Vector2 position, int width, int height)
        {
            if (position.X < 0f
                || position.Y < 0f
                || position.X + width > Main.maxTilesX * 16f
                || position.Y + height > Main.maxTilesY * 16f)
            {
                return false;
            }

            return !Collision.SolidCollision(position, width, height, true);
        }

        private static void BeginPlayerRedirect(int playerIndex, Vector2 targetCenter)
        {
            if (playerIndex < 0 || playerIndex >= Main.maxPlayers)
                return;

            Player targetPlayer = Main.player[playerIndex];
            redirectedPlayer = true;
            redirectedPlayerIndex = playerIndex;
            redirectedPlayerPosition = targetPlayer.position;
            redirectedPlayerVelocity = targetPlayer.velocity;
            targetPlayer.position = targetCenter - new Vector2(targetPlayer.width * 0.5f, targetPlayer.height * 0.5f);
            targetPlayer.velocity = Vector2.Zero;
        }

        private static NPC FindTrainingDummy(NPC npc, float maxRange)
        {
            NPC closest = null;
            float closestDistance = maxRange * maxRange;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC candidate = Main.npc[i];
                if (!candidate.active || candidate.type != NPCID.TargetDummy || candidate.life <= 0)
                    continue;

                float distance = Vector2.DistanceSquared(npc.Center, candidate.Center);
                if (distance >= closestDistance)
                    continue;

                closest = candidate;
                closestDistance = distance;
            }

            return closest;
        }

        private static NPC FindNearestNPC(
            NPC npc,
            bool wantFriendly,
            float maxRange)
        {
            NPC closest = null;
            float closestDistance = maxRange * maxRange;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC candidate = Main.npc[i];
                if (!candidate.active
                    || candidate.whoAmI == npc.whoAmI
                    || candidate.life <= 0
                    || IsFriendlyTarget(candidate) != wantFriendly)
                {
                    continue;
                }

                float distance = Vector2.DistanceSquared(npc.Center, candidate.Center);
                if (distance >= closestDistance)
                    continue;

                closest = candidate;
                closestDistance = distance;
            }

            return closest;
        }

        private static bool IsFriendlyTarget(NPC npc)
        {
            return npc.friendly || npc.type == NPCID.TargetDummy;
        }

        private static bool IsGuardTarget(NPC npc)
        {
            return npc.type == NPCID.TargetDummy || !IsFriendlyTarget(npc);
        }

        private void KeepInsideGuardRadius(NPC npc)
        {
            Vector2 offset = npc.Center - guardPosition;
            float distance = offset.Length();
            if (distance <= GuardRadius || distance <= 0.01f)
                return;

            npc.Center = guardPosition + offset * (GuardRadius / distance);
            npc.velocity = Vector2.Zero;
            npc.netUpdate = true;
        }

        private void ApplyFriendlyContactDamage(NPC npc)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || npc.damage <= 0)
                return;

            Rectangle contactHitbox = npc.Hitbox;
            contactHitbox.Inflate(FriendlyContactHitboxPadding, FriendlyContactHitboxPadding);

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC target = Main.npc[i];
                if (!target.active
                    || target.life <= 0
                    || target.whoAmI == npc.whoAmI
                    || IsFriendlyTarget(target)
                    || !contactHitbox.Intersects(target.Hitbox))
                {
                    continue;
                }

                if (friendlyContactAttackCooldown <= 0)
                {
                    int damage = Math.Max(1, npc.damage);
                    int hitDirection = npc.Center.X < target.Center.X ? 1 : -1;
                    target.StrikeNPC(damage, 4f, hitDirection);
                    friendlyContactAttackCooldown = FriendlyContactCooldownTicks;
                    target.netUpdate = true;
                }

                if (friendlyContactDefenseCooldown <= 0 && target.damage > 0)
                {
                    int hitDirection = target.Center.X < npc.Center.X ? 1 : -1;
                    npc.StrikeNPC(Math.Max(1, target.damage), 4f, hitDirection);
                    friendlyContactDefenseCooldown = FriendlyContactCooldownTicks;
                    npc.netUpdate = true;
                }

                if (!npc.active)
                    return;
            }
        }

        private int FindTargetPlayer(NPC npc)
        {
            if (OwnerIsValid())
                return OwnerPlayerIndex;

            int closestPlayer = -1;
            float closestDistance = float.MaxValue;
            for (int i = 0; i < Main.maxPlayers; i++)
            {
                Player player = Main.player[i];
                if (!player.active || player.dead || player.ghost)
                    continue;

                float distance = Vector2.DistanceSquared(npc.Center, player.Center);
                if (distance >= closestDistance)
                    continue;

                closestPlayer = i;
                closestDistance = distance;
            }

            return closestPlayer;
        }

        private bool OwnerIsValid()
        {
            return OwnerPlayerIndex >= 0
                && OwnerPlayerIndex < Main.maxPlayers
                && Main.player[OwnerPlayerIndex].active
                && !Main.player[OwnerPlayerIndex].dead
                && !Main.player[OwnerPlayerIndex].ghost;
        }

        private static void RestoreRedirectedPlayer()
        {
            if (!redirectedPlayer)
                return;

            if (redirectedPlayerIndex >= 0 && redirectedPlayerIndex < Main.maxPlayers)
            {
                Player player = Main.player[redirectedPlayerIndex];
                if (player != null)
                {
                    player.position = redirectedPlayerPosition;
                    player.velocity = redirectedPlayerVelocity;
                }
            }

            redirectedPlayer = false;
            redirectedPlayerIndex = -1;
            redirectedPlayerPosition = Vector2.Zero;
            redirectedPlayerVelocity = Vector2.Zero;
        }
    }
}
