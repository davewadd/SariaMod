using System.IO;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SariaMod.Items.Strange
{
    public class DerpyRodGlobalProjectile : GlobalProjectile
    {
        public override bool InstancePerEntity => true;

        public bool IsDerpyRodProjectile;
        public DerpyRodAIMode SourceAIMode = DerpyRodAIMode.Stand;
        internal bool HasDerpyRodSource { get; private set; }
        internal int SourceOwnerIndex { get; private set; } = -1;
        internal int SourceFamilyId { get; private set; }
        internal int SourceNPCIndex { get; private set; } = -1;
        internal DerpyRodCondition SourceCondition { get; private set; }
        internal int SourceDurationSeconds { get; private set; }
        internal int SourceHealthPercent { get; private set; } = 100;
        internal int SourceConditionTicks { get; private set; }

        public override void SetDefaults(Projectile projectile)
        {
            IsDerpyRodProjectile = false;
            SourceAIMode = DerpyRodAIMode.Stand;
            HasDerpyRodSource = false;
            SourceOwnerIndex = -1;
            SourceFamilyId = 0;
            SourceNPCIndex = -1;
            SourceCondition = DerpyRodCondition.None;
            SourceDurationSeconds = 0;
            SourceHealthPercent = 100;
            SourceConditionTicks = 0;
        }

        public override void OnSpawn(Projectile projectile, IEntitySource source)
        {
            if (source is EntitySource_Parent parentSource)
            {
                if (parentSource.Entity is NPC parentNPC)
                {
                    DerpyRodGlobalNPC derpyNPC = parentNPC.GetGlobalNPC<DerpyRodGlobalNPC>();
                    if (derpyNPC.IsDerpyRodSpawned && DerpyRodGlobalNPC.IsFollowMovementTargetActive)
                    {
                        // A follow slot is movement-only. This also covers NPC
                        // AIs whose attack branch does not consult line of sight.
                        projectile.active = false;
                        return;
                    }

                    if (derpyNPC.IsDerpyRodSpawned)
                    {
                        InheritSource(projectile, derpyNPC.AIMode, derpyNPC.OwnerPlayerIndex, derpyNPC.FamilyId);
                        SourceNPCIndex = derpyNPC.ControllerIndex(parentNPC);
                        SourceCondition = derpyNPC.Condition;
                        SourceDurationSeconds = derpyNPC.DurationSeconds;
                        SourceHealthPercent = derpyNPC.SpawnHealthPercent;
                        SourceConditionTicks = derpyNPC.GetConditionTicks(parentNPC);
                    }
                }
                else if (parentSource.Entity is Projectile parentProjectile)
                {
                    DerpyRodGlobalProjectile parentGlobal = parentProjectile.GetGlobalProjectile<DerpyRodGlobalProjectile>();
                    if (parentGlobal.HasDerpyRodSource)
                    {
                        InheritSource(projectile, parentGlobal.SourceAIMode, parentGlobal.SourceOwnerIndex, parentGlobal.SourceFamilyId);
                        SourceNPCIndex = parentGlobal.SourceNPCIndex;
                        SourceCondition = parentGlobal.SourceCondition;
                        SourceDurationSeconds = parentGlobal.SourceDurationSeconds;
                        SourceHealthPercent = parentGlobal.SourceHealthPercent;
                        SourceConditionTicks = parentGlobal.SourceConditionTicks;
                    }
                }
            }
        }

        public override void PostAI(Projectile projectile)
        {
            if (SourceConditionTicks > 0)
                SourceConditionTicks--;
            if (IsDerpyRodProjectile)
                ApplyFriendlyFlags(projectile);
        }

        public override bool? CanHitNPC(Projectile projectile, NPC target)
        {
            if (!HasDerpyRodSource)
                return null;

            DerpyRodGlobalNPC targetGlobal = target.GetGlobalNPC<DerpyRodGlobalNPC>();
            if (targetGlobal.IsDerpyRodSpawned && SourceFamilyId != 0
                && targetGlobal.FamilyId == SourceFamilyId)
                return false;

            if (!IsDerpyRodProjectile)
                return null;

            return DerpyRodGlobalNPC.CanModeAttackNPC(SourceAIMode, target);
        }

        public override bool CanHitPlayer(Projectile projectile, Player target)
        {
            return !IsDerpyRodProjectile;
        }

        public override bool CanHitPvp(Projectile projectile, Player target)
        {
            return !IsDerpyRodProjectile;
        }

        public override void SendExtraAI(
            Projectile projectile,
            BitWriter bitWriter,
            BinaryWriter binaryWriter)
        {
            bitWriter.WriteBit(HasDerpyRodSource);
            if (HasDerpyRodSource)
            {
                binaryWriter.Write((byte)SourceAIMode);
                binaryWriter.Write((byte)(SourceOwnerIndex < 0 ? 255 : SourceOwnerIndex));
                binaryWriter.Write(SourceFamilyId);
                binaryWriter.Write((short)SourceNPCIndex);
                binaryWriter.Write((byte)SourceCondition);
                binaryWriter.Write((short)SourceDurationSeconds);
                binaryWriter.Write((byte)SourceHealthPercent);
                binaryWriter.Write(SourceConditionTicks);
            }
        }

        public override void ReceiveExtraAI(
            Projectile projectile,
            BitReader bitReader,
            BinaryReader binaryReader)
        {
            HasDerpyRodSource = bitReader.ReadBit();
            SourceAIMode = HasDerpyRodSource
                ? (DerpyRodAIMode)binaryReader.ReadByte()
                : DerpyRodAIMode.Stand;
            int owner = HasDerpyRodSource ? binaryReader.ReadByte() : 255;
            SourceOwnerIndex = owner == 255 ? -1 : owner;
            SourceFamilyId = HasDerpyRodSource ? binaryReader.ReadInt32() : 0;
            SourceNPCIndex = HasDerpyRodSource ? binaryReader.ReadInt16() : -1;
            SourceCondition = HasDerpyRodSource ? (DerpyRodCondition)binaryReader.ReadByte() : DerpyRodCondition.None;
            SourceDurationSeconds = HasDerpyRodSource ? binaryReader.ReadInt16() : 0;
            SourceHealthPercent = HasDerpyRodSource ? binaryReader.ReadByte() : 100;
            SourceConditionTicks = HasDerpyRodSource ? binaryReader.ReadInt32() : 0;
            IsDerpyRodProjectile = HasDerpyRodSource && UsesFriendlyMode(SourceAIMode);

            if (IsDerpyRodProjectile)
                ApplyFriendlyFlags(projectile);
        }

        private void InheritSource(Projectile projectile, DerpyRodAIMode aiMode, int owner, int family)
        {
            HasDerpyRodSource = true;
            SourceAIMode = aiMode;
            SourceOwnerIndex = owner;
            SourceFamilyId = family;
            IsDerpyRodProjectile = UsesFriendlyMode(aiMode);
            if (IsDerpyRodProjectile)
                ApplyFriendlyFlags(projectile);
            projectile.netUpdate = true;
        }

        private static bool UsesFriendlyMode(DerpyRodAIMode mode) => DerpyRodGlobalNPC.IsNPCCombatMode(mode);

        private static void ApplyFriendlyFlags(Projectile projectile)
        {
            projectile.friendly = true;
            projectile.hostile = false;
            // Native explosive self-damage bypasses player hit hooks, but
            // excludes NPC projectiles. Keep these shots attributed to NPCs.
            projectile.npcProj = true;
        }

        private static bool IsFriendlyTarget(NPC npc)
        {
            return npc.friendly || npc.type == NPCID.TargetDummy;
        }

        private static bool IsGuardTarget(NPC npc)
        {
            return npc.type == NPCID.TargetDummy || !IsFriendlyTarget(npc);
        }

    }
}
