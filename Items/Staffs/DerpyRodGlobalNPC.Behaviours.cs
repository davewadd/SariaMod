using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class DerpyRodGlobalNPC
    {
        internal static bool IsNPCCombatMode(DerpyRodAIMode mode) => mode is DerpyRodAIMode.Follow
            or DerpyRodAIMode.AttackAndDefend or DerpyRodAIMode.Ignore or DerpyRodAIMode.Feral;

        internal static bool CanModeAttackNPC(DerpyRodAIMode mode, NPC target)
        {
            if (target == null || !target.active || target.life <= 0)
                return false;
            return mode switch
            {
                DerpyRodAIMode.Follow => !IsFriendlyTarget(target),
                DerpyRodAIMode.AttackAndDefend => IsGuardTarget(target),
                DerpyRodAIMode.Ignore => IsFriendlyTarget(target),
                DerpyRodAIMode.Feral => true,
                _ => false,
            };
        }

        private bool IsEligibleCombatTarget(NPC npc, NPC target)
        {
            return target != null && target.active && target.life > 0
                && target.whoAmI != npc.whoAmI && !IsFamilyMember(target)
                && (target.type == NPCID.TargetDummy || !target.dontTakeDamage && !target.immortal)
                && CanModeAttackNPC(AIMode, target);
        }

        private void UpdateControlledWormAppearance(NPC npc)
        {
            if (!IsWormAI(originalAIStyle))
                return;
            // Native fades sometimes require head movement, or a visible previous
            // segment. Controlled Stand/Patrol must finish that fade independently.
            if (npc.type is NPCID.EaterofWorldsHead or NPCID.EaterofWorldsBody or NPCID.EaterofWorldsTail
                or NPCID.TheDestroyer or NPCID.TheDestroyerBody or NPCID.TheDestroyerTail
                or NPCID.CultistDragonHead or NPCID.CultistDragonBody1 or NPCID.CultistDragonBody2
                or NPCID.CultistDragonBody3 or NPCID.CultistDragonBody4 or NPCID.CultistDragonTail
                or NPCID.BloodEelHead or NPCID.BloodEelBody or NPCID.BloodEelTail)
            {
                npc.alpha = Math.Max(0, npc.alpha - 42);
                if (npc.type is >= NPCID.CultistDragonHead and <= NPCID.CultistDragonTail
                    or >= NPCID.BloodEelHead and <= NPCID.BloodEelTail)
                    npc.dontTakeDamage = npc.alpha > 0;
            }
        }

        private void SeparateOverlappingSegment(NPC npc)
        {
            if (segmentHeadIndex < 0)
                return;
            int previousIndex = (int)npc.ai[1];
            if (previousIndex < 0 || previousIndex >= Main.maxNPCs || previousIndex == npc.whoAmI)
                return;
            NPC previous = Main.npc[previousIndex];
            if (!previous.active || !IsSameRodFamily(npc, previous)
                || Vector2.DistanceSquared(previous.Center, npc.Center) > 1f)
                return;
            Vector2 heading = previous.velocity;
            if (heading.LengthSquared() < 0.01f)
                heading = new Vector2(previous.direction < 0 ? -1f : 1f, 0f);
            else
                heading.Normalize();
            npc.Center = previous.Center - heading * Math.Max(16f, npc.width * npc.scale);
            npc.oldPosition = npc.position;
            npc.netUpdate = true;
        }

        private static void FaceWormMovement(NPC npc, Vector2 movement)
        {
            if (movement.LengthSquared() <= 0.0001f)
                return;
            npc.rotation = (float)Math.Atan2(movement.Y, movement.X) + 1.57f;
            if (movement.X == 0f)
                return;
            npc.direction = movement.X < 0f ? -1 : 1;
            if (npc.type is NPCID.WyvernHead or NPCID.CultistDragonHead or NPCID.BloodEelHead)
                npc.spriteDirection = -npc.direction;
        }

        private bool PrepareReturnToGuard(NPC npc)
        {
            Vector2 offset = guardPosition - npc.Center;
            float distance = offset.Length();
            if (distance <= FollowStopDistance)
            {
                StopNPC(npc);
                return false;
            }
            if (npc.noGravity || IsWormAI(originalAIStyle))
            {
                npc.velocity = offset * (Math.Min(6f, distance * 0.08f) / distance);
                if (IsWormAI(originalAIStyle))
                    FaceWormMovement(npc, npc.velocity);
                else
                    npc.direction = npc.spriteDirection = offset.X < 0 ? -1 : 1;
                UpdateMobilePlantAnchor(npc);
                return false;
            }
            int playerIndex = FindTargetPlayer(npc);
            if (playerIndex < 0)
            {
                StopNPC(npc);
                return false;
            }
            npc.aiStyle = originalAIStyle;
            npc.friendly = false;
            BeginPlayerRedirect(playerIndex, guardPosition);
            npc.target = playerIndex;
            followMovementTarget = true;
            return true;
        }

        private void PreparePlantPursuitAnchor(NPC npc, Vector2 destination)
        {
            if (originalAIStyle != 13)
                return;
            Vector2 anchor = new Vector2(npc.ai[0] * 16f + 8f, npc.ai[1] * 16f + 8f);
            Vector2 offset = destination - anchor;
            float distance = offset.Length();
            if (distance > 120f)
                MovePlantAnchor(npc, offset * (Math.Min(4f, distance - 120f) / distance));
        }

        private static bool DealControlledContactDamage(NPC attacker, NPC victim)
        {
            if (attacker.damage <= 0 || victim.dontTakeDamage || victim.dontTakeDamageFromHostiles
                || victim.immortal || victim.immune[255] > 0
                || NPCLoader.CanHitNPC(attacker, victim) == false)
                return false;
            int damage = Main.DamageVar(attacker.damage);
            float knockBack = 4f;
            bool critical = false;
            int direction = attacker.Center.X < victim.Center.X ? 1 : -1;
            NPCLoader.ModifyHitNPC(attacker, victim, ref damage, ref knockBack, ref critical);
            double dealt = victim.StrikeNPCNoInteraction(damage, knockBack, direction, critical);
            victim.immune[255] = FriendlyContactCooldownTicks;
            victim.netUpdate = true;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.StrikeNPC, -1, -1, null, victim.whoAmI,
                    damage, knockBack, direction, critical ? 1 : 0);
            NPCLoader.OnHitNPC(attacker, victim, (int)dealt, knockBack, critical);
            return dealt > 0;
        }
    }
}
